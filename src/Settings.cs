using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Endless
{
    internal static class Log
    {
        internal static string Path;
        private static readonly object Gate = new object();

        /// <summary>Timing details for troubleshooting, turned on with --trace.</summary>
        internal static bool Tracing;
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static readonly System.Collections.Concurrent.ConcurrentQueue<string> Pending = new System.Collections.Concurrent.ConcurrentQueue<string>();

        internal static void Trace(string message)
        {
            if (Tracing) Pending.Enqueue(Clock.ElapsedMilliseconds + " " + message);
        }

        internal static void Flush()
        {
            string line;
            StringBuilder text = new StringBuilder();
            while (Pending.TryDequeue(out line)) text.Append("\r\n  ").Append(line);
            if (text.Length > 0) Write("trace" + text);
        }

        /// <summary>Never pass typed text here.</summary>
        internal static void Write(string message)
        {
            if (Path == null) return;
            lock (Gate)
            {
                try
                {
                    FileInfo file = new FileInfo(Path);
                    if (file.Exists && file.Length > 256 * 1024) file.Delete();
                    File.AppendAllText(Path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + message + "\r\n");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static void Error(string where, Exception error) { Write(where + ": " + error.GetType().Name + "\r\n" + error.StackTrace); }
    }

    /// <summary>The key that takes the highlighted word.</summary>
    internal static class AcceptKey
    {
        internal const string Tab = "tab", Enter = "enter", TabOrEnter = "tab-enter", Right = "right", CtrlSpace = "ctrl-space", None = "none";
        internal static readonly string[] All = new string[] { Tab, Enter, TabOrEnter, Right, CtrlSpace, None };

        /// <summary>
        /// Enter also sends messages, so it only takes a word that looks unfinished or misspelled.
        /// </summary>
        internal static bool Matches(string choice, uint vk, bool ctrl, bool misspelled)
        {
            if (ctrl) return choice == CtrlSpace && vk == 0x20;
            if (vk == 0x09) return choice == Tab || choice == TabOrEnter;
            if (vk == 0x0D) return misspelled && (choice == Enter || choice == TabOrEnter);
            return vk == 0x27 && choice == Right;
        }

        /// <summary>What to print on the strip, or null when no key would take the word.</summary>
        internal static string Label(string choice, bool misspelled)
        {
            switch (choice)
            {
                case Tab: case TabOrEnter: return "Tab";
                case Enter: return misspelled ? "Enter" : null;
                case Right: return "\u2192";
                case CtrlSpace: return "Ctrl+Space";
                default: return null;
            }
        }
    }

    internal sealed class Settings
    {
        private static readonly string[] DefaultBlocked = new string[]
        {
            // Terminals and code editors, where Tab and exact spelling matter, and password managers.
            "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "mintty", "alacritty", "wezterm-gui",
            "Code", "Cursor", "devenv", "idea64", "pycharm64", "webstorm64", "rider64", "sublime_text",
            "EndlessWrite", "KeePass", "KeePassXC", "1Password", "Bitwarden", "LockApp", "LogonUI"
        };

        private readonly string path;
        internal string File { get { return path; } }
        private readonly object gate = new object(), file = new object();
        private readonly HashSet<string> blocked = new HashSet<string>(DefaultBlocked, StringComparer.OrdinalIgnoreCase);

        internal volatile bool AutoCorrect;
        /// <summary>Put missing Ukrainian apostrophes in without asking, also without AutoCorrect.</summary>
        internal volatile bool FixApostrophes;
        /// <summary>Remember which words the user types after which, see Phrases.</summary>
        internal volatile bool LearnPhrases;
        internal volatile bool AddSpace = true;
        internal volatile bool Punctuate = true;
        internal volatile bool ArrowsChoose;
        /// <summary>Notice real words in the wrong place, such as "your" for "you're".</summary>
        internal volatile bool FixMixups = true;
        /// <summary>Suggest a word after a space, in languages with downloaded word pairs.</summary>
        internal volatile bool NextWord = true;
        /// <summary>Rest while a full-screen game is in front, see Games.</summary>
        internal volatile bool PauseInGames = true;
        internal volatile bool Announce = true; // Tell screen readers about the suggestions.
        /// <summary>Let a model on this computer choose between the words, see Predictor.</summary>
        internal volatile bool LocalModel;
        /// <summary>The model file for that. Empty for the recommended one.</summary>
        internal volatile string SuggestFile = "";
        /// <summary>The llama.cpp the user picked. Empty to look for one.</summary>
        internal volatile string LlamaPath = "";
        /// <summary>Notice text typed on the wrong keyboard layout, and switch the layout when it is fixed.</summary>
        internal volatile bool FixLayout = true, SwitchLayout = true;
        /// <summary>Left and Right enter the strip without Up. Not possible while Right takes the word.</summary>
        internal bool ArrowsEnter { get { return ArrowsChoose && Accept != AcceptKey.Right; } }
        internal volatile string Accept = AcceptKey.Tab;
        /// <summary>"windows" follows Windows. Otherwise one of Theme.Modes and Theme.Colours.</summary>
        internal volatile string Theme = Endless.Theme.Windows, Colour = Endless.Theme.Violet;
        private readonly HashSet<string> languagesOff = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> told = new HashSet<string>(StringComparer.Ordinal); // Similar programs, see Rivals.
        internal readonly bool FirstRun;
        /// <summary>Keys that turn suggestions on or off, that start rewriting, and that check a message.</summary>
        internal volatile HotKey ToggleKey = HotKey.Toggle, RewriteKey = HotKey.Rewrite, CheckKey = HotKey.Check;
        /// <summary>The user's own instructions for the AI.</summary>
        internal readonly OwnStyles OwnStyles;

        internal volatile string AiService = "anthropic";
        internal volatile string AiAddress = Endless.AiService.Local.Address;
        /// <summary>The model file the app runs itself for rewriting. Empty when a server at AiAddress is used.</summary>
        internal volatile string AiFile = "";
        /// <summary>A server the user typed, looked at besides the usual ones.</summary>
        internal volatile string AiOther = "";
        internal volatile string AiStyle = "improve", AiTone = "keep";
        private readonly Dictionary<string, string> aiModels = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> aiKeys = new Dictionary<string, string>(StringComparer.Ordinal); // Encrypted.

        internal Settings(string path)
        {
            this.path = path;
            OwnStyles = new OwnStyles(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)), "my-styles.json"));
            FirstRun = !System.IO.File.Exists(path);
            if (FirstRun) return;
            Read(System.IO.File.ReadAllLines(path, Encoding.UTF8));
        }

        /// <summary>Takes over the settings of a backup, except for the API keys, which it does not have.</summary>
        internal void Apply(List<string> lines)
        {
            if (lines.Count == 0) return;
            List<string> safe = lines.FindAll(delegate(string line)
            {
                int equals = line.IndexOf('=');
                if (equals < 0 || line.IndexOfAny(new char[] { '\r', '\n' }) >= 0) return false;
                string name = line.Substring(0, equals).Trim();
                if (name.StartsWith("ai-key-", StringComparison.Ordinal)) return false;
                // Whether to remember what is typed is only for the user to say.
                if (name == "learn-phrases") return false;
                // A backup must not choose a program to run.
                if (name == "llama-path" || name == "local-model" || name == "suggest-file" || name == "ai-file") return false;
                // The window says "on this computer" for this address, so a file from elsewhere may not point it to another one.
                Uri uri;
                return (name != "ai-address" && name != "ai-other") || (Uri.TryCreate(Ai.FullAddress(line.Substring(equals + 1)), UriKind.Absolute, out uri) && uri.IsLoopback);
            });
            lock (gate)
            {
                blocked.Clear();
                blocked.UnionWith(DefaultBlocked);
                languagesOff.Clear();
                Read(safe);
            }
            Save();
        }

        private void Read(IEnumerable<string> lines)
        {
            foreach (string line in lines)
            {
                int equals = line.IndexOf('=');
                if (equals < 0) continue;
                string name = line.Substring(0, equals).Trim(), value = line.Substring(equals + 1).Trim();
                if (name == "autocorrect") AutoCorrect = value == "on";
                else if (name == "apostrophes") FixApostrophes = value == "on";
                else if (name == "learn-phrases") LearnPhrases = value == "on";
                else if (name == "addspace") AddSpace = value == "on";
                else if (name == "punctuation") Punctuate = value == "on";
                else if (name == "arrows") ArrowsChoose = value == "on";
                else if (name == "mixed-up-words") FixMixups = value == "on";
                else if (name == "next-word") NextWord = value == "on";
                else if (name == "pause-in-games") PauseInGames = value == "on";
                else if (name == "announce") Announce = value == "on";
                else if (name == "local-model") LocalModel = value == "on";
                else if (name == "suggest-file") SuggestFile = value;
                else if (name == "llama-path") LlamaPath = value;
                else if (name == "layout") FixLayout = value == "on";
                else if (name == "switch-layout") SwitchLayout = value == "on";
                else if (name == "tab" && value == "off") Accept = AcceptKey.None; // Older versions.
                else if (name == "accept" && Array.IndexOf(AcceptKey.All, value) >= 0) Accept = value;
                else if (name == "theme" && Array.IndexOf(Endless.Theme.Modes, value) >= 0) Theme = value;
                else if (name == "colour" && (value == Endless.Theme.Windows || Endless.Theme.Colours.ContainsKey(value))) Colour = value;
                else if (name == "toggle-key") ToggleKey = HotKey.Parse(value) ?? HotKey.Toggle;
                else if (name == "rewrite-key") RewriteKey = HotKey.Parse(value) ?? HotKey.Rewrite;
                else if (name == "check-key") CheckKey = HotKey.Parse(value) ?? HotKey.Check;
                else if (name == "ai-service") AiService = value;
                else if (name == "ai-address") AiAddress = value;
                else if (name == "ai-file") AiFile = value;
                else if (name == "ai-other") AiOther = value;
                else if (name == "ai-style") AiStyle = value;
                else if (name == "ai-tone") AiTone = value;
                else if (name.StartsWith("ai-model-")) aiModels[name.Substring(9)] = value;
                else if (name.StartsWith("ai-key-")) aiKeys[name.Substring(7)] = value;
                else if (name == "language-off") languagesOff.Add(value);
                else if (name == "told") told.Add(value);
                else if (name == "block") blocked.Add(value);
                else if (name == "allow") blocked.Remove(value);
            }
            // Older versions had only one address.
            if (AiOther.Length == 0 && !LocalModels.IsUsual(AiAddress)) AiOther = AiAddress;
            if (ToggleKey.Same(RewriteKey)) { ToggleKey = HotKey.Toggle; RewriteKey = HotKey.Rewrite; }
            // Somebody may have chosen the usual keys for something else before there was anything to check with.
            for (char other = 'F'; CheckKey.Same(ToggleKey) || CheckKey.Same(RewriteKey); other++) CheckKey = HotKey.From(HotKey.Ctrl | HotKey.Alt, other);
        }

        /// <param name="job">See HotKey.Jobs.</param>
        internal HotKey Key(int job) { return job == 1 ? ToggleKey : job == 2 ? RewriteKey : CheckKey; }

        internal void SetKey(int job, HotKey key)
        {
            if (job == 1) ToggleKey = key; else if (job == 2) RewriteKey = key; else CheckKey = key;
            Save();
        }

        internal bool IsBlocked(string app) { lock (gate) return blocked.Contains(app); }

        internal void SetBlocked(string app, bool value)
        {
            lock (gate) { if (value) blocked.Add(app); else blocked.Remove(app); }
            Save();
        }

        internal bool IsLanguageOff(string code) { lock (gate) return languagesOff.Contains(code); }

        internal void SetLanguageOff(string code, bool off)
        {
            lock (gate) { if (off) languagesOff.Add(code); else languagesOff.Remove(code); }
            Save();
        }

        /// <summary>Whether the user has heard that this similar program is running.</summary>
        internal bool IsTold(string program) { lock (gate) return told.Contains(program); }

        internal void SetTold(string program)
        {
            lock (gate) told.Add(program);
            Save();
        }

        /// <summary>The model chosen for a service, or its usual one.</summary>
        internal string AiModel(AiService service)
        {
            string model;
            lock (gate) return aiModels.TryGetValue(service.Id, out model) && model.Length > 0 ? model : service.Model;
        }

        internal void SetAiModel(AiService service, string model)
        {
            lock (gate) aiModels[service.Id] = model.Trim();
            Save();
        }

        /// <summary>Chooses what rewrites on this computer: a file, or a model of the server at an address.</summary>
        internal void SetLocal(string file, string address, string model)
        {
            AiFile = file;
            if (file.Length == 0) AiAddress = address;
            SetAiModel(Endless.AiService.Local, file.Length > 0 ? "" : model);
        }

        /// <summary>Empty when there is none, or when it was saved by another Windows account.</summary>
        internal string AiKey(AiService service)
        {
            string stored;
            lock (gate) if (!aiKeys.TryGetValue(service.Id, out stored)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { return ""; }
            catch (FormatException) { return ""; }
        }

        internal void SetAiKey(AiService service, string key)
        {
            key = key.Trim();
            lock (gate)
            {
                if (key.Length == 0) aiKeys.Remove(service.Id);
                else aiKeys[service.Id] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
            }
            Save();
        }

        /// <param name="keys">Whether to include the encrypted API keys, the local model, learning phrases and which programs were mentioned. They only suit this computer.</param>
        internal List<string> Lines(bool keys)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("autocorrect=" + (AutoCorrect ? "on" : "off"));
            text.AppendLine("apostrophes=" + (FixApostrophes ? "on" : "off"));
            text.AppendLine("addspace=" + (AddSpace ? "on" : "off"));
            text.AppendLine("punctuation=" + (Punctuate ? "on" : "off"));
            text.AppendLine("accept=" + Accept);
            text.AppendLine("arrows=" + (ArrowsChoose ? "on" : "off"));
            text.AppendLine("mixed-up-words=" + (FixMixups ? "on" : "off"));
            text.AppendLine("next-word=" + (NextWord ? "on" : "off"));
            text.AppendLine("pause-in-games=" + (PauseInGames ? "on" : "off"));
            text.AppendLine("announce=" + (Announce ? "on" : "off"));
            if (keys)
            {
                text.AppendLine("learn-phrases=" + (LearnPhrases ? "on" : "off"));
                text.AppendLine("local-model=" + (LocalModel ? "on" : "off"));
                if (SuggestFile.Length > 0) text.AppendLine("suggest-file=" + SuggestFile);
                if (LlamaPath.Length > 0) text.AppendLine("llama-path=" + LlamaPath);
            }
            text.AppendLine("layout=" + (FixLayout ? "on" : "off"));
            text.AppendLine("switch-layout=" + (SwitchLayout ? "on" : "off"));
            text.AppendLine("theme=" + Theme);
            text.AppendLine("colour=" + Colour);
            text.AppendLine("toggle-key=" + ToggleKey);
            text.AppendLine("rewrite-key=" + RewriteKey);
            text.AppendLine("check-key=" + CheckKey);
            text.AppendLine("ai-service=" + AiService);
            text.AppendLine("ai-address=" + AiAddress);
            if (AiOther.Length > 0) text.AppendLine("ai-other=" + AiOther);
            if (keys && AiFile.Length > 0) text.AppendLine("ai-file=" + AiFile);
            text.AppendLine("ai-style=" + AiStyle);
            text.AppendLine("ai-tone=" + AiTone);
            lock (gate)
            {
                foreach (KeyValuePair<string, string> pair in aiModels) text.AppendLine("ai-model-" + pair.Key + "=" + pair.Value);
                if (keys) foreach (KeyValuePair<string, string> pair in aiKeys) text.AppendLine("ai-key-" + pair.Key + "=" + pair.Value);
                if (keys) foreach (string program in told) text.AppendLine("told=" + program);
                foreach (string code in languagesOff) text.AppendLine("language-off=" + code);
                HashSet<string> defaults = new HashSet<string>(DefaultBlocked, StringComparer.OrdinalIgnoreCase);
                foreach (string app in blocked) if (!defaults.Contains(app)) text.AppendLine("block=" + app);
                foreach (string app in defaults) if (!blocked.Contains(app)) text.AppendLine("allow=" + app);
            }
            return new List<string>(text.ToString().Split(new string[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
        }

        internal void Save()
        {
            // Several windows save, each on its own thread. The lines are made inside the lock, so that the last one has them all.
            lock (file)
            {
                try
                {
                    string temporary = path + ".new";
                    System.IO.File.WriteAllLines(temporary, Lines(true).ToArray(), Encoding.UTF8);
                    if (System.IO.File.Exists(path)) System.IO.File.Replace(temporary, path, null); else System.IO.File.Move(temporary, path);
                }
                catch (IOException error) { Log.Error("settings", error); }
                catch (UnauthorizedAccessException error) { Log.Error("settings", error); }
            }
        }
    }
}
