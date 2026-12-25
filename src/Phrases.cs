using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Endless
{
    /// <summary>
    /// Which word the user types after a word, and after a pair of words. Off unless the user switches it on. The file is
    /// encrypted for the Windows account, because words with their neighbours say much more than a list of words.
    /// </summary>
    internal sealed class Phrases
    {
        private const int Most = 20000;      // Followers in all. The rarest and oldest go first.
        private const int Delay = 5000;      // Milliseconds before a change is saved, so that a busy chat does not write all the time.

        // A whole word in ordinary text: not part of an address, a file name or a word with a dash.
        internal static readonly Regex Word = new Regex(@"(?<=^| )\p{L}+(?:['’]\p{L}+)*(?=$| |[.,!?;:)\]}""”»…]+(?: |$))", RegexOptions.Compiled);

        private sealed class Follower
        {
            internal string Word;
            internal int Count;
            internal long Used;              // Rises with every word learned; the highest is the latest.
        }

        /// <summary>What to offer after some words, the best first.</summary>
        internal sealed class Guess
        {
            /// <summary>Typed after the same two words, or more than once after the same one.</summary>
            internal readonly List<string> Strong = new List<string>();
            /// <summary>Typed once after the same word.</summary>
            internal readonly List<string> Weak = new List<string>();
        }

        private readonly string path;
        private readonly object gate = new object(), file = new object();
        private readonly Dictionary<string, List<Follower>> followers = new Dictionary<string, List<Follower>>(StringComparer.Ordinal);
        private readonly Timer saver;
        private int count;
        private long clock;
        private bool changed;
        private bool unread;                 // The file is there but could not be read, so it must not be replaced.

        /// <summary>Learn and offer phrases. What was learned before stays when this goes off, until Wipe.</summary>
        internal volatile bool On;
        /// <summary>Set when the phrases could not be opened, saved or deleted.</summary>
        internal volatile string LastError;

        /// <param name="path">Null to keep them in memory only.</param>
        internal Phrases(string path)
        {
            this.path = path;
            saver = new Timer(delegate { Flush(); });
            if (path == null || !File.Exists(path)) return;
            try { Read(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser))); }
            catch (CryptographicException) { LastError = "they were saved by another Windows account, or are damaged"; unread = true; }
            catch (IOException error) { LastError = error.Message; unread = true; }
            catch (UnauthorizedAccessException error) { LastError = error.Message; unread = true; }
        }

        /// <summary>How many are remembered, counting what follows a single word.</summary>
        internal int Count
        {
            get
            {
                int single = 0;
                lock (gate) foreach (KeyValuePair<string, List<Follower>> pair in followers) if (pair.Key.IndexOf(' ') < 0) single += pair.Value.Count;
                return single;
            }
        }

        /// <summary>The one or two words before the caret or the word being typed, in the same sentence. Null when they say nothing.</summary>
        internal static string Context(string before)
        {
            string last = Pairs.Previous(before);
            if (String.IsNullOrEmpty(last)) return null;
            int from = before.TrimEnd(' ').Length;
            while (from > 0 && Pairs.IsPart(before[from - 1])) from--;
            string earlier = Pairs.Previous(before.Substring(0, from));
            return Vocabulary.Plain(String.IsNullOrEmpty(earlier) ? last : earlier + " " + last).ToLowerInvariant();
        }

        internal Guess After(string context)
        {
            Guess guess = new Guess();
            if (!On || context == null) return guess;
            int space = context.IndexOf(' ');
            lock (gate)
            {
                List<Follower> found;
                if (space >= 0 && followers.TryGetValue(context, out found))
                    foreach (Follower one in Sorted(found)) if (one.Count > 0) guess.Strong.Add(one.Word);
                if (followers.TryGetValue(context.Substring(space + 1), out found))
                    foreach (Follower one in Sorted(found))
                        if (one.Count > 0 && !Has(guess.Strong, one.Word)) (one.Count > 1 ? guess.Strong : guess.Weak).Add(one.Word);
            }
            return guess;
        }

        internal static bool Has(List<string> words, string word) { return words.Exists(delegate(string one) { return String.Equals(one, word, StringComparison.OrdinalIgnoreCase); }); }

        private static List<Follower> Sorted(List<Follower> list)
        {
            List<Follower> sorted = new List<Follower>(list);
            sorted.Sort(delegate(Follower a, Follower b) { return a.Count != b.Count ? b.Count.CompareTo(a.Count) : b.Used.CompareTo(a.Used); });
            return sorted;
        }

        /// <param name="text">What the user typed.</param>
        /// <param name="from">Words before this were learned already, and only say what comes before the others.</param>
        /// <param name="judge">1 for a word worth remembering, 0 for one that may be a mistake and has to come twice, -1 for a mistake.</param>
        internal void Learn(string text, int from, Func<string, int> judge)
        {
            if (!On) return;
            foreach (System.Text.RegularExpressions.Match match in Word.Matches(text))
            {
                if (match.Index < from || match.Length > 40) continue;
                string context = Context(text.Substring(0, match.Index));
                if (context == null) continue;
                string word = Vocabulary.Plain(match.Value);
                int verdict = judge(word);
                if (verdict < 0) continue;
                int space = context.IndexOf(' ');
                lock (gate)
                {
                    clock++;
                    Add(context.Substring(space + 1), word, verdict);
                    if (space >= 0) Add(context, word, verdict);
                    if (count > Most) Prune();
                    changed = true;
                }
            }
            if (path != null && changed) saver.Change(Delay, Timeout.Infinite);
        }

        private void Add(string context, string word, int first)
        {
            List<Follower> list;
            if (!followers.TryGetValue(context, out list)) followers[context] = list = new List<Follower>();
            Follower known = list.Find(delegate(Follower one) { return String.Equals(one.Word, word, StringComparison.OrdinalIgnoreCase); });
            if (known == null) { list.Add(new Follower { Word = word, Count = first, Used = clock }); count++; return; }
            known.Count++;
            known.Used = clock;
            // Follows the latest way to write it, but not somebody shouting.
            if (word.Length == 1 || word != word.ToUpperInvariant()) known.Word = word;
        }

        private void Prune()
        {
            List<Follower> all = new List<Follower>();
            foreach (List<Follower> list in followers.Values) all.AddRange(list);
            all = Sorted(all);
            HashSet<Follower> gone = new HashSet<Follower>(all.GetRange(Most * 9 / 10, all.Count - Most * 9 / 10));
            foreach (string context in new List<string>(followers.Keys))
            {
                followers[context].RemoveAll(gone.Contains);
                if (followers[context].Count == 0) followers.Remove(context);
            }
            count = all.Count - gone.Count;
        }

        /// <summary>Forgets everything, on disk too.</summary>
        internal void Wipe()
        {
            lock (file)
            {
                lock (gate) { followers.Clear(); count = 0; clock = 0; changed = false; }
                LastError = null;
                if (path == null) return;
                try { File.Delete(path); File.Delete(path + ".new"); unread = false; }
                catch (IOException error) { LastError = error.Message; }
                catch (UnauthorizedAccessException error) { LastError = error.Message; }
            }
        }

        // ---- The file: "context, tab, word, tab, count, tab, used" on each line, encrypted --------------

        private void Read(string text)
        {
            foreach (string line in text.Split('\n'))
            {
                string[] parts = line.Split('\t');
                int times;
                long used;
                if (parts.Length != 4 || !Int32.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out times) || !Int64.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out used)) continue;
                List<Follower> list;
                if (!followers.TryGetValue(parts[0], out list)) followers[parts[0]] = list = new List<Follower>();
                list.Add(new Follower { Word = parts[1], Count = times, Used = used });
                count++;
                clock = Math.Max(clock, used);
            }
        }

        /// <summary>Saves what is new. Called by itself a moment after learning, and when the app closes.</summary>
        internal void Flush()
        {
            if (path == null) return;
            lock (file)
            {
                if (unread) return;
                StringBuilder text = new StringBuilder();
                lock (gate)
                {
                    if (!changed) return;
                    changed = false;
                    foreach (KeyValuePair<string, List<Follower>> pair in followers)
                        foreach (Follower one in pair.Value)
                            text.Append(pair.Key).Append('\t').Append(one.Word).Append('\t').Append(one.Count.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(one.Used.ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
                try
                {
                    string temporary = path + ".new";
                    File.WriteAllBytes(temporary, ProtectedData.Protect(Encoding.UTF8.GetBytes(text.ToString()), null, DataProtectionScope.CurrentUser));
                    if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                    LastError = null;
                }
                catch (IOException error) { NotSaved(error); }
                catch (UnauthorizedAccessException error) { NotSaved(error); }
                catch (CryptographicException error) { NotSaved(error); }
            }
        }

        /// <summary>The next Flush tries again.</summary>
        private void NotSaved(Exception error)
        {
            LastError = error.Message;
            lock (gate) changed = true;
        }
    }
}
