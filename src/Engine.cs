using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Endless
{
    internal sealed class Advice
    {
        /// <summary>True when the word looks wrong as it stands.</summary>
        internal bool Misspelled;
        internal readonly List<string> Words = new List<string>();
        /// <summary>The first word is so likely that it is safe to apply without asking.</summary>
        internal bool Certain;
    }

    /// <summary>Turns the word being typed into a few good suggestions. Not thread safe.</summary>
    internal sealed class Engine
    {
        internal const int MaxWords = 3;

        private sealed class Language
        {
            internal string Code;
            internal char Script;
            internal Speller Speller;
            internal Vocabulary Vocabulary;
            internal readonly Dictionary<string, string> Fixes = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, Language> languages = new Dictionary<string, Language>();
        private readonly PersonalWords personal;

        /// <param name="packs">Downloaded languages; may be null.</param>
        /// <param name="isOff">Says whether the user switched a language off; may be null.</param>
        internal Engine(string dataFolder, PersonalWords personal, Packs packs = null, Func<string, bool> isOff = null)
        {
            this.personal = personal;
            foreach (LanguageInfo info in Packs.All)
            {
                if (isOff != null && isOff(info.Code)) continue;
                if (info.Code == "en") Load("en", dataFolder, "en-US", "en-GB");
                else if (info.BuiltIn) Load(info.Code, dataFolder, info.Tag);
                else if (packs != null && packs.Has(info.Code)) Load(info.Code, packs.Folder, info.Tag);
            }
        }

        private void Load(string code, string folder, params string[] tags)
        {
            Language language = new Language();
            language.Code = code;
            language.Speller = Speller.Create(tags);
            string path = Path.Combine(folder, code + ".txt");
            if (File.Exists(path)) language.Vocabulary = new Vocabulary(path);
            string fixes = Path.Combine(folder, code + ".fix.txt");
            if (File.Exists(fixes))
                foreach (string line in File.ReadAllLines(fixes, Encoding.UTF8))
                {
                    int space = line.IndexOf(' ');
                    if (space > 0 && line[0] != '#') language.Fixes[line.Substring(0, space)] = line.Substring(space + 1).Trim();
                }
            language.Script = code == "ru" || code == "uk" ? 'C' : language.Vocabulary != null ? ScriptOf(language.Vocabulary.Sample) : 'L';
            if (language.Speller != null || language.Vocabulary != null) languages[code] = language;
        }

        internal string Describe()
        {
            List<string> parts = new List<string>();
            foreach (Language l in languages.Values)
                parts.Add(l.Code + " (spelling " + (l.Speller != null ? "yes" : "no") + ", completions " + (l.Vocabulary != null ? "yes" : "no") + ")");
            return String.Join(", ", parts.ToArray());
        }

        private static char ScriptOf(string word)
        {
            char c = word.Length > 0 ? word[0] : ' ';
            if (c >= '\u0400' && c <= '\u052F') return 'C';
            if (c >= '\u0370' && c <= '\u03FF') return 'G';
            return Char.IsLetter(c) && c < '\u0250' ? 'L' : '?';
        }

        /// <summary>Languages the word could be in, most likely first.</summary>
        private List<Language> Candidates(string word, string layout)
        {
            char script = ScriptOf(word);
            List<Language> found = new List<Language>();
            foreach (Language language in languages.Values) if (language.Script == script) found.Add(language);
            if (found.Count < 2) return found;

            string likely = layout;
            string lower = word.ToLowerInvariant();
            if (lower.IndexOfAny("іїєґ".ToCharArray()) >= 0) likely = "uk";
            else if (lower.IndexOfAny("ыэё".ToCharArray()) >= 0) likely = "ru";
            string general = likely.Split('_')[0], usual = script == 'C' ? "ru" : "en";
            found.Sort(delegate(Language a, Language b) { return Order(a.Code, likely, general, usual).CompareTo(Order(b.Code, likely, general, usual)); });
            // People mix languages freely in the Latin alphabet, often on one layout. Elsewhere the layout tells them apart.
            if (script != 'L') found.RemoveRange(1, found.Count - 1);
            return found;
        }

        private static int Order(string code, string likely, string general, string usual)
        {
            if (code == likely) return 0;
            if (code == general) return 1;
            if (code == usual) return 2;
            return 3 + Array.FindIndex(Packs.All, delegate(LanguageInfo info) { return info.Code == code; });
        }

        private bool Known(Language language, string word)
        {
            if (personal.Contains(word)) return true;
            if (language.Fixes.ContainsKey(word.ToLowerInvariant())) return false;
            if (language.Vocabulary != null && (language.Vocabulary.Contains(word) || language.Vocabulary.Contains(word.ToLowerInvariant()))) return true;
            // Windows accepts anything written in capitals, so check longer words as ordinary ones.
            if (word.Length > 3 && word == word.ToUpperInvariant())
                word = word.Substring(0, 1) + word.Substring(1).ToLowerInvariant();
            return language.Speller != null && language.Speller.IsCorrect(word);
        }

        internal bool Has(string code) { return languages.ContainsKey(code) && languages[code].Vocabulary != null; }

        /// <summary>
        /// How common a word is, from 0 (no word at all) to about 7, comparable between languages. Words that Windows
        /// learned from typing do not count, because text typed on the wrong layout ends up there too.
        /// </summary>
        /// <param name="code">Null for every language with these letters.</param>
        internal double Commonness(string word, string code)
        {
            if (personal.Contains(word)) return 7;
            double best = 0;
            foreach (Language language in languages.Values)
            {
                if (code == null ? language.Script != ScriptOf(word) : language.Code != code) continue;
                if (language.Vocabulary != null)
                    best = Math.Max(best, Math.Max(language.Vocabulary.Commonness(word), language.Vocabulary.Commonness(word.ToLowerInvariant())));
                // Rare words that only the spell checker knows, and short ones in capitals, which may stand for anything.
                double accepted = word.Length > 1 && word == word.ToUpperInvariant() ? 6 : 4;
                if (best < accepted && code == null && language.Speller != null && Known(language, word) && language.Speller.IsCorrect(word) && !language.Speller.OnlyLearned(word)) best = accepted;
            }
            return best;
        }

        /// <summary>How common the most common word is that starts like this.</summary>
        internal double BestStart(string start, string code = null)
        {
            double best = 0;
            foreach (Language language in languages.Values)
                if (language.Vocabulary != null && (code == null ? language.Script == ScriptOf(start) : language.Code == code))
                    best = Math.Max(best, language.Vocabulary.BestStart(start));
            return best;
        }

        /// <param name="word">Letters and apostrophes only.</param>
        /// <param name="finished">The word was followed by a space, so only corrections make sense.</param>
        /// <param name="layout">Two-letter language of the active keyboard layout.</param>
        internal Advice Advise(string word, bool finished, string layout)
        {
            Advice advice = new Advice();
            word = word.Replace('\u2019', '\'');
            if (word.Length == 0 || word.Length > 30) return advice;
            List<Language> candidates = Candidates(word, layout);
            if (candidates.Count == 0) return advice;
            Language language = candidates[0];
            foreach (Language other in candidates)
                if (Known(other, word)) { language = other; break; }

            bool lone = word == "i" && language.Code == "en";
            advice.Misspelled = lone || (word.Length > 1 && !Known(language, word));
            // Windows learned this word from typing. It may be a name, or a habitual typo: suspicious only
            // when a common word is a single slip away, and never certain.
            bool suspicious = !advice.Misspelled && word.Length > 3 && language.Speller != null && language.Vocabulary != null &&
                !personal.Contains(word) && !language.Vocabulary.Contains(word) && !language.Vocabulary.Contains(word.ToLowerInvariant()) &&
                language.Speller.OnlyLearned(word) && CommonNeighbour(language.Vocabulary, word);
            // Without a spell checker the word list has typos of its own ("vieleicht").
            if (!advice.Misspelled && language.Speller == null && word.Length > 2 && !personal.Contains(word)) suspicious = FarMoreCommonTwin(language.Vocabulary, word);
            if (suspicious) advice.Misspelled = true;
            if (finished && !advice.Misspelled) return advice;
            if (word.Length < 2 && !lone) return advice;

            Dictionary<string, double> scores = new Dictionary<string, double>(StringComparer.Ordinal);
            Dictionary<string, float> costs = new Dictionary<string, float>(StringComparer.Ordinal);
            int length = Vocabulary.Key(word).Length;
            // A correct beginning only gets completions; guessing at "typos" there is just noise.
            float maxCost = !advice.Misspelled ? 0f : length <= 2 ? 0.8f : length <= 4 ? 1.35f : length <= 7 ? 2.1f : 2.8f;
            int apostrophes = Apostrophes(word);

            foreach (Language searched in candidates)
                if (searched.Vocabulary != null && (advice.Misspelled || searched == language))
                foreach (Match match in searched.Vocabulary.Search(word, maxCost))
                {
                    if (finished && match.Remaining > 0) continue;
                    double score = match.Frequency - Penalty(match.Cost) - (searched == language ? 0 : 0.5);
                    if (match.Remaining > 0) score -= 0.25 + 0.06 * match.Remaining;
                    if (Apostrophes(match.Word) != apostrophes) score -= 0.15;
                    Consider(scores, costs, match.Word, score, match.Cost);
                }

            foreach (KeyValuePair<string, int> own in personal.Words)
            {
                string key = Vocabulary.Key(own.Key), typed = Vocabulary.Key(word);
                bool completes = key.Length > typed.Length && key.StartsWith(typed, StringComparison.Ordinal);
                if (completes && finished) continue;
                float cost = completes ? 0f : Typos.Distance(typed, key);
                if (cost > maxCost) continue;
                // Words picked before get more likely each time, up to a point.
                Consider(scores, costs, own.Key, 5.5 + Math.Min(1.5, 0.3 * own.Value) - Penalty(cost), cost);
            }

            string firstChoice = null;
            if (advice.Misspelled && language.Speller != null && !lone)
            {
                int rank = 0;
                foreach (string candidate in language.Speller.Suggest(word, 6))
                {
                    // Skip obscure acronyms: "alot" was never meant as "ALOT".
                    if (candidate.Length > 1 && candidate == candidate.ToUpperInvariant() && word != word.ToUpperInvariant()) continue;
                    if (rank == 0) firstChoice = candidate;
                    float cost = Typos.Distance(Vocabulary.Key(word), Vocabulary.Key(candidate).Replace(" ", ""));
                    if (candidate.IndexOf(' ') >= 0) cost += 0.5f;
                    double frequency = language.Vocabulary == null ? 5 : Math.Max(2.5, language.Vocabulary.FrequencyOf(candidate));
                    double bonus = language.Vocabulary == null ? 3 - 0.6 * rank : rank == 0 ? 1.0 : 0.4 / rank;
                    Consider(scores, costs, candidate, frequency + bonus - Penalty(cost), cost);
                    rank++;
                }
            }

            string known;
            if (advice.Misspelled && language.Fixes.TryGetValue(word.ToLowerInvariant(), out known))
            {
                firstChoice = known;
                Consider(scores, costs, known, 100, 0f);
            }

            List<string> order = new List<string>(scores.Keys);
            order.Sort(delegate(string a, string b)
            {
                int byScore = scores[b].CompareTo(scores[a]);
                return byScore != 0 ? byScore : String.CompareOrdinal(a, b);
            });
            HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
            string first = null, second = null;
            foreach (string candidate in order)
            {
                string cased = MatchCase(word, candidate);
                if (cased == word || language.Fixes.ContainsKey(candidate) || !shown.Add(cased)) continue;
                if (first == null) first = candidate; else if (second == null) second = candidate;
                advice.Words.Add(cased);
                if (advice.Words.Count == MaxWords) break;
            }

            // Two independent judges must agree, and nothing else may come close.
            advice.Certain = advice.Misspelled && !suspicious && first != null &&
                (lone || (length >= 3 && first == firstChoice && costs[first] <= 0.95f &&
                          (second == null || scores[first] - scores[second] >= 1.3)));
            return advice;
        }

        private static bool FarMoreCommonTwin(Vocabulary vocabulary, string word)
        {
            double own = Math.Max(vocabulary.FrequencyOf(word), vocabulary.FrequencyOf(word.ToLowerInvariant()));
            foreach (Match match in vocabulary.Search(word, 0.72f))
                if (match.Remaining == 0 && match.Frequency - own >= (match.Cost <= 0.5f ? 1.7 : 2.5)) return true;
            return false;
        }

        private static bool CommonNeighbour(Vocabulary vocabulary, string word)
        {
            foreach (Match match in vocabulary.Search(word, 0.95f))
                if (match.Remaining == 0 && match.Frequency >= 4) return true;
            return false;
        }

        private static double Penalty(float cost)
        {
            // Two mistakes in one word are more than twice as unlikely as one.
            return 2.1 * cost + 0.25 * cost * cost;
        }

        private static void Consider(Dictionary<string, double> scores, Dictionary<string, float> costs, string word, double score, float cost)
        {
            double old;
            if (scores.TryGetValue(word, out old) && old >= score) return;
            scores[word] = score;
            costs[word] = cost;
        }

        private static int Apostrophes(string word)
        {
            int count = 0;
            foreach (char c in word) if (c == '\'') count++;
            return count;
        }

        internal static string MatchCase(string typed, string word)
        {
            int upper = 0, letters = 0;
            foreach (char c in typed) if (Char.IsLetter(c)) { letters++; if (Char.IsUpper(c)) upper++; }
            if (letters > 1 && upper == letters) return word.ToUpperInvariant();
            if (upper > 0 && Char.IsUpper(typed[0])) return Char.ToUpperInvariant(word[0]) + word.Substring(1);
            return word;
        }
    }

    /// <summary>Words the user added, and how often each suggestion was picked. A plain text file.</summary>
    internal sealed class PersonalWords
    {
        private readonly string path;
        private readonly object gate = new object();
        private Dictionary<string, int> words = new Dictionary<string, int>(StringComparer.Ordinal);
        private DateTime loaded;

        internal PersonalWords(string path)
        {
            this.path = path;
            Reload();
        }

        /// <summary>A snapshot that is never modified afterwards.</summary>
        internal Dictionary<string, int> Words { get { lock (gate) return words; } }

        internal bool Contains(string word)
        {
            Dictionary<string, int> now = Words;
            return now.ContainsKey(word) || now.ContainsKey(word.ToLowerInvariant());
        }

        internal static bool IsWord(string text)
        {
            if (text.Length == 0 || text.Length > 40 || !Char.IsLetter(text[0])) return false;
            foreach (char c in text) if (!Char.IsLetter(c) && c != '\'') return false;
            return true;
        }

        /// <summary>Picks up edits made outside the app.</summary>
        internal void Reload()
        {
            lock (gate)
            {
                try
                {
                    if (path == null || !File.Exists(path)) return;
                    DateTime written = File.GetLastWriteTimeUtc(path);
                    if (written == loaded) return;
                    Dictionary<string, int> fresh = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string[] parts = line.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length == 0 || parts[0][0] == '#') continue;
                        int count;
                        if (parts.Length < 2 || !Int32.TryParse(parts[1], out count)) count = 1;
                        fresh[parts[0]] = count;
                    }
                    words = fresh;
                    loaded = written;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Adds the word, or counts one more use of it.</summary>
        internal void Add(string word) { Set(word, null, 1); }

        internal void Remove(string word) { Set(null, word, 0); }

        internal void Rename(string from, string to) { Set(to, from, 0); }

        /// <summary>Brings a removed word back as it was.</summary>
        internal void Restore(string word, int count) { Set(word, null, count); }

        private void Set(string word, string gone, int more)
        {
            lock (gate)
            {
                Reload();
                Dictionary<string, int> next = new Dictionary<string, int>(words, StringComparer.Ordinal);
                int count = 0, before = 0;
                if (gone != null)
                {
                    next.TryGetValue(gone, out before);
                    next.Remove(gone);
                }
                if (word != null)
                {
                    word = word.Replace('\u2019', '\'');
                    next.TryGetValue(word, out count);
                    next[word] = Math.Max(1, count + before + more);
                }
                words = next;
                if (path == null) return;
                try
                {
                    StringBuilder text = new StringBuilder("# Your words: one per line, then how often you used it.\r\n");
                    foreach (KeyValuePair<string, int> pair in next) text.Append(pair.Key).Append(' ').Append(pair.Value).Append("\r\n");
                    string temporary = path + ".new";
                    File.WriteAllText(temporary, text.ToString(), Encoding.UTF8);
                    if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                    loaded = File.GetLastWriteTimeUtc(path);
                }
                catch (IOException error) { LastError = error.Message; }
                catch (UnauthorizedAccessException error) { LastError = error.Message; }
            }
        }

        /// <summary>Set when the words could not be saved.</summary>
        internal volatile string LastError;
    }
}
