using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Endless
{
    /// <summary>A set of replacements for the text right before the caret.</summary>
    internal sealed class Offer
    {
        internal int Version;
        internal string Old;                 // Text before the caret that gets replaced.
        internal string Word;                // The word it is about.
        internal string[] Words;             // What the user sees.
        internal string[] Meant;             // The words as they are in the dictionary; null when there is no typo to learn from.
        internal string[] Replacements;      // What gets typed instead of Old.
        internal bool CanAdd;                // Offer to add Word to the personal words as a last choice.
        internal bool Certain;
        internal bool Apostrophe;            // Certain, and only puts in a missing Ukrainian apostrophe.
        internal bool Misspelled;
        internal bool Punctuation;           // Fixes a comma or a mixed-up word: no spelling, so nothing to learn from it.
        internal bool Next;                  // Guesses the next word; nothing typed gets replaced.
        internal bool Shortcut;              // The first choice is the user's own saved text; the others are words as usual.
        internal string Notice;              // A few words shown after the choices; may be null.
        internal IntPtr SwitchTo;            // Keyboard layout to change to when a word is taken; zero to leave it.
        internal Rectangle Caret;
        internal int Count { get { return Words.Length + (CanAdd ? 1 : 0); } }
    }

    /// <summary>
    /// Watches key presses, follows the current word, and types replacements. Everything runs on its own
    /// thread, because Windows holds every key press back until the hook has answered.
    /// </summary>
    internal sealed class Keyboard : IDisposable
    {
        internal static readonly UIntPtr Mine = new UIntPtr(0x454E444C); // Marks our own key presses.
        private const string ClosingMarks = ".,!?;:)";

        private readonly Settings settings;
        private readonly Typing typing = new Typing();
        private readonly HashSet<uint> swallowed = new HashSet<uint>();
        private readonly Native.HookProc hookProc;
        private readonly Native.WinEventProc eventProc;
        private readonly Thread thread;
        private readonly ManualResetEvent ready = new ManualResetEvent(false);
        private Control poster;
        private IntPtr hook, foregroundEvent, focusEvent;
        private System.Windows.Forms.Timer clicks, renew;
        private IntPtr lastFocus;

        private volatile Offer shown;        // Set by the popup once it is really on screen.
        private volatile int version, epoch;
        private IntPtr typedOn;              // The keyboard layout of the last letter.
        private int selected;
        private bool choosing;
        private int acceptWhenReady = -1;
        private uint numberHeld;             // The digit that took a word with Alt, until another key goes down.
        private bool spaceAdded;
        private string dismissed;
        private string undoOld, undoNew, undoWord;
        private bool undoSpelling;
        private readonly HashSet<string> leaveAlone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tests replace this to see what would be typed.</summary>
        internal Action<Native.INPUT[]> Inject = delegate(Native.INPUT[] keys) { Native.SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(Native.INPUT))); };

        /// <summary>What has the keyboard focus, and which keys are held. Tests replace these, or they would depend on what the user is doing.</summary>
        internal Func<IntPtr> Focus = delegate { return Native.Gui().Focus; };
        internal static Func<int, bool> Down = delegate(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; };

        /// <summary>Asks the app being typed in to change its keyboard layout.</summary>
        internal Action<IntPtr> SwitchLayout = delegate(IntPtr layout)
        {
            IntPtr window = Native.Gui().Focus;
            Native.PostMessage(window != IntPtr.Zero ? window : Native.GetForegroundWindow(), Native.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
        };

        /// <summary>Paused is the user's own choice, InGame comes and goes with a full-screen game.</summary>
        internal volatile bool Paused, InGame;
        internal bool Resting { get { return Paused || InGame; } }
        internal Exception StartError;
        internal Func<Point, bool> OverPopup = delegate { return false; };

        /// <summary>Raised on the keyboard thread; handlers must return at once.</summary>
        internal event Action<Snapshot> Changed;
        internal event Action Cleared;
        internal event Action<int> SelectionMoved;
        internal event Action<string> Picked;
        /// <summary>The user corrected a word: what was typed, what was meant, and whether the word was finished.</summary>
        internal event Action<string, string, bool> Corrected;
        /// <summary>The user took an automatic fix of this word back. Not raised for punctuation and shortcuts.</summary>
        internal event Action<string> Undone;
        internal event Action<string> Added;
        /// <summary>Text to learn phrases from. Only raised when the user wants that. It may come from any text box.</summary>
        internal event Action<Lesson> Typed;
        /// <summary>Text whose words were left as they are, for counting unknown ones. It may come from any text box.</summary>
        internal event Action<Lesson> Left;

        internal int Version { get { return version; } }
        /// <summary>Another one means that the user went somewhere else.</summary>
        internal int Epoch { get { return epoch; } }

        internal Keyboard(Settings settings)
        {
            this.settings = settings;
            hookProc = OnKey;
            eventProc = OnFocusEvent;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.Highest;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Name = "Keyboard";
        }

        internal void Start()
        {
            thread.Start();
            ready.WaitOne();
            if (StartError != null) throw StartError;
        }

        private void Run()
        {
            poster = new Control();
            poster.CreateControl();
            IntPtr force = poster.Handle;
            // Compile the slow paths before the first real key press.
            typing.Type('a'); typing.Take(); typing.Reset(false, true);
            Translate(0x41, 0x1E);
            Hook();
            if (hook == IntPtr.Zero)
            {
                StartError = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                ready.Set();
                return;
            }
            foregroundEvent = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, eventProc, 0, 0, 2);
            focusEvent = Native.SetWinEventHook(Native.EVENT_OBJECT_FOCUS, Native.EVENT_OBJECT_FOCUS, IntPtr.Zero, eventProc, 0, 0, 2);
            clicks = new System.Windows.Forms.Timer();
            clicks.Interval = 30;
            clicks.Tick += delegate { CheckClick(); };
            clicks.Start();
            // Windows silently drops a hook that was ever too slow (sleep, heavy load), so renew it now and then.
            renew = new System.Windows.Forms.Timer();
            renew.Interval = 60000;
            renew.Tick += delegate { if (swallowed.Count == 0) Hook(); };
            renew.Start();
            ready.Set();
            Application.Run();
            Native.UnhookWindowsHookEx(hook);
            Native.UnhookWinEvent(foregroundEvent);
            Native.UnhookWinEvent(focusEvent);
        }

        private void Hook()
        {
            IntPtr fresh = Native.SetWindowsHookEx(13, hookProc, Native.GetModuleHandle(null), 0);
            if (fresh == IntPtr.Zero) return;
            if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            hook = fresh;
        }

        internal void Post(Action action)
        {
            try { poster.BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        public void Dispose()
        {
            if (thread.IsAlive && StartError == null) Post(Application.ExitThread);
        }

        // ---- What other threads tell us -------------------------------------------------------

        internal void SetShown(Offer offer)
        {
            shown = offer;
            if (offer == null) return;
            Post(delegate
            {
                selected = 0;
                choosing = false;
                if (acceptWhenReady == offer.Version && offer.Version == typing.Version) Accept(offer, 0, false);
                acceptWhenReady = -1;
            });
        }

        internal void Learn(int epoch, string before, bool letterAfter)
        {
            Post(delegate { typing.Learn(epoch, before, letterAfter); Publish(); });
        }

        /// <summary>The text on screen is not what we thought: forget it and look again.</summary>
        internal void Distrust(int forVersion)
        {
            Post(delegate { if (typing.Version == forVersion) { typing.Reset(false, false); version = typing.Version; epoch = typing.Epoch; } });
        }

        internal void Click(Offer offer, int index)
        {
            Post(delegate { if (offer.Version == typing.Version) Accept(offer, index, false); });
        }

        internal void Correct(Offer offer)
        {
            Post(delegate
            {
                if (offer.Version == typing.Version && !leaveAlone.Contains(offer.Word)) Accept(offer, 0, true);
            });
        }

        /// <summary>The word was left alone since a fix was taken back; not any more.</summary>
        internal void FixAgain(string word) { Post(delegate { leaveAlone.Remove(word); }); }

        internal bool LeftAlone(string word) { return word == dismissed; }

        /// <summary>What was typed before or during a game says nothing about the text box after it.</summary>
        internal void SetInGame(bool value)
        {
            InGame = value;
            Post(delegate { swallowed.Clear(); Forget(false, true); });
        }

        // ---- Events -----------------------------------------------------------------------------

        private void OnFocusEvent(IntPtr hookHandle, uint evt, IntPtr window, int obj, int child, uint source, uint time)
        {
            if (evt == Native.EVENT_OBJECT_FOCUS)
            {
                // Background windows, like the one behind Windows' own suggestions, report focus they do not have.
                int from, front;
                Native.GetWindowThreadProcessId(window, out from);
                Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out front);
                if (from != front) { Log.Trace("ignored focus event"); return; }
            }
            Log.Trace("focus event " + evt.ToString("x"));
            Forget(false, true);
        }

        private void CheckClick()
        {
            bool pressed = false;
            foreach (int button in new int[] { 1, 2, 4 }) pressed |= (Native.GetAsyncKeyState(button) & 0x8001) != 0;
            if (!pressed || (typing.Idle && shown == null)) return;
            if (OverPopup(Cursor.Position)) return;
            Log.Trace("click");
            Forget(false, false);
        }

        /// <summary>Hands over the words the user has moved on from.</summary>
        private void Count(bool done, bool going)
        {
            Action<Lesson> handler = Left;
            Lesson lesson = handler == null ? null : typing.Count(done, going);
            if (lesson == null) return;
            lesson.Layout = typedOn;
            handler(lesson);
        }

        private void Teach(bool done, bool going)
        {
            Action<Lesson> handler = Typed;
            if (handler == null || !settings.LearnPhrases) return;
            Lesson lesson = typing.Teach(done, going);
            if (lesson == null) return;
            lesson.Layout = typedOn;
            handler(lesson);
        }

        /// <param name="known">The text box is empty now, because Enter sent the text or started a new line.</param>
        private void Forget(bool known, bool fromFocus)
        {
            Count(known, false);
            Teach(known, false);
            typing.Reset(known, fromFocus);
            version = typing.Version;
            epoch = typing.Epoch;
            spaceAdded = false;
            undoOld = null;
            dismissed = null;
            Clear();
        }

        private void Clear()
        {
            shown = null;
            choosing = false;
            acceptWhenReady = -1;
            Action handler = Cleared;
            if (handler != null) handler();
        }

        private void Publish(bool spellingDone = false)
        {
            version = typing.Version;
            epoch = typing.Epoch;
            Log.Trace("key v" + version);
            Snapshot snapshot = typing.Take();
            snapshot.SpellingDone = spellingDone;
            Action<Snapshot> handler = Changed;
            if (handler != null) handler(snapshot);
        }

        private IntPtr OnKey(int code, IntPtr message, ref Native.KeyInfo info)
        {
            if (code == 0 && info.Extra != Mine && !Resting)
            {
                bool down = (int)message == Native.WM_KEYDOWN || (int)message == Native.WM_SYSKEYDOWN;
                bool swallow = false;
                try { swallow = down ? KeyDown(info.Vk, info.Scan) : swallowed.Remove(info.Vk); }
                catch (Exception error) { Log.Error("key", error); }
                if (swallow)
                {
                    if (down) swallowed.Add(info.Vk);
                    return new IntPtr(1);
                }
            }
            return Native.CallNextHookEx(hook, code, message, ref info);
        }

        /// <returns>True to keep the key from reaching the app.</returns>
        internal bool KeyDown(uint vk, uint scan)
        {
            if (vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x14 || vk == 0x90 || vk == 0x91) return false;

            IntPtr focus = Focus();
            if (focus != lastFocus)
            {
                lastFocus = focus;
                Forget(false, true);
            }

            bool ctrl = Down(0x11), alt = Down(0x12), shift = Down(0x10), win = Down(0x5B) || Down(0x5C);
            bool plain = !ctrl && !alt && !win && !shift;
            Offer offer = shown;
            if (vk == 0x09) Log.Trace("tab v" + typing.Version + " shown " + (offer == null ? "none" : "v" + offer.Version));
            // A held Enter that just took a word must not go on to send the message.
            if (vk == 0x0D && swallowed.Contains(vk)) return true;
            // Nor may a held digit type itself, even when Alt is released first.
            if (vk == numberHeld && swallowed.Contains(vk)) return true;
            numberHeld = 0;
            // Alt+1, 2 and 3 take that word. Not the digits of the number pad, which type characters by their code with Alt.
            if (offer != null && alt && !ctrl && !win && !shift && vk >= 0x31 && vk <= 0x33 && vk - 0x31 < offer.Words.Length)
            {
                numberHeld = vk;
                AcceptWithAlt(offer, (int)(vk - 0x31));
                return true;
            }
            if (offer != null && !choosing && !alt && !win && !shift && AcceptKey.Matches(settings.Accept, vk, ctrl, offer.Misspelled))
            {
                if (offer.Version == typing.Version) { Accept(offer, 0, false); return true; }
                // Typing faster than the suggestions update: wait for the fresh ones instead of losing the Tab.
                // Not for Enter, which may be meant for the app.
                if (vk == 0x09) { acceptWhenReady = typing.Version; return true; }
            }
            if (plain && offer != null)
            {
                bool current = offer.Version == typing.Version;
                if (current && vk == 0x1B)
                {
                    if (!offer.Next) dismissed = offer.Word;
                    Clear();
                    return true;
                }
                if (current && !choosing && vk == 0x26) { Choose(offer, 0); return true; }
                if (current && !choosing && settings.ArrowsEnter && !offer.Next && offer.Count > 1 && (vk == 0x25 || vk == 0x27))
                {
                    Choose(offer, vk == 0x27 ? 1 : -1); // The first word is already highlighted.
                    return true;
                }
                if (current && choosing)
                {
                    if (vk == 0x09 && AcceptKey.Matches(settings.Accept, vk, false, true)) { Accept(offer, selected, false); return true; }
                    if (vk == 0x27 || vk == 0x26 || vk == 0x09) { Choose(offer, selected + 1); return true; }
                    if (vk == 0x25) { Choose(offer, selected - 1); return true; }
                    if (vk == 0x28) { choosing = false; Select(0); return true; }
                    if (vk == 0x0D) { Accept(offer, selected, false); return true; }
                }
            }
            if (choosing) { choosing = false; Select(0); }
            acceptWhenReady = -1;

            if (vk == 0x08)
            {
                spaceAdded = false;
                if (plain && undoOld != null && typing.EndsWith(undoNew))
                {
                    // Backspace right after an automatic fix brings back what was typed, and it stays that way.
                    string wanted = undoOld;
                    leaveAlone.Add(undoWord);
                    Action<string> undone = Undone;
                    if (undone != null && undoSpelling) undone(undoWord);
                    Send(undoNew, wanted);
                    undoOld = null;
                    Publish();
                    return true;
                }
                undoOld = null;
                if (ctrl || alt || win) { Forget(false, false); return false; }
                typing.Backspace();
                Publish();
                return false;
            }
            if (vk == 0x0D) { Forget(!alt && !win, false); return false; }

            string text = win || (ctrl && !alt) || (alt && !ctrl) ? "" : Translate(vk, scan);
            if (text.Length == 0)
            {
                // Copying, volume keys and the like leave the caret where it is.
                bool harmless = (ctrl && !alt && vk == 0x43) || vk == 0x2C || (vk >= 0xA6 && vk <= 0xB7) || vk == 0x2E || vk == 0xE7;
                if (!harmless) Forget(false, false);
                return false;
            }

            undoOld = null;
            if (spaceAdded)
            {
                spaceAdded = false;
                if (text == " ") return true; // The space is already there.
                if (text.Length == 1 && ClosingMarks.IndexOf(text[0]) >= 0 && typing.EndsWith(" "))
                {
                    Send(" ", text);
                    Publish();
                    return true;
                }
            }
            foreach (char c in text) typing.Type(c);
            typedOn = CurrentLayout();
            if (text == " ") Count(false, true);
            if (settings.LearnPhrases && typing.Full) Teach(false, true);
            Publish();
            return false;
        }

        private static string Translate(uint vk, uint scan)
        {
            if (vk == 0xE7) return ((char)scan).ToString(); // Typed by another program as plain text.
            byte[] state = new byte[256];
            foreach (int key in new int[] { 0x10, 0x11, 0x12 }) if (Down(key)) state[key] = 0x80;
            if ((Native.GetKeyState(0x14) & 1) != 0) state[0x14] = 1;
            if ((Native.GetKeyState(0x90) & 1) != 0) state[0x90] = 1;
            return Read(vk, scan, state, CurrentLayout());
        }

        internal static string Read(uint vk, uint scan, byte[] state, IntPtr layout)
        {
            char[] buffer = new char[8];
            // Flag 4 leaves the app's own dead-key state untouched.
            int length = Native.ToUnicodeEx(vk, scan, state, buffer, buffer.Length, 4, layout);
            if (length <= 0) return "";
            string text = new string(buffer, 0, length);
            return Char.IsControl(text[0]) ? "" : text;
        }

        internal static IntPtr CurrentLayout()
        {
            int pid;
            IntPtr focus = Native.Gui().Focus;
            if (focus == IntPtr.Zero) focus = Native.GetForegroundWindow();
            return Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(focus, out pid));
        }

        internal static string LayoutLanguage() { return LanguageOf(CurrentLayout()); }

        internal static string LanguageOf(IntPtr layout)
        {
            try
            {
                System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.GetCultureInfo((int)((long)layout & 0xFFFF));
                if (culture.Name == "pt-BR") return "pt_br";
                string code = culture.TwoLetterISOLanguageName;
                return code == "nb" || code == "nn" ? "no" : code;
            }
            catch (ArgumentException) { return "en"; }
        }

        // ---- Choosing and typing ----------------------------------------------------------------

        private void Choose(Offer offer, int index)
        {
            choosing = true;
            Select((index + offer.Count) % offer.Count);
        }

        private void Select(int index)
        {
            selected = index;
            Action<int> handler = SelectionMoved;
            if (handler != null) handler(choosing ? index : -1);
        }

        private void Accept(Offer offer, int index, bool automatic)
        {
            if (!typing.EndsWith(offer.Old)) { Clear(); return; }
            undoOld = null;
            if (index >= offer.Words.Length)
            {
                dismissed = offer.Word;
                Clear();
                Action<string> added = Added;
                if (added != null) added(offer.Word);
                return;
            }
            string fresh = offer.Replacements[index];
            if (offer.Shortcut && index == 0) { Count(false, true); Teach(false, true); } // The saved text itself is not learned.
            Send(offer.Old, fresh);
            if (offer.SwitchTo != IntPtr.Zero) SwitchLayout(offer.SwitchTo);
            spaceAdded = !automatic && offer.Old == offer.Word && fresh.EndsWith(" ");
            if (automatic) { undoOld = offer.Old; undoNew = fresh; undoWord = offer.Word; undoSpelling = !offer.Punctuation && !offer.Shortcut; }
            Clear();
            bool saved = offer.Shortcut && index == 0;
            if (saved) typing.Settle();
            version = typing.Version;
            if (saved) return; // Nothing in it to fix or to learn from.
            // A fixed word may still need a comma, and a word before a new full stop may still need fixing.
            if ((settings.Punctuate || settings.NextWord || settings.FixMixups) && fresh.EndsWith(" ")) Publish(!offer.Punctuation);
            if (automatic || offer.Punctuation || offer.Next) return;
            Action<string> picked = Picked;
            if (picked != null) picked(offer.Words[index]);
            Action<string, string, bool> corrected = Corrected;
            if (corrected != null && offer.Misspelled && offer.Meant != null) corrected(offer.Word, offer.Meant[index], offer.Old != offer.Word);
        }

        /// <summary>
        /// Lets go of Alt while the word is typed, because Alt+Backspace means undo, and holds it again for the next word.
        /// A key that does nothing goes with each press of Alt, or releasing it would open the menu of the app.
        /// </summary>
        private void AcceptWithAlt(Offer offer, int index)
        {
            bool right = Down(0xA5), left = Down(0xA4) || !right;
            List<Native.INPUT> release = new List<Native.INPUT>(), hold = new List<Native.INPUT>();
            Press(release, 0xE8, 0, 0);
            if (left) { AddKey(release, 0xA4, 0x38, 2); AddKey(hold, 0xA4, 0x38, 0); }
            if (right) { AddKey(release, 0xA5, 0x38, 3); AddKey(hold, 0xA5, 0x38, 1); }
            Press(hold, 0xE8, 0, 0);
            Inject(release.ToArray());
            // When the strip is about to change, the number may belong to another word by now: take nothing.
            try { if (offer.Version == typing.Version) Accept(offer, index, false); }
            finally { Inject(hold.ToArray()); }
        }

        /// <summary>Changes only what differs, in one batch that real key presses cannot interrupt.</summary>
        private void Send(string old, string fresh)
        {
            int same = 0;
            while (same < old.Length && same < fresh.Length && old[same] == fresh[same]) same++;
            List<Native.INPUT> inputs = new List<Native.INPUT>();
            for (int i = same; i < old.Length; i++) Press(inputs, 0x08, 0x0E, 0);
            for (int i = same; i < fresh.Length; i++) Press(inputs, 0, fresh[i], 4);
            typing.Replace(old, fresh);
            if (inputs.Count > 0) Inject(inputs.ToArray());
        }

        private static void Press(List<Native.INPUT> inputs, ushort vk, ushort scan, uint flags)
        {
            for (uint up = 0; up <= 2; up += 2) AddKey(inputs, vk, scan, flags | up);
        }

        private static void AddKey(List<Native.INPUT> inputs, ushort vk, ushort scan, uint flags)
        {
            Native.INPUT input = new Native.INPUT();
            input.Type = 1;
            input.Data.Key.Vk = vk;
            input.Data.Key.Scan = scan;
            input.Data.Key.Flags = flags;
            input.Data.Key.Extra = Mine;
            inputs.Add(input);
        }
    }
}
