// Honest accuracy check: random typing mistakes in common words, not the hand-picked list.
using System; using System.Collections.Generic; using System.IO;
namespace Endless { static class HeldOut { static int Main(string[] a) {
  string lang = a.Length > 2 ? a[2] : "en"; Engine e = new Engine(a[0], new PersonalWords(null)); Random r = new Random(7); var words = new List<string>();
  foreach (string l in File.ReadLines(Path.Combine(a[0], lang + ".txt"))) { string w = l.Split(' ')[0]; if (w.Length >= 4 && w == w.ToLower() && w.IndexOf('\'') < 0) words.Add(w); if (words.Count == 3000) break; }
  string[] rows = lang == "ru" ? new[] { "йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю" } : lang == "uk" ? new[] { "йцукенгшщзхї", "фівапролджє", "ячсмитьбю" } : new[] { "qwertyuiop", "asdfghjkl", "zxcvbnm" };
  int edits = int.Parse(a[1]); { int n = 0, one = 0, three = 0, sure = 0, bad = 0, valid = 0;
    for (int i = 0; i < 1500; i++) { string w = words[r.Next(words.Count)]; if (edits == 2 && w.Length < 6) continue; string t = w;
      for (int k = 0; k < edits; k++) { int p = r.Next(1, t.Length); switch (r.Next(4)) {
        case 0: t = t.Remove(p, 1); break; case 1: t = t.Insert(p, t[p - 1].ToString()); break;
        case 2: if (p + 1 < t.Length) t = t.Substring(0, p) + t[p + 1] + t[p] + t.Substring(p + 2); break;
        default: foreach (string row in rows) { int c = row.IndexOf(t[p]); if (c >= 0) { char near = row[c + 1 < row.Length ? c + 1 : c - 1]; t = t.Substring(0, p) + near + t.Substring(p + 1); break; } } break; } }
      if (t == w) continue; Advice v = e.Advise(t, true, lang); if (!v.Misspelled) { valid++; continue; }
      n++; if (v.Words.Count > 0 && v.Words[0] == w) one++; if (v.Words.Contains(w)) three++; if (v.Certain) { sure++; if (v.Words[0] != w) bad++; } }
    Console.WriteLine(lang + " " + edits + " mistake(s): " + n + " words, first " + 100 * one / n + "%, in three " + 100 * three / n + "%, auto-fix " + 100 * sure / n + "% of which wrong " + (100.0 * bad / Math.Max(1, sure)).ToString("0.0") + "% (" + valid + " happened to be real words)"); }
  return 0; } } }
