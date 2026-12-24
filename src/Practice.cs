using System;
using System.Collections.Generic;

namespace Endless
{
    /// <summary>
    /// A short round of typing the words the user gets wrong most. Each comes twice: first it is shown, later only the
    /// usual mistake is. A word that goes wrong comes back once more at the end.
    /// </summary>
    internal sealed class Practice
    {
        internal const int MaxWords = 6;

        private sealed class Step
        {
            internal LearnedTypo Typo;
            internal bool Hidden, Extra;
        }

        private readonly List<Step> steps = new List<Step>();
        private int at;
        private bool stumbled;

        internal int Right { get; private set; }     // At the first try.
        internal int Tries { get; private set; }     // Words finished so far.

        /// <param name="shuffle">Gives a number from 0 up to, but without, its argument.</param>
        internal Practice(List<LearnedTypo> typos, Func<int, int> shuffle)
        {
            List<LearnedTypo> chosen = Order(typos);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            chosen.RemoveAll(delegate(LearnedTypo typo) { return !seen.Add(typo.Meant); }); // Several typos can stand for one word.
            if (chosen.Count > MaxWords) chosen.RemoveRange(MaxWords, chosen.Count - MaxWords);
            foreach (LearnedTypo typo in chosen) steps.Add(new Step { Typo = typo });
            for (int i = chosen.Count - 1; i > 0; i--)
            {
                int other = shuffle(i + 1);
                LearnedTypo swap = chosen[i];
                chosen[i] = chosen[other];
                chosen[other] = swap;
            }
            foreach (LearnedTypo typo in chosen) steps.Add(new Step { Typo = typo, Hidden = true });
        }

        /// <summary>The most frequent first.</summary>
        internal static List<LearnedTypo> Order(List<LearnedTypo> typos)
        {
            List<LearnedTypo> order = new List<LearnedTypo>(typos);
            order.Sort(delegate(LearnedTypo a, LearnedTypo b) { return a.Count != b.Count ? b.Count.CompareTo(a.Count) : StringComparer.CurrentCultureIgnoreCase.Compare(a.Typed, b.Typed); });
            return order;
        }

        internal bool Done { get { return at >= steps.Count; } }
        internal LearnedTypo Current { get { return steps[at].Typo; } }
        /// <summary>Only the usual mistake is shown, until the word goes wrong once.</summary>
        internal bool Hidden { get { return steps[at].Hidden && !stumbled; } }
        internal int Number { get { return at + 1; } }
        internal int Total { get { return steps.Count; } }

        /// <returns>True when it was right, and the next word is due.</returns>
        internal bool Answer(string typed)
        {
            if (!Same(typed, Current.Meant))
            {
                if (!stumbled && !steps[at].Extra) steps.Add(new Step { Typo = Current, Hidden = true, Extra = true });
                stumbled = true;
                return false;
            }
            Tries++;
            if (!stumbled) Right++;
            stumbled = false;
            at++;
            return true;
        }

        private static bool Same(string a, string b) { return String.Equals(Plain(a), Plain(b), StringComparison.CurrentCultureIgnoreCase); }
        private static string Plain(string text) { return text.Trim().Replace('\u2019', '\''); }
    }
}
