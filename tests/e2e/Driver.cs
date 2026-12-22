// Types into real windows while EndlessWrite.exe runs. Stops at once if any other window comes forward.
using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Runtime.InteropServices; using System.Text; using System.Threading; using System.Windows.Forms;
namespace Endless { static class Driver {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanEx(char c, IntPtr layout);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    delegate bool EnumProc(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    struct LII { public int size; public uint time; }
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[] l);
    static IntPtr LayoutOf(IntPtr h) { int pid; return Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(h, out pid)); }
    // Uses an English layout that is already installed, for the test window only.
    static void English() { var all = new IntPtr[20]; int n = GetKeyboardLayoutList(20, all); for (int i = 0; i < n; i++) if (((long)all[i] & 0x3FF) == 9) { PostMessage(target, 0x50, IntPtr.Zero, all[i]); Pump(400); return; } throw new Exception("test layout not installed"); }
    static IntPtr target; static int failures; static string shots;
    static void Pump(int ms) { Stopwatch s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(4); } }
    static void Key(ushort vk, bool shift) {
        if (Native.GetForegroundWindow() != target) throw new Exception("another window came forward; stopped typing");
        var list = new List<Native.INPUT>(); Action<ushort, uint> add = (v, f) => { var i = new Native.INPUT(); i.Type = 1; i.Data.Key.Vk = v; i.Data.Key.Scan = (ushort)MapVirtualKey(v, 0); i.Data.Key.Flags = f | (v >= 0x25 && v <= 0x28 ? 1u : 0u); list.Add(i); };
        if (shift) add(0x10, 0); add(vk, 0); add(vk, 2); if (shift) add(0x10, 2);
        Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
    }
    static int gap = 45;
    // ~ waits for the popup; \t Tab, \b Backspace, ^ Up, > Right, < Left, ! Escape, \n Enter
    static void Type(string s) { foreach (char c in s) { switch (c) {
        case '~': Pump(350); continue; case '\t': Key(9, false); break; case '\b': Key(8, false); break; case '\n': Key(13, false); break;
        case '^': Key(0x26, false); break; case '>': Key(0x27, false); break; case '<': Key(0x25, false); break; case '!': Key(0x1B, false); break;
        default: int pid; short k = VkKeyScanEx(c, Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(target, out pid))); if (k == -1) throw new Exception("keyboard layout is not English"); Key((ushort)(k & 255), (k & 0x100) != 0); break; }
        Pump(gap); } Pump(150); }
    static void Is(string name, string got, string want) { bool ok = got == want; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + name + ": '" + got + "'" + (ok ? "" : " expected '" + want + "'")); }
    static bool PopupUp() { IntPtr h = FindWindow(null, "Endless Write suggestions"); return h != IntPtr.Zero && IsWindowVisible(h); }
    static void Shot(string name) { Native.RECT r; GetWindowRect(target, out r); using (var b = new Bitmap(r.Right - r.Left, r.Bottom - r.Top)) using (var g = Graphics.FromImage(b)) { g.CopyFromScreen(r.Left, r.Top, 0, 0, b.Size); b.Save(Path.Combine(shots, name + ".png")); } }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    static string Title() { var s = new StringBuilder(2000); GetWindowText(target, s, 2000); string t = s.ToString(); int a = t.IndexOf('|'), b = t.LastIndexOf('|'); return b > a ? t.Substring(a + 1, b - a - 1) : ""; }
    static void Suite(string where, Func<string> read, Action clear) {
        Action<string, string, string> t = (name, keys, want) => { clear(); Pump(120); Type(keys); for (int i = 0; i < 15 && read() != want; i++) Pump(100); Is(where + " " + name, read(), want); };
        t("Tab completes", "i shoul~\tbe", "i should be"); t("Tab fixes a mistake", "becuse~\tit", "because it"); t("fix after the space", "say becuse ~\tit", "say because it");
        t("fix after starting the next word", "becuse i~\tt", "because it"); t("choose with arrows", "shoul~^>\n", "shouldn't "); t("Escape dismisses", "shoul~!d", "should");
        t("comma eats the space", "tommorow~\t, ok", "tomorrow, ok"); t("no double space", "helo~\t you", "hello you"); t("Backspace keeps track", "becuseee\b\b~\t", "because ");
        t("fast Tab", "becuse\t~x", "because x"); clear(); Pump(100); Type("helo wrld~"); Shot(where); Type("\t"); for (int i = 0; i < 15 && read() != "helo world "; i++) Pump(100); Is(where + " second word", read(), "helo world ");
        clear(); Pump(100); Type("say helo~<<"); Type("~"); Is(where + " arrows hide popup", PopupUp() ? "up" : "hidden", "hidden"); Type("~x"); Is(where + " silent mid-word", PopupUp() ? "up" : "hidden", "hidden");
    }
    [STAThread] static int Main(string[] a) {
        shots = a[1]; Console.OutputEncoding = Encoding.UTF8; var li = new LII(); li.size = 8; GetLastInputInfo(ref li); uint idle = unchecked((uint)Environment.TickCount - li.time);
        if (idle < 4000 && a.Length < 3) { Console.WriteLine("BUSY: the keyboard or mouse was used " + idle + " ms ago"); return 3; }
        IntPtr before = Native.GetForegroundWindow(), layout = LayoutOf(before); Process chrome = null; Form f = null;
        try {
            if (a[0] == "box") {
                f = new Form { Text = "EWTEST box", Width = 900, Height = 420, StartPosition = FormStartPosition.CenterScreen, TopMost = true }; var box = new TextBox { Multiline = true, AcceptsTab = true, Font = new Font("Segoe UI", 14), Top = 120, Left = 20, Width = 820, Height = 120 }; var pw = new TextBox { UseSystemPasswordChar = true, Top = 270, Left = 20, Width = 400 }; f.Controls.Add(box); f.Controls.Add(pw);
                var rich = new RichTextBox { AcceptsTab = true, Font = new Font("Segoe UI", 14), Top = 20, Left = 20, Width = 820, Height = 80 }; f.Controls.Add(rich);
                Form form = f; var ui = new Thread(() => { form.Shown += delegate { form.Activate(); box.Focus(); }; Application.Run(form); }); ui.SetApartmentState(ApartmentState.STA); ui.IsBackground = true; ui.Start(); Pump(1200); Action<Action> on = x => form.Invoke(x); Func<Func<string>, string> ask = x => (string)form.Invoke(x);
                on(() => target = form.Handle); SetForegroundWindow(target); Pump(500);
                on(() => { foreach (InputLanguage l in InputLanguage.InstalledInputLanguages) if (((long)l.Handle & 0x3FF) == 9) { InputLanguage.CurrentInputLanguage = l; return; } throw new Exception("test layout not installed"); }); Pump(400);
                if (a.Length < 3) { Suite("box", () => ask(() => box.Text), () => { Key(13, false); Pump(60); on(() => box.Clear()); }); on(() => rich.Focus()); Pump(200); Suite("rich", () => ask(() => rich.Text), () => { Key(13, false); Pump(60); on(() => rich.Clear()); }); }
                on(() => pw.Focus()); Pump(200); Type("becuse~"); Is("password box is ignored", PopupUp() ? "up" : "hidden", "hidden"); Type("\t"); Is("password untouched", ask(() => pw.Text), "becuse");
                if (a.Length > 2) { on(() => { box.Clear(); box.Focus(); }); Pump(200); Type("i recieve ~it"); Is("auto-fix", ask(() => box.Text), "I receive it"); Key(13, false); Pump(60); on(() => box.Clear()); Pump(100); Type("x recieve ~\b~ok"); Is("Backspace undoes auto-fix", ask(() => box.Text), "x recieve ok"); }
            } else {
                string profile = Path.Combine(shots, "chrome-profile"); string page = new Uri(Path.GetFullPath(a[2])).AbsoluteUri;
                chrome = Process.Start(new ProcessStartInfo(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "--user-data-dir=\"" + profile + "\" --no-first-run --no-default-browser-check --disable-sync --window-size=900,560 --app=" + page) { UseShellExecute = false });
                Stopwatch w = Stopwatch.StartNew(); while (target == IntPtr.Zero && w.ElapsedMilliseconds < 15000) { Pump(200); EnumWindows((h, l) => { var s = new StringBuilder(200); GetWindowText(h, s, 200); if (IsWindowVisible(h) && s.ToString().StartsWith("EWTEST|")) target = h; return true; }, IntPtr.Zero); }
                if (target == IntPtr.Zero) throw new Exception("Chrome window did not open"); Pump(800); SetForegroundWindow(target); Pump(700); English();
                Suite("chrome", Title, () => { Key(13, false); });
            }
        } catch (Exception e) { failures++; Console.WriteLine("STOPPED " + e.Message); }
        finally { if (f != null && f.IsHandleCreated) f.Invoke((Action)f.Close); if (chrome != null && target != IntPtr.Zero) { PostMessage(target, 0x10, IntPtr.Zero, IntPtr.Zero); } SetForegroundWindow(before); Pump(200); if (LayoutOf(before) != layout) PostMessage(before, 0x50, IntPtr.Zero, layout); }
        Console.WriteLine(failures == 0 ? "PASS" : failures + " FAILED"); return failures;
    }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
} }
