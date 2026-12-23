using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Endless
{
    /// <summary>The menu of the icon near the clock, in the colours of the rest of the app.</summary>
    internal sealed class TrayMenu : ContextMenuStrip
    {
        private Theme theme;

        internal TrayMenu()
        {
            Font = new Font("Segoe UI", 9.5f);
            Padding = new Padding(4, 6, 4, 6);
            Restyle();
        }

        protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
        {
            Restyle(); // Windows may have switched between light and dark.
            base.OnOpening(e);
        }

        private void Restyle()
        {
            theme = Theme.Current();
            BackColor = theme.Back;
            ForeColor = theme.Text;
            Renderer = new Painter(theme);
        }

        protected override void OnItemAdded(ToolStripItemEventArgs e)
        {
            e.Item.Padding = new Padding(0, 4, 0, 4);
            base.OnItemAdded(e);
        }

        private sealed class Painter : ToolStripRenderer
        {
            private readonly Theme theme;
            internal Painter(Theme theme) { this.theme = theme; }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(theme.Back); }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (Pen pen = new Pen(theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = Popup.Round(new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 6))
                using (SolidBrush brush = new SolidBrush(theme.Accent)) e.Graphics.FillPath(brush, path);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = Ink(e.Item);
                e.TextRectangle = new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height);
                e.TextFormat |= TextFormatFlags.VerticalCenter;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle r = e.ImageRectangle;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen pen = new Pen(Ink(e.Item), Math.Max(1.6f, r.Width / 9f)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    e.Graphics.DrawLines(pen, new PointF[] { new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f), new PointF(r.X + r.Width * 0.8f, r.Y + r.Height * 0.3f) });
                }
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (Pen pen = new Pen(theme.Border)) e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
            }

            private Color Ink(ToolStripItem item) { return item.Selected ? theme.OnAccent : theme.Text; }
        }
    }
}
