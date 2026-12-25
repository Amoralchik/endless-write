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
        foreach (string row in new[] { // Alt with a digit takes that word. held keys | digit | words | stale | swallowed, text, what was sent
            "12 A4|31|3|S one |E8 E8 A4^ + A4 E8 E8 ", "12 A4|32|3|S two |E8 E8 A4^ + A4 E8 E8 ", "12 A5|33|3|S three |E8 E8 A5^ + A5 E8 E8 ", // Alt is up while the word is typed, and the app's menu stays closed.
            "12 A4|33|2|p |", "12 A4|34|3|p |", "12 A4|61|3|p |", "12 A4 11|31|3|p |", "12 A4 10|31|3|p |", "12 A4 5B|31|3|p |", "12 A4|32|3 stale|S hellz|E8 E8 A4^ A4 E8 E8 ", "12 A4|33|2 add|p |" }) {
            string[] p = row.Split('|'); string file = Path.GetTempFileName(); Settings settings = new Settings(file); settings.Accept = "none"; settings.Punctuate = false; Keyboard k = new Keyboard(settings); k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; k.Inject = delegate { }; k.KeyDown(0x7C, 0);
            Typing t = Get<Typing>(k, "typing"); t.Reset(true, false); foreach (char c in "hell") t.Type(c); string sent = "", added = ""; k.Added += delegate(string w) { added = w; };
            k.Inject = delegate(Native.INPUT[] keys) { if (Array.Exists(keys, delegate(Native.INPUT i) { return (i.Data.Key.Flags & 4) != 0; })) { sent += "+ "; return; } foreach (Native.INPUT i in keys) sent += i.Data.Key.Vk.ToString("X") + ((i.Data.Key.Flags & 2) != 0 && i.Data.Key.Vk != 0xE8 ? "^ " : " "); };
            string[] all = { "one", "two", "three" }, words = new string[p[2][0] - '0'], fresh = new string[words.Length]; for (int i = 0; i < words.Length; i++) { words[i] = all[i]; fresh[i] = all[i] + " "; }
            Set(k, "shown", new Offer { Version = t.Version, Word = "hell", Old = "hell", Words = words, Replacements = fresh, CanAdd = p[2].EndsWith("add") }); if (p[2].EndsWith("stale")) t.Type('z');
            Keyboard.Down = delegate(int vk) { return Array.IndexOf(p[0].Split(' '), vk.ToString("X")) >= 0; }; uint digit = Convert.ToUInt32(p[1], 16); bool taken = k.KeyDown(digit, 0);
            Is("alt " + row, (taken ? "S " : "p ") + t.Take().Line + "|" + sent + added, p[3] + "|" + p[4]);
            if (taken) { Get<System.Collections.Generic.HashSet<uint>>(k, "swallowed").Add(digit); string line = t.Take().Line; Is("held digit", k.KeyDown(digit, 0) + "", "True"); Keyboard.Down = delegate { return false; }; Is("held digit without alt", k.KeyDown(digit, 0) + t.Take().Line, "True" + line); }
            Keyboard.Down = delegate { return false; }; File.Delete(file); }
        { // A full-screen game: which windows count, and no key is taken while one is in front.
            var listed = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Games\Hades\Hades.exe" };
            foreach (string row in new[] { @"c:\games\hades\HADES.exe|True", @"D:\SteamLibrary\steamapps\common\X\x.exe|True", @"C:\Program Files\Google\Chrome\Application\chrome.exe|False", @"C:\Program Files (x86)\Steam\steam.exe|False" }) { string[] p = row.Split('|'); Is("game " + p[0], Games.IsGame(p[0], listed) + "", p[1]); }
            Native.RECT screen = new Native.RECT { Left = 1920, Right = 3840, Bottom = 1080 }, work = screen, second = new Native.RECT { Right = 1920, Bottom = 1080 }; work.Bottom = 1040;
            Is("covers", Games.Covers(screen, screen) + " " + Games.Covers(work, screen) + " " + Games.Covers(second, screen), "True False False"); foreach (string path in Games.Listed()) if (path.Length == 0) Is("list of Windows", "empty path", "");
            string file = Path.GetTempFileName(); Settings settings = new Settings(file); Is("pauses at first", settings.PauseInGames + "", "True"); settings.PauseInGames = false; settings.Save(); Is("pause saved", new Settings(file).PauseInGames + "", "False");
            Keyboard k = new Keyboard(settings); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing");
            Func<string> tab = delegate { t.Reset(true, false); foreach (char c in "hell") t.Type(c); Set(k, "shown", new Offer { Version = t.Version, Word = "hell", Old = "hell", Words = new[] { "hello" }, Replacements = new[] { "hello " } });
                Native.KeyInfo info = new Native.KeyInfo { Vk = Tab }; Get<Native.HookProc>(k, "hookProc")(0, new IntPtr(Native.WM_KEYDOWN), ref info); return t.Take().Line; };
            string before = tab(); k.InGame = true; string during = tab(); k.InGame = false; Is("tab around a game", before + "|" + during + "|" + tab(), "hello |hell|hello "); File.Delete(file); }
        { // Similar programs: found by the name of their process, and mentioned once.
            Func<string, string> found = delegate(string running) { return Rivals.Names(Rivals.Among(running.Split(' '))); };
            Is("none", found("explorer TextInputHost EndlessWrite puntos"), ""); Is("one, any case", found("explorer PUNTO punto"), "Punto Switcher"); Is("three", found("Grammarly.Desktop Lightkey punto"), "Lightkey, Punto Switcher and Grammarly");
            Is("title", Rivals.Title(Rivals.Among(new[] { "punto" })) + "|" + Rivals.Title(Rivals.Among(new[] { "punto", "espansod" })), "Punto Switcher is running too|Punto Switcher and Espanso are running too"); Rivals.Running();
            string file = Path.GetTempFileName(); Settings settings = new Settings(file); Is("not told at first", settings.IsTold("Punto Switcher") + "", "False"); settings.SetTold("Punto Switcher"); Is("told once", new Settings(file).IsTold("Punto Switcher") + " " + new Settings(file).IsTold("Espanso"), "True False");
            Is("not in a backup", settings.Lines(false).Contains("told=Punto Switcher") + "", "False"); File.Delete(file); }
        { // Words that were left as they are: handed over once each, also when phrases are off.
            string file = Path.GetTempFileName(); Keyboard k = new Keyboard(new Settings(file)); k.Inject = delegate { }; k.Focus = delegate { return new IntPtr(1); }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing"); t.Reset(true, false); string got = ""; k.Left += delegate(Lesson l) { got += l.Text.Substring(l.From) + ";"; };
            foreach (string word in new[] { "one", "two" }) { foreach (char c in word) t.Type(c); k.KeyDown(0x20, 0x39); } Is("counted on space", got, "one ;"); k.KeyDown(Enter, 0); Is("and on enter", got, "one ;two ;"); File.Delete(file); }
        foreach (bool on in new[] { true, false }) { // Text to learn phrases from: handed over when it is finished, and only if wanted.
            string file = Path.GetTempFileName(); Settings settings = new Settings(file); Is("not learned at first", settings.LearnPhrases + "", "False"); settings.LearnPhrases = on; settings.Save(); Is("learning saved", new Settings(file).LearnPhrases + " " + settings.Lines(false).Exists(delegate(string l) { return l.StartsWith("learn-phrases"); }), on + " False");
            Keyboard k = new Keyboard(settings); k.Inject = delegate { }; IntPtr box = new IntPtr(1); k.Focus = delegate { return box; }; Keyboard.Down = delegate { return false; }; k.KeyDown(0x7C, 0); Typing t = Get<Typing>(k, "typing"); string got = ""; k.Typed += delegate(Lesson l) { got += l.Text + "@" + l.From + ";"; };
            Action<string> type = delegate(string s) { foreach (char c in s) t.Type(c); }; Func<string> take = delegate { string all = got; got = ""; return on ? all : all + "nothing"; }; Func<string, string> want = delegate(string s) { return on ? s : "nothing"; };
            t.Reset(true, false); type("see you at"); k.KeyDown(Enter, 0); Is("enter", take(), want("see you at@0;")); type("see you a"); k.KeyDown(Left, 0); Is("the caret moves", take(), want("see you @0;")); type("abc def "); Is("unknown until a space", take(), want("")); box = new IntPtr(2); k.KeyDown(0x7C, 0); Is("another box", take(), want(" def @0;"));
            t.Reset(true, false); type("send addr"); Set(k, "shown", new Offer { Version = t.Version, Shortcut = true, Word = "addr", Old = "addr", Words = new[] { "1 Main St" }, Replacements = new[] { "1 Main St " } }); k.KeyDown(Tab, 0); type("by noon"); k.KeyDown(Enter, 0); Is("a saved text is left out", take(), want("send @0;by noon@0;")); File.Delete(file); }
        Console.WriteLine(failures == 0 ? "PASS keys" : failures + " FAILED"); return failures;
    } } }
