using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace Endless
{
    /// <summary>
    /// Worker thread between keyboard and popup: checks the text box, asks the engine, and publishes an offer.
    /// Always works on the latest key press and drops older ones.
    /// </summary>
    internal sealed class Advisor
    {
        private const int Refresh = 400;
        private const int LongestShown = 44; // Letters of a saved text on the strip.

        private readonly string dataFolder;
        private readonly Packs packs;
        private volatile bool reload;
        private readonly Keyboard keyboard;
        private readonly Settings settings;
        private readonly PersonalWords personal;
        private readonly Shortcuts shortcuts;
        private readonly Predictor predictor;
        private const int Patience = 60;     // Milliseconds the strip may wait for the local model.
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private Snapshot latest;
        private volatile bool showing;
        private string step = "";
        private Engine engine;
        private Slips slips;
        private Proofreader proofreader;
        private Question question;
        private readonly System.Collections.Concurrent.ConcurrentQueue<Lesson> lessons = new System.Collections.Concurrent.ConcurrentQueue<Lesson>();
        private int trusted = -1, refused = -1; // Epochs whose text box was looked at: fine to learn from, or not.
        private volatile bool broken;

        private sealed class Question
        {
            internal string Text;
            internal IntPtr Layout;
            internal Action<List<Flaw>> Answer;
        }

        internal volatile string LastApp = "";

        /// <summary>Raised on the worker thread with the new offer, or null to hide.</summary>
        internal event Action<Offer> Published;
        internal event Action<string> Failed;

        internal Advisor(string dataFolder, Packs packs, Keyboard keyboard, Settings settings, PersonalWords personal, Shortcuts shortcuts, Predictor predictor)
        {
            this.dataFolder = dataFolder;
            this.packs = packs;
            this.keyboard = keyboard;
            this.settings = settings;
            this.personal = personal;
            this.shortcuts = shortcuts;
            this.predictor = predictor;
            keyboard.Changed += delegate(Snapshot s) { Interlocked.Exchange(ref latest, s); wake.Set(); };
            keyboard.Typed += delegate(Lesson lesson) { lessons.Enqueue(lesson); wake.Set(); };
            keyboard.Left += delegate(Lesson lesson) { lessons.Enqueue(lesson); wake.Set(); };
        }

        internal void Start()
        {
            Thread thread = new Thread(Run);
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Name = "Advisor";
            thread.Start();
        }

        internal void ReloadLanguages() { reload = true; wake.Set(); }

        /// <summary>Checks a whole text. Safe from any thread.</summary>
        /// <param name="answer">Called on the worker thread, with null when the text could not be checked.</param>
        internal void Check(string text, IntPtr layout, Action<List<Flaw>> answer)
        {
            if (broken) { answer(null); return; }
            Interlocked.Exchange(ref question, new Question { Text = text, Layout = layout, Answer = answer });
            wake.Set();
        }

        private void Answer(Question asked)
        {
            List<Flaw> found = null;
            try
            {
                personal.Reload();
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                found = proofreader.Check(asked.Text, settings, Layout.Installed(), asked.Layout, Keyboard.LanguageOf(asked.Layout));
                Log.Trace("checked a text in " + clock.ElapsedMilliseconds + " ms");
            }
            finally { asked.Answer(found); }
        }

        /// <summary>Learns phrases and counts unknown words, but only from a text box that is known to be no password box, in an app that is not blocked.</summary>
        private void Study()
        {
            Lesson lesson;
            while (lessons.TryDequeue(out lesson))
            {
                if (lesson.Epoch != trusted || lesson.Epoch == refused) continue;
                string layout = Keyboard.LanguageOf(lesson.Layout);
                if (lesson.Counting) engine.CountUnknown(lesson.Text, lesson.From, layout);
                else personal.Phrases.Learn(lesson.Text, lesson.From, delegate(string word) { return engine.Judge(word, layout); });
            }
        }

        internal void Hidden() { showing = false; }

        private void Run()
        {
            try
            {
                // Created here because the Windows spell checker answers fastest on the thread that made it.
                engine = new Engine(dataFolder, personal, packs, settings.IsLanguageOff);
                engine.Advise("warmupp", true, "en");
                slips = new Slips(engine);
                proofreader = new Proofreader(engine, shortcuts);
                Layout.Installed();
                Log.Write("Ready: " + engine.Describe());
            }
            catch (Exception error)
            {
                Log.Error("engine", error);
                broken = true;
                Question waiting = Interlocked.Exchange(ref question, null);
                if (waiting != null) waiting.Answer(null);
                Action<string> failed = Failed;
                if (failed != null) failed(error.Message);
                return;
            }
            Offer offer = null;
            while (true)
            {
                bool signalled = showing ? wake.WaitOne(Refresh) : wake.WaitOne();
                try
                {
                    if (reload)
                    {
                        reload = false;
                        engine = new Engine(dataFolder, personal, packs, settings.IsLanguageOff);
                        slips = new Slips(engine);
                        proofreader = new Proofreader(engine, shortcuts);
                        Log.Write("Languages: " + engine.Describe());
                    }
                    Question asked = Interlocked.Exchange(ref question, null);
                    if (asked != null) Answer(asked);
                    Study();
                    if (signalled)
                    {
                        Snapshot snapshot = Interlocked.Exchange(ref latest, null);
                        if (snapshot == null) continue;
                        Log.Trace("consider v" + snapshot.Version + (snapshot.Known ? "" : " unknown"));
                        offer = Consider(snapshot);
                        Log.Trace("done v" + snapshot.Version + " " + (offer == null ? "nothing" : "offer") + " " + step);
                        if (snapshot.Version != keyboard.Version) continue; // A newer key press is already waiting.
                    }
                    else
                    {
                        // Nothing typed for a moment: follow the text box if it scrolled, moved or went away.
                        if (offer == null || offer.Version != keyboard.Version) continue;
                        TextField field = TextField.Inspect();
                        if (field.Editable && !field.Password && field.Caret == offer.Caret) continue;
                        if (!field.Editable || field.Password || field.Caret.IsEmpty) offer = null;
                        else offer.Caret = field.Caret;
                    }
                    showing = offer != null;
                    Action<Offer> handler = Published;
                    if (handler != null) handler(offer);
                }
                catch (Exception error) { Log.Error("advisor", error); }
            }
        }

        private Offer Consider(Snapshot snapshot)
        {
            // Nothing worth asking the app about.
            Mark mark = snapshot.Known && settings.Punctuate ? Punctuation.Advise(snapshot.Line) : null;
            if (mark == null && snapshot.Known && settings.FixMixups) mark = Mixups.Advise(snapshot.Line, engine.Exists);
            if (mark != null && !mark.EndsSentence && !snapshot.Typed(mark.Old)) mark = null;
            bool shortcut = snapshot.Known && snapshot.Word != null && !snapshot.SpellingDone && shortcuts.Find(snapshot.Word) != null;
            if (shortcut) mark = null;
            Slip slip = null;
            if (snapshot.Known && settings.FixLayout && !shortcut && !snapshot.InsideWord && !snapshot.SpellingDone && (mark == null || !mark.EndsSentence))
                slip = slips.Find(snapshot.Line, Layout.Installed(), Keyboard.CurrentLayout());
            if (slip != null && !snapshot.Typed(slip.Old + slip.Trailing)) slip = null;
            if (snapshot.Known && snapshot.Word == null && mark == null && slip == null) return null;
            if (!snapshot.Known && snapshot.Line.Length == 0) return null;

            string app = TextField.ForegroundApp();
            if (app != "EndlessWrite") LastApp = app;
            if (settings.IsBlocked(app)) return null;

            step = "engine";
            TextField field = TextField.Inspect();
            Log.Trace("inspected editable=" + field.Editable + " text=" + (field.Before != null) + " caret=" + field.Caret.Height);
            if (field.Password || !field.Editable)
            {
                refused = snapshot.Epoch;
                return null;
            }
            // When the user has moved on since, this may be another text box.
            if (keyboard.Epoch == snapshot.Epoch) trusted = snapshot.Epoch;

            if (!snapshot.Known)
            {
                // The caret jumped. The app may not have drawn the newest letters yet, so give it a moment.
                for (int attempt = 0; field.Before != null && !Ends(field.Before, snapshot.Line) && attempt < 4; attempt++)
                {
                    if (snapshot.Version != keyboard.Version) return null;
                    Thread.Sleep(25);
                    field = TextField.Inspect();
                }
                if (field.Before != null && Ends(field.Before, snapshot.Line))
                    keyboard.Learn(snapshot.Epoch, field.Before.Substring(0, field.Before.Length - snapshot.Line.Length), field.LetterAfter);
                else if (field.Before == null && snapshot.AfterFocus)
                    keyboard.Learn(snapshot.Epoch, "", false);
                return null;
            }

            // Starts on the next word now, so that the answer is there when its letters come.
            if (snapshot.Finished && !snapshot.InsideWord) predictor.Ask(snapshot.Line, 0);

            Offer offer = slip == null ? null : Make(slip);
            string layout = Keyboard.LayoutLanguage();
            if (offer != null) { }
            else if (mark != null && mark.EndsSentence) offer = Make(mark);
            else if (snapshot.Word == null || snapshot.SpellingDone) offer = Make(mark);
            else if (snapshot.Finished) offer = Make(snapshot.Word, snapshot.Trailing, layout, snapshot.Line) ?? Make(mark);
            else
            {
                // A mistake just left behind matters more than the first letter of the next word.
                if (snapshot.EarlierWord != null) offer = Make(snapshot.EarlierWord, snapshot.EarlierTrailing, layout, snapshot.Line);
                if (offer == null) offer = Make(mark) ?? Make(snapshot.Word, "", layout, snapshot.Line);
            }
            if (offer == null && settings.NextWord && !snapshot.InsideWord && snapshot.Finished) offer = MakeNext(snapshot, layout);
            Log.Trace("engine done");
            if (offer == null) return null;
            step = "verify";
            offer.Version = snapshot.Version;

            // Other software (Word's own autocorrect, undo, input methods) can change text behind our back.
            for (int attempt = 0; field.Before != null && !Ends(field.Before, offer.Old); attempt++)
            {
                if (snapshot.Version != keyboard.Version) return null;
                if (attempt == 6 && mark != null && mark.EndsSentence) return null; // Some editors hide the second space.
                if (attempt == 6) { keyboard.Distrust(snapshot.Version); return null; }
                Thread.Sleep(25);
                field = TextField.Inspect();
                if (field.Password || !field.Editable) return null;
            }
            // Without asking, only text that was seen on the screen gets changed.
            bool seen = field.Before != null && Ends(field.Before, offer.Old);
            if (mark != null && mark.EndsSentence) { if (seen) keyboard.Correct(offer); return null; }
            step = "caret";
            if (field.Caret.IsEmpty) return null;
            offer.Caret = field.Caret;

            if (seen && offer.Certain && (settings.AutoCorrect || (offer.Apostrophe && settings.FixApostrophes)) && offer.Old.EndsWith(" ")) keyboard.Correct(offer);
            return offer;
        }

        /// <summary>Rich editors hide a trailing space until the next letter, and some apps curl quotes.</summary>
        private static bool Ends(string before, string text)
        {
            before = before.Replace('\u2019', '\'');
            text = text.Replace('\u2019', '\'');
            return before.EndsWith(text, StringComparison.Ordinal);
        }

        private Offer Make(Mark mark)
        {
            if (mark == null || keyboard.LeftAlone(mark.Key)) return null;
            Offer offer = new Offer();
            offer.Word = mark.Key;
            offer.Old = mark.Old;
            offer.Words = new string[] { mark.Shown };
            offer.Replacements = new string[] { mark.Fresh };
            offer.Certain = mark.Certain;
            offer.Punctuation = true;
            return offer;
        }

        private Offer Make(Slip slip)
        {
            if (keyboard.LeftAlone(slip.Old)) return null;
            Offer offer = new Offer();
            offer.Word = slip.Old;
            offer.Old = slip.Old + slip.Trailing;
            offer.Words = slip.Fresh.ToArray();
            string ending = slip.Trailing.Length > 0 ? slip.Trailing : settings.AddSpace && !slip.Unfinished ? " " : "";
            offer.Replacements = new string[offer.Words.Length];
            for (int i = 0; i < offer.Words.Length; i++) offer.Replacements[i] = offer.Words[i] + ending;
            offer.Misspelled = true;
            bool change = settings.SwitchLayout && !slip.Active;
            if (change) offer.SwitchTo = slip.Meant.Handle;
            offer.Notice = "Wrong keyboard layout" + (change ? " \u00B7 switches to " + Packs.Find(slip.Meant.Code).Name : "");
            return offer;
        }

        private Offer MakeNext(Snapshot snapshot, string layout)
        {
            if (snapshot.Trailing != " ") return null;
            string previous = Pairs.Previous(snapshot.Line);
            List<string> words = previous == null ? new List<string>() : engine.Next(previous, layout, delegate { return predictor.Ask(snapshot.Line, Patience); }, Phrases.Context(snapshot.Line));
            if (words.Count == 0) return null;
            Offer offer = new Offer();
            offer.Next = true;
            offer.Word = offer.Old = "";
            offer.Words = words.ToArray();
            offer.Replacements = words.ConvertAll<string>(delegate(string word) { return settings.AddSpace ? word + " " : word; }).ToArray();
            return offer;
        }

        private Offer Make(string word, string trailing, string layout, string line)
        {
            if (keyboard.LeftAlone(word)) return null;
            personal.Reload();
            string saved = shortcuts.Find(word);
            string before = line.Substring(0, Math.Max(0, line.Length - word.Length - trailing.Length));
            // The answer for a finished word is old. Asking again would only hold up the one for the next word.
            Advice advice = engine.Advise(word, trailing.Length > 0, layout, Pairs.Previous(before), delegate { return trailing.Length > 0 ? predictor.Known(before) : predictor.Ask(before, Patience); }, Phrases.Context(before));
            if (saved != null)
            {
                // The words stay within reach, because the shortcut may be the beginning of one.
                int same = advice.Words.IndexOf(saved);
                if (same >= 0) { advice.Words.RemoveAt(same); advice.Originals.RemoveAt(same); }
                advice.Words.Insert(0, saved);
                advice.Originals.Insert(0, saved);
                if (advice.Words.Count > Engine.MaxWords) { advice.Words.RemoveAt(Engine.MaxWords); advice.Originals.RemoveAt(Engine.MaxWords); }
            }
            if (advice.Words.Count == 0) return null;
            Offer offer = new Offer();
            offer.Word = word;
            offer.Old = word + trailing;
            offer.Words = advice.Words.ToArray();
            offer.Meant = advice.Originals.ToArray();
            offer.Replacements = new string[offer.Words.Length];
            string ending = trailing.Length > 0 ? trailing : settings.AddSpace ? " " : "";
            for (int i = 0; i < offer.Words.Length; i++) offer.Replacements[i] = offer.Words[i] + ending;
            offer.CanAdd = advice.Misspelled && trailing.Length > 0 && word.Length > 2;
            offer.Certain = advice.Certain;
            offer.Apostrophe = advice.Apostrophe && saved == null;
            offer.Misspelled = advice.Misspelled;
            if (saved == null) return offer;
            offer.Shortcut = true;
            offer.CanAdd = false;
            offer.Certain = Shortcuts.CanUndo(saved); // The user said so.
            if (saved.Length > LongestShown) offer.Words[0] = saved.Substring(0, LongestShown - 1).TrimEnd() + "\u2026";
            return offer;
        }
    }
}
