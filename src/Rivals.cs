using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Endless
{
    /// <summary>A program that also suggests, fixes or replaces words in every app.</summary>
    internal sealed class Rival
    {
        internal readonly string Name, Process, Advice;
        internal Rival(string name, string process, string advice) { Name = name; Process = process; Advice = advice; }
    }

    /// <summary>
    /// Notices programs that do the same job, because two of them can change the same word. Windows' own suggestions
    /// are a setting and not a program, see Popup.WindowsSuggestionsOn.
    /// </summary>
    internal static class Rivals
    {
        private const string Checks = "It also marks and fixes mistakes, so you may be offered two fixes for the same word.";
        private const string Expands = "It also replaces short words with longer texts, so do not give both the same short word.";

        /// <summary>Process names are without ".exe". Leave out programs that only work inside one app or browser.</summary>
        internal static readonly Rival[] Known = new Rival[]
        {
            new Rival("Lightkey", "Lightkey", "It also suggests words, and both may use the same key to take one. Use only one of them at a time."),
            new Rival("Punto Switcher", "punto", "It also changes words typed on the wrong keyboard layout. Switch that off there, or switch off \u201CNotice when I type on the wrong keyboard layout\u201D below."),
            new Rival("Grammarly", "Grammarly.Desktop", Checks),
            new Rival("LanguageTool", "LanguageTool", Checks),
            new Rival("PhraseExpress", "phraseexpress", Expands),
            new Rival("Espanso", "espansod", Expands),
            new Rival("Beeftext", "Beeftext", Expands)
        };

        /// <summary>Those among the names of running processes, each once.</summary>
        internal static List<Rival> Among(IEnumerable<string> processes)
        {
            HashSet<string> names = new HashSet<string>(processes, StringComparer.OrdinalIgnoreCase);
            List<Rival> found = new List<Rival>();
            foreach (Rival rival in Known) if (names.Contains(rival.Process)) found.Add(rival);
            return found;
        }

        /// <summary>Looks only at the programs of this user, not at those of somebody else who is also signed in.</summary>
        internal static List<Rival> Running()
        {
            List<string> names = new List<string>();
            int session;
            using (Process mine = Process.GetCurrentProcess()) session = mine.SessionId;
            foreach (Process process in Process.GetProcesses())
                using (process)
                {
                    try { if (process.SessionId == session) names.Add(process.ProcessName); }
                    catch (InvalidOperationException) { } // It has just ended.
                }
            return Among(names);
        }

        /// <summary>"Punto Switcher", "Punto Switcher and Grammarly", or "Lightkey, Punto Switcher and Grammarly".</summary>
        internal static string Names(List<Rival> rivals)
        {
            string text = "";
            for (int i = 0; i < rivals.Count; i++) text += (i == 0 ? "" : i == rivals.Count - 1 ? " and " : ", ") + rivals[i].Name;
            return text;
        }

        internal static string Title(List<Rival> rivals) { return Names(rivals) + (rivals.Count == 1 ? " is" : " are") + " running too"; }

        /// <summary>Looks once a minute on its own thread, and calls back there with every one that is running.</summary>
        internal static void Watch(Action<List<Rival>> found)
        {
            Thread thread = new Thread(delegate()
            {
                Thread.Sleep(15000); // Other programs that start with Windows may still be on their way.
                while (true)
                {
                    try
                    {
                        List<Rival> now = Running();
                        if (now.Count > 0) found(now);
                    }
                    catch (Exception error) { Log.Error("rivals", error); }
                    Thread.Sleep(60000);
                }
            });
            thread.IsBackground = true;
            thread.Name = "Rivals";
            thread.Start();
        }
    }
}
