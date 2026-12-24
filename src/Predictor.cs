using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Endless
{
    /// <summary>
    /// A small language model on this computer that says which words fit the sentence so far. It runs in llama.cpp,
    /// a separate program that the user already has. One question for each word is enough: the answer covers
    /// every word that could come next, so letters typed later only look it up.
    /// </summary>
    internal sealed class Predictor : IDisposable
    {
        internal const string ModelName = "Gemma 3 270M";
        internal const string ModelTerms = "https://ai.google.dev/gemma/terms";
        internal const string RuntimePage = "https://github.com/ggml-org/llama.cpp/releases/latest";
        internal const long ModelBytes = 291543744;
        /// <summary>Tests replace these with a pretend server.</summary>
        internal static string ModelAddress = "https://huggingface.co/ggml-org/gemma-3-270m-GGUF/resolve/main/gemma-3-270m-Q8_0.gguf";
        internal static string ModelHash = "e00cf79514204dfe2f4d6943f277ffea7fd8a4c8e955b4b7a869cfc157694881";

        internal const string Off = "off", Starting = "starting", Ready = "ready", Failed = "failed";
        private const int Asked = 4000;      // Words, or beginnings of words, in each answer.
        private const int Remembered = 6;    // Answers.
        private const int Restarts = 2;

        private readonly Settings settings;
        private readonly string folder;
        private readonly object gate = new object();
        private readonly LinkedList<KeyValuePair<string, Fit>> answers = new LinkedList<KeyValuePair<string, Fit>>();
        private readonly Dictionary<string, int> firsts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly string secret = Guid.NewGuid().ToString("N");
        private Process process;
        private IntPtr job;
        private Thread worker;
        private string waiting;
        private volatile string address;
        private volatile string state = Off;
        private int restarts;
        private bool closed;

        internal string State { get { return state; } }
        /// <summary>Raised on any thread when State changes.</summary>
        internal event Action Changed;

        internal Predictor(Settings settings, string folder)
        {
            this.settings = settings;
            this.folder = Path.Combine(folder, "model");
        }

        // ---- What is there -----------------------------------------------------------------------

        internal string ModelPath { get { return Path.Combine(folder, "gemma-3-270m-Q8_0.gguf"); } }
        internal bool HasModel { get { return File.Exists(ModelPath); } }

        internal static bool IsRuntime(string path)
        {
            string name = Path.GetFileName(path ?? "").ToLowerInvariant();
            return (name == "llama-server.exe" || name == "llama.exe") && File.Exists(path);
        }

        /// <summary>The llama.cpp to use: the chosen one, or the first one in the usual places. Null when there is none.</summary>
        internal static string FindRuntime(string chosen)
        {
            if (IsRuntime(chosen)) return chosen;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            List<string> folders = new List<string>();
            foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (part.Trim().Length > 0) folders.Add(part.Trim().Trim('"'));
            folders.Add(Path.Combine(local, @"Microsoft\WinGet\Links"));
            folders.Add(Path.Combine(home, @"scoop\shims"));
            folders.Add(Path.Combine(local, @"Programs\llama.cpp"));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "llama.cpp"));
            folders.Add(@"C:\llama.cpp");
            folders.Add(Path.Combine(home, "llama.cpp"));
            // Other programs that bring their own copy.
            folders.AddRange(Below(Path.Combine(local, @"hermes\runtimes\llamacpp")));
            folders.Add(Path.Combine(home, @".unsloth\llama.cpp\build\bin\Release"));
            foreach (string name in new string[] { "llama-server.exe", "llama.exe" })
                foreach (string place in folders)
                {
                    try { string path = Path.Combine(place, name); if (Path.IsPathRooted(path) && File.Exists(path)) return path; }
                    catch (ArgumentException) { } // PATH can contain anything.
                }
            return null;
        }

        /// <summary>Folders in a folder, the newest first.</summary>
        private static List<string> Below(string parent)
        {
            List<string> found = new List<string>();
            try
            {
                if (!Directory.Exists(parent)) return found;
                found.AddRange(Directory.GetDirectories(parent));
                found.Sort(delegate(string a, string b) { return Directory.GetLastWriteTimeUtc(b).CompareTo(Directory.GetLastWriteTimeUtc(a)); });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return found;
        }

        /// <summary>Downloads the model and checks that it is exactly the expected file. Throws with a readable message.</summary>
        /// <returns>False when it was stopped.</returns>
        internal bool Download(Action<int> progress, Func<bool> stop)
        {
            Directory.CreateDirectory(folder);
            string fresh = ModelPath + ".new";
            HttpWebRequest request = null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                request = (HttpWebRequest)WebRequest.Create(ModelAddress);
                request.UserAgent = "EndlessWrite";
                request.Timeout = request.ReadWriteTimeout = 30000;
                string hash;
                using (WebResponse response = request.GetResponse())
                using (Stream from = response.GetResponseStream())
                using (FileStream to = File.Create(fresh))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] buffer = new byte[1 << 17];
                    long done = 0;
                    int read, shown = -1;
                    while ((read = Read(from, buffer)) > 0)
                    {
                        if (stop()) { request.Abort(); return false; }
                        done += read;
                        if (done > ModelBytes) { request.Abort(); break; }
                        to.Write(buffer, 0, read);
                        sha.TransformBlock(buffer, 0, read, null, 0);
                        int percent = (int)(done * 100 / ModelBytes);
                        if (percent != shown) { shown = percent; progress(Math.Min(99, percent)); }
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
                if (hash != ModelHash) throw new InvalidDataException("The downloaded file was not the expected one, so it was deleted. Try again later.");
                if (File.Exists(ModelPath)) File.Delete(ModelPath);
                File.Move(fresh, ModelPath);
                return true;
            }
            catch (WebException) { throw new InvalidDataException("Download failed. Check your internet connection and try again."); }
            finally
            {
                if (request != null) request.Abort();
                if (File.Exists(fresh)) File.Delete(fresh);
            }
        }

        private static int Read(Stream from, byte[] buffer)
        {
            try { return from.Read(buffer, 0, buffer.Length); }
            catch (IOException error) { throw new WebException(error.Message, error); }
        }

        internal void RemoveModel()
        {
            Stop();
            File.Delete(ModelPath);
        }

        // ---- Running it --------------------------------------------------------------------------

        /// <summary>Starts or stops llama.cpp to match the settings. Returns at once.</summary>
        internal void Apply()
        {
            Stop();
            if (!settings.LocalModel) return;
            lock (gate)
            {
                if (closed) return;
                restarts = 0;
                Launch();
            }
            Tell();
        }

        /// <summary>Call it inside the lock.</summary>
        private void Launch()
        {
            string runtime = FindRuntime(settings.LlamaPath);
            state = Failed;
            if (runtime == null || !HasModel) return;
            try
            {
                int port = FreePort();
                ProcessStartInfo start = new ProcessStartInfo(runtime);
                // On the processor only: it is fast enough, and leaves the graphics card to games.
                start.Arguments = (Path.GetFileName(runtime).ToLowerInvariant() == "llama.exe" ? "serve " : "") +
                    "-m \"" + ModelPath + "\" --host 127.0.0.1 --port " + port + " --device none -ngl 0 -c 512 -np 1 --cache-ram 0 -t " +
                    Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                // Keeps web pages and other programs from asking it. In the environment, because command lines are visible.
                start.EnvironmentVariables["LLAMA_API_KEY"] = secret;
                process = Process.Start(start);
                Tie(process);
                address = "http://127.0.0.1:" + port;
                state = Starting;
                Process mine = process;
                worker = new Thread(delegate() { Work(mine); });
                worker.IsBackground = true;
                worker.Name = "Predictor";
                worker.Start();
            }
            catch (Exception error) { Log.Error("model", error); }
        }

        private void Stop()
        {
            lock (gate)
            {
                Process old = process;
                process = null;
                state = Off;
                waiting = null;
                answers.Clear();
                End(old);
            }
            wake.Set();
            Tell();
        }

        private static void End(Process old)
        {
            if (old == null) return;
            try { if (!old.HasExited) { old.Kill(); old.WaitForExit(3000); } }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public void Dispose()
        {
            lock (gate) closed = true;
            Stop();
        }

        private void Tell()
        {
            Action handler = Changed;
            if (handler != null) handler();
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        /// <summary>Asks for the newest text only. Ends when its process was replaced.</summary>
        private void Work(Process mine)
        {
            try
            {
                Stopwatch clock = Stopwatch.StartNew();
                while (!Healthy())
                {
                    if (process != mine) return;
                    if (mine.HasExited || clock.ElapsedMilliseconds > 90000) { Broke(mine); return; }
                    Thread.Sleep(150);
                }
                Predict("Hello, how are");
                lock (gate)
                {
                    if (process != mine) return;
                    state = Ready;
                }
                Log.Write("Local model ready after " + clock.ElapsedMilliseconds + " ms");
                Tell();
                while (process == mine)
                {
                    string text;
                    lock (gate) { text = waiting; waiting = null; }
                    if (text == null)
                    {
                        wake.WaitOne(5000);
                        if (process == mine && mine.HasExited) { Broke(mine); return; }
                        continue;
                    }
                    clock.Restart();
                    Fit fit = Predict(text);
                    Log.Trace("model answered in " + clock.ElapsedMilliseconds + " ms");
                    lock (gate)
                    {
                        if (process != mine) return;
                        answers.AddFirst(new KeyValuePair<string, Fit>(text, fit));
                        if (answers.Count > Remembered) answers.RemoveLast();
                        Monitor.PulseAll(gate);
                    }
                }
            }
            catch (Exception error)
            {
                if (process != mine) return;
                Log.Error("model", error);
                Broke(mine);
            }
        }

        private void Broke(Process mine)
        {
            lock (gate)
            {
                if (process != mine) return;
                bool worked = state == Ready;
                End(mine);
                process = null;
                state = Failed;
                Log.Write("Local model stopped");
                if (worked && restarts++ < Restarts && !closed) Launch();
            }
            Tell();
        }

        private bool Healthy()
        {
            try { return Send("/health", null, 2000).IndexOf("ok", StringComparison.Ordinal) >= 0; }
            catch (WebException) { return false; }
        }

        // ---- Asking it ---------------------------------------------------------------------------

        /// <summary>What fits after this text, if that is known already.</summary>
        internal Fit Known(string before)
        {
            before = before.TrimEnd(' ');
            lock (gate) return Find(before);
        }

        /// <summary>What fits after this text. Null when it takes longer than the wait, or without a model.</summary>
        /// <param name="wait">Milliseconds. With 0 it only starts working on the answer.</param>
        internal Fit Ask(string before, int wait)
        {
            before = before.TrimEnd(' ');
            if (state != Ready || before.Length == 0) return null;
            lock (gate)
            {
                Fit fit = Find(before);
                if (fit != null) return fit;
                waiting = before;
                wake.Set();
                Stopwatch clock = Stopwatch.StartNew();
                while (true)
                {
                    int left = wait - (int)clock.ElapsedMilliseconds;
                    if (left <= 0 || state != Ready) return null;
                    Monitor.Wait(gate, left);
                    fit = Find(before);
                    if (fit != null) return fit;
                }
            }
        }

        private Fit Find(string before)
        {
            foreach (KeyValuePair<string, Fit> answer in answers) if (answer.Key == before) return answer.Value;
            return null;
        }

        private static readonly Regex Entry = new Regex("\"id\":\\s*(\\d+),\\s*\"token\":\\s*\"((?:[^\"\\\\]|\\\\.)*)\",\\s*\"bytes\":\\s*\\[[^\\]]*\\],\\s*\"logprob\":\\s*(-?[0-9.eE+-]+)", RegexOptions.Compiled);

        private Fit Predict(string text)
        {
            Dictionary<string, object> question = new Dictionary<string, object>();
            question["prompt"] = text;
            question["n_predict"] = 1;
            question["n_probs"] = Asked;
            question["temperature"] = 0;
            question["cache_prompt"] = true;
            string answer = Send("/completion", new JavaScriptSerializer().Serialize(question), 10000);
            int from = answer.IndexOf("\"top_logprobs\"", StringComparison.Ordinal);
            Dictionary<int, double> chances = new Dictionary<int, double>();
            List<KeyValuePair<string, double>> words = new List<KeyValuePair<string, double>>();
            if (from >= 0)
                foreach (System.Text.RegularExpressions.Match match in Entry.Matches(answer, from))
                {
                    double chance = Math.Max(-100, Double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)) / Math.Log(10);
                    chances[Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] = chance;
                    string word = match.Groups[2].Value;
                    if (word.Length > 1 && word[0] == ' ' && word.IndexOf('\\') < 0) words.Add(new KeyValuePair<string, double>(word.Substring(1), chance));
                }
            if (chances.Count == 0) throw new InvalidDataException("llama.cpp gave an answer in an unknown form.");
            return new Fit(chances, words, Firsts);
        }

        /// <summary>The number of the first piece of each word, as the model cuts them. Null when it does not answer.</summary>
        private Dictionary<string, int> Firsts(List<string> words)
        {
            Dictionary<string, int> found = new Dictionary<string, int>(StringComparer.Ordinal);
            List<string> unknown = new List<string>();
            foreach (string word in words)
            {
                int number;
                if (firsts.TryGetValue(word, out number)) found[word] = number;
                else unknown.Add(word);
            }
            if (unknown.Count == 0) return found;
            try
            {
                Dictionary<string, object> question = new Dictionary<string, object>();
                question["content"] = " " + String.Join("\n ", unknown.ToArray());
                question["add_special"] = false;
                question["with_pieces"] = true;
                IDictionary<string, object> answer = (IDictionary<string, object>)new JavaScriptSerializer().DeserializeObject(Send("/tokenize", new JavaScriptSerializer().Serialize(question), 300));
                int at = 0;
                bool first = true;
                if (firsts.Count > 20000) firsts.Clear();
                foreach (object item in (object[])answer["tokens"])
                {
                    IDictionary<string, object> token = (IDictionary<string, object>)item;
                    string piece = token["piece"] as string;
                    if (piece == "\n") { at++; first = true; continue; }
                    if (first && at < unknown.Count) found[unknown[at]] = firsts[unknown[at]] = Convert.ToInt32(token["id"], CultureInfo.InvariantCulture);
                    first = false;
                }
                return found;
            }
            catch (WebException) { return null; }
        }

        private string Send(string path, string body, int timeout)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address + path);
            request.Proxy = null;            // The text must not leave this computer.
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = timeout;
            request.ServicePoint.Expect100Continue = false;
            request.ServicePoint.UseNagleAlgorithm = false;
            request.Headers["Authorization"] = "Bearer " + secret;
            if (body != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.ContentLength = bytes.Length;
                using (Stream to = request.GetRequestStream()) to.Write(bytes, 0, bytes.Length);
            }
            try
            {
                using (WebResponse response = request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
            }
            catch (IOException error) { throw new WebException(error.Message, error); }
        }

        // ---- Never left behind -------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            internal long ProcessTime, JobTime;
            internal uint Flags;
            internal UIntPtr Smallest, Largest;
            internal uint Processes;
            internal UIntPtr Affinity;
            internal uint Priority, Scheduling;
            internal ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes;
            internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        /// <summary>Windows ends it together with this app, even after a crash.</summary>
        private void Tie(Process child)
        {
            if (job == IntPtr.Zero)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                Limits limits = new Limits();
                limits.Flags = 0x2000; // End all when the last handle is closed.
                SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Limits)));
            }
            AssignProcessToJobObject(job, child.Handle);
        }
    }
}
