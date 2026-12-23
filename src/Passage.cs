using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Endless
{
    /// <summary>
    /// The text someone wants rewritten, in the app they are writing in. It is read and replaced with the usual
    /// copy and paste keys, because those work in every app. Needs an STA thread, and blocks for a moment.
    /// </summary>
    internal sealed class Passage
    {
        private const ushort C = 0x43, A = 0x41, V = 0x56, Right = 0x27;

        internal IntPtr Window;
        internal Rectangle Near;             // Where on the screen the text is.
        internal string Text = "";
        internal bool Whole;                 // Nothing was selected, so we selected all of the box.
        private int started = 'I';           // The letter that started this; it has to be up before we press keys.
        internal string Problem;             // Why there is no text, in words for the user.

        /// <summary>Only remembers the window, to go back to.</summary>
        internal static Passage Nothing()
        {
            Passage passage = new Passage();
            passage.Window = Native.GetForegroundWindow();
            passage.Near = new Rectangle(Cursor.Position, new Size(1, 1));
            return passage;
        }

        /// <returns>Null when there is nothing to say, such as in our own windows.</returns>
        internal static Passage Take(Settings settings)
        {
            Passage passage = Nothing();
            passage.started = (int)settings.RewriteKey.Vk;
            string app = TextField.ForegroundApp();
            if (app == "EndlessWrite" || app.Length == 0) return null;
            // Also protects terminals, where the copy keys would stop the running program.
            if (settings.IsBlocked(app)) { passage.Problem = "Endless Write is switched off in " + app + ". Right-click its icon near the clock to change that."; return passage; }
            TextField field = TextField.Inspect();
            if (field.Password) { passage.Problem = "This is a password box, so it was not read."; return passage; }
            if (!field.Editable) { passage.Problem = "Click in a text box first, then press " + settings.RewriteKey + " again."; return passage; }
            if (!field.Selected.IsEmpty) passage.Near = field.Selected;
            else if (!field.Caret.IsEmpty) passage.Near = field.Caret;
            if (!passage.KeysReleased()) { passage.Problem = "Let go of the keys and press " + settings.RewriteKey + " once more."; return passage; }

            IDataObject saved = Save();
            try
            {
                // Before is only known when there is just a caret and no selection.
                if (field.Before == null) passage.Text = Copy();
                if (passage.Text.Length == 0)
                {
                    passage.Whole = true;
                    Press(A);
                    passage.Text = Copy();
                }
            }
            finally { Restore(saved); }
            if (passage.Text.Trim().Length == 0) passage.Problem = "There is no text here yet. Write something first.";
            else if (passage.Text.Length > Ai.MaxText) passage.Problem = "That is " + passage.Text.Length.ToString("N0") + " characters; " + Ai.MaxText.ToString("N0") + " is the most at once. Select a smaller piece.";
            return passage;
        }

        /// <summary>Puts the new text in place of the old, unless the old is no longer there.</summary>
        internal bool Replace(string fresh)
        {
            if (!Return() || !KeysReleased()) return false;
            IDataObject saved = Save();
            try
            {
                if (Whole) Press(A);
                if (Copy() != Text) return false;
                if (!Put(fresh, true)) return false;
                Press(V);
                Wait(500); // Apps fetch the text in their own time.
                return true;
            }
            finally { Restore(saved); }
        }

        /// <summary>Goes back without changes. Leaving everything selected would let the next key wipe it.</summary>
        internal void Leave()
        {
            if (!Return() || !Whole || !KeysReleased()) return;
            Press(Right);
        }

        private bool Return()
        {
            Native.SetForegroundWindow(Window);
            for (int i = 0; i < 50; i++)
            {
                // The window comes first, and its text box gets the keyboard a moment later.
                if (Native.GetForegroundWindow() == Window && Native.Gui().Focus != IntPtr.Zero) { Wait(80); return true; }
                Wait(20);
            }
            return false;
        }

        /// <summary>
        /// Once we have put something on the clipboard, Windows makes the next program that copies wait for our answer.
        /// Plain sleeping would never give it.
        /// </summary>
        private static void Wait(int milliseconds)
        {
            const uint OnlySentMessages = 0x40 << 16;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                Native.MSG message;
                Native.PeekMessage(out message, IntPtr.Zero, 0, 0, OnlySentMessages);
                System.Threading.Thread.Sleep(5);
            }
            while (clock.ElapsedMilliseconds < milliseconds);
        }

        // ---- Keys -----------------------------------------------------------------------------------

        /// <summary>Keys still held from the shortcut would turn Ctrl+C into something else.</summary>
        private bool KeysReleased()
        {
            for (int i = 0; i < 150; i++)
            {
                bool down = false;
                foreach (int key in new int[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x0D, started }) down |= (Native.GetAsyncKeyState(key) & 0x8000) != 0;
                if (!down) return true;
                Wait(20);
            }
            return false;
        }

        private static void Press(ushort key)
        {
            List<Native.INPUT> inputs = new List<Native.INPUT>();
            bool ctrl = key != Right;
            if (ctrl) Add(inputs, 0x11, 0x1D, 0);
            ushort scan = (ushort)(key == C ? 0x2E : key == A ? 0x1E : key == V ? 0x2F : 0x4D);
            Add(inputs, key, scan, ctrl ? 0u : 1u);
            Add(inputs, key, scan, ctrl ? 2u : 3u);
            if (ctrl) Add(inputs, 0x11, 0x1D, 2);
            Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
        }

        private static void Add(List<Native.INPUT> inputs, ushort vk, ushort scan, uint flags)
        {
            Native.INPUT input = new Native.INPUT();
            input.Type = 1;
            input.Data.Key.Vk = vk;
            input.Data.Key.Scan = scan;
            input.Data.Key.Flags = flags;
            input.Data.Key.Extra = Keyboard.Mine;
            inputs.Add(input);
        }

        // ---- Clipboard ------------------------------------------------------------------------------

        private static string Copy()
        {
            uint before = Native.GetClipboardSequenceNumber();
            Press(C);
            for (int i = 0; i < 25; i++)
            {
                Wait(20);
                if (Native.GetClipboardSequenceNumber() == before) continue;
                Wait(30); // Some apps clear it first and fill it a moment later.
                try { return Clipboard.GetText(TextDataFormat.UnicodeText); }
                catch (ExternalException) { } // Another program is looking at it: try again.
            }
            return "";
        }

        internal static bool Put(string text, bool passing)
        {
            DataObject data = new DataObject();
            data.SetData(DataFormats.UnicodeText, text);
            // Keeps it out of the Win+V history and other clipboard tools.
            if (passing) data.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[4]));
            return Set(data);
        }

        private static bool Set(IDataObject data)
        {
            try { Clipboard.SetDataObject(data, true, 10, 30); return true; }
            catch (ExternalException) { return false; }
        }

        internal static IDataObject Save()
        {
            DataObject copy = new DataObject();
            try
            {
                IDataObject now = Clipboard.GetDataObject();
                if (now == null) return null;
                bool any = false;
                foreach (string format in new string[] { DataFormats.UnicodeText, DataFormats.Rtf, DataFormats.Html, DataFormats.FileDrop, DataFormats.Bitmap })
                {
                    object value = now.GetDataPresent(format) ? now.GetData(format) : null;
                    if (value == null) continue;
                    copy.SetData(format, value);
                    any = true;
                }
                if (!any) return null;
                copy.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[4]));
                return copy;
            }
            catch (ExternalException) { return null; }
        }

        internal static void Restore(IDataObject saved)
        {
            if (saved != null) { Set(saved); return; }
            try { Clipboard.Clear(); }
            catch (ExternalException) { }
        }
    }
}
