using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;

namespace Endless
{
    /// <summary>A model on this computer that can rewrite text, or one that can be downloaded.</summary>
    internal sealed class LocalModel
    {
        internal string Name, Source;
        internal string Address;             // Of the server that has it, or null.
        internal string File;                // Or null.
        internal long Size;
        internal string Download, Hash, About; // Set when it is not there yet.
        /// <summary>The app downloaded it, so it may delete it.</summary>
        internal bool Own;
    }

    /// <summary>Finds models: in programs that run now, in the folders where other programs keep them, and good ones to download.</summary>
    internal static class LocalModels
    {
        /// <summary>Where Ollama, LM Studio and llama.cpp usually answer. Not "localhost", which takes Windows two seconds longer. Tests replace these.</summary>
        internal static KeyValuePair<string, string>[] Servers = new KeyValuePair<string, string>[]
        {
            new KeyValuePair<string, string>("Ollama", "http://127.0.0.1:11434/v1"),
            new KeyValuePair<string, string>("LM Studio", "http://127.0.0.1:1234/v1"),
            new KeyValuePair<string, string>("llama.cpp", "http://127.0.0.1:8080/v1")
        };

        internal static LocalModel[] Offers = new LocalModel[]
        {
            new LocalModel
            {
                Name = "Gemma 3 4B", File = "gemma-3-4b-it-Q4_K_M.gguf", Size = 2489757856, About = "by Google, under the Gemma terms. Small and fast. Good in English, but misses some mistakes in Russian and Ukrainian",
                Download = "https://huggingface.co/ggml-org/gemma-3-4b-it-GGUF/resolve/main/gemma-3-4b-it-Q4_K_M.gguf",
                Hash = "882e8d2db44dc554fb0ea5077cb7e4bc49e7342a1f0da57901c0802ea21a0863"
            }
        };

        internal static bool IsUsual(string address)
        {
            if (Plain(address) == Plain(AiService.Local.Address)) return true;
            foreach (KeyValuePair<string, string> server in Servers) if (Plain(server.Value) == Plain(address)) return true;
            return false;
        }

        internal static string Plain(string address) { return Ai.FullAddress(address).ToLowerInvariant().Replace("//localhost", "//127.0.0.1"); }

        // ---- Running now ----------------------------------------------------------------------------

        /// <summary>Asks the usual servers and the given addresses what they have. Those that do not answer are left out.</summary>
        internal static List<LocalModel> Running(params string[] others)
        {
            List<KeyValuePair<string, string>> ask = new List<KeyValuePair<string, string>>(Servers);
            foreach (string other in others)
                if (other.Length > 0 && !ask.Exists(delegate(KeyValuePair<string, string> known) { return Plain(known.Value) == Plain(other); }))
                    ask.Add(new KeyValuePair<string, string>(Host(other), other));
            HashSet<int> open = OpenPorts();
            List<LocalModel>[] answers = new List<LocalModel>[ask.Count];
            using (CountdownEvent left = new CountdownEvent(ask.Count))
            {
                for (int i = 0; i < ask.Count; i++)
                {
                    int mine = i;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { answers[mine] = Ask(ask[mine].Key, ask[mine].Value, open); }
                        catch (Exception error) { Log.Error("model list", error); }
                        finally { left.Signal(); }
                    });
                }
                left.Wait();
            }
            List<LocalModel> found = new List<LocalModel>();
            foreach (List<LocalModel> answer in answers) if (answer != null) found.AddRange(answer);
            return found;
        }

        private static List<LocalModel> Ask(string name, string address, HashSet<int> open)
        {
            Uri uri;
            // Windows takes seconds to say that nobody listens, so look first.
            if (Uri.TryCreate(Ai.FullAddress(address), UriKind.Absolute, out uri) && uri.IsLoopback && open != null && !open.Contains(uri.Port)) return null;
            List<LocalModel> found = new List<LocalModel>();
            try
            {
                foreach (AiModel model in Ai.ModelsAt(address))
                    if (model.Id.IndexOf("embed", StringComparison.OrdinalIgnoreCase) < 0) found.Add(new LocalModel { Name = model.Id, Source = name, Address = address });
            }
            catch (AiException) { }
            return found;
        }

        private static string Host(string address)
        {
            Uri uri;
            return Uri.TryCreate(Ai.FullAddress(address), UriKind.Absolute, out uri) ? uri.Authority : address;
        }

        private static HashSet<int> OpenPorts()
        {
            try
            {
                HashSet<int> ports = new HashSet<int>();
                foreach (IPEndPoint point in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()) ports.Add(point.Port);
                return ports;
            }
            catch (NetworkInformationException) { return null; }
        }

        // ---- On the disk ----------------------------------------------------------------------------

        /// <summary>Folders where programs keep models, with the name of the program. Tests replace this.</summary>
        internal static Func<List<KeyValuePair<string, string>>> Places = delegate
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string hub = Environment.GetEnvironmentVariable("HF_HUB_CACHE"), root = Environment.GetEnvironmentVariable("HF_HOME"), cache = Environment.GetEnvironmentVariable("LLAMA_CACHE");
            List<KeyValuePair<string, string>> places = new List<KeyValuePair<string, string>>();
            places.Add(new KeyValuePair<string, string>("Hugging Face", !String.IsNullOrEmpty(hub) ? hub : !String.IsNullOrEmpty(root) ? Path.Combine(root, "hub") : Path.Combine(home, @".cache\huggingface\hub")));
            places.Add(new KeyValuePair<string, string>("LM Studio", Path.Combine(home, @".lmstudio\models")));
            places.Add(new KeyValuePair<string, string>("LM Studio", Path.Combine(home, @".cache\lm-studio\models")));
            places.Add(new KeyValuePair<string, string>("llama.cpp", !String.IsNullOrEmpty(cache) ? cache : Path.Combine(local, "llama.cpp")));
            return places;
        };

        /// <param name="own">The folder for models downloaded by the app.</param>
        /// <param name="chosen">A file the user picked. May be anywhere, or empty.</param>
        internal static List<LocalModel> Installed(string own, string chosen)
        {
            List<LocalModel> found = new List<LocalModel>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> files = new List<string>();
            Collect(own, 1, files);
            foreach (string file in files) Add(found, seen, file, "Downloaded here", true);
            foreach (KeyValuePair<string, string> place in Places())
            {
                files.Clear();
                Collect(place.Value, 6, files);
                foreach (string file in files) Add(found, seen, file, place.Key, false);
            }
            if (chosen.Length > 0 && !found.Exists(delegate(LocalModel model) { return String.Equals(model.File, chosen, StringComparison.OrdinalIgnoreCase); }))
            {
                seen.Clear(); // The same file elsewhere would hide the one in use.
                Add(found, seen, chosen, "Chosen file", false);
            }
            return found;
        }

        private static void Collect(string folder, int depth, List<string> files)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                files.AddRange(Directory.GetFiles(folder, "*.gguf"));
                if (depth > 1) foreach (string below in Directory.GetDirectories(folder)) Collect(below, depth - 1, files);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Add(List<LocalModel> found, HashSet<string> seen, string file, string source, bool own)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            // Large models come in parts, and the first one stands for all.
            System.Text.RegularExpressions.Match part = System.Text.RegularExpressions.Regex.Match(name, @"-(\d{5})-of-\d{5}$");
            if (part.Success && part.Groups[1].Value != "00001") return;
            if (own && name.StartsWith("gemma-3-270m", StringComparison.Ordinal)) return; // The one for suggestions.
            long size;
            if (!CanChat(file, out size) || !seen.Add(name + size)) return;
            found.Add(new LocalModel { Name = name, Source = source, File = file, Size = part.Success ? 0 : size, Own = own });
        }

        /// <summary>
        /// Reads the description at the start of a model file. Only models that say how to talk to them can follow
        /// instructions; that leaves out those for speech, pictures and search.
        /// </summary>
        internal static bool CanChat(string file, out long size)
        {
            size = 0;
            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    size = stream.Length;
                    if (reader.ReadUInt32() != 0x46554747 || reader.ReadUInt32() < 2) return false; // "GGUF"
                    reader.ReadUInt64();
                    ulong count = reader.ReadUInt64();
                    for (ulong i = 0; i < count && i < 10000; i++)
                    {
                        ulong length = reader.ReadUInt64();
                        if (length > 1000) return false;
                        string key = Encoding.UTF8.GetString(reader.ReadBytes((int)length));
                        if (key == "tokenizer.chat_template") return true;
                        Skip(reader, reader.ReadUInt32());
                    }
                }
            }
            catch (InvalidDataException) { }
            catch (OverflowException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            return false;
        }

        private static readonly int[] Widths = new int[] { 1, 1, 2, 2, 4, 4, 4, 1, 0, 0, 8, 8, 8 };

        private static void Skip(BinaryReader reader, uint type)
        {
            if (type == 8) { Jump(reader, reader.ReadUInt64()); return; }
            if (type != 9) { Jump(reader, Width(type)); return; }
            uint inner = reader.ReadUInt32();
            ulong count = reader.ReadUInt64();
            if (inner == 9) throw new InvalidDataException();
            if (inner != 8) { Jump(reader, checked(count * Width(inner))); return; }
            for (ulong i = 0; i < count; i++) Jump(reader, reader.ReadUInt64());
        }

        private static ulong Width(uint type)
        {
            if (type >= Widths.Length || Widths[type] == 0) throw new InvalidDataException();
            return (ulong)Widths[type];
        }

        private static void Jump(BinaryReader reader, ulong bytes)
        {
            Stream stream = reader.BaseStream;
            if (bytes > (ulong)(stream.Length - stream.Position)) throw new InvalidDataException();
            // Seeking would throw the buffer away for every short word.
            if (bytes < 256) for (ulong i = 0; i < bytes; i++) stream.ReadByte();
            else stream.Seek((long)bytes, SeekOrigin.Current);
        }
    }

    /// <summary>Runs one model file for rewriting: started when it is needed, and closed after a while without work.</summary>
    internal sealed class ModelServer : IDisposable
    {
        /// <summary>Milliseconds without work. Big models take a lot of memory. Tests shorten it.</summary>
        internal static int Idle = 5 * 60 * 1000;
        private const int Longest = 180000;  // To load a model.

        private readonly Settings settings;
        private readonly object gate = new object();
        private readonly string secret = Guid.NewGuid().ToString("N");
        private readonly Timer timer;
        private Process process;
        private string running, address, runtime;
        private bool healthy, closed;
        private int working;

        internal ModelServer(Settings settings)
        {
            this.settings = settings;
            timer = new Timer(delegate { lock (gate) if (working == 0) End(); }, null, Timeout.Infinite, Timeout.Infinite);
        }

        internal bool Possible { get { return Llama.FindRuntime(settings.LlamaPath) != null; } }

        /// <summary>Starts loading a model and returns at once.</summary>
        internal void Warm(string file)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { lock (gate) if (working == 0) { Launch(file); Rest(); } }
                catch (AiException) { } // It is said when the model is really needed.
            });
        }

        /// <summary>Waits until the model can answer. Call Done afterwards, unless this throws.</summary>
        internal void Begin(string file, Func<bool> cancelled, out string where, out string key)
        {
            Process mine;
            lock (gate)
            {
                Launch(file);
                mine = process;
                where = address + "/v1";
                key = secret;
                working++;
                timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            bool good = false;
            try
            {
                Stopwatch clock = Stopwatch.StartNew();
                while (true)
                {
                    if (cancelled()) throw new OperationCanceledException();
                    lock (gate)
                    {
                        if (process != mine) throw new AiException("Another model was started. Try again.");
                        if (healthy) break;
                    }
                    if (mine.HasExited || clock.ElapsedMilliseconds > Longest)
                    {
                        lock (gate) if (process == mine) End();
                        throw new AiException("llama.cpp could not load this model. There may not be enough memory for it, or your llama.cpp is too old for it. Choose a smaller model, or get a newer llama.cpp.");
                    }
                    if (Healthy(where)) lock (gate) healthy = process == mine;
                    else Thread.Sleep(150);
                }
                good = true;
            }
            finally { if (!good) Done(); }
        }

        internal void Done()
        {
            lock (gate)
            {
                working--;
                Rest();
            }
        }

        internal void Stop() { lock (gate) End(); }

        public void Dispose()
        {
            lock (gate) { closed = true; End(); }
            timer.Dispose();
        }

        /// <summary>Call these inside the lock.</summary>
        private void Rest() { if (working == 0 && !closed) timer.Change(Idle, Timeout.Infinite); }

        private void End()
        {
            Llama.End(process);
            process = null;
            running = null;
            healthy = false;
        }

        private void Launch(string file)
        {
            string found = Llama.FindRuntime(settings.LlamaPath);
            if (process != null && running == file && runtime == found && !process.HasExited) return;
            End();
            if (closed || found == null) throw new AiException("Set up llama.cpp in Settings, Local model first.");
            try
            {
                // Room for the longest text and its answer. Layers go to the graphics card as far as they fit.
                process = Llama.Start(found, "-m \"" + file + "\" -c 12288 -np 1 --reasoning-budget 0", secret, out address);
                running = file;
                runtime = found;
            }
            catch (System.ComponentModel.Win32Exception) { throw new AiException("llama.cpp could not be started. Choose another copy in Settings, Local model."); }
        }

        private static bool Healthy(string where)
        {
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(where.Substring(0, where.Length - 3) + "/health");
                request.Proxy = null;
                request.Timeout = request.ReadWriteTimeout = 2000;
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse()) return response.StatusCode == HttpStatusCode.OK;
            }
            catch (WebException) { return false; }
        }
    }
}
