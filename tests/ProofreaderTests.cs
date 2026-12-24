// Checks whole messages. The layouts are written out here, so none has to be installed.
using System; using System.Collections.Generic; using System.Text;
namespace Endless { static class ProofreaderTests {
    static int failures; static Proofreader p; static Settings settings; static List<Layout> all; static Shortcuts shorts;
    static Layout Make(int handle, string code, string low, string up) { Layout l = new Layout(new IntPtr(handle), code); for (int i = 0; i < low.Length; i++) { l.Add(i * 2, low[i]); l.Add(i * 2 + 1, up[i]); } return l; }
    static string[] codes = { "", "en", "ru", "uk" };
    static List<Flaw> Check(string text, int active) { return p.Check(text, settings, all, new IntPtr(active), codes[active]); }
    static void Fail(string what) { failures++; Console.WriteLine("FAIL " + what); }
    // What Enter would give, whichever layout is on.
    static void Fixes(string text, string want) { for (int i = 1; i <= 3; i++) { string got = Proofreader.Apply(text, Check(text, i)); if (got != want) Fail("[" + codes[i] + "] '" + text + "' gave '" + got + "' expected '" + want + "'"); } }
    // Nothing is even pointed out.
    static void Clean(string text) { for (int i = 1; i <= 3; i++) foreach (Flaw f in Check(text, i)) Fail("[" + codes[i] + "] '" + text + "' marks '" + f.Old + "' > '" + String.Join("|", f.Choices) + "'"); }
    static void Show(string text) { StringBuilder s = new StringBuilder(); int at = 0; foreach (Flaw f in Check(text, 1)) { s.Append(text, at, f.Start - at).Append(f.Chosen >= 0 ? "{" : "[").Append(f.Old).Append(">").Append(String.Join("|", f.Choices)).Append(f.Chosen >= 0 ? "}" : "]"); at = f.End; } Console.WriteLine("  " + s.Append(text.Substring(at))); }
    static int Main(string[] a) {
        Console.OutputEncoding = Encoding.UTF8; PersonalWords own = new PersonalWords(null); shorts = new Shortcuts(null); settings = new Settings(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "endless-write-none.txt"));
        p = new Proofreader(new Engine(a[0], own), shorts);
        all = new List<Layout> { Make(1, "en", "`1234567890-=qwertyuiop[]asdfghjkl;'zxcvbnm,./\\", "~!@#$%^&*()_+QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?|"),
            Make(2, "ru", "ё1234567890-=йцукенгшщзхъфывапролджэячсмитьбю.\\", "Ё!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,/"),
            Make(3, "uk", "'1234567890-=йцукенгшщзхїфівапролджєячсмитьбю.ґ", "₴!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ,Ґ") };
        if (a.Length > 1) { foreach (string line in System.IO.File.ReadAllLines(a[1], Encoding.UTF8)) Show(line); return 0; }
        // English
        Fixes("I will recieve it tommorow, definately.", "I will receive it tomorrow, definitely."); Fixes("Hey, your going right? It was better then the last one.", "Hey, you're going right? It was better than the last one."); Fixes("It was better then.\nyour welcome!", "It was better then.\nyou're welcome!");
        Fixes("i tried but i failed", "I tried, but I failed"); Fixes("a\r\n  teh  end \r\n", "a\r\n  the  end \r\n"); Fixes("becuse becuse", "because because"); Fixes("", ""); Fixes(" \n", " \n");
        // Russian and Ukrainian, also while the keyboard is on another layout
        Fixes("вообщем он хочет учится", "в общем он хочет учиться"); Fixes("кто нибудь знает?", "кто-нибудь знает?"); Fixes("Це дуже цікаво але дорого", "Це дуже цікаво, але дорого"); Fixes("Привет! Как дела? Привіт! Як справи?", "Привет! Как дела? Привіт! Як справи?");
        List<Flaw> unsure = Check("я думаю что да", 1); if (unsure.Count != 1 || unsure[0].Kind != FlawKind.Comma || unsure[0].Start != 7 || unsure[0].Chosen != -1) Fail("an unsure comma is only pointed out");
        // Wrong layout
        Fixes("ghbdtn rfr ltkf?", "привет как дела?"); Fixes("руддщ and thanks", "hello and thanks"); Fixes("ok ghbdtn", "ok привет");
        // Left alone
        foreach (string text in new[] { "@teh #teh /teh :teh: teh@teh.com https://a.com/teh www.teh.com teh.com C:\\teh\\teh", "`teh` and ```\nteh cod\n```", "GPU NASA HTTP", "Yesterday I met Xanthor in Kharkiv", "The quick brown fox jumps over the lazy dog.", "well-known co-op, and/or 3rd abc123 snake_case", "я купил new keyboard, она быстрая", "что-то кое-кто по-моему", "Мы вчера ходили в кино, было очень круто!", "Дякую, скинь посилання, бо я не можу знайти" }) Clean(text);
        // What the user has and wants
        own.Add("wrld"); shorts.Save("recieve", "x y"); Clean("wrld recieve"); own.Remove("wrld"); shorts.Remove("recieve"); own.Kept.Add("becuse"); Fixes("becuse", "becuse"); if (Check("becuse", 1).Count != 1) Fail("kept words are still pointed out"); own.Kept.Remove("becuse");
        settings.FixMixups = false; Clean("your going"); settings.FixMixups = true; settings.FixLayout = false; foreach (Flaw f in Check("ghbdtn", 1)) if (f.Kind == FlawKind.Layout) Fail("layout is switched off"); settings.FixLayout = true; settings.Punctuate = false; Clean("Це дуже цікаво але дорого"); settings.Punctuate = true;
        List<Flaw> cut = Check("see you tommor", 1); if (cut.Count != 1 || Array.IndexOf(cut[0].Choices, "tomorrow") < 0) Fail("unfinished words offer the whole word"); if (cut.Count == 1) { cut[0].Chosen = Array.IndexOf(cut[0].Choices, "tomorrow"); if (Proofreader.Apply("see you tommor", cut) != "see you tomorrow") Fail("another choice"); }
        // The longest text there can be
        StringBuilder big = new StringBuilder(); while (big.Length < Ai.MaxText) big.Append("i recieve teh servr tomorow, ghbdtn rfr ltkf, думаю что вообщем да "); System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); int count = Check(big.ToString(), 1).Count; Console.WriteLine("  " + count + " mistakes in " + big.Length + " characters took " + clock.ElapsedMilliseconds + " ms"); if (clock.ElapsedMilliseconds > 10000) Fail("too slow");
        List<Flaw> last = Check(big.ToString(), 2); for (int i = 1; i < last.Count; i++) if (last[i].Start < last[i - 1].End) { Fail("overlap"); break; }
        Console.WriteLine(failures == 0 ? "PASS proofreader" : failures + " FAILED"); return failures;
    } } }
