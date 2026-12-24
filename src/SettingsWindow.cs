using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Endless
{
    public abstract class Row : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Refresh()
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(null));
        }
    }

    public sealed class LanguageRow : Row
    {
        internal LanguageInfo Info;
        internal bool Installed, Off, Busy;
        internal string Message = "";
        public string Name { get { return Info.Name; } }
        public string Code { get { return Info.Code.ToUpperInvariant(); } }
        public bool InUse { get { return Installed && !Off; } }
        public string Action { get { return Busy ? "Downloading\u2026" : !Installed ? "Download" : !Info.BuiltIn ? "Remove" : Off ? "Turn on" : "Turn off"; } }
        public string ActionName { get { return Action + " " + Info.Name; } }
        public bool Ready { get { return !Busy; } }
        public string Status { get { return Message.Length > 0 ? Message : !Installed ? "" : Off ? "Off" : Percent >= 0 ? "Adding next words\u2026" : Pairs ? "On, with next words" : "On"; } }
        // Which words follow each other: a second download for languages that are on.
        internal bool Pairs;
        internal int Percent = -1;           // While they are being downloaded.
        internal volatile bool Stop;
        public bool PairsShown { get { return InUse && !Busy; } }
        public string PairsAction { get { return Percent >= 0 ? "Stop (" + Percent + "%)" : Pairs ? "Remove next words" : "Add next words"; } }
        public string PairsName { get { return PairsAction + ", " + Info.Name; } }
        public string PairsNote { get { return Pairs || Percent >= 0 ? "" : "Download, " + Endless.Packs.PairsSize(Info.Code) + " MB"; } }
        public bool HasStatus { get { return Status.Length > 0; } }
    }

    public sealed class WordRow : Row
    {
        internal int Count;
        internal bool Edit;
        public string Word { get; internal set; }
        public string Draft { get; set; }
        internal LearnedTypo Typo;           // Set when this is not a word but a typo and its correction.
        internal bool Kept;                  // Set when this is a word that is never fixed without asking.
        public string Shown { get { return Typo == null ? Word : Typo.Typed + " \u2192 " + Typo.Meant; } }
        public string Used { get { return Kept ? "never fixed by itself" : Typo != null ? (Count > 1 ? "typo, corrected " + Count + " times" : "typo, corrected once") : Count > 1 ? "used " + Count + " times" : ""; } }
        public bool CanEdit { get { return Typo == null && !Kept; } }
        public bool Viewing { get { return !Edit; } }
        public bool Editing { get { return Edit; } }
        public string EditName { get { return "Edit " + Word; } }
        public string DeleteName { get { return "Delete " + Word; } }
    }

    public sealed class ShortcutRow : Row
    {
        internal bool Edit;
        public string Name { get; internal set; }
        public string Text { get; internal set; }
        public string DraftName { get; set; }
        public string DraftText { get; set; }
        public bool Viewing { get { return !Edit; } }
        public bool Editing { get { return Edit; } }
        public string EditName { get { return "Edit " + Name; } }
        public string EditText { get { return "Text for " + Name; } }
        public string DeleteName { get { return "Delete " + Name; } }
    }

    public sealed class TypoRow
    {
        internal LearnedTypo Typo;
        public string Typed { get { return Typo.Typed; } }
        public string Meant { get { return Typo.Meant; } }
        public string Times { get { return Typo.Count == 1 ? "once" : Typo.Count.ToString("N0") + " times"; } }
    }

    public sealed class StyleRow
    {
        internal OwnStyle Style;
        public string Name { get { return Style.Name; } }
        public string Text { get { return OwnStyles.Tidy(Style.Text); } }
        public string EditName { get { return "Edit " + Name; } }
        public string DeleteName { get { return "Delete " + Name; } }
    }

    public sealed class ModelRow
    {
        internal AiModel Model;
        internal bool Chosen, Typed;
        internal LocalModel Local;           // Set for models on this computer.
        internal string Detail;
        internal int Percent = -1;           // While it is being downloaded.
        /// <summary>The title of a group, on its first row.</summary>
        public string Head { get; internal set; }
        public bool HasHead { get { return Head != null; } }
        public string Id { get { return Typed ? "Use \u201C" + Model.Id + "\u201D as typed" : Model.Id; } }
        public string Speed { get { return Detail ?? (Model.AlwaysThinks ? "Always thinks before it answers, so it is slow" : ""); } }
        public bool HasSpeed { get { return Speed.Length > 0; } }
        public string Action { get { return Percent >= 0 ? "Stop, " + Percent + "%" : Local != null && Local.Download != null ? "Download" : Chosen ? "In use" : "Use"; } }
        public string ActionName { get { return Action + " " + Model.Id; } }
        public bool Ready { get { return !Chosen; } }
        public bool CanDelete { get { return Local != null && Local.Own; } }
        public string DeleteName { get { return "Delete " + Model.Id; } }
    }

    /// <summary>Settings, languages and personal words. Lives on its own thread so it can never slow typing down.</summary>
    internal sealed class SettingsWindow
    {
        private readonly Settings settings;
        private readonly PersonalWords personal;
        private readonly Shortcuts shortcuts;
        private readonly Packs packs;
        private readonly Action languagesChanged;
        private readonly Predictor predictor; // Null in most tests.
        private readonly string modelFolder;
        private readonly object gate = new object();
        private Dispatcher dispatcher;

        internal Window Window;
        internal readonly ObservableCollection<LanguageRow> LanguageRows = new ObservableCollection<LanguageRow>();
        internal readonly ObservableCollection<WordRow> WordRows = new ObservableCollection<WordRow>();
        internal readonly ObservableCollection<ShortcutRow> ShortcutRows = new ObservableCollection<ShortcutRow>();
        private KeyValuePair<string, string> removedShortcut;
        private string removedWord;
        private int removedCount;
        private List<KeyValuePair<string, int>> removedTypo; // Null when a word was removed.
        private bool removedKept;
        private bool filling;
        private Theme painted;
        /// <summary>By job, see HotKey.Jobs: another program has these keys.</summary>
        internal readonly bool[] KeyTaken = new bool[HotKey.Jobs + 1];
        /// <summary>Gets the job, see HotKey.Jobs, and the new keys. False when another program has them.</summary>
        internal Func<int, HotKey, bool> ChangeKey;
        private volatile int recording;      // Which job waits for new keys; 0 for none.
        /// <summary>Called when all keys may have changed at once.</summary>
        internal Action KeysRestored = delegate { };
        internal Func<bool> IsRunning;
        internal Action Toggle;

        internal SettingsWindow(Settings settings, PersonalWords personal, Shortcuts shortcuts, Packs packs, Action languagesChanged, Predictor predictor = null, string modelFolder = null)
        {
            this.settings = settings;
            this.personal = personal;
            this.shortcuts = shortcuts;
            this.packs = packs;
            this.languagesChanged = languagesChanged;
            this.predictor = predictor;
            this.modelFolder = modelFolder;
            if (predictor != null) predictor.Changed += delegate
            {
                Window open = Window;
                if (open != null) open.Dispatcher.BeginInvoke((Action)delegate { if (Window != null) FillModel(); });
            };
        }

        /// <summary>Safe from any thread.</summary>
        internal void Open()
        {
            lock (gate) if (dispatcher == null) dispatcher = Ui.Thread("Settings");
            dispatcher.BeginInvoke((Action)delegate
            {
                if (Window == null)
                {
                    Build();
                    ShowNew();
                }
                if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
                Window.Activate();
            });
        }

        private void ShowNew()
        {
            Window.Closed += delegate { Window = null; recording = 0; };
            Window.Show();
        }

        private T Part<T>(string name) where T : class { return Window.FindName(name) as T; }

        /// <summary>Creates the window without showing it.</summary>
        internal void Build()
        {
            Window = Ui.Load("SettingsWindow.xaml");
            recording = 0;
            using (System.Drawing.Icon icon = App.MakeIcon(true))
                Window.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            using (System.Drawing.Bitmap logo = App.DrawIcon(60, true)) Part<Image>("Logo").Source = Ui.Picture(logo, 1);
            Part<Button>("Minimise").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Part<Button>("Maximise").Click += delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Part<Button>("CloseWindow").Click += delegate { Window.Close(); };
            Window.StateChanged += delegate { Part<Button>("Maximise").Content = Window.WindowState == WindowState.Maximized ? "\uE923" : "\uE922"; };
            Part<CheckBox>("Running").Click += delegate { Toggle(); };
            FillRunning();
            Paint(Theme.Current());

            string[] pages = new string[] { "Typing", "Languages", "Model", "Words", "Typos", "Shortcuts", "Ai", "Styles", "Look", "About" };
            foreach (string page in pages)
            {
                string mine = page;
                Part<RadioButton>("Nav" + page).Checked += delegate
                {
                    foreach (string other in pages) Part<FrameworkElement>("Page" + other).Visibility = other == mine ? Visibility.Visible : Visibility.Collapsed;
                    if (mine == "Words") { personal.Reload(); FillWords(); }
                    practice = null;
                    if (mine == "Model") FillModel();
                    if (mine == "Typos") FillTypos();
                    if (mine == "Shortcuts") { shortcuts.Reload(); TellShortcut("", false); FillShortcuts(); }
                    if (mine == "Styles") { settings.OwnStyles.Reload(); TellStyle("", false); FillStyles(); }
                };
            }

            foreach (RadioButton key in Part<WrapPanel>("Keys").Children)
            {
                string choice = (string)key.Tag;
                key.IsChecked = choice == settings.Accept;
                key.Checked += delegate { settings.Accept = choice; settings.Save(); ExplainKey(); DrawPreview(); };
            }
            ExplainKey();
            Switch("AutoCorrect", settings.AutoCorrect, delegate(bool on) { settings.AutoCorrect = on; settings.Save(); });
            Switch("Arrows", settings.ArrowsChoose, delegate(bool on) { settings.ArrowsChoose = on; settings.Save(); DrawPreview(); });
            Switch("AddSpace", settings.AddSpace, delegate(bool on) { settings.AddSpace = on; settings.Save(); });
            Switch("Punctuate", settings.Punctuate, delegate(bool on) { settings.Punctuate = on; settings.Save(); });
            Switch("FixMixups", settings.FixMixups, delegate(bool on) { settings.FixMixups = on; settings.Save(); });
            Switch("NextWord", settings.NextWord, delegate(bool on) { settings.NextWord = on; settings.Save(); });
            Switch("FixLayout", settings.FixLayout, delegate(bool on) { settings.FixLayout = on; settings.Save(); Part<CheckBox>("SwitchLayout").IsEnabled = on; });
            Switch("SwitchLayout", settings.SwitchLayout, delegate(bool on) { settings.SwitchLayout = on; settings.Save(); });
            Part<CheckBox>("SwitchLayout").IsEnabled = settings.FixLayout;
            Switch("Startup", App.StartsWithWindows, delegate(bool on) { App.StartsWithWindows = on; });

            BuildKeys();
            BuildLook();
            BuildAbout();
            BuildAi();
            BuildShortcuts();
            BuildTypos();
            BuildStyles();
            BuildModel();
            FillLanguages();
            Part<ItemsControl>("Languages").ItemsSource = LanguageRows;
            Part<ItemsControl>("Languages").AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                LanguageRow row = ((FrameworkElement)e.OriginalSource).DataContext as LanguageRow;
                if (row != null && (string)((FrameworkElement)e.OriginalSource).Name == "PairsButton") ActPairs(row);
                else if (row != null) Act(row);
            }));

            FillWords();
            ItemsControl words = Part<ItemsControl>("Words");
            words.ItemsSource = WordRows;
            words.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                FrameworkElement button = (FrameworkElement)e.OriginalSource;
                WordRow row = button.DataContext as WordRow;
                if (row != null) Act(row, button.Tag as string);
            }));
            words.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                WordRow row = e.OriginalSource is TextBox ? ((TextBox)e.OriginalSource).DataContext as WordRow : null;
                if (row == null || (e.Key != Key.Enter && e.Key != Key.Escape)) return;
                Act(row, e.Key == Key.Enter ? "save" : "cancel");
                e.Handled = true;
            };
            TextBox box = Part<TextBox>("NewWord");
            box.TextChanged += delegate
            {
                Part<TextBlock>("NewWordHint").Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
                if (!filling) { Tell("", false); FillWords(); }
            };
            box.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) AddWord(); };
            Part<Button>("AddWord").Click += delegate { AddWord(); };
            Part<Button>("Undo").Click += delegate
            {
                if (removedKept) personal.Kept.Add(removedWord);
                else if (removedTypo != null) personal.Typos.Restore(removedWord, removedTypo);
                else personal.Restore(removedWord, removedCount);
                Tell("\u201C" + removedWord + "\u201D is back.", false);
                FillWords();
            };
        }

        internal void Paint(Theme theme)
        {
            Ui.Paint(Window, theme);
            painted = theme;
            System.Drawing.Color windows = Theme.WindowsColour();
            Part<System.Windows.Shapes.Ellipse>("WindowsColour").Fill = new SolidColorBrush(Color.FromRgb(windows.R, windows.G, windows.B));
            DrawPreview();
        }

        /// <summary>Safe from any thread. Call it after suggestions were turned on or off elsewhere.</summary>
        internal void ShowRunning()
        {
            lock (gate) if (dispatcher == null) return;
            dispatcher.BeginInvoke((Action)delegate { if (Window != null) FillRunning(); });
        }

        private void FillRunning()
        {
            bool on = IsRunning != null && IsRunning();
            Part<FrameworkElement>("RunningPanel").Visibility = IsRunning != null ? Visibility.Visible : Visibility.Collapsed;
            Part<CheckBox>("Running").IsChecked = on;
            Part<TextBlock>("RunningText").Text = on ? "Suggestions on" : "Suggestions off";
            Part<TextBlock>("RunningKey").Text = KeyTaken[1] ? "" : settings.ToggleKey.ToString();
            Part<TextBlock>("RunningKey").Visibility = KeyTaken[1] ? Visibility.Collapsed : Visibility.Visible;
        }

        private void DrawPreview()
        {
            Offer offer = new Offer { Word = "tommor", Words = new string[] { "tomorrow", "tomorrow's", "Tommy" }, Misspelled = true };
            float scale = Native.ScaleAt(new System.Drawing.Point(0, 0));
            using (System.Drawing.Bitmap strip = Popup.Draw(offer, 0, -1, false, AcceptKey.Label(settings.Accept, true), settings.ArrowsEnter, scale, painted, new List<System.Drawing.Rectangle>()))
                Part<Image>("Preview").Source = Part<Image>("LookPreview").Source = Ui.Picture(strip, scale);
        }

        private void Switch(string name, bool on, Action<bool> change)
        {
            CheckBox box = Part<CheckBox>(name);
            box.IsChecked = on;
            box.Click += delegate { change(box.IsChecked == true); };
        }

        private void ExplainKey()
        {
            string text;
            switch (settings.Accept)
            {
                case AcceptKey.Enter: text = "Enter takes the word when it looks unfinished or misspelled. Otherwise it works as usual, so it still sends your message. Press Esc first to send a word as you wrote it."; break;
                case AcceptKey.TabOrEnter: text = "Tab always takes the word. Enter takes it only when it looks unfinished or misspelled, so it still sends your message otherwise."; break;
                case AcceptKey.Right: text = "Right arrow takes the word while suggestions are visible."; break;
                case AcceptKey.CtrlSpace: text = "Tab and Enter keep their usual jobs."; break;
                case AcceptKey.None: text = "No key takes the first word directly. Press Up first, or click."; break;
                default: text = "In forms, press Esc first if you want Tab to go to the next field."; break;
            }
            Part<TextBlock>("KeyNote").Text = text;
            bool taken = settings.Accept == AcceptKey.Right;
            Part<CheckBox>("Arrows").IsEnabled = !taken;
            Part<TextBlock>("ArrowsNote").Text = taken ? "Not available while Right arrow takes the word."
                : "While suggestions are visible, press Esc first to move the text cursor instead.";
        }

        // ---- Look -----------------------------------------------------------------------------------

        private void BuildLook()
        {
            WrapPanel colours = Part<WrapPanel>("Colours");
            int place = 0;
            foreach (KeyValuePair<string, System.Drawing.Color> colour in Theme.Colours)
            {
                RadioButton swatch = new RadioButton();
                swatch.Style = (Style)Window.FindResource("Swatch");
                swatch.GroupName = "Colour";
                swatch.Tag = colour.Key;
                swatch.Background = new SolidColorBrush(Color.FromRgb(colour.Value.R, colour.Value.G, colour.Value.B));
                string name = char.ToUpperInvariant(colour.Key[0]) + colour.Key.Substring(1);
                swatch.ToolTip = name;
                System.Windows.Automation.AutomationProperties.SetName(swatch, name);
                colours.Children.Insert(place++, swatch);
            }
            ChooseLook("Themes", settings.Theme, delegate(string choice) { settings.Theme = choice; });
            ChooseLook("Colours", settings.Colour, delegate(string choice) { settings.Colour = choice; });

            // Follow Windows while the window is open.
            Window.SourceInitialized += delegate { ((HwndSource)PresentationSource.FromVisual(Window)).AddHook(WindowsChanged); };
        }

        private void ChooseLook(string panel, string current, Action<string> change)
        {
            foreach (RadioButton option in Part<WrapPanel>(panel).Children)
            {
                string choice = (string)option.Tag;
                option.IsChecked = choice == current;
                option.Checked += delegate { change(choice); settings.Save(); Paint(Theme.Current()); };
            }
        }

        private IntPtr WindowsChanged(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int SettingChange = 0x001A, ColourChange = 0x0320;
            if ((message == SettingChange || message == ColourChange) && Window != null) Window.Dispatcher.BeginInvoke((Action)delegate { if (Window != null) Paint(Theme.Current()); });
            return IntPtr.Zero;
        }

        // ---- Keys that work everywhere --------------------------------------------------------------

        private static readonly string[] KeyButtons = new string[] { null, "ToggleKey", "RewriteKey", "CheckKey" };

        private void BuildKeys()
        {
            for (int i = 1; i <= HotKey.Jobs; i++)
            {
                int id = i;
                Button button = Part<Button>(KeyButtons[id]);
                button.Click += delegate
                {
                    recording = recording == id ? 0 : id;
                    ShowKeys();
                    Part<TextBlock>("HotKeyNote").Text = recording == 0 ? "" : HotKey.Rule + " Esc cancels.";
                };
                button.LostKeyboardFocus += delegate { if (recording == id) { recording = 0; ShowKeys(); Part<TextBlock>("HotKeyNote").Text = ""; } };
                button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (recording != id) return;
                    e.Handled = true;
                    if (!e.IsRepeat) Record(System.Windows.Input.Keyboard.Modifiers, e.Key == Key.System ? e.SystemKey : e.Key);
                };
            }
            ShowKeys();
        }

        private void ShowKeys()
        {
            for (int id = 1; id <= HotKey.Jobs; id++)
            {
                Part<Button>(KeyButtons[id]).Content = recording == id ? "Press the keys\u2026" : settings.Key(id).ToString();
                TextBlock taken = Part<TextBlock>(KeyButtons[id] + "Taken");
                taken.Text = KeyTaken[id] ? "Another program already uses these keys, so they do nothing here. Click them to choose others." : "";
                taken.Visibility = KeyTaken[id] ? Visibility.Visible : Visibility.Collapsed;
            }
            Part<TextBlock>("AiIntro").Text = KeyTaken[2] ? "Another program already uses " + settings.RewriteKey + ", so rewriting cannot be started. Choose other keys at the end of the Typing page."
                : "Press " + settings.RewriteKey + " in any text box to rewrite the selected text, or all of it when nothing is selected. Nothing is sent until you press Rewrite.";
            FillRunning();
        }

        internal void Record(ModifierKeys held, Key key)
        {
            if (key == Key.Escape) { recording = 0; ShowKeys(); Part<TextBlock>("HotKeyNote").Text = ""; return; }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
            uint modifiers = ((held & ModifierKeys.Control) != 0 ? HotKey.Ctrl : 0) | ((held & ModifierKeys.Alt) != 0 ? HotKey.Alt : 0) | ((held & ModifierKeys.Shift) != 0 ? HotKey.Shift : 0);
            HotKey chosen = (held & ModifierKeys.Windows) != 0 ? null : HotKey.From(modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
            if (chosen == null) Part<TextBlock>("HotKeyNote").Text = "Those keys cannot be used. " + HotKey.Rule;
            else Finish(chosen);
        }

        private void Finish(HotKey chosen)
        {
            int id = recording;
            if (id == 0) return;
            TextBlock note = Part<TextBlock>("HotKeyNote");
            for (int other = 1; other <= HotKey.Jobs; other++)
                if (other != id && chosen.Same(settings.Key(other))) { note.Text = chosen + " already does another job here. Press different keys."; return; }
            bool worked = ChangeKey(id, chosen);
            if (worked) recording = 0;
            note.Text = worked ? "Saved. " + chosen + " works from now on." : "Another program already uses " + chosen + ". Press different keys.";
            ShowKeys();
        }

        /// <summary>
        /// Our own keys never arrive in the window, because Windows gives them to the app. Safe from any thread.
        /// </summary>
        /// <returns>True when they were pressed to choose keys, and should do nothing else.</returns>
        internal bool Recorded(int id)
        {
            if (recording == 0) return false;
            dispatcher.BeginInvoke((Action)delegate { if (Window != null) Finish(settings.Key(id)); });
            return true;
        }

        // ---- About ----------------------------------------------------------------------------------

        private bool updateFound;
        /// <summary>Tests replace this.</summary>
        internal Action<string> OpenPage = delegate(string address) { System.Diagnostics.Process.Start(address); };

        private void BuildAbout()
        {
            updateFound = false;
            Part<Image>("AboutLogo").Source = Part<Image>("Logo").Source;
            foreach (Button link in Part<WrapPanel>("AboutLinks").Children)
            {
                string address = Updates.Project + (string)link.Tag;
                link.Click += delegate { OpenPage(address); };
            }
            foreach (string name in new string[] { "ListLicence", "ListSource" })
            {
                string address = (string)Part<Button>(name).Tag;
                Part<Button>(name).Click += delegate { OpenPage(address); };
            }
            // The lines of a paragraph belong together, however wide the window is.
            TextBlock licence = Part<TextBlock>("Licence");
            licence.Text = Ui.Read("LICENSE").Trim().Replace("\r", "").Replace("\n\n", "\r").Replace('\n', ' ').Replace("\r", "\n\n");
            Part<Button>("ShowLicence").Click += delegate
            {
                bool show = licence.Visibility != Visibility.Visible;
                licence.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                Part<Button>("ShowLicence").Content = show ? "Hide the MIT licence" : "Show the MIT licence";
                if (show) licence.BringIntoView();
            };
            Part<Button>("MakeBackup").Click += delegate { MakeBackup(); };
            Part<Button>("RestoreBackup").Click += delegate { RestoreBackup(); };
            FillChanges();
            Part<TextBlock>("VersionText").Text = "Endless Write " + Updates.Current;
            Part<Button>("CheckUpdates").Click += delegate { if (updateFound) OpenPage(Updates.Page); else CheckUpdates(); };
        }

        // ---- Backup ---------------------------------------------------------------------------------

        /// <summary>Ask for a file; null when the user changed their mind. Tests replace these.</summary>
        internal Func<Window, string> AskSave = delegate(Window owner)
        {
            Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog { FileName = Backup.FileName, DefaultExt = ".json", Filter = "Endless Write backup (*.json)|*.json", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        };
        internal Func<Window, string> AskOpen = delegate(Window owner)
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Endless Write backup (*.json)|*.json|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        };

        private void MakeBackup()
        {
            string path = AskSave(Window);
            if (path == null) return;
            TextBlock note = Part<TextBlock>("BackupNote");
            try
            {
                Backup backup = Backup.Take(settings, personal, shortcuts);
                backup.Write(path);
                note.Text = "Saved " + backup.Summary + " in \u201C" + Path.GetFileName(path) + "\u201D. It is not encrypted, so keep it somewhere private.";
            }
            catch (IOException error) { note.Text = "The backup could not be saved: " + error.Message; }
            catch (UnauthorizedAccessException error) { note.Text = "The backup could not be saved: " + error.Message; }
        }

        private void RestoreBackup()
        {
            string path = AskOpen(Window), text;
            if (path == null) return;
            try
            {
                Backup backup = Backup.Read(path);
                // A way back, in case it was the wrong file.
                string before = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings.File)), "before-restore " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) + ".json");
                Backup.Take(settings, personal, shortcuts).Write(before);
                string problem = backup.Restore(settings, personal, shortcuts);
                KeysRestored();
                languagesChanged();
                text = (problem == null ? "Restored " + backup.Summary + ". Nothing was deleted." : "Not everything could be restored: " + problem + ".") + " A copy of how it was before is in " + before;
            }
            catch (InvalidDataException error) { Part<TextBlock>("BackupNote").Text = error.Message; return; }
            catch (IOException error) { Part<TextBlock>("BackupNote").Text = "Nothing was restored: " + error.Message; return; }
            catch (UnauthorizedAccessException error) { Part<TextBlock>("BackupNote").Text = "Nothing was restored: " + error.Message; return; }

            // Every page may show something old now, so start with a new window in the same place.
            Window old = Window;
            WindowState state = old.WindowState;
            Rect place = old.RestoreBounds;
            old.Close();
            Build();
            Window.WindowStartupLocation = WindowStartupLocation.Manual;
            if (!place.IsEmpty) { Window.Left = place.Left; Window.Top = place.Top; Window.Width = place.Width; Window.Height = place.Height; }
            Window.WindowState = state;
            Window.ShowActivated = old.ShowActivated;
            Part<RadioButton>("NavAbout").IsChecked = true;
            Part<TextBlock>("BackupNote").Text = text;
            ShowNew();
        }

        /// <summary>Shows CHANGELOG.md: a "## " line starts a version, and a "- " line is one change.</summary>
        private void FillChanges()
        {
            StackPanel list = Part<StackPanel>("Changes");
            foreach (string line in Ui.Read("CHANGELOG.md").Replace("\r", "").Split('\n'))
            {
                if (line.StartsWith("## "))
                {
                    TextBlock version = new TextBlock();
                    version.Text = "Version " + line.Substring(3).Trim();
                    version.FontWeight = FontWeights.SemiBold;
                    version.Margin = new Thickness(0, 12, 0, 2);
                    list.Children.Add(version);
                }
                else if (line.StartsWith("- "))
                {
                    DockPanel row = new DockPanel();
                    TextBlock dot = new TextBlock(), change = new TextBlock();
                    dot.Text = "\u2022";
                    change.Text = System.Text.RegularExpressions.Regex.Replace(line.Substring(2).Trim(), "`([^`]+)`", "\u201C$1\u201D");
                    dot.Style = change.Style = (Style)Window.FindResource("Note");
                    dot.Margin = new Thickness(4, 0, 10, 0);
                    row.Margin = new Thickness(0, 3, 0, 3);
                    row.Children.Add(dot);
                    row.Children.Add(change);
                    list.Children.Add(row);
                }
            }
        }

        private void CheckUpdates()
        {
            Button button = Part<Button>("CheckUpdates");
            TextBlock note = Part<TextBlock>("UpdateNote");
            Window asked = Window;
            button.IsEnabled = false;
            note.Text = "Asking GitHub\u2026";
            Dispatcher ui = asked.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text;
                bool found = false;
                try
                {
                    Version newest = Updates.Newest();
                    found = newest > Updates.Current;
                    text = found ? "Version " + newest + " is out. Exit Endless Write before you unpack it over this one; your settings and words are kept." : "You have the newest version.";
                }
                catch (InvalidDataException error) { text = error.Message; }
                ui.BeginInvoke((Action)delegate
                {
                    if (Window != asked) return; // Closed in the meantime.
                    updateFound = found;
                    button.Content = found ? "Open download page" : "Check for updates";
                    button.IsEnabled = true;
                    note.Text = text;
                });
            });
        }

        // ---- AI rewriting ---------------------------------------------------------------------------

        private AiService service;
        private AiModel[] models = new AiModel[0];
        private string listProblem;

        internal void ShowAi() { Open(); dispatcher.BeginInvoke((Action)delegate { Part<RadioButton>("NavAi").IsChecked = true; }); }

        private void BuildAi()
        {
            foreach (RadioButton choice in Part<WrapPanel>("AiServices").Children)
            {
                AiService mine = AiService.Find((string)choice.Tag);
                choice.IsChecked = mine == AiService.Find(settings.AiService);
                choice.Checked += delegate { settings.AiService = mine.Id; settings.Save(); FillAi(mine); };
            }
            TextBox address = Part<TextBox>("AiAddress"), search = Part<TextBox>("AiSearch");
            PasswordBox key = Part<PasswordBox>("AiKey");
            Action connect = delegate { settings.AiOther = address.Text.Trim(); settings.Save(); LoadModels(); };
            address.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) connect(); };
            Part<Button>("AiAddressSave").Click += delegate { connect(); };
            Part<Button>("AiOtherServer").Click += delegate
            {
                FrameworkElement row = Part<FrameworkElement>("AiAddressRow");
                row.Visibility = row.IsVisible ? Visibility.Collapsed : Visibility.Visible;
                if (row.Visibility == Visibility.Visible) address.Focus();
            };
            Part<Button>("AiRefresh").Click += delegate { LoadModels(); };
            Part<Button>("AiSetUp").Click += delegate { Part<RadioButton>("NavModel").IsChecked = true; };
            Part<Button>("AiPickFile").Click += delegate { PickFile(); };
            key.PasswordChanged += delegate
            {
                Part<TextBlock>("AiKeyHint").Visibility = key.Password.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
                Part<Button>("AiKeySave").IsEnabled = key.Password.Trim().Length > 0;
            };
            key.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && key.Password.Trim().Length > 0) SaveKey(); };
            Part<Button>("AiKeySave").Click += delegate { SaveKey(); };
            Part<Button>("AiKeyReplace").Click += delegate { ShowKey(true, ""); key.Focus(); };
            Part<Button>("AiKeyCancel").Click += delegate { ShowKey(false, ""); };
            Part<Button>("AiKeyRemove").Click += delegate { settings.SetAiKey(service, ""); ShowKey(true, "The key was removed from this computer."); LoadModels(); };
            search.TextChanged += delegate
            {
                Part<TextBlock>("AiSearchHint").Visibility = search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
                FilterModels();
            };
            Part<CheckBox>("AiQuick").Click += delegate { FilterModels(); };
            Part<Button>("AiTry").Click += delegate { TryModel(); };
            Part<ItemsControl>("AiModels").AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                ModelRow row = ((FrameworkElement)e.OriginalSource).DataContext as ModelRow;
                if (row == null) return;
                if (row.Local != null) { ActLocal(row, (string)((FrameworkElement)e.OriginalSource).Tag); return; }
                settings.SetAiModel(service, row.Model.Id);
                if (row.Typed) search.Clear();
                ShowModel();
                FilterModels();
            }));
            // Looking up models needs the internet, so not before this page is opened.
            Part<RadioButton>("NavAi").Checked += delegate { FillAi(AiService.Find(settings.AiService)); };
        }

        private void FillAi(AiService chosen)
        {
            service = chosen;
            filling = true;
            Part<TextBlock>("AiServiceNote").Text = chosen.About;
            Part<TextBox>("AiAddress").Text = settings.AiOther;
            Part<TextBox>("AiSearch").Text = "";
            filling = false;
            Part<FrameworkElement>("AiAddressRow").Visibility = Visibility.Collapsed;
            Part<FrameworkElement>("AiLocalTools").Visibility = chosen == AiService.Local ? Visibility.Visible : Visibility.Collapsed;
            Part<FrameworkElement>("AiKeyRow").Visibility = chosen == AiService.Local ? Visibility.Collapsed : Visibility.Visible;
            Part<FrameworkElement>("AiQuick").Visibility = chosen == AiService.OpenRouter ? Visibility.Visible : Visibility.Collapsed;
            ShowKey(settings.AiKey(chosen).Length == 0, "");
            LoadModels();
        }

        // The key itself is never shown again once it is saved.
        private void ShowKey(bool entry, string note)
        {
            string saved = settings.AiKey(service);
            Part<PasswordBox>("AiKey").Clear();
            Part<Button>("AiKeySave").IsEnabled = false;
            Part<FrameworkElement>("AiKeyEntry").Visibility = entry ? Visibility.Visible : Visibility.Collapsed;
            Part<FrameworkElement>("AiKeySaved").Visibility = entry ? Visibility.Collapsed : Visibility.Visible;
            Part<Button>("AiKeyCancel").Visibility = saved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Part<TextBlock>("AiKeyName").Text = "\u2713 Saved" + (saved.Length >= 16 ? ", ends in " + saved.Substring(saved.Length - 4) : "");
            Part<TextBlock>("AiKeyNote").Text = note.Length > 0 ? note
                : entry ? "It is checked, then stored encrypted on this computer. It is only ever sent to " + service.Name + "."
                : "Encrypted by Windows for your account, so other Windows accounts and copies of the file cannot use it.";
        }

        private void SaveKey()
        {
            string key = Part<PasswordBox>("AiKey").Password.Trim();
            AiService target = service;
            Button save = Part<Button>("AiKeySave");
            save.IsEnabled = false;
            Part<TextBlock>("AiKeyNote").Text = "Checking the key\u2026";
            Ask(delegate { Ai.CheckKey(target, key); return true; }, delegate(bool ok, AiException problem)
            {
                if (problem != null && (problem.Status == 401 || problem.Status == 403))
                {
                    save.IsEnabled = true;
                    Part<TextBlock>("AiKeyNote").Text = target.Name + " did not accept this key, so it was not saved. Check that you copied all of it.";
                    return;
                }
                settings.SetAiKey(target, key);
                bool stored = new Settings(settings.File).AiKey(target) == key;
                if (!stored) { save.IsEnabled = true; Part<TextBlock>("AiKeyNote").Text = "The key could not be saved. Check that the disk is not full."; return; }
                ShowKey(false, problem == null ? "Saved, and " + target.Name + " accepts it. It is encrypted by Windows for your account."
                    : "Saved, but it could not be checked right now: " + problem.Message);
                LoadModels();
            });
        }

        private void ShowModel()
        {
            if (service == AiService.Local) { ShowLocal(); return; }
            string id = settings.AiModel(service);
            AiModel known = Array.Find(models, delegate(AiModel m) { return m.Id == id; });
            Part<TextBlock>("AiModel").Text = id.Length == 0 ? "None chosen yet" : id;
            Part<Button>("AiTry").IsEnabled = id.Length > 0;
            Part<TextBlock>("AiNote").Text = id.Length == 0 ? "Choose one from the list below."
                : known != null && known.AlwaysThinks ? "This model always thinks before it answers, which can take a minute. Choose one without that remark for quick rewrites." : "";
        }

        private void LoadModels()
        {
            if (service == AiService.Local) { LoadLocal(); return; }
            Ai ai = new Ai(settings);
            models = new AiModel[0];
            listProblem = "Loading the list\u2026";
            ShowModel();
            FilterModels();
            Ask(delegate { return ai.Models(); }, delegate(AiModel[] found, AiException problem)
            {
                models = found ?? new AiModel[0];
                listProblem = problem != null ? problem.Message : models.Length == 0 ? "The service has no models." : null;
                ShowModel();
                FilterModels();
            });
        }

        private void FilterModels()
        {
            if (service == AiService.Local) { FilterLocal(); return; }
            string[] parts = Part<TextBox>("AiSearch").Text.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string typed = Part<TextBox>("AiSearch").Text.Trim(), chosen = settings.AiModel(service);
            bool quick = service == AiService.OpenRouter && Part<CheckBox>("AiQuick").IsChecked == true, exact = false;
            List<ModelRow> rows = new List<ModelRow>();
            foreach (AiModel model in models)
            {
                exact |= model.Id == typed;
                if (quick && model.AlwaysThinks) continue;
                if (!Array.TrueForAll(parts, delegate(string part) { return model.Id.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; })) continue;
                rows.Add(new ModelRow { Model = model, Chosen = model.Id == chosen });
            }
            int count = rows.Count;
            // New or private models may be missing from the list.
            if (typed.Length > 0 && typed.IndexOf(' ') < 0 && !exact) rows.Add(new ModelRow { Model = new AiModel { Id = typed }, Typed = true, Chosen = typed == chosen });
            Part<ItemsControl>("AiModels").ItemsSource = rows;
            Part<TextBlock>("AiSearchHint").Text = models.Length > 0 ? "Search " + models.Length + " models" : "Search models, or type a name";
            Part<TextBlock>("AiListNote").Visibility = Visibility.Visible;
            Part<TextBlock>("AiListNote").Text = listProblem ?? (count == 0 ? "No model matches." : count == 1 ? "1 model" : count + " models");
        }

        // ---- Models on this computer ----------------------------------------------------------------

        private List<LocalModel> locals = new List<LocalModel>();
        private bool looking;
        private string localMessage = "";
        private LocalModel fetching;         // Being downloaded, also with the window closed.
        private int fetched;
        private volatile bool stopFetching;

        /// <summary>Tests replace this. Returns null when nothing was chosen.</summary>
        internal Func<Window, string> AskModel = delegate(Window owner)
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a model", Filter = "Models for llama.cpp|*.gguf" };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        };

        private void ShowLocal()
        {
            Ai ai = new Ai(settings);
            string missing = ai.Missing;
            Part<TextBlock>("AiModel").Text = ai.ModelName.Length == 0 ? "None chosen yet" : ai.ModelName;
            Part<Button>("AiTry").IsEnabled = missing == null;
            Part<TextBlock>("AiNote").Text = localMessage.Length > 0 ? localMessage : ai.ModelName.Length == 0 ? "Choose one from the list below." : missing ?? "";
            Part<Button>("AiSetUp").Visibility = Llama.FindRuntime(settings.LlamaPath) == null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void LoadLocal()
        {
            string other = settings.AiOther, used = settings.AiAddress, file = settings.AiFile;
            looking = true;
            localMessage = "";
            ShowLocal();
            FilterLocal();
            Ask(delegate
            {
                List<LocalModel> all = LocalModels.Running(other, used);
                all.AddRange(LocalModels.Installed(modelFolder ?? "", file));
                return all;
            }, delegate(List<LocalModel> found, AiException problem)
            {
                locals = found ?? new List<LocalModel>();
                looking = false;
                ShowLocal();
                FilterLocal();
            });
        }

        private bool InUse(LocalModel model)
        {
            if (model.File != null) return String.Equals(settings.AiFile, model.File, StringComparison.OrdinalIgnoreCase);
            return settings.AiFile.Length == 0 && settings.AiModel(AiService.Local) == model.Name && LocalModels.Plain(settings.AiAddress) == LocalModels.Plain(model.Address);
        }

        private void FilterLocal()
        {
            string[] parts = Part<TextBox>("AiSearch").Text.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<LocalModel> all = new List<LocalModel>(locals);
            foreach (LocalModel offer in LocalModels.Offers)
                if (modelFolder != null && !locals.Exists(delegate(LocalModel model) { return model.File != null && Path.GetFileName(model.File).Equals(offer.File, StringComparison.OrdinalIgnoreCase); })) all.Add(offer);
            List<ModelRow> rows = new List<ModelRow>();
            string last = null;
            foreach (LocalModel model in all)
            {
                string size = model.Size > 0 ? (model.Size / 1e9).ToString("0.0") + " GB" : "";
                string searched = model.Name + " " + model.Source;
                if (!Array.TrueForAll(parts, delegate(string part) { return searched.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; })) continue;
                string head = model.Download != null ? "To download" : model.File != null ? "On your disk" : "Running now";
                ModelRow row = new ModelRow { Model = new AiModel { Id = model.Name }, Local = model, Chosen = model.Download == null && InUse(model), Head = head == last ? null : head };
                row.Detail = model.Download != null ? size + " from Hugging Face, " + model.About : model.File != null ? (size.Length > 0 ? size + ", " : "") + model.Source : "In " + model.Source;
                if (model == fetching) row.Percent = fetched;
                last = head;
                rows.Add(row);
            }
            Part<ItemsControl>("AiModels").ItemsSource = rows;
            Part<TextBlock>("AiSearchHint").Text = "Search models on this computer";
            Part<TextBlock>("AiListNote").Text = looking ? "Looking for models\u2026" : rows.Count == 0 ? (parts.Length > 0 ? "No model matches." : "No models found. Choose a file, or start Ollama or LM Studio and look again.") : "";
            Part<TextBlock>("AiListNote").Visibility = Part<TextBlock>("AiListNote").Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PickFile()
        {
            string file = AskModel(Window);
            if (file == null) return;
            long size;
            if (!LocalModels.CanChat(file, out size))
            {
                localMessage = "That file cannot rewrite text. Choose a GGUF model made for chatting, often marked \u201Cit\u201D or \u201Cinstruct\u201D.";
                ShowLocal();
                return;
            }
            settings.SetLocal(file, "", "");
            LoadLocal();
        }

        private void ActLocal(ModelRow row, string action)
        {
            LocalModel model = row.Local;
            localMessage = "";
            if (action == "delete") DeleteLocal(model);
            else if (model.Download != null)
            {
                if (model == fetching) stopFetching = true;
                else if (fetching == null) Fetch(model);
            }
            else settings.SetLocal(model.File ?? "", model.Address ?? "", model.Name);
            ShowLocal();
            FilterLocal();
        }

        private void DeleteLocal(LocalModel model)
        {
            if (InUse(model))
            {
                if (Ai.Server != null) Ai.Server.Stop();
                settings.SetLocal("", settings.AiAddress, "");
            }
            try
            {
                File.Delete(model.File);
                locals.Remove(model);
            }
            catch (IOException) { localMessage = "Could not delete it. Try again in a moment."; }
            catch (UnauthorizedAccessException) { localMessage = "Could not delete it. Try again in a moment."; }
        }

        private void Fetch(LocalModel offer)
        {
            fetching = offer;
            fetched = 0;
            stopFetching = false;
            string target = Path.Combine(modelFolder, offer.File);
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Action show = delegate { if (Window != null && service == AiService.Local) { ShowLocal(); FilterLocal(); } };
            Thread download = new Thread(delegate()
            {
                string message = "";
                bool done = false;
                try { done = Llama.Fetch(offer.Download, target, offer.Size, offer.Hash, delegate(int percent) { ui.BeginInvoke((Action)delegate { fetched = percent; show(); }); }, delegate { return stopFetching; }); }
                catch (InvalidDataException error) { message = error.Message; }
                catch (Exception error)
                {
                    Log.Error("model download", error);
                    message = "Could not save the model. Check that the disk is not full.";
                }
                ui.BeginInvoke((Action)delegate
                {
                    fetching = null;
                    localMessage = message;
                    if (done)
                    {
                        locals.Add(new LocalModel { Name = Path.GetFileNameWithoutExtension(target), Source = "Downloaded here", File = target, Size = offer.Size, Own = true });
                        // It was downloaded to be used, unless another one was chosen before.
                        if (settings.AiFile.Length == 0 && settings.AiModel(AiService.Local).Length == 0) settings.SetLocal(target, "", "");
                    }
                    show();
                });
            });
            download.IsBackground = true;
            download.Start();
        }

        private void TryModel()
        {
            Ai ai = new Ai(settings);
            TextBlock note = Part<TextBlock>("AiNote");
            Button test = Part<Button>("AiTry");
            test.IsEnabled = false;
            note.Text = "Testing " + ai.ModelName + "\u2026" + (service == AiService.Local ? " The first time, the model has to be loaded, which can take a minute." : "");
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            Ask(delegate { return ai.Rewrite("i recieve it tommorow", "fix", "keep", delegate { }); }, delegate(string text, AiException problem)
            {
                test.IsEnabled = true;
                note.Text = problem != null ? problem.Message
                    : "It works, and took " + (clock.ElapsedMilliseconds / 1000.0).ToString("0.0") + " seconds. \u201Ci recieve it tommorow\u201D became \u201C" + text + "\u201D.";
            });
        }

        /// <summary>Asks in the background. The answer is dropped if another service was chosen or the window closed meanwhile.</summary>
        private void Ask<T>(Func<T> question, Action<T, AiException> answer)
        {
            AiService asked = service;
            Window window = Window;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                T result = default(T);
                AiException problem = null;
                try { result = question(); }
                catch (AiException error) { problem = error; }
                catch (Exception error)
                {
                    Log.Error("settings", error);
                    problem = new AiException("Something went wrong. Try again.");
                }
                ui.BeginInvoke((Action)delegate { if (asked == service && window == Window) answer(result, problem); });
            });
        }

        // ---- My typos -------------------------------------------------------------------------------

        private const int TyposShown = 50;
        private Practice practice;           // Null when there is no round going on.

        private void BuildTypos()
        {
            practice = null;
            TextBox box = Part<TextBox>("PracticeBox");
            box.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; AnswerPractice(); }
                else if (e.Key == Key.Escape) { e.Handled = true; StopPractice(); }
            };
            Part<Button>("PracticeCheck").Click += delegate { AnswerPractice(); };
            Part<Button>("PracticeStop").Click += delegate { StopPractice(); };
            Part<Button>("StartPractice").Click += delegate
            {
                practice = new Practice(personal.Typos.All(), new Random().Next);
                if (practice.Done) { StopPractice(); return; }
                Part<TextBlock>("PracticeNote").Text = "";
                ShowPractice();
            };
        }

        private void FillTypos()
        {
            List<LearnedTypo> typos = Practice.Order(personal.Typos.All());
            int times = 0;
            foreach (LearnedTypo typo in typos) times += typo.Count;
            Part<TextBlock>("TyposNote").Text = typos.Count == 0 ? "No typos yet. They appear here as you fix them."
                : (typos.Count == 1 ? "1 typo" : typos.Count.ToString("N0") + " typos") + ", fixed " + (times == 1 ? "once" : times.ToString("N0") + " times") + (typos.Count > TyposShown ? ". These are the " + TyposShown + " most frequent." : ".");
            if (typos.Count > TyposShown) typos.RemoveRange(TyposShown, typos.Count - TyposShown);
            Part<ItemsControl>("Typos").ItemsSource = typos.ConvertAll<TypoRow>(delegate(LearnedTypo typo) { return new TypoRow { Typo = typo }; });
            Part<Button>("StartPractice").IsEnabled = typos.Count > 0;
            Part<FrameworkElement>("PracticePanel").Visibility = Visibility.Collapsed;
            Part<FrameworkElement>("TyposPanel").Visibility = Visibility.Visible;
        }

        private void ShowPractice()
        {
            Part<FrameworkElement>("TyposPanel").Visibility = Visibility.Collapsed;
            Part<FrameworkElement>("PracticePanel").Visibility = Visibility.Visible;
            Part<TextBlock>("PracticeCount").Text = "Word " + practice.Number + " of " + practice.Total;
            Part<TextBlock>("PracticeAsk").Text = practice.Hidden ? "You often type this. Write it the right way:" : "Type this word:";
            TextBlock word = Part<TextBlock>("PracticeWord");
            word.Text = practice.Hidden ? practice.Current.Typed : practice.Current.Meant;
            word.TextDecorations = practice.Hidden ? TextDecorations.Strikethrough : null;
            word.Opacity = practice.Hidden ? 0.7 : 1;
            TextBox box = Part<TextBox>("PracticeBox");
            box.Clear();
            box.Focus();
        }

        private void AnswerPractice()
        {
            if (practice == null) return;
            string typed = Part<TextBox>("PracticeBox").Text.Trim();
            if (typed.Length == 0) return;
            string word = practice.Current.Meant;
            bool right = practice.Answer(typed);
            Part<TextBlock>("PracticeNote").Text = right ? "\u2713 " + word + " is right." : "Not quite: you typed \u201C" + typed + "\u201D. Try it once more.";
            if (!practice.Done) { ShowPractice(); return; }
            string result = "Well done! " + practice.Right + " of " + practice.Tries + " were right at the first try.";
            StopPractice();
            Part<TextBlock>("TyposNote").Text = result;
        }

        private void StopPractice()
        {
            practice = null;
            FillTypos();
            Part<Button>("StartPractice").Focus();
        }

        // ---- Own styles for the AI ------------------------------------------------------------------

        internal readonly ObservableCollection<StyleRow> StyleRows = new ObservableCollection<StyleRow>();
        private OwnStyle removedStyle;
        private int removedPlace;
        private string editedStyle;          // Name of the one in the form; null for a new one.

        internal void ShowStyles() { Open(); dispatcher.BeginInvoke((Action)delegate { Part<RadioButton>("NavStyles").IsChecked = true; Part<TextBox>("StyleName").Focus(); }); }

        private void BuildStyles()
        {
            editedStyle = null;
            foreach (string name in new string[] { "StyleName", "StyleText" })
            {
                TextBox box = Part<TextBox>(name);
                TextBlock hint = Part<TextBlock>(name + "Hint");
                box.TextChanged += delegate { hint.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; };
            }
            Part<TextBox>("StyleName").MaxLength = OwnStyles.MaxName;
            foreach (Button example in Part<WrapPanel>("StyleExamples").Children)
            {
                Button mine = example;
                mine.Click += delegate { EditStyle(null, (string)mine.Content, (string)mine.Tag); };
            }
            Part<Button>("SaveStyle").Click += delegate { SaveStyle(); };
            Part<Button>("CancelStyle").Click += delegate { TellStyle("", false); EditStyle(null, "", ""); FillStyles(); };
            Part<Button>("UndoStyle").Click += delegate
            {
                bool back = settings.OwnStyles.Save(removedStyle.Name, removedStyle.Text, null, removedPlace);
                TellStyle(back ? "\u201C" + removedStyle.Name + "\u201D is back." : "", false);
                FillStyles();
            };
            ItemsControl list = Part<ItemsControl>("OwnStyles");
            list.ItemsSource = StyleRows;
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                FrameworkElement button = (FrameworkElement)e.OriginalSource;
                StyleRow row = button.DataContext as StyleRow;
                if (row == null) return;
                if ((string)button.Tag == "edit") { TellStyle("Editing \u201C" + row.Name + "\u201D.", false); EditStyle(row.Name, row.Name, row.Style.Text); }
                else DeleteStyle(row.Style);
            }));
        }

        private void FillStyles()
        {
            StyleRows.Clear();
            foreach (OwnStyle style in settings.OwnStyles.All) StyleRows.Add(new StyleRow { Style = style });
            TextBlock note = Part<TextBlock>("StyleNote");
            if (note.Text.Length == 0) note.Text = StyleRows.Count == 0 ? "No styles of your own yet. Try one of the examples." : StyleRows.Count == 1 ? "1 style" : StyleRows.Count + " styles";
        }

        private void TellStyle(string text, bool undo)
        {
            OwnStyles own = settings.OwnStyles;
            if (own.LastError != null) { text = "Your styles could not be opened or saved: " + own.LastError; own.LastError = null; undo = false; }
            Part<TextBlock>("StyleNote").Text = text;
            Part<Button>("UndoStyle").Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
        }

        private void EditStyle(string current, string name, string text)
        {
            editedStyle = current;
            Part<TextBox>("StyleName").Text = name;
            Part<TextBox>("StyleText").Text = text;
            Part<Button>("SaveStyle").Content = current == null ? "Add style" : "Save";
            Part<Button>("CancelStyle").Visibility = name.Length > 0 || current != null ? Visibility.Visible : Visibility.Collapsed;
            if (name.Length > 0) Part<TextBox>("StyleText").Focus();
        }

        private void SaveStyle()
        {
            OwnStyles own = settings.OwnStyles;
            string name = OwnStyles.Tidy(Part<TextBox>("StyleName").Text), text = Part<TextBox>("StyleText").Text.Trim();
            string problem = name.Length == 0 ? "Give the style a name."
                : text.Length == 0 ? "Write what the AI should do with your text."
                : text.Length > OwnStyles.MaxText ? "The instruction can have up to " + OwnStyles.MaxText.ToString("N0") + " characters. This one has " + text.Length.ToString("N0") + "."
                : (editedStyle == null || !OwnStyles.Same(name, editedStyle)) && own.Has(name) ? "You already have a style called \u201C" + name + "\u201D." : null;
            if (problem != null) { TellStyle(problem, false); return; }
            bool chosen = editedStyle != null && settings.AiStyle == OwnStyle.Prefix + editedStyle, isNew = editedStyle == null;
            if (!own.Save(name, text, editedStyle)) { TellStyle("", false); return; }
            // A new one is most likely wanted for the next text.
            if (chosen || isNew) { settings.AiStyle = OwnStyle.Prefix + name; settings.Save(); }
            TellStyle(isNew ? "Added \u201C" + name + "\u201D. It is chosen the next time you press " + settings.RewriteKey + "." : "Saved \u201C" + name + "\u201D.", false);
            EditStyle(null, "", "");
            FillStyles();
        }

        private void DeleteStyle(OwnStyle style)
        {
            int place = Array.IndexOf(settings.OwnStyles.All, style);
            bool gone = settings.OwnStyles.Remove(style.Name);
            if (gone) { removedStyle = style; removedPlace = place; }
            if (gone && editedStyle == style.Name) EditStyle(null, "", "");
            TellStyle(gone ? "Deleted \u201C" + style.Name + "\u201D." : "", gone);
            FillStyles();
        }

        // ---- Languages ----------------------------------------------------------------------------

        // ---- Local model -------------------------------------------------------------------------

        private int modelPercent = -1;       // While it is being downloaded, also with the window closed.
        private volatile bool stopModel;
        private string modelMessage = "", runtimeMessage = "";

        /// <summary>Tests replace this. Returns null when nothing was chosen.</summary>
        internal Func<Window, string> AskRuntime = delegate(Window owner)
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose llama-server.exe", Filter = "llama.cpp|llama-server.exe;llama.exe" };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        };

        private void BuildModel()
        {
            Part<FrameworkElement>("NavModel").Visibility = predictor == null ? Visibility.Collapsed : Visibility.Visible;
            if (predictor == null) return;
            Part<Button>("RuntimeGet").Click += delegate { OpenPage(Predictor.RuntimePage); };
            Part<Button>("ModelTerms").Click += delegate { OpenPage(Predictor.ModelTerms); };
            Part<Button>("RuntimeChoose").Click += delegate
            {
                string path = AskRuntime(Window);
                if (path == null) return;
                bool good = Llama.IsRuntime(path);
                runtimeMessage = good ? "" : "That is not llama.cpp. Choose the file llama-server.exe.";
                if (good)
                {
                    settings.LlamaPath = path;
                    settings.Save();
                    if (settings.LocalModel) predictor.Apply();
                }
                FillModel();
            };
            Part<Button>("ModelAction").Click += delegate { ActModel(); };
            Part<CheckBox>("UseModel").Click += delegate
            {
                settings.LocalModel = Part<CheckBox>("UseModel").IsChecked == true;
                settings.Save();
                predictor.Apply();
                FillModel();
            };
            FillModel();
        }

        private void FillModel()
        {
            if (predictor == null) return;
            const string Yes = "\uE73E", No = "\uE783";
            string runtime = Llama.FindRuntime(settings.LlamaPath);
            bool model = predictor.HasModel;
            Part<TextBlock>("RuntimeMark").Text = runtime != null ? Yes : No;
            Part<TextBlock>("RuntimeText").Text = runtime != null ? "llama.cpp found" : "llama.cpp not found";
            Part<TextBlock>("RuntimeNote").Text = runtimeMessage.Length > 0 ? runtimeMessage : runtime ??
                "The free program that runs the model. Install it with \u201Cwinget install llama.cpp\u201D, or download the Windows CPU version, unpack it and choose llama-server.exe.";
            Part<Button>("RuntimeGet").Visibility = runtime != null ? Visibility.Collapsed : Visibility.Visible;

            string size = (Predictor.ModelBytes + 500000) / 1000000 + " MB";
            Part<TextBlock>("ModelMark").Text = model ? Yes : No;
            Part<TextBlock>("ModelText").Text = Predictor.ModelName + (model ? " is downloaded" : "");
            Part<TextBlock>("ModelNote").Text = modelMessage.Length > 0 ? modelMessage : modelPercent >= 0 ? "Downloading, " + modelPercent + "%. You can go on typing." :
                model ? size + " on your disk." : "The recommended model. Downloads " + size + " from Hugging Face. By downloading it you accept its terms, see below.";
            Part<Button>("ModelAction").Content = modelPercent >= 0 ? "Stop" : model ? "Remove" : "Download";
            System.Windows.Automation.AutomationProperties.SetName(Part<Button>("ModelAction"), modelPercent >= 0 ? "Stop the download" : model ? "Remove the model" : "Download the model");

            string state = predictor.State;
            CheckBox use = Part<CheckBox>("UseModel");
            use.IsChecked = settings.LocalModel;
            use.IsEnabled = settings.LocalModel || (runtime != null && model);
            Part<TextBlock>("UseModelNote").Text =
                !settings.LocalModel ? (use.IsEnabled ? "Uses about 550 MB of memory while it is on, and only the processor." : "Needs llama.cpp and the model above.") :
                state == Predictor.Ready ? "It is running. Uses about 550 MB of memory." :
                state == Predictor.Starting ? "Starting\u2026" :
                runtime == null || !model ? "Needs llama.cpp and the model above. Until then, suggestions work as before." :
                "It could not start. Your llama.cpp may be too old: get a newer one, or choose another. Suggestions work as before.";
        }

        private void ActModel()
        {
            modelMessage = "";
            if (modelPercent >= 0) stopModel = true;
            else if (predictor.HasModel)
            {
                settings.LocalModel = false;
                settings.Save();
                try { predictor.RemoveModel(); }
                catch (IOException) { modelMessage = "Could not remove it. Try again in a moment."; }
                catch (UnauthorizedAccessException) { modelMessage = "Could not remove it. Try again in a moment."; }
            }
            else
            {
                modelPercent = 0;
                stopModel = false;
                Dispatcher ui = Dispatcher.CurrentDispatcher;
                Action show = delegate { if (Window != null) FillModel(); };
                Thread download = new Thread(delegate()
                {
                    string message = "";
                    try { predictor.Download(delegate(int percent) { ui.BeginInvoke((Action)delegate { if (modelPercent >= 0) modelPercent = percent; show(); }); }, delegate { return stopModel; }); }
                    catch (InvalidDataException error) { message = error.Message; }
                    catch (Exception error)
                    {
                        Log.Error("model download", error);
                        message = "Could not save the model. Check that the disk is not full.";
                    }
                    ui.BeginInvoke((Action)delegate { modelPercent = -1; modelMessage = message; show(); });
                });
                download.IsBackground = true;
                download.Start();
            }
            FillModel();
        }

        private void FillLanguages()
        {
            LanguageRows.Clear();
            foreach (bool installed in new bool[] { true, false })
                foreach (LanguageInfo info in Packs.All)
                {
                    LanguageRow row = new LanguageRow();
                    row.Info = info;
                    row.Installed = info.BuiltIn || packs.Has(info.Code);
                    row.Off = settings.IsLanguageOff(info.Code);
                    row.Pairs = packs.HasPairs(info.Code);
                    LanguageRow running;
                    if (learning.TryGetValue(info.Code, out running)) row = running; // The window was closed meanwhile.
                    if (row.Installed == installed) LanguageRows.Add(row);
                }
        }

        private readonly Dictionary<string, LanguageRow> learning = new Dictionary<string, LanguageRow>();

        /// <summary>Adds or removes the word pairs of a language, or stops adding them.</summary>
        internal void ActPairs(LanguageRow row)
        {
            row.Message = "";
            if (row.Percent >= 0) row.Stop = true;
            else if (row.Pairs)
            {
                try
                {
                    packs.RemovePairs(row.Info.Code);
                    row.Pairs = false;
                    languagesChanged();
                }
                catch (IOException) { row.Message = "Could not remove them. Try again in a moment."; }
                catch (UnauthorizedAccessException) { row.Message = "Could not remove them. Try again in a moment."; }
            }
            else
            {
                row.Percent = 0;
                row.Stop = false;
                learning[row.Info.Code] = row;
                Dispatcher ui = Dispatcher.CurrentDispatcher;
                Thread worker = new Thread(delegate()
                {
                    string message = "";
                    bool done = false;
                    try
                    {
                        int words = packs.DownloadPairs(row.Info, delegate(int percent) { ui.BeginInvoke((Action)delegate { if (row.Percent >= 0) { row.Percent = percent; row.Refresh(); } }); }, delegate { return row.Stop; });
                        done = words > 0;
                        if (done) { languagesChanged(); }
                    }
                    catch (InvalidDataException error) { message = error.Message; }
                    catch (Exception error)
                    {
                        Log.Error("pairs", error);
                        message = "Could not save the next words. Check that the disk is not full.";
                    }
                    ui.BeginInvoke((Action)delegate
                    {
                        row.Percent = -1;
                        row.Pairs = done;
                        row.Message = message;
                        learning.Remove(row.Info.Code);
                        // Removed or switched off while it was running.
                        if (done && !row.Installed) { row.Pairs = false; packs.RemovePairs(row.Info.Code); }
                        row.Refresh();
                    });
                });
                worker.IsBackground = true;
                worker.Priority = ThreadPriority.BelowNormal;
                worker.Start();
            }
            row.Refresh();
        }

        internal void Act(LanguageRow row)
        {
            row.Message = "";
            if (row.Info.BuiltIn)
            {
                row.Off = !row.Off;
                settings.SetLanguageOff(row.Info.Code, row.Off);
                languagesChanged();
            }
            else if (row.Installed)
            {
                try
                {
                    row.Stop = true;
                    packs.Remove(row.Info.Code);
                    row.Installed = row.Pairs = false;
                    languagesChanged();
                }
                catch (IOException) { row.Message = "Could not remove it. Try again in a moment."; }
                catch (UnauthorizedAccessException) { row.Message = "Could not remove it. Try again in a moment."; }
            }
            else if (!row.Busy)
            {
                row.Busy = true;
                Dispatcher ui = Dispatcher.CurrentDispatcher;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string message;
                    bool done = false;
                    try
                    {
                        message = "On, " + packs.Download(row.Info).ToString("N0") + " words";
                        done = true;
                        languagesChanged();
                    }
                    catch (InvalidDataException error) { message = error.Message; }
                    catch (Exception error)
                    {
                        Log.Error("download", error);
                        message = "Could not save the language. Check that the disk is not full.";
                    }
                    ui.BeginInvoke((Action)delegate { row.Busy = false; row.Installed = done; row.Message = message; row.Refresh(); });
                });
            }
            row.Refresh();
        }

        // ---- Shortcuts ----------------------------------------------------------------------------

        private void BuildShortcuts()
        {
            FillShortcuts();
            ItemsControl list = Part<ItemsControl>("Shortcuts");
            list.ItemsSource = ShortcutRows;
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                FrameworkElement button = (FrameworkElement)e.OriginalSource;
                ShortcutRow row = button.DataContext as ShortcutRow;
                if (row != null) Act(row, button.Tag as string);
            }));
            list.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                ShortcutRow row = e.OriginalSource is TextBox ? ((TextBox)e.OriginalSource).DataContext as ShortcutRow : null;
                if (row == null || (e.Key != Key.Enter && e.Key != Key.Escape)) return;
                Act(row, e.Key == Key.Enter ? "save" : "cancel");
                e.Handled = true;
            };
            // A text box of one line would drop everything after the first line.
            DataObject.AddPastingHandler(Part<FrameworkElement>("PageShortcuts"), delegate(object sender, DataObjectPastingEventArgs e)
            {
                string text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if (text != null && text.IndexOfAny(new char[] { '\r', '\n' }) >= 0) e.DataObject = new DataObject(DataFormats.UnicodeText, Shortcuts.OneLine(text));
            });
            foreach (string name in new string[] { "ShortcutName", "ShortcutText" })
            {
                TextBox box = Part<TextBox>(name);
                TextBlock hint = Part<TextBlock>(name + "Hint");
                box.TextChanged += delegate { hint.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; };
                box.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) AddShortcut(); };
            }
            Part<Button>("AddShortcut").Click += delegate { AddShortcut(); };
            Part<Button>("UndoShortcut").Click += delegate
            {
                shortcuts.Save(removedShortcut.Key, removedShortcut.Value);
                TellShortcut("\u201C" + removedShortcut.Key + "\u201D is back.", false);
                FillShortcuts();
            };
        }

        private void FillShortcuts()
        {
            Dictionary<string, string> all = shortcuts.All;
            List<string> names = new List<string>(all.Keys);
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            ShortcutRows.Clear();
            foreach (string name in names)
            {
                ShortcutRow row = new ShortcutRow();
                row.Name = row.DraftName = name;
                row.Text = row.DraftText = all[name];
                ShortcutRows.Add(row);
            }
            TextBlock note = Part<TextBlock>("ShortcutNote");
            if (note.Text.Length == 0) note.Text = names.Count == 0 ? "No shortcuts yet. Try \u201Comw\u201D for \u201Con my way\u201D." : names.Count == 1 ? "1 shortcut" : names.Count + " shortcuts";
        }

        private void TellShortcut(string text, bool undo)
        {
            if (shortcuts.LastError != null) { text = "Your shortcuts could not be opened or saved: " + shortcuts.LastError; shortcuts.LastError = null; undo = false; }
            Part<TextBlock>("ShortcutNote").Text = text;
            Part<Button>("UndoShortcut").Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <param name="current">Name it has now; null for a new one.</param>
        private string Problem(string name, string text, string current)
        {
            if (name.Length < 2) return "Use at least two letters for the short word.";
            if (!PersonalWords.IsWord(name)) return "The short word can only have letters, up to 40, and no spaces or digits.";
            if (text.Length == 0) return "Type the text it stands for.";
            if (text.Length > Shortcuts.MaxText) return "The text can have up to " + Shortcuts.MaxText + " characters. This one has " + text.Length + ".";
            return name != current && shortcuts.All.ContainsKey(name) ? "\u201C" + name + "\u201D is already a shortcut. Edit it in the list." : null;
        }

        private void AddShortcut()
        {
            TextBox name = Part<TextBox>("ShortcutName"), text = Part<TextBox>("ShortcutText");
            string key = Shortcuts.Key(name.Text), value = Shortcuts.OneLine(text.Text), problem = Problem(key, value, null);
            if (problem != null) { TellShortcut(problem, false); return; }
            shortcuts.Save(key, value);
            bool saved = shortcuts.LastError == null;
            TellShortcut("Added \u201C" + key + "\u201D.", false);
            if (saved) { name.Clear(); text.Clear(); }
            FillShortcuts();
            name.Focus();
        }

        internal void Act(ShortcutRow row, string action)
        {
            if (action == "delete")
            {
                removedShortcut = new KeyValuePair<string, string>(row.Name, row.Text);
                shortcuts.Remove(row.Name);
                TellShortcut("Deleted \u201C" + row.Name + "\u201D.", true);
                FillShortcuts();
            }
            else if (action == "save")
            {
                string name = Shortcuts.Key(row.DraftName ?? ""), text = Shortcuts.OneLine(row.DraftText ?? ""), problem = Problem(name, text, row.Name);
                if (problem != null) { TellShortcut(problem, false); return; }
                shortcuts.Save(name, text, row.Name);
                TellShortcut("Saved \u201C" + name + "\u201D.", false);
                FillShortcuts();
            }
            else
            {
                row.Edit = action == "edit";
                row.DraftName = row.Name;
                row.DraftText = row.Text;
                row.Refresh();
            }
        }

        // ---- Words --------------------------------------------------------------------------------

        private void FillWords()
        {
            string filter = Part<TextBox>("NewWord").Text.Trim();
            List<string> words = new List<string>();
            Dictionary<string, int> all = personal.Words;
            foreach (string word in all.Keys) if (word.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0) words.Add(word);
            words.Sort(StringComparer.CurrentCultureIgnoreCase);
            WordRows.Clear();
            foreach (string word in words)
            {
                WordRow row = new WordRow();
                row.Word = row.Draft = word;
                row.Count = all[word];
                WordRows.Add(row);
            }
            List<LearnedTypo> typos = personal.Typos.All();
            int learned = typos.Count;
            typos.RemoveAll(delegate(LearnedTypo t) { return (t.Typed + " " + t.Meant).IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0; });
            typos.Sort(delegate(LearnedTypo a, LearnedTypo b) { return StringComparer.CurrentCultureIgnoreCase.Compare(a.Typed, b.Typed); });
            foreach (LearnedTypo typo in typos)
            {
                WordRow row = new WordRow();
                row.Typo = typo;
                row.Word = row.Draft = typo.Typed;
                row.Count = typo.Count;
                WordRows.Add(row);
            }
            List<string> kept = personal.Kept.All();
            learned += kept.Count;
            kept.RemoveAll(delegate(string word) { return word.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0; });
            kept.Sort(StringComparer.CurrentCultureIgnoreCase);
            foreach (string word in kept)
            {
                WordRow row = new WordRow();
                row.Kept = true;
                row.Word = row.Draft = word;
                WordRows.Add(row);
            }
            TextBlock note = Part<TextBlock>("WordNote");
            if (note.Text.Length == 0 || note.Tag == null)
            {
                note.Tag = null;
                note.Text = all.Count == 0 && learned == 0 ? "No words yet. Add names, slang or anything else you use often."
                    : words.Count == 0 && filter.Length > 0 ? "Not in your words yet. Press Enter to add it."
                    : (words.Count == 1 ? "1 word" : words.Count + " words") + (typos.Count == 0 ? "" : typos.Count == 1 ? ", 1 typo" : ", " + typos.Count + " typos") + (kept.Count == 0 ? "" : ", " + kept.Count + " never fixed by itself");
            }
        }

        private void Tell(string text, bool undo)
        {
            TextBlock note = Part<TextBlock>("WordNote");
            if (personal.LastError != null) { text = "Your words could not be saved: " + personal.LastError; personal.LastError = null; }
            if (personal.Typos.LastError != null) { text = "Your typos could not be saved: " + personal.Typos.LastError; personal.Typos.LastError = null; }
            if (personal.Kept.LastError != null) { text = "Your words could not be saved: " + personal.Kept.LastError; personal.Kept.LastError = null; }
            note.Text = text;
            note.Tag = text.Length > 0 ? "message" : null;
            Part<Button>("Undo").Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string Problem(string word)
        {
            if (word.Length < 2) return "Type at least two letters.";
            return PersonalWords.IsWord(word) ? null : "Use one word of up to 40 letters. Apostrophes are fine; spaces, digits and dashes are not.";
        }

        internal void AddWord()
        {
            TextBox box = Part<TextBox>("NewWord");
            string word = box.Text.Trim().Replace('\u2019', '\''), problem = Problem(word);
            if (problem == null && personal.Words.ContainsKey(word)) problem = "\u201C" + word + "\u201D is already in your words.";
            if (problem != null) { Tell(problem, false); return; }
            personal.Add(word);
            filling = true;
            box.Clear();
            filling = false;
            Tell("Added \u201C" + word + "\u201D.", false);
            FillWords();
            box.Focus();
        }

        internal void Act(WordRow row, string action)
        {
            if (action == "delete")
            {
                removedWord = row.Word;
                removedCount = row.Count;
                removedTypo = null;
                removedKept = row.Kept;
                if (row.Kept) personal.Kept.Remove(row.Word);
                else if (row.Typo == null) personal.Remove(row.Word);
                else
                {
                    removedTypo = personal.Typos.Forget(row.Word);
                    if (removedTypo == null) { FillWords(); return; } // Gone already.
                }
                Tell("Deleted \u201C" + row.Shown + "\u201D.", true);
                FillWords();
            }
            else if (action == "save")
            {
                string word = (row.Draft ?? "").Trim().Replace('\u2019', '\''), problem = Problem(word);
                if (problem == null && word != row.Word && personal.Words.ContainsKey(word)) problem = "\u201C" + word + "\u201D is already in your words.";
                if (problem != null) { Tell(problem, false); return; }
                if (word != row.Word) personal.Rename(row.Word, word);
                Tell("Saved \u201C" + word + "\u201D.", false);
                FillWords();
            }
            else
            {
                row.Edit = action == "edit";
                row.Draft = row.Word;
                row.Refresh();
            }
        }
    }
}
