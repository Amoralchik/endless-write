using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using UiaRect = System.Windows.Rect;

namespace Endless
{
    /// <summary>What Windows accessibility says about the text box that has the keyboard.</summary>
    internal sealed class TextField
    {
        internal const int LookBack = 64;

        internal string App = "";
        internal bool Editable, Password;
        internal Rectangle Caret;            // Empty when unknown.
        internal string Before;              // Up to LookBack characters of the current line; null when unreadable.
        internal bool LetterAfter;
        internal Rectangle Selected;         // End of the selected text; empty when nothing is selected or it is unknown.
        internal bool HasSelection;          // Some text is certainly selected.
        private IntPtr window;               // The window with the keyboard. Browsers have only one for all their boxes.
        private int[] id;                    // Which box it is inside that window; null when unknown.
        private bool sure;                   // The id belongs to a text box, and not to something around it.

        // Replaced as a whole: several threads ask.
        private static volatile Tuple<int, string> lastApp = Tuple.Create(0, "");

        internal static string AppName(int pid)
        {
            Tuple<int, string> last = lastApp;
            if (pid == last.Item1) return last.Item2;
            string name = "";
            try { using (Process process = Process.GetProcessById(pid)) name = process.ProcessName; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            lastApp = Tuple.Create(pid, name);
            return name;
        }

        internal static string ForegroundApp()
        {
            int pid;
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
            return AppName(pid);
        }

        /// <summary>Whether the other one is the same text box as this, as far as Windows can tell.</summary>
        internal bool Same(TextField other)
        {
            if (window != other.window) return false;
            return !sure || id == null || other.id == null || System.Linq.Enumerable.SequenceEqual(id, other.id);
        }

        /// <summary>Slow apps can take a while to answer, so call this from a worker thread only.</summary>
        internal static TextField Inspect()
        {
            TextField field = new TextField();
            field.App = ForegroundApp();
            Native.GuiThreadInfo gui = Native.Gui();
            field.window = gui.Focus;
            Rectangle classic = Rectangle.Empty;
            if (gui.Caret != IntPtr.Zero && gui.CaretRect.Bottom > gui.CaretRect.Top)
            {
                Native.POINT corner = new Native.POINT(gui.CaretRect.Left, gui.CaretRect.Top);
                Native.ClientToScreen(gui.Caret, ref corner);
                classic = new Rectangle(corner.X, corner.Y, 1, gui.CaretRect.Bottom - gui.CaretRect.Top);
                field.Editable = true;
            }
            if (field.ReadClassic(gui.Focus)) { field.Caret = classic; return field; }
            try { field.ReadAccessible(); }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
            catch (TimeoutException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            if (field.Caret.IsEmpty) field.Caret = classic;
            return field;
        }

        /// <summary>
        /// Old-style edit boxes (Notepad, many tools) answer directly, much faster than through accessibility.
        /// Returns false when this is some other kind of control.
        /// </summary>
        private bool ReadClassic(IntPtr window)
        {
            const uint GetText = 0x0D, GetSelection = 0xB0, GetPasswordChar = 0xD2, AbortIfHung = 2, Timeout = 150;
            StringBuilder name = new StringBuilder(256);
            if (window == IntPtr.Zero || Native.GetClassName(window, name, 256) == 0) return false;
            string type = name.ToString().ToUpperInvariant();
            if (type != "EDIT" && type != "TEDIT" && type != "TMEMO" && !type.StartsWith("WINDOWSFORMS10.EDIT.")) return false;

            int style = Native.GetWindowLong(window, -16);
            IntPtr result;
            if ((style & 0x20) != 0) { Password = true; return true; }
            // If it does not answer, assume the worst.
            if (Native.SendMessageTimeout(window, GetPasswordChar, IntPtr.Zero, IntPtr.Zero, AbortIfHung, Timeout, out result) == IntPtr.Zero || result != IntPtr.Zero) { Password = true; return true; }
            Editable = (style & 0x800) == 0;
            if (!Editable || Native.SendMessageTimeout(window, GetSelection, IntPtr.Zero, IntPtr.Zero, AbortIfHung, Timeout, out result) == IntPtr.Zero) return true;
            int start = (int)((long)result & 0xFFFF), end = (int)(((long)result >> 16) & 0xFFFF);
            HasSelection = start != end;
            if (start != end || start == 0xFFFF) return true; // Selected text, or too long for this message.
            StringBuilder text = new StringBuilder(end + 2);
            if (Native.GetTextTimeout(window, GetText, new IntPtr(end + 2), text, AbortIfHung, Timeout, out result) == IntPtr.Zero || text.Length < end) return true;
            LetterAfter = text.Length > end && Char.IsLetter(text[end]);
            int from = Math.Max(0, end - LookBack);
            Before = Clean(text.ToString(from, end - from));
            Before = Before.Substring(Before.LastIndexOf('\n') + 1);
            return true;
        }

        private void ReadAccessible()
        {
            AutomationElement element = AutomationElement.FocusedElement;
            if (element == null) return;
            AutomationElement.AutomationElementInformation info = element.Current;
            if (info.IsPassword) { Password = true; return; }
            id = element.GetRuntimeId();

            object pattern;
            bool readOnly = false, hasValue = element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern);
            if (hasValue) readOnly = ((ValuePattern)pattern).Current.IsReadOnly;
            if (info.ControlType == ControlType.Edit && !readOnly) Editable = sure = true;

            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return;
            TextPattern text = (TextPattern)pattern;
            TextPatternRange[] selection = text.GetSelection();
            if (selection == null || selection.Length == 0) return;
            TextPatternRange caret = selection[0];
            if (!Editable && !readOnly)
            {
                // Rich editors without a proper role still say whether their text can be changed.
                object locked = caret.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                Editable = sure = locked is bool && !(bool)locked;
            }
            if (!Editable) return;
            if (caret.CompareEndpoints(TextPatternRangeEndpoint.Start, caret, TextPatternRangeEndpoint.End) != 0)
            {
                HasSelection = true;
                Selected = First(caret.GetBoundingRectangles(), true);
                return;
            }

            // Ranges can run past the box into the page around it: always stay inside.
            TextPatternRange all = text.DocumentRange;
            TextPatternRange before = caret.Clone();
            before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -LookBack);
            if (before.CompareEndpoints(TextPatternRangeEndpoint.Start, all, TextPatternRangeEndpoint.Start) < 0)
                before.MoveEndpointByRange(TextPatternRangeEndpoint.Start, all, TextPatternRangeEndpoint.Start);
            string raw = before.GetText(LookBack * 2);
            Before = Clean(raw);
            int newline = Before.LastIndexOf('\n');
            if (newline >= 0) Before = Before.Substring(newline + 1);

            TextPatternRange after = caret.Clone();
            after.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1);
            string next = after.CompareEndpoints(TextPatternRangeEndpoint.End, all, TextPatternRangeEndpoint.End) <= 0 ? after.GetText(1) : "";
            LetterAfter = next.Length > 0 && Char.IsLetter(next[0]);

            Caret = First(caret.GetBoundingRectangles(), false);
            if (Caret.IsEmpty && raw.Length > 0)
            {
                // Browsers give no rectangle for a bare caret; the right edge of the last letter is the same place.
                TextPatternRange letter = caret.Clone();
                letter.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
                Caret = First(letter.GetBoundingRectangles(), true);
            }
            if (Caret.IsEmpty)
            {
                UiaRect box = info.BoundingRectangle;
                if (!box.IsEmpty && box.Height > 0 && box.Height < 200) Caret = new Rectangle((int)box.X + 8, (int)box.Y, 1, (int)box.Height);
            }
        }

        /// <summary>Removes the invisible fillers rich editors put in their text.</summary>
        internal static string Clean(string text)
        {
            return text.Replace("\uFEFF", "").Replace("\u200B", "").Replace("\u2060", "").Replace('\u00A0', ' ').Replace('\r', '\n').Replace('\uFFFC', ' ');
        }

        private static Rectangle First(UiaRect[] rects, bool rightEdge)
        {
            for (int i = rects.Length - 1; i >= 0; i--)
            {
                UiaRect r = rects[i];
                if (r.IsEmpty || r.Height <= 0 || Double.IsNaN(r.X) || Double.IsInfinity(r.X)) continue;
                return new Rectangle((int)Math.Round(rightEdge ? r.Right : r.X), (int)Math.Round(r.Y), 1, (int)Math.Round(r.Height));
            }
            return Rectangle.Empty;
        }
    }
}
