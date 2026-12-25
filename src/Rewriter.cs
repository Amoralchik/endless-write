using System;
using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Endless
{
    /// <summary>The window that rewrites a piece of text with AI: choose a style and tone, look at the result, replace.</summary>
    internal sealed class Rewriter
    {
        private readonly Settings settings;
        private readonly Action openSettings, openStyles;
        private readonly object gate = new object();
        private Dispatcher dispatcher;
        private Ai running;
        private Passage passage;
        private Action mainAction;
        private bool tried;                  // Something was already sent, so other choices may be sent at once too.
        private bool settled;                // The text needs no more care when the window closes.

        internal Window Window;

        internal Rewriter(Settings settings, Action openSettings, Action openStyles)
        {
            this.settings = settings;
            this.openSettings = openSettings;
            this.openStyles = openStyles;
        }

        /// <summary>Safe from any thread.</summary>
        internal void Start()
        {
            lock (gate) if (dispatcher == null) dispatcher = Ui.Thread("Rewriter");
            dispatcher.BeginInvoke((Action)delegate
            {
                if (Window != null) { Window.Activate(); return; }
                // Leave the text alone when there is nowhere to send it yet.
                Passage taken = new Ai(settings).Missing != null ? Passage.Nothing() : Passage.Take(settings, settings.RewriteKey);
                if (taken == null) return;
                Ai.Prepare(settings);
                Build(taken);
                Window.Show();
                Window.Activate();
                Native.SetForegroundWindow(new WindowInteropHelper(Window).Handle);
                Part<Button>("Main").Focus();
            });
        }

        private T Part<T>(string name) where T : class { return Window.FindName(name) as T; }

        /// <summary>Creates the window without showing it.</summary>
        internal void Build(Passage taken)
        {
            passage = taken;
            tried = settled = false;
            Window = Ui.Load("Rewriter.xaml");
            Window.SourceInitialized += delegate { Ui.Place(Window, passage.Near); };
            Window.SizeChanged += delegate { Ui.Place(Window, passage.Near); };
            Window.Closing += delegate { Stop(); };
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Window.Closed += delegate
            {
                Window = null;
                // Closed with Alt+F4: the text must not stay selected. Later, because this window is only just going away.
                if (!settled && taken.Whole) ui.BeginInvoke((Action)taken.Leave);
            };
            Part<Button>("Main").Click += delegate { mainAction(); };
            Part<Button>("Close").Click += delegate { Dismiss(); };
            Part<Button>("Again").Click += delegate { Run(); };
            Part<Button>("Copy").Click += delegate
            {
                Part<TextBlock>("Note").Text = Passage.Put(Part<TextBox>("Draft").Text, false) ? "Copied." : "Could not copy. Another program is using the clipboard.";
            };
            AddOwnStyles();
            Choose("Styles", settings.AiStyle, delegate(string choice) { settings.AiStyle = choice; });
            Choose("Tones", settings.AiTone, delegate(string choice) { settings.AiTone = choice; });

            string missing = new Ai(settings).Missing;
            if (passage.Problem != null) ShowMessage(passage.Problem, "OK", Dismiss);
            else if (missing != null) ShowMessage("AI rewriting is not set up yet. " + missing, "Open settings", delegate { Window.Close(); openSettings(); });
            else
            {
                ShowOriginal("This will be sent to " + new Ai(settings).Destination + ".");
                new Ai(settings).Warm();
            }
        }

        /// <summary>The user's own styles come after the built-in ones, and a button to make more at the end.</summary>
        private void AddOwnStyles()
        {
            WrapPanel panel = Part<WrapPanel>("Styles");
            settings.OwnStyles.Reload();
            foreach (OwnStyle style in settings.OwnStyles.All)
            {
                RadioButton button = new RadioButton();
                button.Style = (Style)Window.FindResource("Key");
                button.GroupName = "Style";
                button.Tag = style.Id;
                TextBlock name = new TextBlock(); // As plain text, an underscore would disappear.
                name.Text = style.Name;
                button.Content = name;
                System.Windows.Automation.AutomationProperties.SetName(button, style.Name);
                button.ToolTip = style.Text.Length > 200 ? style.Text.Substring(0, 200) + "\u2026" : style.Text;
                panel.Children.Insert(panel.Children.Count - 1, button);
            }
            Part<Button>("NewStyle").Click += delegate { Dismiss(); openStyles(); };
        }

        private void Choose(string panel, string selected, Action<string> change)
        {
            RadioButton first = null;
            bool found = false;
            foreach (RadioButton button in System.Linq.Enumerable.OfType<RadioButton>(Part<WrapPanel>(panel).Children))
            {
                string choice = (string)button.Tag;
                if (first == null) first = button;
                if (choice == selected) { button.IsChecked = true; found = true; }
                button.Checked += delegate
                {
                    change(choice);
                    settings.Save();
                    if (tried) Run();
                };
            }
            if (!found) first.IsChecked = true;
        }

        // ---- What the window shows ------------------------------------------------------------------

        private void Show(string caption, string text, string note, string main, Action action, bool done)
        {
            Part<TextBlock>("Caption").Text = caption;
            TextBox draft = Part<TextBox>("Draft");
            draft.Text = text;
            draft.IsReadOnly = !done;
            Part<TextBlock>("Note").Text = note;
            Part<Button>("Main").Content = main;
            Part<Button>("Main").IsEnabled = action != null;
            mainAction = action;
            Part<FrameworkElement>("Busy").Visibility = action == null && SystemParameters.ClientAreaAnimation ? Visibility.Visible : Visibility.Hidden;
            Part<Button>("Again").Visibility = Part<Button>("Copy").Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowMessage(string message, string main, Action action)
        {
            Show("", "", message, main, action, false);
            Part<FrameworkElement>("Choices").Visibility = Visibility.Collapsed;
            Part<TextBlock>("Note").Foreground = Window.Foreground;
            if (main == "OK") Part<Button>("Close").Visibility = Visibility.Collapsed;
        }

        private void ShowOriginal(string note)
        {
            Show(passage.Whole ? "Your text" : "Selected text", passage.Text.Trim(), note, "Rewrite", Run, false);
        }

        // ---- Rewriting ------------------------------------------------------------------------------

        private void Stop()
        {
            Ai old = running;
            running = null;
            if (old != null) old.Cancel();
        }

        private void Run()
        {
            Stop();
            tried = true;
            Ai ai = running = new Ai(settings);
            string text = passage.Text, style = settings.AiStyle, tone = settings.AiTone;
            Show("Rewritten", "", "Waiting for " + ai.Destination + "\u2026", "Replace", null, false);
            // Some models think for a long time, and a window where nothing moves looks broken.
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate
            {
                if (running != ai) { timer.Stop(); return; }
                bool slow = ai.Known != null && ai.Known.AlwaysThinks;
                Part<TextBlock>("Note").Text = (Part<TextBox>("Draft").Text.Length > 0 ? "Writing\u2026 " : "Waiting for " + ai.Destination + "\u2026 ") + (int)clock.Elapsed.TotalSeconds + " s"
                    + (slow && clock.Elapsed.TotalSeconds > 5 ? ". This model always thinks first. Settings, AI rewriting has quicker ones." : "");
            };
            timer.Start();
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null, problem = null;
                try
                {
                    result = ai.Rewrite(text, style, tone, delegate(string sofar)
                    {
                        ui.BeginInvoke((Action)delegate { if (running == ai) { Part<TextBox>("Draft").Text = sofar; Part<TextBox>("Draft").ScrollToEnd(); } });
                    });
                }
                catch (AiException error) { problem = error.Message; }
                catch (OperationCanceledException) { return; }
                catch (Exception error) { Log.Error("rewrite", error); problem = "Something went wrong. Try again."; }
                ui.BeginInvoke((Action)delegate
                {
                    if (running != ai) return;
                    running = null;
                    if (problem != null) { ShowOriginal(problem); return; }
                    Show("Rewritten", result, result == text.Trim().Replace("\r\n", "\n") ? "Nothing needed changing." : "You can edit it before replacing.", "Replace", Replace, true);
                    Part<Button>("Main").Focus();
                });
            });
        }

        private void Replace()
        {
            string fresh = Ai.Fit(passage.Text, Part<TextBox>("Draft").Text);
            Window.Hide();
            if (passage.Replace(fresh)) { settled = true; Window.Close(); return; }
            Passage.Put(fresh, false);
            Window.Show();
            Window.Activate();
            Part<TextBlock>("Note").Text = "Your text changed or could not be reached, so nothing was replaced. The new text is copied: paste it with Ctrl+V.";
        }

        private void Dismiss()
        {
            Passage left = passage;
            settled = true;
            Window.Close();
            left.Leave();
        }
    }
}
