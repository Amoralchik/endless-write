// Text typed on the wrong keyboard layout. The layouts are written out here, so none has to be installed.
using System; using System.Collections.Generic; using System.Text;
namespace Endless { static class SlipTests {
    static int failures; static Slips slips; static List<Layout> all;
    static Layout Make(int handle, string code, string low, string up) { Layout l = new Layout(new IntPtr(handle), code); for (int i = 0; i < low.Length; i++) { l.Add(i * 2, low[i]); l.Add(i * 2 + 1, up[i]); } return l; }
    // Gives "what is replaced > first choice", with ... when the word goes on and * when the layout was already switched.
    static string Find(string line, int active) { Slip s = slips.Find(line, all, new IntPtr(active)); return s == null ? "-" : s.Old + ">" + s.Fresh[0] + (s.Unfinished ? "..." : "") + (s.Active ? "*" : ""); }
    static void Is(string line, int active, string want) { string got = Find(line, active); if (got != want) { failures++; Console.WriteLine("FAIL '" + line + "' gave '" + got + "' expected '" + want + "'"); } }
    static int Main(string[] a) {
        Console.OutputEncoding = Encoding.UTF8; const int en = 1, ru = 2, uk = 3; PersonalWords own = new PersonalWords(null); slips = new Slips(new Engine(a[0], own));
        all = new List<Layout> { Make(en, "en", "`1234567890-=qwertyuiop[]asdfghjkl;'zxcvbnm,./\\", "~!@#$%^&*()_+QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?|"),
            Make(ru, "ru", "ё1234567890-=йцукенгшщзхъфывапролджэячсмитьбю.\\", "Ё!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,/"),
            Make(uk, "uk", "'1234567890-=йцукенгшщзхїфівапролджєячсмитьбю.ґ", "₴!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ,Ґ") };
        Is("ghbdtn", en, "ghbdtn>привет"); Is("ghbdtn ", en, "ghbdtn>привет"); Is("Ghbdtn", en, "Ghbdtn>Привет"); Is("ghbdsn ", en, "ghbdsn>привіт"); Is("lzre. ", en, "lzre.>дякую"); Is("cgfcb,j ", en, "cgfcb,j>спасибо"); Is("k.,k. ", en, "k.,k.>люблю");
        Is("ghbdtn? ", en, "ghbdtn?>привет,"); Is("(ghbdtn", en, "(ghbdtn>(привет"); Is("руддщ ", ru, "руддщ>hello"); Is("руддщ ", uk, "руддщ>hello"); Is("еру ", ru, "еру>the"); Is("єто ", uk, "єто>это");
        Is("hi ghbdtn ", en, "ghbdtn>привет"); Is("z [jxe ", en, "z [jxe>я хочу"); Is("ghbdtn rfr ltkf ", en, "ghbdtn rfr ltkf>привет как дела"); Is("ghbdtn r", en, "ghbdtn r>привет к..."); Is("ghbd", en, "ghbd>привет");
        Is("ghbdtn ", ru, "ghbdtn>привет*"); // Switched after noticing.
        foreach (string s in "hello |the |teh |becuse |vs |vs. |btw |npm |e.g. |i.e. |U.S. |and/or |well,then |don't |:D |<3 |/gif |#tag |@name |foo.bar |abc123 |https://ghb |I |a |t|th|gh| |".Split('|')) Is(s, en, "-");
        foreach (string s in "привет |превет |шею |я |что |ещ|б|х|ё|ёж |спс |".Split('|')) Is(s, ru, "-"); foreach (string s in "привіт |дякую |беру |ві|її |п'ять |".Split('|')) Is(s, uk, "-");
        own.Typos.Learn("ghbdtn", "gibbon", true); Is("ghbdtn ", en, "-"); own.Typos.Forget("ghbdtn"); // Corrected to something else before.
        own.Add("ghbdtn"); Is("ghbdtn ", en, "-"); own.Remove("ghbdtn"); all.RemoveRange(1, 2); Is("ghbdtn ", en, "-");
        Console.WriteLine(failures == 0 ? "PASS slips" : failures + " FAILED"); return failures;
    } } }
