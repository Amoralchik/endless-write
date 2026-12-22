// Which keys take a word and which reach the app. Nothing is typed: the output is captured.
using System; using System.IO; using System.Reflection;
namespace Endless { static class KeyTests {
    static int failures; const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, Hidden).GetValue(o); }
    static void Set(object o, string f, object v) { o.GetType().GetField(f, Hidden).SetValue(o, v); }
    // keys: vk codes; returns "S" (swallowed) or "p" (passed to the app) for each, then what the text became.
    static bool arrows;
    static string Run(string accept, string text, bool misspelled, bool stale, params uint[] keys) {
        string file = Path.GetTempFileName(); Settings settings = new Settings(file); settings.Accept = accept; settings.ArrowsChoose = arrows; Keyboard k = new Keyboard(settings); k.Inject = delegate { };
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
        Console.WriteLine(failures == 0 ? "PASS keys" : failures + " FAILED"); return failures;
    } } }
