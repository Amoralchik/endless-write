// Which keys take a word and which reach the app. Nothing is typed: the output is captured.
using System; using System.IO; using System.Reflection;
namespace Endless { static class KeyTests {
    static int failures; const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, Hidden).GetValue(o); }
    static void Set(object o, string f, object v) { o.GetType().GetField(f, Hidden).SetValue(o, v); }
    // keys: vk codes; returns "S" (swallowed) or "p" (passed to the app) for each, then what the text became.
    static bool arrows;
    static string Run(string accept, string text, bool misspelled, bool stale, params uint[] keys) {
        string file = Path.GetTempFileName(); Settings settings = new Settings(file); settings.Accept = accept; settings.ArrowsChoose = arrows; Keyboard k = new Keyboard(settings); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; };
        k.KeyDown(0x7C, 0); // settles the focus check
        Typing typing = Get<Typing>(k, "typing"); typing.Reset(true, false); foreach (char c in text) typing.Type(c);
        Offer o = new Offer { Version = typing.Version, Word = text, Old = text, Words = new[] { "first", "second" }, Replacements = new[] { "first ", "second " }, Misspelled = misspelled }; if (stale) typing.Type('z');
        Set(k, "shown", o); string result = "";
        foreach (uint vk in keys) { bool s = k.KeyDown(vk, 0); if (s) Get<System.Collections.Generic.HashSet<uint>>(k, "swallowed").Add(vk); result += s ? "S" : "p"; }
        File.Delete(file); return result + " " + typing.Take().Line; }
    static void Is(string what, string got, string want) { if (got != want) { failures++; Console.WriteLine("FAIL " + what + ": '" + got + "' expected '" + want + "'"); } }
    static int Main() {
        const uint Tab = 9, Enter = 13, Up = 0x26, Right = 0x27, Esc = 0x1B;
        Is("tab", Run("tab", "incre", true, false, Tab), "S first "); Is("tab mode leaves enter", Run("tab", "incre", true, false, Enter), "p ");
        Is("enter completes", Run("enter", "incre", true, false, Enter), "S first "); Is("held enter does not send", Run("enter", "incre", true, false, Enter, Enter), "SS first ");
        Is("enter on a good word sends", Run("enter", "hello", false, false, Enter), "p "); Is("enter mode leaves tab", Run("enter", "incre", true, false, Tab).Substring(0, 1), "p");
        Is("esc then enter sends", Run("enter", "incre", true, false, Esc, Enter), "Sp "); Is("enter never waits", Run("enter", "incre", true, true, Enter), "p ");
        Is("both: tab", Run("tab-enter", "hello", false, false, Tab), "S first "); Is("both: enter", Run("tab-enter", "incre", true, false, Enter), "S first ");
        Is("right", Run("right", "incre", true, false, Right), "S first "); Is("none", Run("none", "incre", true, false, Tab).Substring(0, 1), "p");
        foreach (string a in AcceptKey.All) { Is(a + ": up right enter", Run(a, "hello", false, false, Up, Right, Enter), "SSS second "); Is(a + ": up enter", Run(a, "hello", false, false, Up, Enter), "SS first "); }
        const uint Left = 0x25, Down = 0x28;
        Is("arrows off: right moves the caret", Run("tab", "hello", false, false, Right), "p "); Is("up right tab", Run("tab", "hello", false, false, Up, Right, Tab), "SSS second ");
        arrows = true; Is("right enter", Run("tab", "hello", false, false, Right, Enter), "SS second "); Is("right tab", Run("tab", "hello", false, false, Right, Tab), "SS second "); Is("left wraps", Run("enter", "hello", false, false, Left, Enter), "SS second ");
        Is("right left enter", Run("tab", "hello", false, false, Right, Left, Enter), "SSS first "); Is("esc then left", Run("tab", "hello", false, false, Esc, Left), "Sp "); Is("right down tab", Run("tab", "hello", false, false, Right, Down, Tab), "SSS first ");
        Is("stale arrows pass", Run("tab", "incre", true, true, Right), "p "); Is("right accepts wins", Run("right", "incre", true, false, Right), "S first "); Is("up still works", Run("tab", "hello", false, false, Up, Right, Enter), "SSS second "); arrows = false;
        Is("ctrl+space", AcceptKey.Matches("ctrl-space", 0x20, true, false) + "" + AcceptKey.Matches("ctrl-space", 0x20, false, false) + AcceptKey.Matches("tab", 9, true, true), "TrueFalseFalse");
        foreach (string line in new[] { "hello  |hello. ", "хочу чтобы |хочу, чтобы " }) { // Applied by itself; Backspace restores it, and it stays that way.
            string[] p = line.Split('|'); string file = Path.GetTempFileName(); Keyboard k = new Keyboard(new Settings(file)); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing"); t.Reset(true, false); foreach (char c in p[0]) t.Type(c);
            string back = ""; k.Undone += delegate(string w) { back = w; }; string picked = null; k.Picked += delegate(string w) { picked = w; }; Mark m = Punctuation.Advise(p[0]); Offer o = new Offer { Version = t.Version, Word = m.Key, Old = m.Old, Words = new[] { m.Shown }, Replacements = new[] { m.Fresh }, Certain = true, Punctuation = true };
            MethodInfo accept = typeof(Keyboard).GetMethod("Accept", Hidden); accept.Invoke(k, new object[] { o, 0, true }); Is("mark applied", t.Take().Line, p[1]);
            Is("backspace undoes it", k.KeyDown(8, 0) + " " + t.Take().Line, "True " + p[0]); Is("and it is left alone", Get<System.Collections.Generic.HashSet<string>>(k, "leaveAlone").Contains(m.Key) + back, "True");
            accept.Invoke(k, new object[] { o, 0, false }); Is("mark is not a personal word", picked, null); File.Delete(file); }
        foreach (string kind in new[] { "typo", "typo ", "good", "layout" }) { // Only corrections by hand are learned; taking an automatic one back is reported.
            string file = Path.GetTempFileName(); Keyboard k = new Keyboard(new Settings(file)); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing"); t.Reset(true, false); string old = kind.Trim() == "typo" ? kind.Replace("typo", "Becuse") : "Becuse"; foreach (char c in old) t.Type(c);
            string log = ""; k.Corrected += delegate(string typed, string meant, bool end) { log += typed + ">" + meant + end; }; k.Undone += delegate(string word) { log += "undone " + word; };
            Offer o = new Offer { Version = t.Version, Word = "Becuse", Old = old, Words = new[] { "Because" }, Meant = kind == "layout" ? null : new[] { "because" }, Replacements = new[] { "Because " }, Misspelled = kind != "good" }; Set(k, "shown", o); k.KeyDown(Tab, 0); Is("learns " + kind, log, kind == "typo" ? "Becuse>becauseFalse" : kind == "typo " ? "Becuse>becauseTrue" : "");
            log = ""; t.Reset(true, false); foreach (char c in "Becuse ") t.Type(c); o.Old = "Becuse "; typeof(Keyboard).GetMethod("Accept", Hidden).Invoke(k, new object[] { o, 0, true }); Is("automatic is not learned", log, ""); k.KeyDown(8, 0); Is("undo is reported", log, "undone Becuse"); File.Delete(file); }
        foreach (uint key in new[] { Tab, Esc, Right }) { // A guess at the next word types it, is not kept as a personal word, and leaves the arrows alone.
            string file = Path.GetTempFileName(); Settings settings = new Settings(file); settings.ArrowsChoose = true; settings.Punctuate = false; Keyboard k = new Keyboard(settings); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing"); t.Reset(true, false); foreach (char c in "see ") t.Type(c);
            string picked = "", again = ""; k.Picked += delegate(string word) { picked = word; }; k.Changed += delegate(Snapshot s) { again = s.Line; }; Set(k, "shown", new Offer { Next = true, Version = t.Version, Word = "", Old = "", Words = new[] { "you", "it" }, Replacements = new[] { "you ", "it " } });
            string got = k.KeyDown(key, 0) + " " + t.Take().Line + "|" + picked + again; Is("next word " + key, got, key == Tab ? "True see you |see you " : key == Esc ? "True see |" : "False |"); if (key == Esc) Is("esc only hides this one", k.LeftAlone("") + "", "False"); File.Delete(file); }
        foreach (int layout in new[] { 0, 42 }) { // Taking a word typed on the wrong layout also switches the layout, if wanted.
            string file = Path.GetTempFileName(); Keyboard k = new Keyboard(new Settings(file)); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; string asked = ""; k.SwitchLayout = delegate(IntPtr l) { asked += l; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing"); t.Reset(true, false); foreach (char c in "ghbdtn") t.Type(c);
            Set(k, "shown", new Offer { Version = t.Version, Word = "ghbdtn", Old = "ghbdtn", Words = new[] { "привет" }, Replacements = new[] { "привет " }, Misspelled = true, SwitchTo = new IntPtr(layout) });
            Is("layout " + layout, k.KeyDown(Tab, 0) + " " + t.Take().Line + asked, "True привет " + (layout == 0 ? "" : "42")); File.Delete(file); }
        Console.WriteLine(failures == 0 ? "PASS keys" : failures + " FAILED"); return failures;
    } } }
