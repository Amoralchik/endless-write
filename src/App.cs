using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Endless Write")]
[assembly: AssemblyProduct("Endless Write")]
[assembly: AssemblyVersion("1.5.0.0")]

namespace Endless
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (EventWaitHandle open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\EndlessWriteSettings"))
            using (Mutex mutex = new Mutex(true, @"Local\EndlessWrite", out first))
            {
                if (!first)
                {
                    open.Set(); // Starting it again opens the settings of the one already running.
                    return 0;
                }
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EndlessWrite");
                if (args.Length >= 2 && args[0] == "--profile") folder = args[1]; // Used by the tests.
                Log.Tracing = Array.IndexOf(args, "--trace") >= 0;
                try
                {
                    Directory.CreateDirectory(folder);
                    Log.Path = Path.Combine(folder, "endless.log");
                    using (App app = new App(folder, open)) Application.Run(app);
                    return 0;
                }
                catch (Exception error)
                {
                    Log.Error("start", error);
                    MessageBox.Show("Endless Write could not start: " + error.Message, "Endless Write", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
        }
    }

    internal sealed class App : ApplicationContext
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private sealed class HotkeyWindow : NativeWindow
        {
            internal Action<int> Pressed;
            internal HotkeyWindow() { CreateHandle(new CreateParams()); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY) Pressed((int)m.WParam);
                base.WndProc(ref m);
            }
        }

        private readonly Packs packs;
        private readonly SettingsWindow window;
        private readonly Rewriter rewriter;
        private readonly Checker checker;
        private readonly Settings settings;
        private readonly PersonalWords personal;
        private readonly Shortcuts shortcuts;
        private readonly Keyboard keyboard;
        private readonly Advisor advisor;
        private readonly Predictor predictor;
        private readonly Popup popup = new Popup();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly Icon active, resting;
        private readonly HotkeyWindow hotkey = new HotkeyWindow();
        private readonly ToolStripMenuItem on, here, builtIn, rival;
        private string menuApp = "";

        internal App(string folder, EventWaitHandle open)
        {
            settings = new Settings(Path.Combine(folder, "settings.txt"));
            Theme.Choice = settings;
            personal = new PersonalWords(Path.Combine(folder, "my-words.txt"));
            personal.Phrases.On = settings.LearnPhrases;
            shortcuts = new Shortcuts(Path.Combine(folder, "my-shortcuts.txt"));
            string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            packs = new Packs(Path.Combine(folder, "languages"), data);

            IntPtr handle = popup.Handle;
            keyboard = new Keyboard(settings);
            keyboard.OverPopup = popup.Covers;
            popup.Speaks = delegate { return settings.Announce; };
            keyboard.Cleared += delegate { OnUi(popup.Dismiss); };
            keyboard.SelectionMoved += delegate(int index) { OnUi(delegate { popup.Highlight(index); }); };
            keyboard.Picked += delegate(string word) { ThreadPool.QueueUserWorkItem(delegate { if (word.IndexOf(' ') < 0) personal.Add(word); }); };
            keyboard.Corrected += delegate(string typed, string meant, bool finished) { ThreadPool.QueueUserWorkItem(delegate { personal.Typos.Learn(typed, meant, finished); }); };
            keyboard.Undone += delegate(string word) { ThreadPool.QueueUserWorkItem(delegate { personal.Typos.Forget(word); personal.Kept.Add(word); }); };
            personal.Kept.Removed += keyboard.FixAgain;
            keyboard.Added += delegate(string word) { ThreadPool.QueueUserWorkItem(delegate { personal.Add(word); }); };
            predictor = new Predictor(settings, folder);
            Ai.Server = new ModelServer(settings);
            advisor = new Advisor(data, packs, keyboard, settings, personal, shortcuts, predictor);
            advisor.Published += delegate(Offer offer) { OnUi(delegate { Present(offer); }); };
            popup.Clicked += delegate(Offer offer, int index) { keyboard.Click(offer, index); };
            advisor.Failed += delegate(string message)
            {
                OnUi(delegate { MessageBox.Show("The word lists could not be loaded: " + message, "Endless Write", MessageBoxButtons.OK, MessageBoxIcon.Error); });
            };
            advisor.Start();
            keyboard.Start();
            if (Log.Tracing)
            {
                System.Windows.Forms.Timer flush = new System.Windows.Forms.Timer();
                flush.Interval = 500;
                flush.Tick += delegate { Log.Flush(); };
                flush.Start();
            }

            active = MakeIcon(true);
            resting = MakeIcon(false);
            ContextMenuStrip menu = new TrayMenu();
            on = Item(menu, "Suggestions on", Toggle);
            here = Item(menu, "", delegate { settings.SetBlocked(menuApp, !settings.IsBlocked(menuApp)); });
            menu.Items.Add(new ToolStripSeparator());
            window = new SettingsWindow(settings, personal, shortcuts, packs, advisor.ReloadLanguages, predictor, Path.Combine(folder, "model"));
            Item(menu, "Settings\u2026", window.Open).Font = new Font(menu.Font, FontStyle.Bold);
            builtIn = Item(menu, "Windows suggestions are on too: open their setting\u2026", delegate { Process.Start("ms-settings:typing"); });
            rival = Item(menu, "", window.ShowTyping);
            Item(menu, "Exit", ExitThread);
            menu.Opening += delegate { RefreshMenu(); };

            tray.ContextMenuStrip = menu;
            tray.Icon = active;
            tray.Text = "Endless Write";
            tray.Visible = true;
            tray.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) window.Open(); };
            tray.BalloonTipClicked += delegate { window.ShowTyping(); };
            ThreadPool.RegisterWaitForSingleObject(open, delegate { window.Open(); }, null, -1, false);
            rewriter = new Rewriter(settings, window.ShowAi, window.ShowStyles);
            checker = new Checker(settings, personal, advisor.Check);
            window.IsRunning = delegate { return !keyboard.Paused; };
            window.Toggle = delegate { OnUi(Toggle); };
            hotkey.Pressed = delegate(int id) { if (window.Recorded(id)) return; if (id == 2) rewriter.Start(); else if (id == 3) checker.Start(); else Toggle(); };
            RegisterAll();
            window.KeysRestored = delegate { popup.Invoke((Action)RegisterAll); };
            window.ChangeKey = delegate(int id, HotKey key) { return (bool)popup.Invoke((Func<bool>)delegate { return ChangeKey(id, key); }); };
            Log.Write("Started");
            predictor.Apply();
            Games.Watch(delegate { return settings.PauseInGames; }, delegate(bool playing) { keyboard.SetInGame(playing); OnUi(ShowState); });
            Rivals.Watch(delegate(List<Rival> running) { OnUi(delegate { Warn(running); }); });

            if (settings.FirstRun)
            {
                settings.Save();
                tray.ShowBalloonTip(8000, "Endless Write is running", "Type in any app. Press Tab to take the highlighted word, or Up to choose another. Click the icon for settings.", ToolTipIcon.None);
            }
        }

        private bool Register(int id, HotKey key) { return Native.RegisterHotKey(hotkey.Handle, id, key.Modifiers | HotKey.NoRepeat, key.Vk); }

        private void RegisterAll()
        {
            for (int id = 1; id <= HotKey.Jobs; id++) Native.UnregisterHotKey(hotkey.Handle, id);
            for (int id = 1; id <= HotKey.Jobs; id++) window.KeyTaken[id] = !Register(id, settings.Key(id));
            ShowToggleKey();
        }

        /// <summary>Keeps the old keys when another program has the new ones.</summary>
        private bool ChangeKey(int id, HotKey key)
        {
            Native.UnregisterHotKey(hotkey.Handle, id);
            bool worked = Register(id, key);
            if (worked)
            {
                settings.SetKey(id, key);
            }
            window.KeyTaken[id] = !worked && !Register(id, settings.Key(id));
            ShowToggleKey();
            return worked;
        }

        private void ShowToggleKey() { on.ShortcutKeyDisplayString = window.KeyTaken[1] ? "" : settings.ToggleKey.ToString(); }

        private void OnUi(Action action)
        {
            try { popup.BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        private void Present(Offer offer)
        {
            if (offer == null) { keyboard.SetShown(null); popup.Dismiss(); return; }
            if (offer.Version != keyboard.Version || keyboard.Resting) { advisor.Hidden(); return; }
            popup.Present(offer, AcceptKey.Label(settings.Accept, offer.Misspelled), settings.ArrowsEnter);
            Log.Trace("shown v" + offer.Version);
            keyboard.SetShown(offer);
        }

        private static ToolStripMenuItem Item(ContextMenuStrip menu, string text, Action action)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }

        private void RefreshMenu()
        {
            menuApp = advisor.LastApp;
            on.Checked = !keyboard.Paused;
            here.Visible = menuApp.Length > 0;
            here.Text = "Suggest in " + menuApp;
            here.Checked = menuApp.Length > 0 && !settings.IsBlocked(menuApp);
            builtIn.Visible = Popup.WindowsSuggestionsOn();
            List<Rival> running = Rivals.Running();
            rival.Visible = running.Count > 0;
            if (running.Count > 0) rival.Text = Rivals.Title(running) + ": what to do\u2026";
        }

        /// <summary>Speaks up once for each program. After that, only the menu and the settings mention it.</summary>
        private void Warn(List<Rival> running)
        {
            if (keyboard.Resting) return; // Nothing can clash now, and a game should not be disturbed.
            List<Rival> fresh = running.FindAll(delegate(Rival one) { return !settings.IsTold(one.Name); });
            if (fresh.Count == 0) return;
            foreach (Rival one in fresh) settings.SetTold(one.Name);
            tray.ShowBalloonTip(8000, Rivals.Title(fresh), "Endless Write does a similar job, so a word may be changed twice. Click here to see what to do.", ToolTipIcon.None);
        }

        private void Toggle()
        {
            keyboard.Paused = !keyboard.Paused;
            keyboard.SetShown(null);
            popup.Dismiss();
            ShowState();
            window.ShowRunning();
        }

        private void ShowState()
        {
            tray.Icon = keyboard.Resting ? resting : active;
            tray.Text = keyboard.Paused ? "Endless Write \u2014 off" : keyboard.InGame ? "Endless Write \u2014 paused during the game" : "Endless Write";
        }

        internal static bool StartsWithWindows
        {
            get { using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey)) return key != null && key.GetValue("EndlessWrite") != null; }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue("EndlessWrite", "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue("EndlessWrite", false);
                }
            }
        }

        internal static Icon MakeIcon(bool on)
        {
            using (Bitmap image = DrawIcon(32, on)) return Icon.FromHandle(image.GetHicon());
        }

        internal static Bitmap DrawIcon(int size, bool on)
        {
            Bitmap image = new Bitmap(size, size);
            float edge = Math.Max(1, size * 0.03f);
            using (Graphics g = Graphics.FromImage(image))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Tile(g, new RectangleF(0, 0, size, size), size * 0.2f, Color.FromArgb(62, 62, 68));
                Tile(g, new RectangleF(edge, edge, size - 2 * edge, size - 2 * edge), size * 0.2f - edge, Color.FromArgb(22, 22, 23));
                Color faint = Color.FromArgb(106, 106, 114), grey = Color.FromArgb(152, 152, 159);
                Stroke(g, size, 0.71f, 0.25f, 0.71f, 0.75f, on ? Color.FromArgb(125, 127, 255) : faint);
                Stroke(g, size, 0.26f, 0.40f, 0.50f, 0.40f, on ? Color.FromArgb(237, 237, 238) : grey);
                Stroke(g, size, 0.26f, 0.61f, 0.43f, 0.61f, on ? grey : faint);
            }
            return image;
        }

        private static void Tile(Graphics g, RectangleF area, float radius, Color color)
        {
            using (GraphicsPath tile = Popup.Round(area, radius))
            using (SolidBrush brush = new SolidBrush(color)) g.FillPath(brush, tile);
        }

        private static void Stroke(Graphics g, int size, float x1, float y1, float x2, float y2, Color color)
        {
            using (Pen pen = new Pen(color, size * 0.11f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.DrawLine(pen, size * x1, size * y1, size * x2, size * y2);
            }
        }

        protected override void ExitThreadCore()
        {
            tray.Visible = false;
            for (int id = 1; id <= HotKey.Jobs; id++) Native.UnregisterHotKey(hotkey.Handle, id);
            keyboard.Dispose();
            predictor.Dispose();
            personal.Phrases.Flush();
            Ai.Server.Dispose();
            Log.Write("Stopped");
            base.ExitThreadCore();
        }
    }
}
