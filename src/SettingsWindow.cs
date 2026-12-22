using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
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
        public string Action { get { return Busy ? "Downloading\u2026" : !Installed ? "Download" : !Info.BuiltIn ? "Remove" : Off ? "Turn on" : "Turn off"; } }
        public string ActionName { get { return Action + " " + Info.Name; } }
        public bool Ready { get { return !Busy; } }
        public string Status { get { return Message.Length > 0 ? Message : !Installed ? "" : Off ? "Off" : "On"; } }
        public bool HasStatus { get { return Status.Length > 0; } }
    }

    public sealed class WordRow : Row
    {
        internal int Count;
        internal bool Edit;
        public string Word { get; internal set; }
        public string Draft { get; set; }
        public string Used { get { return Count > 1 ? "used " + Count + " times" : ""; } }
        public bool Viewing { get { return !Edit; } }
        public bool Editing { get { return Edit; } }
        public string EditName { get { return "Edit " + Word; } }
        public string DeleteName { get { return "Delete " + Word; } }
    }

    /// <summary>Settings, languages and personal words. Lives on its own thread so it can never slow typing down.</summary>
    internal sealed class SettingsWindow
    {
        private readonly Settings settings;
        private readonly PersonalWords personal;
        private readonly Packs packs;
        private readonly Action languagesChanged;
        private readonly object gate = new object();
        private Dispatcher dispatcher;

        internal Window Window;
        internal readonly ObservableCollection<LanguageRow> LanguageRows = new ObservableCollection<LanguageRow>();
        internal readonly ObservableCollection<WordRow> WordRows = new ObservableCollection<WordRow>();
        private string removedWord;
        private int removedCount;
        private bool filling;

        internal SettingsWindow(Settings settings, PersonalWords personal, Packs packs, Action languagesChanged)
        {
            this.settings = settings;
            this.personal = personal;
            this.packs = packs;
            this.languagesChanged = languagesChanged;
        }

        /// <summary>Safe from any thread.</summary>
        internal void Open()
        {
            lock (gate)
            {
                if (dispatcher == null)
                {
                    using (ManualResetEvent ready = new ManualResetEvent(false))
                    {
                        Thread thread = new Thread(delegate()
                        {
                            dispatcher = Dispatcher.CurrentDispatcher;
                            dispatcher.UnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e) { Log.Error("settings window", e.Exception); e.Handled = true; };
                            ready.Set();
                            Dispatcher.Run();
                        });
                        thread.SetApartmentState(ApartmentState.STA);
                        thread.IsBackground = true;
                        thread.Name = "Settings";
                        thread.Start();
                        ready.WaitOne();
                    }
                }
            }
            dispatcher.BeginInvoke((Action)delegate
            {
                if (Window == null)
                {
                    Build();
                    Window.Closed += delegate { Window = null; };
                    Window.Show();
                }
                if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
                Window.Activate();
            });
        }

        private T Part<T>(string name) where T : class { return Window.FindName(name) as T; }

        /// <summary>Creates the window without showing it.</summary>
        internal void Build()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("SettingsWindow.xaml")) Window = (Window)XamlReader.Load(xaml);
            Paint(Theme.Current());
            using (System.Drawing.Icon icon = App.MakeIcon(true))
                Window.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

            string[] pages = new string[] { "Typing", "Languages", "Words" };
            foreach (string page in pages)
            {
                string mine = page;
                Part<RadioButton>("Nav" + page).Checked += delegate
                {
                    foreach (string other in pages) Part<FrameworkElement>("Page" + other).Visibility = other == mine ? Visibility.Visible : Visibility.Collapsed;
                    if (mine == "Words") { personal.Reload(); FillWords(); }
                };
            }

            foreach (RadioButton key in Part<WrapPanel>("Keys").Children)
            {
                string choice = (string)key.Tag;
                key.IsChecked = choice == settings.Accept;
                key.Checked += delegate { settings.Accept = choice; settings.Save(); ExplainKey(); };
            }
            ExplainKey();
            Switch("AutoCorrect", settings.AutoCorrect, delegate(bool on) { settings.AutoCorrect = on; settings.Save(); });
            Switch("Arrows", settings.ArrowsChoose, delegate(bool on) { settings.ArrowsChoose = on; settings.Save(); });
            Switch("AddSpace", settings.AddSpace, delegate(bool on) { settings.AddSpace = on; settings.Save(); });
            Switch("Punctuate", settings.Punctuate, delegate(bool on) { settings.Punctuate = on; settings.Save(); });
            Switch("Startup", App.StartsWithWindows, delegate(bool on) { App.StartsWithWindows = on; });

            FillLanguages();
            Part<ItemsControl>("Languages").ItemsSource = LanguageRows;
            Part<ItemsControl>("Languages").AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                LanguageRow row = ((FrameworkElement)e.OriginalSource).DataContext as LanguageRow;
                if (row != null) Act(row);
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
                personal.Restore(removedWord, removedCount);
                Tell("\u201C" + removedWord + "\u201D is back.", false);
                FillWords();
            };
        }

        internal void Paint(Theme theme)
        {
            bool dark = theme.Back.GetBrightness() < 0.5f;
            Brush(dark ? "#1F2023" : "#FFFFFF", "Back");
            Brush(dark ? "#292A2E" : "#F3F4F6", "Side");
            Brush(dark ? "#303136" : "#F7F8F9", "Field");
            Brush(dark ? "#45474D" : "#D3D6DB", "Line");
            Brush(dark ? "#1AFFFFFF" : "#12000000", "Hover");
            Set("Text", theme.Text); Set("Muted", theme.Muted); Set("Accent", theme.Accent); Set("OnAccent", theme.OnAccent);
        }

        private void Brush(string color, string name) { Window.Resources[name] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
        private void Set(string name, System.Drawing.Color c) { Window.Resources[name] = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)); }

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

        // ---- Languages ----------------------------------------------------------------------------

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
                    if (row.Installed == installed) LanguageRows.Add(row);
                }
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
                    packs.Remove(row.Info.Code);
                    row.Installed = false;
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
            TextBlock note = Part<TextBlock>("WordNote");
            if (note.Text.Length == 0 || note.Tag == null)
            {
                note.Tag = null;
                note.Text = all.Count == 0 ? "No words yet. Add names, slang or anything else you use often."
                    : words.Count == 0 ? "Not in your words yet. Press Enter to add it." : words.Count == 1 ? "1 word" : words.Count + " words";
            }
        }

        private void Tell(string text, bool undo)
        {
            TextBlock note = Part<TextBlock>("WordNote");
            if (personal.LastError != null) { text = "Your words could not be saved: " + personal.LastError; personal.LastError = null; }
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
                personal.Remove(row.Word);
                Tell("Deleted \u201C" + row.Word + "\u201D.", true);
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
