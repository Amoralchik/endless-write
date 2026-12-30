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
        /// <summary>The same words as they are in the dictionary, without the capitals of the typed word.</summary>
        internal readonly List<string> Originals = new List<string>();
        /// <summary>The first word is so likely that it is safe to apply without asking.</summary>
        internal bool Certain;
        /// <summary>Certain, and all it does is put a missing apostrophe into a Ukrainian word.</summary>
        internal bool Apostrophe;
    }

    /// <summary>How well words fit after the sentence so far, according to the local model.</summary>
    internal sealed class Fit
    {
        private readonly Dictionary<int, double> chances;
        private readonly Func<List<string>, Dictionary<string, int>> firsts;
        private readonly double least = 0;

        /// <summary>Beginnings of words, and short whole words, with the logarithm of their chance.</summary>
        internal readonly List<KeyValuePair<string, double>> Words;

        /// <param name="chances">Logarithm of the chance of each piece the model can continue with.</param>
        /// <param name="firsts">Finds the number of the first piece of words. Null when it cannot.</param>
        internal Fit(Dictionary<int, double> chances, List<KeyValuePair<string, double>> words, Func<List<string>, Dictionary<string, int>> firsts)
        {
            this.chances = chances;
            this.firsts = firsts;
            Words = words;
            foreach (double chance in chances.Values) least = Math.Min(least, chance);
        }

        /// <summary>The logarithm of the chance of each word, judged by its first piece. Null when unknown.</summary>
        internal Dictionary<string, double> Of(List<string> words)
        {
            Dictionary<string, int> numbers = firsts(words);
            if (numbers == null) return null;
            Dictionary<string, double> found = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (string word in words)
            {
                int number;
                double chance;
                found[word] = numbers.TryGetValue(word, out number) && chances.TryGetValue(number, out chance) ? chance : least - 0.5;
            }
            return found;
        }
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
            internal Pairs Pairs;            // Null unless the user downloaded them.
            internal readonly Dictionary<string, string> Fixes = new Dictionary<string, string>(StringComparer.Ordinal);
            // What the fixes lead to. Some of it is not in the word list, so it would be unknown without a spell checker.
            internal readonly HashSet<string> Fixed = new HashSet<string>(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, Language> languages = new Dictionary<string, Language>();
        private readonly PersonalWords personal;
        private readonly Packs packs;

        /// <param name="packs">Downloaded languages; may be null.</param>
        /// <param name="isOff">Says whether the user switched a language off; may be null.</param>
        internal Engine(string dataFolder, PersonalWords personal, Packs packs = null, Func<string, bool> isOff = null)
        {
            this.personal = personal;
            this.packs = packs;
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
                    if (space > 0 && line[0] != '#') { language.Fixes[line.Substring(0, space)] = line.Substring(space + 1).Trim(); language.Fixed.Add(line.Substring(space + 1).Trim()); }
                }
            if (packs != null && packs.HasPairs(code)) language.Pairs = new Pairs(packs.PairsOf(code));
            language.Script = code == "ru" || code == "uk" ? 'C' : language.Vocabulary != null ? ScriptOf(language.Vocabulary.Sample) : 'L';
            if (language.Speller != null || language.Vocabulary != null) languages[code] = language;
        }

        internal string Describe()
        {
            List<string> parts = new List<string>();
            foreach (Language l in languages.Values)
                parts.Add(l.Code + " (spelling " + (l.Speller != null ? "yes" : "no") + ", completions " + (l.Vocabulary != null ? "yes" : "no") + (l.Pairs != null ? ", next words" : "") + ")");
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
            if (language.Fixed.Contains(word.ToLowerInvariant())) return true;
            // Windows may have picked the typo up as a word by now.
            if (personal.Typos.Find(word) != null) return false;
            // Windows accepts anything written in capitals, so check longer words as ordinary ones.
            if (word.Length > 3 && word == word.ToUpperInvariant())
                word = word.Substring(0, 1) + word.Substring(1).ToLowerInvariant();
            return language.Speller != null && language.Speller.IsCorrect(word);
        }

        internal bool Has(string code) { return languages.ContainsKey(code) && languages[code].Vocabulary != null; }

        /// <summary>Whether a word is in the word list of a language that is on.</summary>
        internal bool Exists(string word, string code)
        {
            Language language;
            return languages.TryGetValue(code, out language) && language.Vocabulary != null && language.Vocabulary.Contains(word);
        }

        /// <summary>
        /// How common a word is, from 0 (no word at all) to about 7, comparable between languages. Words that Windows
        /// learned from typing do not count, because text typed on the wrong layout ends up there too.
        /// </summary>
        /// <param name="code">Null for every language with these letters.</param>
        internal double Commonness(string word, string code)
        {
            if (personal.Contains(word) || (code == null && personal.Typos.Find(word) != null)) return 7;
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
        /// <param name="previous">The word before, see Pairs.Previous. Null when it says nothing.</param>
        /// <param name="fit">Asked for the opinion of the local model once there are words to choose from. May return null.</param>
        /// <param name="phrase">The one or two words before, see Phrases.Context. Null when they say nothing.</param>
        internal Advice Advise(string word, bool finished, string layout, string previous = null, Func<Fit> fit = null, string phrase = null)
        {
            Advice advice = new Advice();
            word = Vocabulary.Plain(word);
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
                language.Speller.OnlyLearned(word) && (CommonNeighbour(language.Vocabulary, word) || WithApostrophe(language, word) != null);
            // Without a spell checker the word list has typos of its own ("vieleicht").
            if (!advice.Misspelled && language.Speller == null && word.Length > 2 && !personal.Contains(word) && !language.Fixed.Contains(word.ToLowerInvariant())) suspicious = FarMoreCommonTwin(language.Vocabulary, word);
            if (suspicious) advice.Misspelled = true;
            // Left as it is again and again, so it is meant that way. Not once the user has said what else it should be.
            if (advice.Misspelled && !lone && personal.Repeated.Contains(word) && personal.Typos.Find(word) == null) advice.Misspelled = false;
            if (finished && !advice.Misspelled) return advice;
            List<string> habits = finished ? new List<string>() : Continued(phrase, word);
            if (word.Length < 2 && !lone)
            {
                foreach (string candidate in habits) { advice.Words.Add(MatchCase(word, candidate)); advice.Originals.Add(candidate); }
                return advice;
            }

            Dictionary<string, double> scores = new Dictionary<string, double>(StringComparer.Ordinal);
            Dictionary<string, float> costs = new Dictionary<string, float>(StringComparer.Ordinal);
            int length = Vocabulary.Key(word).Length;
            // A correct beginning only gets completions; guessing at "typos" there is just noise.
            float maxCost = !advice.Misspelled ? 0f : length <= 2 ? 0.8f : length <= 4 ? 1.35f : length <= 7 ? 2.1f : 2.8f;
            int apostrophes = Apostrophes(word);
            List<KeyValuePair<string, double>> followers = previous == null || language.Pairs == null ? null : language.Pairs.After(previous);
            Dictionary<string, double> shares = null;
            if (followers != null)
            {
                shares = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, double> follower in followers) shares[follower.Key.ToLowerInvariant()] = follower.Value;
            }

            foreach (Language searched in candidates)
                if (searched.Vocabulary != null && (advice.Misspelled || searched == language))
                foreach (Match match in searched.Vocabulary.Search(word, maxCost))
                {
                    if (finished && match.Remaining > 0) continue;
                    double score = InContext(match.Word, match.Frequency, shares, language) - Penalty(match.Cost) - (searched == language ? 0 : 0.5);
                    if (match.Remaining > 0) score -= 0.25 + 0.06 * match.Remaining;
                    if (Apostrophes(match.Word) != apostrophes) score -= 0.15;
                    Consider(scores, costs, match.Word, score, match.Cost);
                }

            // Words that fit here may be too rare for the search above to return them.
            if (followers != null)
                foreach (KeyValuePair<string, double> follower in followers)
                {
                    string key = Vocabulary.Key(follower.Key), typed = Vocabulary.Key(word);
                    bool completes = key.Length > typed.Length && key.StartsWith(typed, StringComparison.Ordinal);
                    if (completes ? finished : !advice.Misspelled) continue;
                    float cost = completes ? 0f : Typos.Distance(typed, key);
                    if (cost > maxCost) continue;
                    double score = InContext(follower.Key, language.Vocabulary.FrequencyOf(follower.Key), shares, language) - Penalty(cost);
                    if (completes) score -= 0.25 + 0.06 * (key.Length - typed.Length);
                    if (Apostrophes(follower.Key) != apostrophes) score -= 0.15;
                    Consider(scores, costs, follower.Key, score, cost);
                }

            foreach (KeyValuePair<string, int> own in personal.Words)
            {
                string key = Vocabulary.Key(own.Key), typed = Vocabulary.Key(word);
                bool completes = key.Length > typed.Length && key.StartsWith(typed, StringComparison.Ordinal);
                if (completes && finished) continue;
                float cost = completes ? 0f : Typos.Distance(typed, key);
                if (cost > maxCost) continue;
                // Words picked before get more likely each time, up to a point.
                Consider(scores, costs, own.Key, InContext(own.Key, 5.5 + Math.Min(1.5, 0.3 * own.Value), shares, language) - Penalty(cost), cost);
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
                    double frequency = language.Vocabulary == null ? 5 : InContext(candidate, Math.Max(2.5, language.Vocabulary.FrequencyOf(candidate)), shares, language);
                    double bonus = language.Vocabulary == null ? 3 - 0.6 * rank : rank == 0 ? 1.0 : 0.4 / rank;
                    Consider(scores, costs, candidate, frequency + bonus - Penalty(cost), cost);
                    rank++;
                }
            }

            string known = null;
            if (advice.Misspelled && language.Fixes.TryGetValue(word.ToLowerInvariant(), out known))
            {
                firstChoice = known;
                Consider(scores, costs, known, 100, 0f);
            }
            else if (advice.Misspelled && (known = WithApostrophe(language, word)) != null)
            {
                firstChoice = known;
                Consider(scores, costs, known, 90, 0f);
            }

            List<string> order = new List<string>(scores.Keys);
            order.Sort(delegate(string a, string b)
            {
                int byScore = scores[b].CompareTo(scores[a]);
                return byScore != 0 ? byScore : String.CompareOrdinal(a, b);
            });
            string first = null, second = null;
            foreach (string candidate in order)
            {
                if (language.Fixes.ContainsKey(candidate) || MatchCase(word, candidate) == word || (first != null && MatchCase(word, candidate) == MatchCase(word, first))) continue;
                if (first == null) first = candidate; else { second = candidate; break; }
            }
            if (fit != null && order.Count > 1 && Judged(language.Code)) Reorder(order, scores, word, advice.Misspelled ? 0.3 : 0.5, fit());
            if (habits.Count > 0)
            {
                // The user's own habit says more than any list.
                order.RemoveAll(delegate(string candidate) { return Phrases.Has(habits, candidate); });
                order.InsertRange(0, habits);
            }
            HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (string candidate in order)
            {
                string cased = MatchCase(word, candidate);
                if (cased == word || language.Fixes.ContainsKey(candidate) || !shown.Add(cased)) continue;
                advice.Words.Add(cased);
                advice.Originals.Add(candidate);
                if (advice.Words.Count == MaxWords) break;
            }

            // Nothing else may come close. A word with two mistakes often looks like a rare word with one, or like a common
            // one with an unlikely mistake, so both need to be ruled out.
            advice.Certain = advice.Misspelled && !suspicious && first != null &&
                (lone || (length >= 3 && costs[first] <= 0.95f && (known != null || Usual(language, first)) &&
                          (second == null ? 1000 : scores[first] - scores[second]) >= LeadNeeded(first, firstChoice, costs[first])));
            // In a short word a letter may be missing just as well: "бюсь" can be "б'юсь" or "боюсь". The common ones are in the list of fixes.
            if (word.Length < 5 && first == known && !language.Fixes.ContainsKey(word.ToLowerInvariant())) advice.Certain = false;
            // The model may put another word first, but it never makes a fix certain.
            if (advice.Words.Count > 0 && first != null && advice.Originals[0] != first) advice.Certain = false;
            if (advice.Misspelled) PreferLearned(advice, word, finished);
            if (personal.Kept.Contains(word)) advice.Certain = false;
            advice.Apostrophe = advice.Certain && language.Code == "uk" && Apostrophes(word) == 0 && Apostrophes(advice.Originals[0]) == 1 &&
                String.Equals(advice.Originals[0].Replace("'", ""), word, StringComparison.OrdinalIgnoreCase);
            return advice;
        }

        /// <summary>What the user usually types here that starts like this word. One place stays free for other words.</summary>
        private List<string> Continued(string phrase, string word)
        {
            string typed = Vocabulary.Key(word);
            List<string> found = personal.Phrases.After(phrase).Strong.FindAll(delegate(string candidate)
            {
                string key = Vocabulary.Key(candidate);
                return key.Length > typed.Length && key.StartsWith(typed, StringComparison.Ordinal);
            });
            if (found.Count > MaxWords - 1) found.RemoveRange(MaxWords - 1, found.Count - MaxWords + 1);
            return found;
        }

        /// <summary>
        /// The Ukrainian word that this one is without its apostrophe, or null. Works for every form of a word that the word list
        /// or the spell checker knows, so not each one has to be in the list of fixes.
        /// </summary>
        private static string WithApostrophe(Language language, string word)
        {
            if (language.Code != "uk" || word.Length < 3 || word.IndexOf('\'') >= 0) return null;
            string lower = word.ToLowerInvariant(), found = null;
            for (int i = 1; i < lower.Length; i++)
            {
                if ("яюєї".IndexOf(lower[i]) < 0 || "бпвмфркздтнс".IndexOf(lower[i - 1]) < 0) continue;
                string candidate = lower.Insert(i, "'");
                if (!(language.Vocabulary != null && language.Vocabulary.Contains(candidate)) && !language.Fixed.Contains(candidate) &&
                    !(language.Speller != null && language.Speller.IsCorrect(candidate) && !language.Speller.OnlyLearned(candidate))) continue;
                if (found != null) return null;
                found = candidate;
            }
            return found;
        }

        /// <summary>For Phrases: 1 for a word, 0 for one that may be a mistake, -1 for one that is.</summary>
        internal int Judge(string word, string layout)
        {
            Advice advice = Advise(word, true, layout);
            if (!advice.Misspelled) return 1;
            if (advice.Certain || personal.Typos.Find(word) != null) return -1;
            return Char.IsUpper(word[0]) ? 1 : 0; // Most likely a name.
        }

        /// <summary>
        /// Counts the words that no list knows. Obvious mistakes are left out, or a habitual typo would soon pass for a word.
        /// </summary>
        /// <param name="from">Words before this were counted already.</param>
        internal void CountUnknown(string text, int from, string layout)
        {
            foreach (System.Text.RegularExpressions.Match match in Phrases.Word.Matches(text))
            {
                if (match.Index < from || match.Length > 30) continue;
                string word = Vocabulary.Plain(match.Value);
                if (!personal.Repeated.Contains(word) && !Mistake(word, layout)) personal.Repeated.Add(word);
            }
        }

        /// <summary>False for a word that is unknown but has no clear fix. True for known words too: there is nothing to count.</summary>
        private bool Mistake(string word, string layout)
        {
            if (personal.Typos.Find(word) != null) return true;
            Advice advice = Advise(word, true, layout);
            if (!advice.Misspelled || advice.Certain) return true;
            // A word the user brought back after a fix is never certain, but the lists still know better.
            foreach (Language language in Candidates(word, layout)) if (language.Fixes.ContainsKey(word.ToLowerInvariant())) return true;
            return false;
        }

        /// <summary>Mixes how common a word is with how often it follows the word before it.</summary>
        private static double InContext(string word, double frequency, Dictionary<string, double> shares, Language language)
        {
            if (shares == null) return frequency;
            double share;
            shares.TryGetValue(word.ToLowerInvariant(), out share);
            return Math.Log10(OnItsOwn * Math.Pow(10, frequency) + (1 - OnItsOwn) * share * language.Vocabulary.Total);
        }

        private const double OnItsOwn = 0.2;

        // Languages in which the model was measured to help, with whole chat sentences. In Ukrainian its next words were no better.
        private static bool Judged(string code) { return code == "en" || code == "ru" || code == "uk"; }
        private static bool JudgedNext(string code) { return code == "en" || code == "ru"; }

        /// <summary>Lets the model choose among the best words, never add one.</summary>
        private static void Reorder(List<string> order, Dictionary<string, double> scores, string word, double weight, Fit fit)
        {
            if (fit == null) return;
            List<string> best = order.GetRange(0, Math.Min(12, order.Count));
            Dictionary<string, double> chances = fit.Of(best.ConvertAll<string>(delegate(string candidate) { return MatchCase(word, candidate); }));
            if (chances == null) return;
            Dictionary<string, double> mixed = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (string candidate in best) mixed[candidate] = scores[candidate] + weight * chances[MatchCase(word, candidate)];
            best.Sort(delegate(string a, string b)
            {
                int byScore = mixed[b].CompareTo(mixed[a]);
                return byScore != 0 ? byScore : String.CompareOrdinal(a, b);
            });
            for (int i = 0; i < best.Count; i++) order[i] = best[i];
        }

        // Fine when typed, but not to be suggested out of the blue.
        private static readonly string[] Rude = "fuck shit bitch cunt nigg whore slut \u0431\u043b\u044f \u0445\u0443\u0439 \u0445\u0443\u0435 \u0445\u0443\u0451 \u043f\u0438\u0437\u0434 \u0435\u0431\u0430 \u0441\u0443\u043a\u0430".Split(' ');

        private static bool IsRude(string word)
        {
            string lower = word.ToLowerInvariant();
            return Array.Exists(Rude, delegate(string rude) { return lower.StartsWith(rude, StringComparison.Ordinal); });
        }

        /// <summary>Words likely to come after this one; empty without a good guess.</summary>
        /// <param name="phrase">The one or two words before, see Phrases.Context. What the user typed after them comes first.</param>
        internal List<string> Next(string previous, string layout, Func<Fit> fit = null, string phrase = null)
        {
            Phrases.Guess own = personal.Phrases.After(phrase);
            own.Strong.RemoveAll(IsRude);
            own.Weak.RemoveAll(IsRude);
            List<string> usual = Usually(previous, layout, fit), found = new List<string>();
            // One place stays free for what other people say, if there is anything.
            int mine = Math.Min(own.Strong.Count, usual.Count > 0 ? MaxWords - 1 : MaxWords);
            foreach (List<string> words in new List<string>[] { own.Strong.GetRange(0, mine), usual, own.Strong, own.Weak })
                foreach (string word in words) if (found.Count < MaxWords && !Phrases.Has(found, word)) found.Add(word);
            return found;
        }

        private List<string> Usually(string previous, string layout, Func<Fit> fit)
        {
            List<string> found = new List<string>();
            Fit opinion = fit == null || previous.Length == 0 ? null : fit();
            if (opinion != null)
                foreach (Language language in Candidates(previous, layout))
                {
                    if (!JudgedNext(language.Code) || language.Vocabulary == null) break;
                    found = Next(language, previous, opinion);
                    if (found.Count > 0) return found;
                    break;
                }
            if (previous.Length == 0) return found;
            foreach (Language language in Candidates(previous, layout))
            {
                List<KeyValuePair<string, double>> followers = language.Pairs == null ? null : language.Pairs.After(previous);
                if (followers == null) continue;
                foreach (KeyValuePair<string, double> follower in followers)
                {
                    if (follower.Value < 0.03 || found.Count == MaxWords) break;
                    if (!IsRude(follower.Key)) found.Add(follower.Key);
                }
                break;
            }
            return found;
        }

        /// <summary>The usual followers and the short words the model expects, by both opinions.</summary>
        private static List<string> Next(Language language, string previous, Fit fit)
        {
            Dictionary<string, double> scores = new Dictionary<string, double>(StringComparer.Ordinal);
            Dictionary<string, double> shares = new Dictionary<string, double>(StringComparer.Ordinal);
            List<KeyValuePair<string, double>> followers = language.Pairs == null ? null : language.Pairs.After(previous);
            if (followers != null) foreach (KeyValuePair<string, double> follower in followers) { if (shares.Count == 25) break; shares[follower.Key] = follower.Value; }
            Dictionary<string, double> chances = fit.Of(new List<string>(shares.Keys));
            if (chances == null) return new List<string>();
            foreach (KeyValuePair<string, double> likely in fit.Words)
                if (likely.Value > -2 && !chances.ContainsKey(likely.Key) && language.Vocabulary.FrequencyOf(likely.Key) >= 4) chances[likely.Key] = likely.Value;
            foreach (KeyValuePair<string, double> word in chances)
            {
                double share;
                shares.TryGetValue(word.Key, out share);
                scores[word.Key] = word.Value + NextShare * Math.Log10(share + 0.002);
            }
            List<string> order = new List<string>(scores.Keys);
            order.Sort(delegate(string a, string b)
            {
                int byScore = scores[b].CompareTo(scores[a]);
                return byScore != 0 ? byScore : String.CompareOrdinal(a, b);
            });
            List<string> found = new List<string>();
            foreach (string word in order)
            {
                if (found.Count == MaxWords) break;
                double share;
                shares.TryGetValue(word, out share);
                if (chances[word] < -1.7 && share < 0.03) continue;
                if (!IsRude(word)) found.Add(word);
            }
            return found;
        }

        private const double NextShare = 0.2;

        /// <summary>Cost of the usual slips: a letter doubled, left out, swapped or hit next to the right one.</summary>
        private const float LikelySlip = 0.8f;

        /// <summary>
        /// How far the first word must be ahead of the second to be put in without asking. The spell checker is a second,
        /// independent judge. It does not know which words are common or which keys are neighbours (for "wprld" it says "worlds"),
        /// so a usual slip can do without its vote when the lead is larger. With 2.0, words with two mistakes went wrong more often.
        /// </summary>
        private static double LeadNeeded(string first, string firstChoice, float cost)
        {
            if (first == firstChoice) return cost <= LikelySlip ? 1.6 : 3.2;
            return firstChoice != null && cost <= LikelySlip ? 2.4 : Double.PositiveInfinity;
        }

        /// <summary>Common enough to be put in without asking.</summary>
        private bool Usual(Language language, string word)
        {
            return language.Vocabulary == null || language.Vocabulary.FrequencyOf(word) >= 3.5 || personal.Contains(word);
        }

        /// <summary>What the user meant by this typo before goes first.</summary>
        private void PreferLearned(Advice advice, string word, bool finished)
        {
            LearnedTypo learned = personal.Typos.Find(word);
            if (learned == null) return;
            string cased = MatchCase(word, learned.Meant);
            if (cased == word) return;
            int at = advice.Words.IndexOf(cased);
            if (at != 0)
            {
                if (at < 0 && advice.Words.Count == MaxWords) at = MaxWords - 1;
                if (at > 0) { advice.Words.RemoveAt(at); advice.Originals.RemoveAt(at); }
                advice.Words.Insert(0, cased);
                advice.Originals.Insert(0, learned.Meant);
                advice.Certain = false;
            }
            if (finished && word.Length >= 3 && learned.Sure) advice.Certain = true;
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
            Typos = new LearnedTypos(path == null ? null : Path.Combine(Path.GetDirectoryName(path), "my-typos.txt"));
            Kept = new KeptWords(path == null ? null : Path.Combine(Path.GetDirectoryName(path), "my-kept.txt"));
            Phrases = new Phrases(path == null ? null : Path.Combine(Path.GetDirectoryName(path), "my-phrases.dat"));
            Reload();
        }

        internal readonly LearnedTypos Typos;
        internal readonly KeptWords Kept;
        internal readonly RepeatedWords Repeated = new RepeatedWords();
        internal readonly Phrases Phrases;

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

        internal const string Unreadable = "the file could not be read";

        /// <summary>Picks up edits made outside the app.</summary>
        /// <returns>False when the file could not be read. Then it must not be replaced either.</returns>
        internal bool Reload()
        {
            lock (gate)
            {
                try
                {
                    if (path == null || !File.Exists(path)) return true;
                    DateTime written = File.GetLastWriteTimeUtc(path);
                    if (written == loaded) return true;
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
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>Adds the word, or counts one more use of it.</summary>
        internal void Add(string word)
        {
            Set(word, null, 1);
            Typos.Forget(word); // It is a word now.
        }

        internal void Remove(string word) { Set(null, word, 0); }

        internal void Rename(string from, string to) { Set(to, from, 0); }

        /// <summary>Brings a removed word back as it was.</summary>
        internal void Restore(string word, int count) { Set(word, null, count); }

        private void Set(string word, string gone, int more)
        {
            lock (gate)
            {
                if (!Reload()) { LastError = Unreadable; return; }
                Dictionary<string, int> next = new Dictionary<string, int>(words, StringComparer.Ordinal);
                int count = 0, before = 0;
                if (gone != null)
                {
                    next.TryGetValue(gone, out before);
                    next.Remove(gone);
                }
                if (word != null)
                {
                    word = Vocabulary.Plain(word);
                    next.TryGetValue(word, out count);
                    next[word] = Math.Max(1, count + before + more);
                }
                Save(next);
            }
        }

        /// <summary>Adds many words at once. A word that is there already keeps its higher count.</summary>
        internal void Merge(Dictionary<string, int> more)
        {
            lock (gate)
            {
                if (!Reload()) { LastError = Unreadable; return; }
                Dictionary<string, int> next = new Dictionary<string, int>(words, StringComparer.Ordinal);
                foreach (KeyValuePair<string, int> pair in more)
                {
                    int count;
                    next.TryGetValue(pair.Key, out count);
                    next[pair.Key] = Math.Max(count, pair.Value);
                }
                Save(next);
            }
        }

        /// <summary>Inside the lock.</summary>
        private void Save(Dictionary<string, int> next)
        {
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

        /// <summary>Set when the words could not be saved.</summary>
        internal volatile string LastError;
    }

    /// <summary>
    /// Words the user brought back after an automatic fix. Still offered a fix, but never changed without asking.
    /// A plain text file.
    /// </summary>
    internal sealed class KeptWords
    {
        private readonly string path;
        private readonly object gate = new object();
        // Replaced as a whole, never modified.
        private volatile HashSet<string> words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool read;

        /// <summary>Set when the words could not be saved.</summary>
        internal volatile string LastError;
        /// <summary>This word may be fixed again.</summary>
        internal event Action<string> Removed;

        internal KeptWords(string path)
        {
            this.path = path;
            Load();
        }

        /// <summary>Reads the file, unless that was done before.</summary>
        /// <returns>False when it could not be read. Then it must not be replaced either.</returns>
        internal bool Load()
        {
            lock (gate)
            {
                if (read) return true;
                try
                {
                    HashSet<string> found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (path != null && File.Exists(path))
                        foreach (string line in File.ReadAllLines(path, Encoding.UTF8)) if (PersonalWords.IsWord(line.Trim())) found.Add(line.Trim());
                    words = found;
                    return read = true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>Call it inside the lock, before any change.</summary>
        private bool Ready()
        {
            if (Load()) return true;
            LastError = PersonalWords.Unreadable;
            return false;
        }

        private static string Key(string word) { return Vocabulary.Plain(word).ToLowerInvariant(); }

        internal bool Contains(string word) { return words.Contains(Key(word)); }

        internal List<string> All() { return new List<string>(words); }

        internal void Add(string word)
        {
            string key = Key(word);
            if (!PersonalWords.IsWord(key)) return;
            lock (gate)
            {
                if (!Ready()) return;
                HashSet<string> next = new HashSet<string>(words, StringComparer.OrdinalIgnoreCase);
                if (next.Add(key)) Save(next);
            }
        }

        internal void Remove(string word)
        {
            lock (gate)
            {
                if (!Ready()) return;
                HashSet<string> next = new HashSet<string>(words, StringComparer.OrdinalIgnoreCase);
                if (next.Remove(Key(word))) Save(next);
            }
            Action<string> handler = Removed;
            if (handler != null) handler(word);
        }

        internal void Merge(List<string> more)
        {
            lock (gate)
            {
                if (!Ready()) return;
                HashSet<string> next = new HashSet<string>(words, StringComparer.OrdinalIgnoreCase);
                foreach (string word in more) next.Add(Key(word));
                Save(next);
            }
        }

        private void Save(HashSet<string> next)
        {
            words = next;
            if (path == null) return;
            try
            {
                StringBuilder text = new StringBuilder("# Words you brought back after an automatic fix: one per line. They are never changed without asking.\r\n");
                foreach (string word in next) text.Append(word).Append("\r\n");
                string temporary = path + ".new";
                File.WriteAllText(temporary, text.ToString(), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
            }
            catch (IOException error) { LastError = error.Message; }
            catch (UnauthorizedAccessException error) { LastError = error.Message; }
        }
    }

    /// <summary>
    /// Unknown words the user typed and left as they are. After a few times they are no longer taken for mistakes.
    /// In memory only: typed text is never saved unless the user picks, adds or corrects it.
    /// </summary>
    internal sealed class RepeatedWords
    {
        internal const int Enough = 3;
        private const int Most = 5000;

        private readonly object gate = new object();
        private readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal bool Contains(string word)
        {
            int count;
            lock (gate) return counts.TryGetValue(Vocabulary.Plain(word), out count) && count >= Enough;
        }

        internal void Add(string word)
        {
            word = Vocabulary.Plain(word);
            lock (gate)
            {
                int count;
                counts.TryGetValue(word, out count);
                if (count == 0 && counts.Count >= Most) counts.Clear(); // Weeks of typing. The words in use are soon back.
                counts[word] = count + 1;
            }
        }
    }

    /// <summary>What the user meant by a typo. Never modified once it is in use.</summary>
    internal sealed class LearnedTypo
    {
        private const int Enough = 3;

        internal string Typed;
        internal string Meant;               // The word chosen most often; of equals, the latest.
        internal int Count, Rival;           // How often it was chosen, and the next best word.
        /// <summary>Chosen often enough to be applied without asking, if the user wants automatic fixes.</summary>
        internal bool Sure { get { return Count >= Enough && Count >= 4 * Rival; } }
    }

    /// <summary>The user's own typos and what they were corrected to. A plain text file.</summary>
    internal sealed class LearnedTypos
    {
        private readonly string path;
        private readonly object gate = new object();
        // Latest choice first. The lists are never modified once they are in here.
        private Dictionary<string, List<KeyValuePair<string, int>>> typos = new Dictionary<string, List<KeyValuePair<string, int>>>(StringComparer.Ordinal);
        private bool read;

        internal LearnedTypos(string path)
        {
            this.path = path;
            Load();
        }

        /// <summary>Reads the file, unless that was done before.</summary>
        /// <returns>False when it could not be read. Then it must not be replaced either.</returns>
        internal bool Load()
        {
            lock (gate)
            {
                if (read) return true;
                try
                {
                    if (path != null && File.Exists(path))
                        foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                        {
                            string[] parts = line.Split(new char[] { ' ' }, 3);
                            int count;
                            if (parts.Length < 3 || line[0] == '#' || !Int32.TryParse(parts[1], out count) || count < 1 || parts[2].Trim().Length == 0) continue;
                            List<KeyValuePair<string, int>> choices;
                            if (!typos.TryGetValue(parts[0], out choices)) typos[parts[0]] = choices = new List<KeyValuePair<string, int>>();
                            choices.Add(new KeyValuePair<string, int>(parts[2].Trim(), count));
                        }
                    return read = true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>Call it inside the lock, before any change.</summary>
        private bool Ready()
        {
            if (Load()) return true;
            LastError = PersonalWords.Unreadable;
            return false;
        }

        private static string Key(string typed) { return Vocabulary.Plain(typed).ToLowerInvariant(); }

        /// <returns>Null when this typo was never corrected.</returns>
        internal LearnedTypo Find(string typed)
        {
            string key = Key(typed);
            lock (gate)
            {
                List<KeyValuePair<string, int>> choices;
                return typos.TryGetValue(key, out choices) ? Best(key, choices) : null;
            }
        }

        private static LearnedTypo Best(string typed, List<KeyValuePair<string, int>> choices)
        {
            LearnedTypo best = new LearnedTypo();
            best.Typed = typed;
            foreach (KeyValuePair<string, int> choice in choices)
                if (choice.Value > best.Count) { best.Rival = best.Count; best.Count = choice.Value; best.Meant = choice.Key; }
                else if (choice.Value > best.Rival) best.Rival = choice.Value;
            return best;
        }

        internal List<LearnedTypo> All()
        {
            List<LearnedTypo> all = new List<LearnedTypo>();
            lock (gate) foreach (KeyValuePair<string, List<KeyValuePair<string, int>>> pair in typos) all.Add(Best(pair.Key, pair.Value));
            return all;
        }

        /// <summary>Every choice for every typo, not only the best ones.</summary>
        internal List<LearnedTypo> Every()
        {
            List<LearnedTypo> every = new List<LearnedTypo>();
            lock (gate)
                foreach (KeyValuePair<string, List<KeyValuePair<string, int>>> pair in typos)
                    foreach (KeyValuePair<string, int> choice in pair.Value) every.Add(new LearnedTypo { Typed = pair.Key, Meant = choice.Key, Count = choice.Value });
            return every;
        }

        /// <summary>Adds many at once. What is there already keeps its higher count.</summary>
        internal void Merge(List<LearnedTypo> more)
        {
            lock (gate)
            {
                if (!Ready()) return;
                foreach (LearnedTypo typo in more)
                {
                    string key = Key(typo.Typed);
                    List<KeyValuePair<string, int>> old;
                    List<KeyValuePair<string, int>> fresh = typos.TryGetValue(key, out old) ? new List<KeyValuePair<string, int>>(old) : new List<KeyValuePair<string, int>>();
                    int at = fresh.FindIndex(delegate(KeyValuePair<string, int> choice) { return choice.Key == typo.Meant; });
                    if (at < 0) fresh.Add(new KeyValuePair<string, int>(typo.Meant, typo.Count));
                    else fresh[at] = new KeyValuePair<string, int>(typo.Meant, Math.Max(fresh[at].Value, typo.Count));
                    typos[key] = fresh;
                }
                Save();
            }
        }

        /// <param name="finished">False when the word was still being typed.</param>
        internal void Learn(string typed, string meant, bool finished)
        {
            string key = Key(typed);
            if (!PersonalWords.IsWord(key) || key.Length < 2 || key == meant) return;
            // A beginning that was only completed is no typo, and a short one could become many words.
            if (!finished && (key.Length < 4 || meant.StartsWith(key, StringComparison.OrdinalIgnoreCase))) return;
            lock (gate)
            {
                if (!Ready()) return;
                List<KeyValuePair<string, int>> old, fresh = new List<KeyValuePair<string, int>>();
                int count = 1;
                if (typos.TryGetValue(key, out old))
                    foreach (KeyValuePair<string, int> choice in old) if (choice.Key == meant) count += choice.Value; else fresh.Add(choice);
                fresh.Insert(0, new KeyValuePair<string, int>(meant, count));
                typos[key] = fresh;
                Save();
            }
        }

        /// <returns>What Restore needs to bring it back, or null when there was nothing to forget.</returns>
        internal List<KeyValuePair<string, int>> Forget(string typed)
        {
            string key = Key(typed);
            lock (gate)
            {
                if (!Ready()) return null;
                List<KeyValuePair<string, int>> old;
                if (!typos.TryGetValue(key, out old)) return null;
                typos.Remove(key);
                Save();
                return old;
            }
        }

        internal void Restore(string typed, List<KeyValuePair<string, int>> choices)
        {
            lock (gate) { if (!Ready()) return; typos[Key(typed)] = choices; Save(); }
        }

        private void Save()
        {
            if (path == null) return;
            try
            {
                StringBuilder text = new StringBuilder("# Your typos: what you typed, how often you corrected it, and the word you meant.\r\n");
                foreach (KeyValuePair<string, List<KeyValuePair<string, int>>> pair in typos)
                    foreach (KeyValuePair<string, int> choice in pair.Value)
                        text.Append(pair.Key).Append(' ').Append(choice.Value).Append(' ').Append(choice.Key).Append("\r\n");
                string temporary = path + ".new";
                File.WriteAllText(temporary, text.ToString(), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
            }
            catch (IOException error) { LastError = error.Message; }
            catch (UnauthorizedAccessException error) { LastError = error.Message; }
        }

        /// <summary>Set when the typos could not be saved.</summary>
        internal volatile string LastError;
    }
}
