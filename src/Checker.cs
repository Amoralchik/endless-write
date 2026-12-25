using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Endless
{
    /// <summary>The window that shows a whole message with its mistakes, and puts the corrected one in its place. Works offline.</summary>
    internal sealed class Checker
    {
        /// <summary>Looks for mistakes in the background: gets the text, the layout in use, and where to send the answer.</summary>
        internal delegate void Search(string text, IntPtr layout, Action<List<Flaw>> answer);

        private readonly Settings settings;
        private readonly PersonalWords personal;
        private readonly Search search;
        private readonly object gate = new object();
        private Dispatcher dispatcher;
        private Passage passage;
        private List<Flaw> flaws;
        private readonly List<Hyperlink> links = new List<Hyperlink>();
        private Action mainAction;
        private bool settled;                // The text needs no more care when the window closes.

        internal Window Window;
        internal ContextMenu Menu;           // The choices for one mistake, while they are open.

        internal Checker(Settings settings, PersonalWords personal, Search search)
        {
            this.settings = settings;
            this.personal = personal;
            this.search = search;
        }

        /// <summary>Safe from any thread.</summary>
        internal void Start()
        {
            lock (gate) if (dispatcher == null) dispatcher = Ui.Thread("Checker");
            dispatcher.BeginInvoke((Action)delegate
            {
                if (Window != null) { Window.Activate(); return; }
                IntPtr layout = Keyboard.CurrentLayout();
                Passage taken = Passage.Take(settings, settings.CheckKey);
                if (taken == null) return;
                Build(taken, layout);
                Window.Show();
                Window.Activate();
                Native.SetForegroundWindow(new WindowInteropHelper(Window).Handle);
                Part<Button>("Main").Focus();
            });
        }

        private T Part<T>(string name) where T : class { return Window.FindName(name) as T; }

        /// <summary>Creates the window without showing it.</summary>
        internal void Build(Passage taken, IntPtr layout)
        {
            passage = taken;
            flaws = null;
            settled = false;
            Window window = Window = Ui.Load("Checker.xaml");
            Window.SourceInitialized += delegate { Ui.Place(Window, passage.Near); };
            Window.SizeChanged += delegate { Ui.Place(Window, passage.Near); };
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Window.Closed += delegate
            {
                Window = null;
                // Closed with Alt+F4: the text must not stay selected. Later, because this window is only just going away.
                if (!settled && taken.Whole) ui.BeginInvoke((Action)taken.Leave);
            };
            Part<Button>("Main").Click += delegate { mainAction(); };
            Part<Button>("Close").Click += delegate { Dismiss(); };
            Part<Button>("Copy").Click += delegate
            {
                Part<TextBlock>("Note").Text = Passage.Put(Proofreader.Apply(passage.Text, flaws).Trim(), false) ? "Copied." : "Could not copy. Another program is using the clipboard.";
            };
            if (passage.Problem != null) { ShowMessage(passage.Problem); return; }

            Part<TextBlock>("Caption").Text = passage.Whole ? "Your text" : "Selected text";
            Part<TextBlock>("Message").Text = passage.Text.Trim();
            Show("Looking for mistakes\u2026", "Fix", null);
            search(passage.Text, layout, delegate(List<Flaw> found)
            {
                ui.BeginInvoke((Action)delegate
                {
                    if (Window != window) return; // Closed in the meantime.
                    if (found == null) { ShowMessage("The word lists could not be loaded, so the text was not checked."); return; }
                    flaws = found;
                    Refresh();
                    Part<Button>("Main").Focus();
                });
            });
        }

        // ---- What the window shows ------------------------------------------------------------------

        private void Show(string note, string main, Action action)
        {
            Part<TextBlock>("Note").Text = note;
            Part<Button>("Main").Content = main;
            Part<Button>("Main").IsEnabled = action != null;
            mainAction = action;
        }

        private void ShowMessage(string message)
        {
            Show(message, "OK", Dismiss);
            Part<FrameworkElement>("Content").Visibility = Part<Button>("Close").Visibility = Part<Button>("Copy").Visibility = Visibility.Collapsed;
            Part<TextBlock>("Note").Foreground = Window.Foreground;
        }

        private void Refresh()
        {
            Draw();
            int fixes = 0;
            foreach (Flaw flaw in flaws) if (flaw.Chosen >= 0) fixes++;
            int open = flaws.Count - fixes;
            Part<Button>("Copy").Visibility = fixes > 0 ? Visibility.Visible : Visibility.Collapsed;
            // Without anything to change, Enter only goes back to the text.
            if (flaws.Count == 0) Show("No mistakes found.", "Close", Dismiss);
            else if (fixes == 0) Show("Nothing here is certain. Click an underlined word to choose a fix.", "Close", Dismiss);
            else Show(open == 0 ? "Click a change to choose something else, or to keep your own."
                : (open == 1 ? "1 more place is" : open + " more places are") + " only underlined, because it may be right. Click it to choose.".Replace("it may be right. Click it", open == 1 ? "it may be right. Click it" : "they may be right. Click one"),
                fixes == 1 ? "Fix 1 mistake" : "Fix " + fixes + " mistakes", Replace);
            Part<Button>("Close").Visibility = fixes > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Draw()
        {
            TextBlock message = Part<TextBlock>("Message");
            message.Inlines.Clear();
            links.Clear();
            string text = passage.Text.TrimEnd();
            int at = text.Length - text.TrimStart().Length;
            foreach (Flaw flaw in flaws)
            {
                if (flaw.Start > at) message.Inlines.Add(new Run(text.Substring(at, flaw.Start - at)));
                at = flaw.End;
                Flaw mine = flaw;
                Hyperlink link = new Hyperlink();
                link.Style = (Style)Window.FindResource(flaw.Chosen < 0 ? "Doubt" : "Change");
                if (flaw.Chosen < 0) link.Inlines.Add(new Run(flaw.Old.Length > 0 ? flaw.Old : "\u2038"));
                else
                {
                    if (flaw.Old.Length > 0)
                    {
                        Run old = new Run(flaw.Old);
                        old.Style = (Style)Window.FindResource("Gone");
                        link.Inlines.Add(old);
                        link.Inlines.Add(new Run(" "));
                    }
                    link.Inlines.Add(new Run(flaw.Fresh));
                }
                AutomationProperties.SetName(link, Describe(flaw));
                link.ToolTip = Reason(flaw);
                link.Click += delegate { Choose(mine, link); };
                links.Add(link);
                message.Inlines.Add(link);
            }
            if (at < text.Length) message.Inlines.Add(new Run(text.Substring(at)));
        }

        private static string Reason(Flaw flaw)
        {
            switch (flaw.Kind)
            {
                case FlawKind.Layout: return "Typed on the wrong keyboard layout";
                case FlawKind.MixedUp: return "A real word, but probably not the one you meant";
                case FlawKind.Comma: return flaw.Chosen < 0 ? "A comma may be missing here" : "A comma was missing here";
                default: return flaw.Chosen < 0 ? "Not a word this app knows" : "Misspelled";
            }
        }

        private static string Describe(Flaw flaw)
        {
            if (flaw.Kind == FlawKind.Comma) return Reason(flaw);
            return flaw.Chosen < 0 ? flaw.Old + ", maybe a mistake" : flaw.Old + ", becomes " + flaw.Fresh;
        }

        // ---- Choosing -------------------------------------------------------------------------------

        private void Choose(Flaw flaw, Hyperlink link)
        {
            ContextMenu menu = Menu = new ContextMenu();
            // A menu is a window of its own and does not see the styles and colours of ours.
            menu.Resources.MergedDictionaries.Add(Window.Resources);
            for (int i = 0; i < flaw.Choices.Length; i++)
            {
                int choice = i;
                Add(menu, flaw.Kind == FlawKind.Comma ? "Add a comma" : flaw.Choices[i], flaw.Chosen == i, delegate { flaw.Chosen = choice; });
            }
            if (flaw.Choices.Length > 0) menu.Items.Add(new Separator());
            Add(menu, flaw.Kind == FlawKind.Comma ? "No comma" : "Keep \u201C" + flaw.Old + "\u201D", flaw.Chosen < 0, delegate { flaw.Chosen = -1; });
            if (flaw.Kind == FlawKind.Spelling && PersonalWords.IsWord(flaw.Old.Replace('\u2019', '\'')))
                Add(menu, "Add \u201C" + flaw.Old + "\u201D to my words", false, delegate
                {
                    personal.Add(flaw.Old.Replace('\u2019', '\''));
                    flaws.RemoveAll(delegate(Flaw other) { return other.Kind == FlawKind.Spelling && other.Old == flaw.Old; });
                });
            Rect place = link.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            menu.PlacementTarget = Part<TextBlock>("Message");
            menu.Placement = PlacementMode.Bottom;
            menu.PlacementRectangle = place;
            menu.IsOpen = true;
        }

        private void Add(ContextMenu menu, string text, bool chosen, Action action)
        {
            MenuItem item = new MenuItem();
            TextBlock header = new TextBlock(); // As plain text, an underscore would disappear.
            header.Text = text;
            item.Header = header;
            AutomationProperties.SetName(item, text);
            item.IsChecked = chosen;
            item.Click += delegate
            {
                int place = links.FindIndex(delegate(Hyperlink l) { return l.IsKeyboardFocusWithin; });
                action();
                Refresh();
                // Enter should fix the text next, unless somebody walks through it with the keyboard.
                if (place >= 0 && place < links.Count) links[place].Focus(); else Part<Button>("Main").Focus();
            };
            menu.Items.Add(item);
        }

        internal IList<Hyperlink> Links { get { return links; } }

        // ---- Leaving --------------------------------------------------------------------------------

        private void Replace()
        {
            string fresh = Proofreader.Apply(passage.Text, flaws);
            Window.Hide();
            if (passage.Replace(fresh))
            {
                Learn();
                settled = true;
                Window.Close();
                return;
            }
            Passage.Put(fresh, false);
            Window.Show();
            Window.Activate();
            Part<TextBlock>("Note").Text = "Your text changed or could not be reached, so nothing was replaced. The corrected text is copied: paste it with Ctrl+V.";
        }

        /// <summary>The user saw these fixes and wanted them, so they count like words taken from the strip.</summary>
        private void Learn()
        {
            foreach (Flaw flaw in flaws)
                if (flaw.Chosen >= 0 && flaw.Kind == FlawKind.Spelling) personal.Typos.Learn(flaw.Old, flaw.Meant[flaw.Chosen], true);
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
