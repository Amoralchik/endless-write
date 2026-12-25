using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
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
        internal const string ModelTerms = "https://ai.google.dev/gemma/terms";
        internal const string RuntimePage = "https://github.com/ggml-org/llama.cpp/releases/latest";

        internal const string Off = "off", Starting = "starting", Ready = "ready", Failed = "failed";
        private const int Asked = 4000;      // Words, or beginnings of words, in each answer.
        private const int Remembered = 6;    // Answers.
        private const int Restarts = 2;

        private readonly Settings settings;
        private readonly string folder;
        private readonly object gate = new object();
        private readonly LinkedList<KeyValuePair<string, Fit>> answers = new LinkedList<KeyValuePair<string, Fit>>();
        private volatile Dictionary<string, int> firsts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly string secret = Guid.NewGuid().ToString("N");
        private Process process;
        private Thread worker;
        private string waiting;
        private string address;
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

        /// <summary>The usual model, when no other was chosen.</summary>
        internal string UsualPath { get { return Path.Combine(folder, "gemma-3-270m-Q8_0.gguf"); } }
        internal string ModelPath { get { string chosen = settings.SuggestFile; return chosen.Length > 0 ? chosen : UsualPath; } }
        internal bool HasModel { get { return File.Exists(ModelPath); } }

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
            string runtime = Llama.FindRuntime(settings.LlamaPath);
            state = Failed;
            if (runtime == null || !HasModel) return;
            try
            {
                // On the processor only: it is fast enough, and leaves the graphics card to games.
                process = Llama.Start(runtime, "-m \"" + ModelPath + "\" --device none -ngl 0 -c 512 -np 1 --cache-ram 0 -t " +
                    Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)), secret, out address);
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
                firsts = new Dictionary<string, int>(StringComparer.Ordinal); // Every model cuts words in its own way.
                Llama.End(old);
            }
            wake.Set();
            Tell();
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
                Llama.End(mine);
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
            Dictionary<string, int> found = new Dictionary<string, int>(StringComparer.Ordinal), firsts = this.firsts;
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
                Dictionary<string, int> numbers = Numbers(Send("/tokenize", new JavaScriptSerializer().Serialize(question), 300), unknown);
                if (numbers == null) return null;
                if (firsts.Count > 20000) firsts.Clear();
                foreach (KeyValuePair<string, int> pair in numbers) found[pair.Key] = firsts[pair.Key] = pair.Value;
                return found;
            }
            catch (WebException) { return null; }
        }

        /// <summary>Reads the answer of /tokenize. Null when it has another form, as in older versions of llama.cpp.</summary>
        internal static Dictionary<string, int> Numbers(string answer, List<string> words)
        {
            IDictionary<string, object> parsed;
            try { parsed = new JavaScriptSerializer().DeserializeObject(answer) as IDictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            object value;
            object[] tokens = parsed != null && parsed.TryGetValue("tokens", out value) ? value as object[] : null;
            if (tokens == null) return null;
            Dictionary<string, int> numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            int at = 0;
            bool first = true;
            foreach (object item in tokens)
            {
                IDictionary<string, object> token = item as IDictionary<string, object>;
                object piece, id;
                // Half a letter comes as a list of bytes instead of a text.
                if (token == null || !token.TryGetValue("piece", out piece) || !token.TryGetValue("id", out id) || !(id is int)) return null;
                if (piece as string == "\n") { at++; first = true; continue; }
                if (first && at < words.Count) numbers[words[at]] = (int)id;
                first = false;
            }
            return numbers;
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
    }
}
