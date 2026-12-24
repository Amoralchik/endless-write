// Which words are practised, and in what order.
using System; using System.Collections.Generic;
namespace Endless { static class PracticeTests {
    static int failures;
    static void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }
    static LearnedTypo T(string typed, string meant, int count) { return new LearnedTypo { Typed = typed, Meant = meant, Count = count }; }
    static int Main() {
        Console.OutputEncoding = System.Text.Encoding.UTF8; Func<int, int> last = n => n - 1, first = n => 0;
        Check(new Practice(new List<LearnedTypo>(), last).Done, "nothing to practise");
        var p = new Practice(new List<LearnedTypo> { T("teh", "the", 2), T("becuse", "because", 9), T("becase", "Because", 1) }, last); Check(p.Total == 4 && p.Current.Meant == "because" && !p.Hidden && p.Number == 1, "most frequent first, each word once");
        Check(!p.Answer("becuse") && p.Total == 5 && p.Number == 1, "wrong: again, and once more later"); Check(!p.Answer("") && p.Total == 5, "only once more"); Check(p.Answer(" BECAUSE ") && p.Right == 0 && p.Tries == 1, "right at last"); Check(p.Answer("the") && p.Right == 1 && p.Hidden && p.Current.Meant == "because", "then from memory");
        Check(!p.Answer("x") && !p.Hidden && p.Total == 6, "shown after a mistake"); p.Answer("because"); p.Answer("the"); Check(p.Number == 5 && p.Hidden, "extra words from memory"); Check(!p.Answer("x") && p.Total == 6, "extra words do not add more"); p.Answer("because"); p.Answer("because"); Check(p.Done && p.Tries == 6 && p.Right == 3, "ends: " + p.Right + " of " + p.Tries);
        var many = new List<LearnedTypo>(); for (int i = 0; i < 20; i++) many.Add(T("t" + i, "w" + i, i)); p = new Practice(many, first); Check(p.Total == 2 * Practice.MaxWords && p.Current.Meant == "w19" && many[0].Typed == "t0", "a short round"); p = new Practice(new List<LearnedTypo> { T("dont", "don't", 1) }, last); Check(p.Answer("don\u2019t"), "curly apostrophe"); p = new Practice(new List<LearnedTypo> { T("спасибa", "спасибо", 1) }, last); Check(p.Answer("Спасибо"), "Russian");
        Console.WriteLine(failures == 0 ? "PASS practice" : failures + " FAILED"); return failures;
    } } }
