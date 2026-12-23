using System;
using System.Collections.Generic;
using System.Text;

namespace Endless
{
    /// <summary>Which character every key gives on one keyboard layout.</summary>
    internal sealed class Layout
    {
        internal readonly IntPtr Handle;
        internal readonly string Code;       // Language, as in Packs.
        private readonly Dictionary<char, int> keys = new Dictionary<char, int>();
        private readonly Dictionary<int, char> characters = new Dictionary<int, char>();

        internal Layout(IntPtr handle, string code) { Handle = handle; Code = code; }

        /// <param name="key">Any number, as long as the same key has the same number on every layout.</param>
        internal void Add(int key, char character)
        {
            characters[key] = character;
            if (!keys.ContainsKey(character)) keys[character] = key;
        }

        /// <summary>What the same key presses give on another layout, or null when this layout cannot have typed the text.</summary>
        internal string Retype(string text, Layout other)
        {
            StringBuilder result = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                int key;
                char fresh;
                if (!keys.TryGetValue(c, out key) || !other.characters.TryGetValue(key, out fresh)) return null;
                result.Append(fresh == '\u2019' ? '\'' : fresh);
            }
            // The key of ё has a quote or an accent on other layouts, which no word starts or ends with.
            string made = result.ToString();
            if (text.Length > 0 && Char.IsLetter(text[0]) && !Char.IsLetter(made[0])) return null; // Nor with a comma.
            return made.IndexOf('`') >= 0 || made.StartsWith("'") || made.EndsWith("'") ? null : made;
        }

        private static readonly Dictionary<IntPtr, Layout> Read = new Dictionary<IntPtr, Layout>();

        /// <summary>The layouts the user has in Windows. Call from one thread only.</summary>
        internal static List<Layout> Installed()
        {
            IntPtr[] handles = new IntPtr[32];
            int count = Native.GetKeyboardLayoutList(handles.Length, handles);
            List<Layout> found = new List<Layout>();
            for (int i = 0; i < count; i++)
            {
                Layout layout;
                if (!Read.TryGetValue(handles[i], out layout)) Read[handles[i]] = layout = From(handles[i]);
                found.Add(layout);
            }
            return found;
        }

        private static Layout From(IntPtr handle)
        {
            Layout layout = new Layout(handle, Keyboard.LanguageOf(handle));
            // By position on the keyboard, because layouts also disagree about which key is called "Z".
            for (uint scan = 0x02; scan <= 0x56; scan++)
            {
                if (scan > 0x35 && scan < 0x56) continue;
                uint vk = Native.MapVirtualKeyEx(scan, 1, handle);
                if (vk == 0) continue;
                for (int shift = 0; shift < 2; shift++)
                {
                    byte[] state = new byte[256];
                    if (shift == 1) state[0x10] = 0x80;
                    string text = Keyboard.Read(vk, scan, state, handle);
                    if (text.Length == 1 && text[0] != ' ') layout.Add((int)scan * 2 + shift, text[0]);
                }
            }
            return layout;
        }
    }

    /// <summary>Text that was typed on the wrong keyboard layout: "ghbdtn" is "привет".</summary>
    internal sealed class Slip
    {
        internal string Old;                 // Without the space after it.
        internal string Trailing;
        internal readonly List<string> Fresh = new List<string>();
        internal bool Unfinished;            // The last word goes on, so do not put a space after it.
        internal Layout Meant;
        internal bool Active;                // The user has already switched to it.
    }

    /// <summary>
    /// Finds text typed on the wrong layout. It must be a common word on the other layout and no word as it stands:
    /// a missed slip is better than a wrong one. Used from one thread only.
    /// </summary>
    internal sealed class Slips
    {
        private const int MaxLength = 40;    // The app is only asked for the last 64 characters.

        private enum Kind { None, Weak, Strong }

        private readonly Engine engine;
        private readonly List<string> recent = new List<string>(); // Languages typed in, latest last.

        internal Slips(Engine engine) { this.engine = engine; }

        /// <returns>Null when the text looks right.</returns>
        internal Slip Find(string line, List<Layout> layouts, IntPtr active)
        {
            Layout now = layouts.Find(delegate(Layout l) { return l.Handle == active; });
            if (now == null || layouts.Count < 2) return null;
            if (recent.Count == 0 || recent[recent.Count - 1] != now.Code) { recent.Remove(now.Code); recent.Add(now.Code); }

            bool finished = line.EndsWith(" ");
            string text = finished ? line.Substring(0, line.Length - 1) : line;
            string[] words = text.Split(' ');
            if (words[words.Length - 1].Length == 0) return null;

            Slip best = null;
            double bestScore = 0;
            foreach (Layout other in layouts)
            {
                if (other.Code == now.Code) continue;
                double score;
                Slip slip = Try(words, finished, now, other, out score);
                if (slip != null && score > bestScore) { best = slip; bestScore = score; }
                // The layout may have been switched after noticing the mistake.
                slip = Try(words, finished, other, now, out score);
                if (slip != null && score > bestScore) { best = slip; bestScore = score; slip.Active = true; }
            }
            return best;
        }

        private Slip Try(string[] words, bool finished, Layout typed, Layout meant, out double score)
        {
            // Many words look the same in Russian and Ukrainian: then the layout used last decides.
            score = 0.1 * recent.IndexOf(meant.Code);
            if (!engine.Has(meant.Code)) return null;

            int from = words.Length, length = 0;
            bool strong = false;
            Slip slip = new Slip();
            string last = words[words.Length - 1], lastFresh = typed.Retype(last, meant);
            if (lastFresh == null || lastFresh == last) return null;
            List<string> endings = new List<string>();
            if (!finished)
            {
                double weight;
                endings = Endings(last, lastFresh, meant.Code, out weight);
                if (endings.Count > 0) { strong = true; score += weight; }
                else
                {
                    // Too early to tell, but the words before it may be clear.
                    if (words.Length < 2 || Core(lastFresh).Length == 0) return null;
                    endings.Add(lastFresh);
                    slip.Unfinished = true;
                }
                from--;
                length = last.Length;
            }

            string before = "";
            while (from > 0)
            {
                string word = words[from - 1];
                if (word.Length == 0 || length + word.Length + 1 > MaxLength) break;
                string fresh = typed.Retype(word, meant);
                if (fresh == null || fresh == word) break;
                double weight;
                Kind kind = Judge(word, fresh, meant.Code, out weight);
                if (kind == Kind.None) break;
                if (kind == Kind.Strong) { strong = true; score += weight; }
                before = fresh + (from == words.Length ? "" : " ") + before;
                length += word.Length + 1;
                from--;
            }
            if (!strong || from == words.Length) return null;

            slip.Old = String.Join(" ", words, from, words.Length - from);
            slip.Trailing = finished ? " " : "";
            slip.Meant = meant;
            if (finished) slip.Fresh.Add(before);
            else foreach (string ending in endings) slip.Fresh.Add(before + ending);
            return slip;
        }

        private Kind Judge(string typed, string fresh, string code, out double weight)
        {
            weight = 0;
            string core = Core(fresh);
            if (core.Length == 0) return Kind.None;
            if (core.Length == 1)
            {
                char c = Char.ToLowerInvariant(core[0]);
                return typed.Length == 1 && Alone(code).IndexOf(c) >= 0 && "aiAI".IndexOf(typed) < 0 ? Kind.Weak : Kind.None;
            }
            double meant = engine.Commonness(core, code), own = Own(typed);
            if (meant < (core.Length == 2 ? 5.3 : core.Length == 3 ? 4.5 : 3)) return Kind.None;
            // A real word is not a shorter one with a full stop: "шею" is not "it.".
            if (own > 0 && Char.IsLetter(typed[typed.Length - 1]) && !Char.IsLetter(fresh[fresh.Length - 1])) return Kind.None;
            // "vs" could be itself or "мы", and only the words around it can tell.
            if (own > 0 && meant - own < 2.5) return meant >= 5.3 && meant - own >= 1 ? Kind.Weak : Kind.None;
            weight = meant;
            return Kind.Strong;
        }

        /// <summary>Likely words for a last word that is still being typed; empty when it may be fine as it is.</summary>
        private List<string> Endings(string typed, string fresh, string code, out double weight)
        {
            List<string> found = new List<string>();
            string core = Core(fresh);
            bool whole = Judge(typed, fresh, code, out weight) == Kind.Strong;
            // Punctuation at the end finishes the word.
            bool open = core.Length > 0 && fresh.EndsWith(core, StringComparison.Ordinal);
            string opening = open ? fresh.Substring(0, fresh.Length - core.Length) : "";
            // The first letters of a good word can look like a slip.
            if (whole && weight - engine.BestStart(Trim(typed)) < 2) return found;
            if (whole) found.Add(fresh);
            if (!open || core.Length < 3) return found;
            if (!whole)
            {
                double meant = engine.BestStart(core, code);
                if (meant < 4.5 || meant - engine.BestStart(Trim(typed)) < 2 || Own(typed) > 0) return found;
                weight = meant - 1;
            }
            foreach (string word in engine.Advise(core, false, code).Words)
                if (found.Count < 2 && word.StartsWith(core, StringComparison.OrdinalIgnoreCase)) found.Add(opening + word);
            return found;
        }

        /// <summary>How common the text is as it stands, in any language with these letters. 0 when it is no word.</summary>
        private double Own(string typed)
        {
            string trimmed = Trim(typed);
            if (Core(trimmed).Length > 0) return engine.Commonness(trimmed, null);
            // "well,then" is two words without a space.
            double lowest = 10;
            int longest = 0;
            foreach (string part in trimmed.Split(",.;:[]{}<>\"/`~-".ToCharArray(), StringSplitOptions.RemoveEmptyEntries))
            {
                lowest = Math.Min(lowest, engine.Commonness(part, null));
                longest = Math.Max(longest, part.Length);
            }
            return longest >= 3 ? lowest : 0;
        }

        private static string Trim(string text)
        {
            int from = 0, to = text.Length;
            while (from < to && !Char.IsLetter(text[from])) from++;
            while (to > from && !Char.IsLetter(text[to - 1])) to--;
            return text.Substring(from, to - from);
        }

        /// <summary>The word without punctuation around it, or nothing when it is not a single word.</summary>
        private static string Core(string text)
        {
            string core = Trim(text);
            foreach (char c in core) if (!Char.IsLetter(c) && c != '\'') return "";
            return core;
        }

        /// <summary>Words of a single letter.</summary>
        private static string Alone(string code) { return code == "ru" ? "авикосуя" : code == "uk" ? "авезийіоуяє" : code == "en" ? "ai" : ""; }
    }
}
