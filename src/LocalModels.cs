using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Endless
{
    /// <summary>A model on this computer, or one that can be downloaded, for rewriting or for suggestions.</summary>
    internal sealed class LocalModel
    {
        internal string Name, Source;
        internal string Address;             // Of the server that has it, or null.
        internal string File;                // Or null.
        internal long Size;
        internal string Download, Hash;      // Set when it is not there yet.
        internal string About, Maker, Licence, Page, Tag; // Only for models in the lists below.
        internal int Languages;              // 0 when it is not known.
        internal bool Small;                 // For suggestions, not for rewriting.
        internal bool Tested, Featured;
        internal int Percent = -1;           // While it is being downloaded.
        internal volatile bool Stop;
        /// <summary>The app downloaded it, so it may delete it.</summary>
        internal bool Own;

        /// <summary>What the lists say about it, or null.</summary>
        internal LocalModel Facts { get { return Download != null ? this : File != null ? LocalModels.Known(File) : null; } }
        internal string Title { get { LocalModel facts = Facts; return facts != null ? facts.Name : Name; } }

        /// <summary>Roughly how much memory it takes while it runs, or 0 when that is not known.</summary>
        internal long Need { get { return Size <= 0 ? 0 : Size + (Small ? 260000000 : 1000000000); } }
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

        /// <summary>
        /// Models to download for rewriting. The first is the recommended one. Language counts come from the makers.
        /// Tested means tried with this app; only recommend those.
        /// </summary>
        internal static LocalModel[] Offers = new LocalModel[]
        {
            new LocalModel
            {
                Name = "Gemma 3 4B", Maker = "Google", File = "gemma-3-4b-it-Q4_K_M.gguf", Size = 2489757856, Languages = 140, Licence = "Gemma terms", Tested = true, Featured = true,
                About = "Small and fast. Good in English, but misses some mistakes in Russian and Ukrainian",
                Page = "https://huggingface.co/ggml-org/gemma-3-4b-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-3-4b-it-GGUF/resolve/main/gemma-3-4b-it-Q4_K_M.gguf",
                Hash = "882e8d2db44dc554fb0ea5077cb7e4bc49e7342a1f0da57901c0802ea21a0863"
            },
            new LocalModel
            {
                Name = "Gemma 4 E4B", Maker = "Google", File = "gemma-4-E4B-it-Q4_0.gguf", Size = 4590807392, Languages = 140, Licence = "Apache 2.0", Featured = true, Tag = "Newer Gemma",
                About = "The generation after Gemma 3, and a larger download",
                Page = "https://huggingface.co/ggml-org/gemma-4-E4B-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-4-E4B-it-GGUF/resolve/main/gemma-4-E4B-it-Q4_0.gguf",
                Hash = "a555b900214b477d8880e7832e0b8925e139b0159640036b09fe472b6f2097f2"
            },
            new LocalModel
            {
                Name = "Qwen3.5 4B", Maker = "Alibaba", File = "Qwen3.5-4B-Q4_K_M.gguf", Size = 3032091584, Languages = 201, Licence = "Apache 2.0", Featured = true, Tag = "Most languages",
                About = "Trained in more languages than the others here",
                Page = "https://huggingface.co/ggml-org/Qwen3.5-4B-GGUF",
                Download = "https://huggingface.co/ggml-org/Qwen3.5-4B-GGUF/resolve/main/Qwen3.5-4B-Q4_K_M.gguf",
                Hash = "217002fa8008ef4fc6d548353a3aebef055a96e6ff8e0e2c0953ef8254a89c14"
            },
            new LocalModel
            {
                Name = "Gemma 4 E2B", Maker = "Google", File = "gemma-4-E2B-it-Q4_0.gguf", Size = 2841481184, Languages = 140, Licence = "Apache 2.0",
                About = "The smaller Gemma 4",
                Page = "https://huggingface.co/ggml-org/gemma-4-E2B-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-4-E2B-it-GGUF/resolve/main/gemma-4-E2B-it-Q4_0.gguf",
                Hash = "8e30dff3ac4c8434c49a7036fa15564bdbb6044e42bf04550bf1a096ad7e6a52"
            },
            new LocalModel
            {
                Name = "Gemma 4 12B", Maker = "Google", File = "gemma-4-12B-it-Q4_0.gguf", Size = 7219673216, Languages = 140, Licence = "Apache 2.0",
                About = "A larger Gemma 4, for a graphics card with 10 GB or more",
                Page = "https://huggingface.co/ggml-org/gemma-4-12B-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-4-12B-it-GGUF/resolve/main/gemma-4-12B-it-Q4_0.gguf",
                Hash = "3712b9bd32cae83a22f67ee7a4466d8d7a4f21646ac8a07d19bf9418e8767a70"
            },
            new LocalModel
            {
                Name = "Gemma 4 26B A4B", Maker = "Google", File = "gemma-4-26B-A4B-it-Q4_0.gguf", Size = 14618145824, Languages = 140, Licence = "Apache 2.0",
                About = "Very large, but uses only a part of itself for each word, so it is quicker than its size",
                Page = "https://huggingface.co/ggml-org/gemma-4-26B-A4B-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-4-26B-A4B-it-GGUF/resolve/main/gemma-4-26B-A4B-it-Q4_0.gguf",
                Hash = "d208665ab1cd3a69f7a9a4bc59430e8448c8093d9b06334f566ac59d6d504a03"
            },
            new LocalModel
            {
                Name = "Gemma 3 12B", Maker = "Google", File = "gemma-3-12b-it-Q4_K_M.gguf", Size = 7300574976, Languages = 140, Licence = "Gemma terms",
                About = "The bigger brother of Gemma 3 4B",
                Page = "https://huggingface.co/ggml-org/gemma-3-12b-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-3-12b-it-GGUF/resolve/main/gemma-3-12b-it-Q4_K_M.gguf",
                Hash = "7bb69bff3f48a7b642355d64a90e481182a7794707b3133890646b1efa778ff5"
            },
            new LocalModel
            {
                Name = "Gemma 3 1B", Maker = "Google", File = "gemma-3-1b-it-Q4_K_M.gguf", Size = 806058240, Languages = 1, Licence = "Gemma terms",
                About = "Very small, for simple fixes in English on an older computer",
                Page = "https://huggingface.co/ggml-org/gemma-3-1b-it-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-3-1b-it-GGUF/resolve/main/gemma-3-1b-it-Q4_K_M.gguf",
                Hash = "8ccc5cd1f1b3602548715ae25a66ed73fd5dc68a210412eea643eb20eb75a135"
            },
            new LocalModel
            {
                Name = "Qwen3 4B", Maker = "Alibaba", File = "Qwen3-4B-Q4_K_M.gguf", Size = 2497280640, Languages = 100, Licence = "Apache 2.0",
                About = "The Qwen before Qwen3.5. Also runs in an older llama.cpp",
                Page = "https://huggingface.co/ggml-org/Qwen3-4B-GGUF",
                Download = "https://huggingface.co/ggml-org/Qwen3-4B-GGUF/resolve/main/Qwen3-4B-Q4_K_M.gguf",
                Hash = "ab27b9bfa375a178d6cba48f3ad892b94b7739659dcc7aae8058ce0ffed6b328"
            },
            new LocalModel
            {
                Name = "Qwen3 1.7B", Maker = "Alibaba", File = "Qwen3-1.7B-Q4_K_M.gguf", Size = 1282439264, Languages = 100, Licence = "Apache 2.0",
                About = "Small, for computers with little memory",
                Page = "https://huggingface.co/ggml-org/Qwen3-1.7B-GGUF",
                Download = "https://huggingface.co/ggml-org/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf",
                Hash = "d2387ca2dbfee2ffabce7120d3770dadca0b293052bc2f0e138fdc940d9bc7b5"
            },
            new LocalModel
            {
                Name = "SmolLM3 3B", Maker = "Hugging Face", File = "SmolLM3-Q4_K_M.gguf", Size = 1915305312, Languages = 6, Licence = "Apache 2.0",
                About = "Open data and training. English, French, Spanish, German, Italian and Portuguese",
                Page = "https://huggingface.co/ggml-org/SmolLM3-3B-GGUF",
                Download = "https://huggingface.co/ggml-org/SmolLM3-3B-GGUF/resolve/main/SmolLM3-Q4_K_M.gguf",
                Hash = "8334b850b7bd46238c16b0c550df2138f0889bf433809008cc17a8b05761863e"
            }
        };

        /// <summary>The same for suggestions. They have to answer while somebody types, so all are small.</summary>
        internal static LocalModel[] SmallOffers = new LocalModel[]
        {
            new LocalModel
            {
                Name = "Gemma 3 270M", Maker = "Google", File = "gemma-3-270m-Q8_0.gguf", Size = 291543744, Languages = 140, Licence = "Gemma terms", Small = true, Tested = true, Featured = true,
                About = "Tiny and quick. Helps most in English, somewhat in Russian and a little in Ukrainian",
                Page = "https://huggingface.co/ggml-org/gemma-3-270m-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-3-270m-GGUF/resolve/main/gemma-3-270m-Q8_0.gguf",
                Hash = "e00cf79514204dfe2f4d6943f277ffea7fd8a4c8e955b4b7a869cfc157694881"
            },
            new LocalModel
            {
                Name = "Qwen3.5 0.8B Base", Maker = "Alibaba", File = "Qwen3.5-0.8B-Base-Q4_0.gguf", Size = 563035840, Languages = 201, Licence = "Apache 2.0", Small = true, Featured = true, Tag = "Most languages",
                About = "About three times as large, so its answers take longer",
                Page = "https://huggingface.co/ggml-org/Qwen3.5-0.8B-Base-GGUF",
                Download = "https://huggingface.co/ggml-org/Qwen3.5-0.8B-Base-GGUF/resolve/main/Qwen3.5-0.8B-Base-Q4_0.gguf",
                Hash = "0dabf7f08793293d999ea306cee8c9caa3d76099e791ea2b0ce8f555f4e4098d"
            },
            new LocalModel
            {
                Name = "Gemma 3 270M, compact", Maker = "Google", File = "gemma-3-270m-qat-Q4_0.gguf", Size = 241409024, Languages = 140, Licence = "Gemma terms", Small = true, Featured = true, Tag = "Smallest",
                About = "The recommended model, packed smaller by Google",
                Page = "https://huggingface.co/ggml-org/gemma-3-270m-qat-GGUF",
                Download = "https://huggingface.co/ggml-org/gemma-3-270m-qat-GGUF/resolve/main/gemma-3-270m-qat-Q4_0.gguf",
                Hash = "0c4a546e737759fd7c60f4c34704f12cc3273222ba44a5bc3d6ba9d6053a9f9f"
            },
            new LocalModel
            {
                Name = "Qwen3 0.6B Base", Maker = "Alibaba", File = "Qwen3-0.6B-Base-Q8_0.gguf", Size = 639446720, Languages = 119, Licence = "Apache 2.0", Small = true,
                About = "The Qwen before Qwen3.5. Also runs in an older llama.cpp",
                Page = "https://huggingface.co/ggml-org/Qwen3-0.6B-Base-GGUF",
                Download = "https://huggingface.co/ggml-org/Qwen3-0.6B-Base-GGUF/resolve/main/Qwen3-0.6B-Base-Q8_0.gguf",
                Hash = "ebb25a17e79b1f43834410fb711ac3dc985364eb875b45914181f55b9993f2d0"
            }
        };

        /// <summary>Larger ones cannot keep up with typing.</summary>
        internal const long MostForTyping = 2000000000;

        /// <summary>What is known about a model file, by its name. Null for one that is not in the lists.</summary>
        internal static LocalModel Known(string file)
        {
            string name = Path.GetFileName(file ?? "");
            Predicate<LocalModel> same = delegate(LocalModel offer) { return offer.File.Equals(name, StringComparison.OrdinalIgnoreCase); };
            return Array.Find(Offers, same) ?? Array.Find(SmallOffers, same);
        }

        /// <summary>Whether all typed words are in the text. Spaces, dots and dashes do not matter, so "gemma3" finds "gemma-3-4b".</summary>
        internal static bool Matches(string typed, string text)
        {
            string plain = Letters(text);
            foreach (string part in typed.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (plain.IndexOf(Letters(part), StringComparison.Ordinal) < 0) return false;
            return true;
        }

        private static string Letters(string text)
        {
            StringBuilder kept = new StringBuilder();
            foreach (char c in text) if (Char.IsLetterOrDigit(c)) kept.Append(Char.ToLowerInvariant(c));
            return kept.ToString();
        }

        internal static string Bytes(long size) { return size >= 1000000000 ? (size / 1e9).ToString("0.0") + " GB" : (size + 500000) / 1000000 + " MB"; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Memory
        {
            internal uint Length, Load;
            internal ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended;
        }

        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref Memory memory);

        /// <summary>Memory of this computer in bytes, or 0. Tests replace this.</summary>
        internal static Func<long> InstalledMemory = delegate
        {
            Memory memory = new Memory();
            memory.Length = (uint)Marshal.SizeOf(typeof(Memory));
            return GlobalMemoryStatusEx(ref memory) ? (long)memory.Total : 0;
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
        /// <param name="small">Look for models for suggestions, which need not be able to chat.</param>
        internal static List<LocalModel> Installed(string own, string chosen, bool small = false)
        {
            List<LocalModel> found = new List<LocalModel>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> files = new List<string>();
            Collect(own, 1, files);
            foreach (string file in files) Add(found, seen, file, "Downloaded here", true, small);
            foreach (KeyValuePair<string, string> place in Places())
            {
                files.Clear();
                Collect(place.Value, 6, files);
                foreach (string file in files) Add(found, seen, file, place.Key, false, small);
            }
            if (chosen.Length > 0 && !found.Exists(delegate(LocalModel model) { return String.Equals(model.File, chosen, StringComparison.OrdinalIgnoreCase); }))
            {
                seen.Clear(); // The same file elsewhere would hide the one in use.
                Add(found, seen, chosen, "Chosen file", false, small);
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

        private static void Add(List<LocalModel> found, HashSet<string> seen, string file, string source, bool own, bool small)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            // Large models come in parts, and the first one stands for all.
            System.Text.RegularExpressions.Match part = System.Text.RegularExpressions.Regex.Match(name, @"-(\d{5})-of-\d{5}$");
            if (part.Success && part.Groups[1].Value != "00001") return;
            LocalModel known = Known(file);
            if (own && known != null && known.Small != small) return; // Downloaded for the other job.
            long size;
            if (!(small ? !part.Success && CanSuggest(file, out size) : CanChat(file, out size)) || !seen.Add(name + size)) return;
            found.Add(new LocalModel { Name = name, Source = source, File = file, Size = part.Success ? 0 : size, Own = own, Small = small });
        }

        /// <summary>
        /// Only models that say how to talk to them can follow instructions; that leaves out those for speech, pictures and search.
        /// </summary>
        internal static bool CanChat(string file, out long size)
        {
            bool chat, writes;
            Inspect(file, out size, out chat, out writes);
            return chat;
        }

        /// <summary>Any model that writes text and is small enough to keep up with typing.</summary>
        internal static bool CanSuggest(string file, out long size)
        {
            bool chat, writes;
            size = 0;
            try { if (new FileInfo(file).Length > MostForTyping) return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            Inspect(file, out size, out chat, out writes);
            return chat || writes;
        }

        /// <summary>What was read before, by path, size and time of the file: reading takes up to a second for each.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool[]> Read = new System.Collections.Concurrent.ConcurrentDictionary<string, bool[]>(StringComparer.OrdinalIgnoreCase);

        private static void Inspect(string file, out long size, out bool chat, out bool writes)
        {
            size = 0;
            chat = writes = false;
            string key;
            try
            {
                FileInfo info = new FileInfo(file);
                if (!info.Exists) return;
                size = info.Length;
                key = file + "|" + size + "|" + info.LastWriteTimeUtc.Ticks;
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            catch (ArgumentException) { return; }
            catch (NotSupportedException) { return; }
            bool[] known;
            if (Read.TryGetValue(key, out known)) { chat = known[0]; writes = known[1]; return; }
            if (ReadStart(file, out size, out chat, out writes)) Read[key] = new bool[] { chat, writes };
        }

        /// <summary>Reads the description at the start of a model file, up to what says that it can chat.</summary>
        /// <returns>False when the file could not be opened, which may be different next time.</returns>
        private static bool ReadStart(string file, out long size, out bool chat, out bool writes)
        {
            size = 0;
            chat = writes = false;
            bool words = false, search = false;
            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    size = stream.Length;
                    if (reader.ReadUInt32() != 0x46554747 || reader.ReadUInt32() < 2) return true; // "GGUF"
                    reader.ReadUInt64();
                    ulong count = reader.ReadUInt64();
                    for (ulong i = 0; i < count && i < 10000; i++)
                    {
                        ulong length = reader.ReadUInt64();
                        if (length > 1000) return true;
                        string key = Encoding.UTF8.GetString(reader.ReadBytes((int)length));
                        if (key == "tokenizer.chat_template") { chat = true; return true; }
                        words |= key == "tokenizer.ggml.tokens";
                        search |= key.EndsWith(".pooling_type", StringComparison.Ordinal);
                        Skip(reader, reader.ReadUInt32());
                    }
                    writes = words && !search;
                    return true;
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
