using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Endless
{
    /// <summary>One model in the long list. Everything is read from the model, so Refresh is enough after a change.</summary>
    public sealed class PickRow : Row
    {
        internal LocalModel Model;
        internal ModelPicker Picker;
        /// <summary>The title of a group, on its first row.</summary>
        public string Head { get; internal set; }
        public bool HasHead { get { return Head != null; } }
        public string Name { get { return Model.Title; } }
        public string About { get { return ModelPicker.About(Model); } }
        public string Meta { get { return ModelPicker.Meta(Model); } }
        public bool HasMeta { get { return Meta.Length > 0; } }
        public bool InUse { get { return Picker.InUse(Model); } }
        public bool CanUse { get { return Model.Download == null && !InUse; } }
        public bool CanGet { get { return Model.Download != null && Model.Percent < 0; } }
        public bool Loading { get { return Model.Percent >= 0; } }
        public string Size { get { return LocalModels.Bytes(Model.Size); } }
        public string Progress { get { return "Stop, " + Model.Percent + "%"; } }
        public bool CanDelete { get { return Model.Own; } }
        public bool HasPage { get { return Model.Facts != null; } }
        public string UseName { get { return "Use " + Name; } }
        public string GetName { get { return "Download " + Name + ", " + Size; } }
        public string StopName { get { return "Stop downloading " + Name; } }
        public string DeleteName { get { return "Delete " + Name; } }
        public string PageName { get { return "Details of " + Name; } }
    }

    /// <summary>
    /// The panel over the settings that compares models and lists all of them, for suggestions and for rewriting.
    /// Outlives the window, because downloads go on when it is closed.
    /// </summary>
    internal sealed class ModelPicker
    {
        private readonly SettingsWindow owner;
        private readonly Settings settings;
        private readonly Predictor predictor;    // Null in most tests: then there is only rewriting.
        private readonly string folder;
        private readonly Action changed;

        private bool small, looking, filling;
        private int round;                       // Answers of an older look around are dropped.
        private List<LocalModel> found = new List<LocalModel>();
        private readonly Dictionary<LocalModel, Button> stops = new Dictionary<LocalModel, Button>();
        private readonly string[] messages = new string[] { "", "" };
        private IInputElement before;

        internal List<PickRow> Rows = new List<PickRow>();
        /// <summary>The models that are compared, from left to right.</summary>
        internal List<LocalModel> Compared = new List<LocalModel>();

        /// <param name="changed">Called when another model was chosen, or a download went on.</param>
        internal ModelPicker(SettingsWindow owner, Settings settings, Predictor predictor, string folder, Action changed)
        {
            this.owner = owner;
            this.settings = settings;
            this.predictor = predictor;
            this.folder = folder;
            this.changed = changed;
        }

        private T Part<T>(string name) where T : class { return owner.Window.FindName(name) as T; }

        internal void Build()
        {
            Part<Border>("PickerShade").MouseLeftButtonDown += delegate { Close(); };
            foreach (string name in new string[] { "PickerClose", "PickerCloseAll" }) Part<Button>(name).Click += delegate { Close(); };
            Part<FrameworkElement>("Picker").KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
            ComboBox job = Part<ComboBox>("PickerJob");
            job.IsEnabled = predictor != null;
            job.SelectionChanged += delegate { if (!filling) { small = job.SelectedIndex == 0; Look(); ShowTable(); } };
            Part<Button>("PickerFind").Click += delegate { ShowAll(); };
            Part<Button>("PickerMore").Click += delegate { ShowAll(); };
            Part<Button>("PickerBack").Click += delegate { ShowTable(); Part<Button>("PickerMore").Focus(); };
            Part<Button>("PickerFile").Click += delegate { AddFile(); };
            TextBox search = Part<TextBox>("PickerSearch");
            search.TextChanged += delegate
            {
                Part<TextBlock>("PickerSearchHint").Visibility = search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
                if (!filling) FillList();
            };
            Part<ItemsControl>("PickerList").AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                FrameworkElement button = (FrameworkElement)e.OriginalSource;
                PickRow row = button.DataContext as PickRow;
                if (row != null) Act(row.Model, (string)button.Tag);
            }));
        }

        private bool IsOpen { get { return owner.Window != null && Part<FrameworkElement>("Picker").Visibility == Visibility.Visible; } }
        private bool ListOpen { get { return Part<FrameworkElement>("PickerAll").Visibility == Visibility.Visible; } }

        /// <param name="suggestions">For suggestions, otherwise for rewriting.</param>
        internal void Open(bool suggestions, bool list = false)
        {
            small = suggestions && predictor != null;
            messages[small ? 1 : 0] = "";
            filling = true;
            Part<ComboBox>("PickerJob").SelectedIndex = small ? 0 : 1;
            Part<TextBox>("PickerSearch").Text = "";
            filling = false;
            before = System.Windows.Input.Keyboard.FocusedElement;
            Part<FrameworkElement>("Picker").Visibility = Visibility.Visible;
            Look();
            if (list) ShowAll();
            else { ShowTable(); Part<Button>("PickerMore").Focus(); }
        }

        internal void Close()
        {
            Part<FrameworkElement>("Picker").Visibility = Visibility.Collapsed;
            if (before != null) before.Focus();
            before = null;
            changed();
        }

        // ---- What there is ----------------------------------------------------------------------------

        private LocalModel[] Offers { get { return folder == null ? new LocalModel[0] : small ? LocalModels.SmallOffers : LocalModels.Offers; } }

        /// <summary>What the pages say about the last action, or about a download.</summary>
        internal string Message(bool suggestions)
        {
            if (messages[suggestions ? 1 : 0].Length > 0) return messages[suggestions ? 1 : 0];
            foreach (LocalModel offer in suggestions ? LocalModels.SmallOffers : LocalModels.Offers)
                if (offer.Percent >= 0) return "Downloading " + offer.Name + ", " + offer.Percent + "%. You can go on typing.";
            return "";
        }

        internal void Forget(bool suggestions) { messages[suggestions ? 1 : 0] = ""; }

        /// <summary>The chosen model, whether it runs or not. Null when there is none.</summary>
        internal LocalModel Chosen(bool suggestions)
        {
            string file = suggestions ? (predictor != null && predictor.HasModel ? predictor.ModelPath : "") : settings.AiFile;
            if (file.Length > 0)
            {
                long size = 0;
                try { size = new FileInfo(file).Length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                bool own = Owns(file);
                return new LocalModel { Name = System.IO.Path.GetFileNameWithoutExtension(file), File = file, Size = size, Small = suggestions, Own = own, Source = own ? "Downloaded here" : "Model file" };
            }
            string name = suggestions ? "" : settings.AiModel(AiService.Local);
            return name.Length == 0 ? null : new LocalModel { Name = name, Address = settings.AiAddress, Source = "Another program" };
        }

        /// <summary>Whether the file is in the folder for downloaded models. Only those may be deleted.</summary>
        internal bool Owns(string file)
        {
            if (folder == null || String.IsNullOrEmpty(file)) return false;
            try { return System.IO.Path.GetFullPath(file).StartsWith(System.IO.Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (IOException) { return false; }
        }

        private static bool Same(LocalModel a, LocalModel b)
        {
            if (a == null || b == null) return false;
            if (a.File != null && b.File != null && a.Download == null && b.Download == null) return String.Equals(a.File, b.File, StringComparison.OrdinalIgnoreCase);
            return a.File == null && b.File == null && a.Name == b.Name && LocalModels.Plain(a.Address) == LocalModels.Plain(b.Address);
        }

        internal bool InUse(LocalModel model) { return (!model.Small || settings.LocalModel) && Same(model, Chosen(model.Small)); }

        /// <summary>The copy of an offer that is on the disk already, or the offer itself.</summary>
        private LocalModel Here(LocalModel offer)
        {
            LocalModel there = found.Find(delegate(LocalModel model) { return model.File != null && System.IO.Path.GetFileName(model.File).Equals(offer.File, StringComparison.OrdinalIgnoreCase); });
            if (there != null) return there;
            string path = System.IO.Path.Combine(folder, offer.File);
            return !File.Exists(path) ? offer : new LocalModel { Name = System.IO.Path.GetFileNameWithoutExtension(path), File = path, Size = offer.Size, Small = small, Own = true, Source = "Downloaded here" };
        }

        /// <summary>Asks the programs that run and looks through the folders, in the background.</summary>
        private void Look()
        {
            int mine = ++round;
            bool suggestions = small;
            string other = settings.AiOther, used = settings.AiAddress, file = suggestions ? settings.SuggestFile : settings.AiFile, own = folder ?? "";
            found = new List<LocalModel>();
            looking = true;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<LocalModel> all = new List<LocalModel>();
                try
                {
                    if (!suggestions) all.AddRange(LocalModels.Running(other, used));
                    all.AddRange(LocalModels.Installed(own, file, suggestions));
                }
                catch (Exception error) { Log.Error("models", error); }
                ui.BeginInvoke((Action)delegate
                {
                    if (mine != round) return;
                    looking = false;
                    found = all;
                    Update();
                });
            });
        }

        // ---- In words -----------------------------------------------------------------------------------

        internal static string About(LocalModel model)
        {
            LocalModel facts = model.Facts;
            return facts != null ? facts.About : model.File != null ? model.Name + ".gguf" : "Runs in " + model.Source;
        }

        private static string Spoken(LocalModel facts) { return facts == null || facts.Languages == 0 ? "" : facts.Languages == 1 ? "English" : facts.Languages + " languages"; }

        internal static string Meta(LocalModel model)
        {
            List<string> parts = new List<string>();
            LocalModel facts = model.Facts;
            if (facts != null) { parts.Add(facts.Maker); parts.Add(Spoken(facts)); }
            if (model.Size > 0) parts.Add(LocalModels.Bytes(model.Size));
            if (facts != null) parts.Add(facts.Licence);
            if (model.Download == null && model.File != null) parts.Add(model.Source);
            return String.Join(" \u00B7 ", parts.ToArray());
        }

        /// <summary>For estimates, which should not look exact.</summary>
        internal static string Roughly(long bytes) { return LocalModels.Bytes(bytes >= 1000000000 ? bytes : (bytes + 25000000) / 50000000 * 50000000); }

        private static string Fits(long need)
        {
            long all = LocalModels.InstalledMemory();
            return need == 0 || all == 0 ? null : need <= all / 2 ? "Yes" : need <= all * 0.8 ? "Only just" : "Too big";
        }

        // ---- Comparing ----------------------------------------------------------------------------------

        private void ShowTable()
        {
            Part<FrameworkElement>("PickerAll").Visibility = Visibility.Collapsed;
            Part<FrameworkElement>("PickerCompare").Visibility = Visibility.Visible;
            Part<FrameworkElement>("PickerPanel").VerticalAlignment = VerticalAlignment.Center;
            FillTable();
        }

        private void FillTable()
        {
            LocalModel chosen = Chosen(small);
            Compared = new List<LocalModel>();
            if (chosen != null) Compared.Add(chosen);
            foreach (LocalModel offer in Offers)
            {
                if (!offer.Featured || Compared.Count == 3) continue;
                LocalModel model = Here(offer);
                if (!Same(model, chosen)) Compared.Add(model);
            }

            Grid table = Part<Grid>("PickerTable");
            table.Children.Clear();
            table.RowDefinitions.Clear();
            table.ColumnDefinitions.Clear();
            stops.Clear();
            string[] titles = new string[] { null, "Memory it needs", "Fits this computer", "Languages", "Tested in this app", "Licence", null };
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
            for (int i = 0; i < Math.Max(1, Compared.Count); i++) table.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < titles.Length; i++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = i == 0 ? 0 : 46 });

            if (chosen != null)
            {
                Border back = new Border { CornerRadius = new CornerRadius(12) };
                back.SetResourceReference(Border.BackgroundProperty, "Field");
                Grid.SetRowSpan(back, titles.Length);
                Put(table, back, 0, 1);
            }
            for (int i = 0; i < titles.Length - 1; i++)
            {
                Border line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                Grid.SetColumnSpan(line, table.ColumnDefinitions.Count);
                Put(table, line, i, 0);
                if (titles[i] != null) Put(table, Words(titles[i], "Note", new Thickness(0, 12, 12, 12)), i, 0);
            }

            long least = Int64.MaxValue;
            int most = 0;
            foreach (LocalModel model in Compared)
            {
                if (model.Need > 0) least = Math.Min(least, model.Need);
                if (model.Facts != null) most = Math.Max(most, model.Facts.Languages);
            }
            for (int i = 0; i < Compared.Count; i++)
            {
                LocalModel model = Compared[i], facts = model.Facts;
                int column = i + 1;
                Thickness inside = new Thickness(16, 12, 12, 12);
                bool best = facts != null && facts.Tested && facts == Array.Find(Offers, delegate(LocalModel offer) { return offer.Tested; });

                StackPanel top = new StackPanel { Margin = new Thickness(16, 16, 12, 16) };
                TextBlock tag = Words(best ? "Recommended" : facts == null ? model.Source : facts.Tag ?? facts.Maker, "Note", new Thickness(0, 0, 0, 2));
                if (best) { tag.SetResourceReference(TextBlock.ForegroundProperty, "Text"); tag.FontWeight = FontWeights.SemiBold; }
                top.Children.Add(tag);
                TextBlock name = Words(model.Title, "Sub", new Thickness(0, 0, 0, 4));
                name.FontSize = 16;
                top.Children.Add(name);
                top.Children.Add(Words(About(model), "Note", new Thickness()));
                Put(table, top, 0, column);

                Put(table, Cell(model.Need > 0 ? "About " + Roughly(model.Need) : null, Compared.Count > 1 && model.Need == least, inside), 1, column);
                string fits = Fits(model.Need);
                Put(table, fits == "Yes" ? (UIElement)Tick(inside) : Cell(fits, false, inside), 2, column);
                Put(table, Cell(facts == null ? null : facts.Languages == 1 ? "English" : facts.Languages.ToString(), Compared.Count > 1 && facts != null && facts.Languages == most, inside), 3, column);
                Put(table, facts != null && facts.Tested ? (UIElement)Tick(inside) : Cell(facts == null ? null : "Not yet", false, inside), 4, column);
                Put(table, Cell(facts == null ? null : facts.Licence, false, inside), 5, column);
                FrameworkElement action = Action(model, best);
                action.Margin = new Thickness(16, 14, 12, 16);
                Put(table, action, 6, column);
            }
            ShowNotes();
        }

        private static void Put(Grid table, UIElement what, int row, int column)
        {
            Grid.SetRow(what, row);
            Grid.SetColumn(what, column);
            table.Children.Add(what);
        }

        private TextBlock Words(string text, string style, Thickness margin)
        {
            return new TextBlock { Text = text, Style = (Style)owner.Window.FindResource(style), Margin = margin, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        }

        private TextBlock Cell(string text, bool best, Thickness margin)
        {
            TextBlock cell = Words(text ?? "\u2014", "Note", margin);
            if (text == null) AutomationProperties.SetName(cell, "Not known");
            cell.FontSize = 14;
            if (best) { cell.FontWeight = FontWeights.Bold; cell.SetResourceReference(TextBlock.ForegroundProperty, "Text"); }
            return cell;
        }

        private StackPanel Tick(Thickness margin)
        {
            StackPanel cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = margin, VerticalAlignment = VerticalAlignment.Center };
            TextBlock mark = Words("\uE73E", "Glyph", new Thickness(0, 0, 10, 0));
            mark.FontSize = 13;
            cell.Children.Add(mark);
            cell.Children.Add(Cell("Yes", false, new Thickness()));
            return cell;
        }

        private FrameworkElement Action(LocalModel model, bool best)
        {
            if (InUse(model))
            {
                StackPanel used = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 34 };
                Ellipse dot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, "Accent");
                used.Children.Add(dot);
                used.Children.Add(Words("In use", "Sub", new Thickness()));
                return used;
            }
            Button button = new Button { HorizontalAlignment = HorizontalAlignment.Left };
            if (best) button.Style = (Style)owner.Window.FindResource("Primary");
            stops[model] = button;
            Label(model, button);
            button.Click += delegate { Act(model, model.Download == null ? "use" : model.Percent >= 0 ? "stop" : "get"); };
            return button;
        }

        private static void Label(LocalModel model, Button button)
        {
            string text = model.Download == null ? "Use" : model.Percent >= 0 ? "Stop, " + model.Percent + "%" : "Download " + LocalModels.Bytes(model.Size);
            button.Content = text;
            AutomationProperties.SetName(button, text + ", " + model.Title);
        }

        // ---- The long list ------------------------------------------------------------------------------

        private void ShowAll()
        {
            Part<FrameworkElement>("PickerCompare").Visibility = Visibility.Collapsed;
            Part<FrameworkElement>("PickerAll").Visibility = Visibility.Visible;
            Part<FrameworkElement>("PickerPanel").VerticalAlignment = VerticalAlignment.Stretch;
            Part<TextBlock>("PickerAllTitle").Text = small ? "All models for suggestions" : "All models for rewriting";
            FillList();
            owner.Window.UpdateLayout();
            Part<TextBox>("PickerSearch").Focus();
        }

        private List<LocalModel> Everything()
        {
            List<LocalModel> all = new List<LocalModel>(found);
            LocalModel chosen = Chosen(small);
            // Shown at once, also while the folders are looked through.
            if (looking && chosen != null) all.Add(chosen);
            foreach (LocalModel offer in Offers)
            {
                LocalModel model = Here(offer);
                if (!all.Exists(delegate(LocalModel other) { return other == model || Same(other, model); })) all.Add(model);
            }
            // Stable, unlike List.Sort: the order within a group has a meaning.
            List<LocalModel> sorted = new List<LocalModel>();
            for (int group = 0; group < 3; group++) foreach (LocalModel model in all) if (Group(model) == group) sorted.Add(model);
            return sorted;
        }

        private static int Group(LocalModel model) { return model.Download != null ? 2 : model.File != null ? 1 : 0; }

        private void FillList()
        {
            string typed = Part<TextBox>("PickerSearch").Text;
            List<LocalModel> all = Everything();
            Rows = new List<PickRow>();
            int last = -1;
            foreach (LocalModel model in all)
            {
                if (!LocalModels.Matches(typed, model.Title + " " + model.Name + " " + About(model) + " " + Meta(model) + " " + model.Source)) continue;
                int group = Group(model);
                Rows.Add(new PickRow { Model = model, Picker = this, Head = group == last ? null : new string[] { "Running now", "On your disk", "To download" }[group] });
                last = group;
            }
            Part<ItemsControl>("PickerList").ItemsSource = Rows;
            Part<TextBlock>("PickerSearchHint").Text = "Search " + all.Count + (all.Count == 1 ? " model" : " models");
            ShowNotes();
        }

        private void ShowNotes()
        {
            string message = messages[small ? 1 : 0];
            bool searched = Part<TextBox>("PickerSearch").Text.Trim().Length > 0;
            string list = message.Length > 0 ? message : looking ? "Looking for models on this computer\u2026"
                : Rows.Count > 0 ? "" : searched ? "No model matches. With \u201CAdd model file\u201D you can use any GGUF model." : "No models found. Add a model file, or start Ollama or LM Studio.";
            Say("PickerNote", message);
            Say("PickerAllNote", list);
            int more = Everything().Count - Compared.Count;
            Part<TextBlock>("PickerMoreText").Text = more <= 0 ? "All models" : more == 1 ? "1 more model" : more + " more models";
        }

        private void Say(string name, string text)
        {
            TextBlock note = Part<TextBlock>(name);
            note.Text = text;
            note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Shows what changed. New rows take the focus away, so put it somewhere useful.</summary>
        private void Update()
        {
            if (IsOpen)
            {
                bool inside = Part<FrameworkElement>("Picker").IsKeyboardFocusWithin, typing = Part<TextBox>("PickerSearch").IsKeyboardFocused;
                if (ListOpen) FillList(); else FillTable();
                if (inside && !typing)
                {
                    owner.Window.UpdateLayout();
                    if (!Part<FrameworkElement>("Picker").IsKeyboardFocusWithin) (ListOpen ? (UIElement)Part<TextBox>("PickerSearch") : Part<Button>("PickerMore")).Focus();
                }
            }
            if (owner.Window != null) changed();
        }

        /// <summary>Changes only words, so that buttons stay where they are.</summary>
        private void Progress(LocalModel offer)
        {
            if (owner.Window == null) return;
            if (IsOpen)
            {
                foreach (PickRow row in Rows) if (row.Model == offer) row.Refresh();
                Button button;
                if (stops.TryGetValue(offer, out button)) Label(offer, button);
            }
            changed();
        }

        // ---- Doing it -----------------------------------------------------------------------------------

        private void Act(LocalModel model, string action)
        {
            messages[model.Small ? 1 : 0] = "";
            if (action == "page") { owner.OpenPage(model.Facts.Page); return; }
            if (action == "stop") { model.Stop = true; return; }
            if (action == "get") { if (model.Percent < 0) Fetch(model); }
            else if (action == "delete") Delete(model);
            else Use(model);
            Update();
        }

        private void Use(LocalModel model)
        {
            if (!model.Small) { settings.SetLocal(model.File ?? "", model.Address ?? "", model.Name); return; }
            SetSuggest(model.File);
            settings.LocalModel = Llama.FindRuntime(settings.LlamaPath) != null;
            if (!settings.LocalModel) messages[1] = "Chosen. It also needs llama.cpp: set that up on the page Local model, then switch the model on.";
            settings.Save();
            predictor.Apply();
        }

        private void SetSuggest(string file)
        {
            settings.SuggestFile = String.Equals(file, predictor.UsualPath, StringComparison.OrdinalIgnoreCase) ? "" : file;
            settings.Save();
        }

        private void AddFile()
        {
            string file = owner.AskModel(owner.Window);
            if (file == null) return;
            long size;
            int job = small ? 1 : 0;
            messages[job] = "";
            if (small && !LocalModels.CanSuggest(file, out size))
                messages[job] = "That file cannot be used for suggestions. Choose a GGUF model that writes text and has less than " + LocalModels.Bytes(LocalModels.MostForTyping) + ", so that it keeps up with typing.";
            else if (!small && !LocalModels.CanChat(file, out size))
                messages[job] = "That file cannot rewrite text. Choose a GGUF model made for chatting, often marked \u201Cit\u201D or \u201Cinstruct\u201D.";
            else
            {
                Use(new LocalModel { Name = System.IO.Path.GetFileNameWithoutExtension(file), File = file, Small = small });
                Look();
            }
            Update();
        }

        private void Delete(LocalModel model)
        {
            if (!Owns(model.File)) { messages[model.Small ? 1 : 0] = "Only models that were downloaded here can be deleted."; return; }
            if (Same(model, Chosen(model.Small)))
            {
                if (model.Small)
                {
                    settings.LocalModel = false;
                    SetSuggest(predictor.UsualPath);
                    predictor.Apply();
                }
                else
                {
                    if (Ai.Server != null) Ai.Server.Stop();
                    settings.SetLocal("", settings.AiAddress, "");
                }
            }
            try
            {
                File.Delete(model.File);
                found.RemoveAll(delegate(LocalModel other) { return Same(other, model); });
            }
            catch (IOException) { messages[model.Small ? 1 : 0] = "Could not delete it. Try again in a moment."; }
            catch (UnauthorizedAccessException) { messages[model.Small ? 1 : 0] = "Could not delete it. Try again in a moment."; }
        }

        private void Fetch(LocalModel offer)
        {
            offer.Percent = 0;
            offer.Stop = false;
            string target = System.IO.Path.Combine(folder, offer.File);
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Thread download = new Thread(delegate()
            {
                string message = "";
                bool done = false;
                try { done = Llama.Fetch(offer.Download, target, offer.Size, offer.Hash, delegate(int percent) { ui.BeginInvoke((Action)delegate { if (offer.Percent >= 0) { offer.Percent = percent; Progress(offer); } }); }, delegate { return offer.Stop; }); }
                catch (InvalidDataException error) { message = error.Message; }
                catch (Exception error)
                {
                    Log.Error("model download", error);
                    message = "Could not save the model. Check that the disk is not full.";
                }
                ui.BeginInvoke((Action)delegate
                {
                    offer.Percent = -1;
                    messages[offer.Small ? 1 : 0] = message;
                    // It was downloaded to be used, unless another one was chosen before. Suggestions stay off until they are switched on.
                    if (done && offer.Small && !predictor.HasModel) SetSuggest(target);
                    else if (done && !offer.Small && Chosen(false) == null) settings.SetLocal(target, "", "");
                    Update();
                });
            });
            download.IsBackground = true;
            download.Start();
        }
    }
}
