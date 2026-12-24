using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Endless
{
    /// <summary>What the app's windows share: a thread of their own, styles and colours.</summary>
    internal static class Ui
    {
        /// <summary>Windows live on their own threads, so they can never slow typing down.</summary>
        internal static Dispatcher Thread(string name)
        {
            Dispatcher dispatcher = null;
            using (ManualResetEvent ready = new ManualResetEvent(false))
            {
                Thread thread = new Thread(delegate()
                {
                    dispatcher = Dispatcher.CurrentDispatcher;
                    dispatcher.UnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e) { Log.Error(name, e.Exception); e.Handled = true; };
                    ready.Set();
                    Dispatcher.Run();
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.IsBackground = true;
                thread.Name = name;
                thread.Start();
                ready.WaitOne();
            }
            return dispatcher;
        }

        internal static Window Load(string name)
        {
            Window window = (Window)XamlReader.Parse(Read(name).Replace("<!--STYLES-->", Read("Styles.xaml"))
                .Replace("MOTION", SystemParameters.ClientAreaAnimation ? "0:0:0.14" : "0:0:0"));
            Paint(window, Theme.Current());
            return window;
        }

        /// <summary>Room for the shadow around a window that floats next to a text, see Rewriter.xaml and Checker.xaml.</summary>
        internal const int Edge = 20;

        /// <summary>Puts a window below the text when it fits there, else above, always completely on the screen. In real pixels.</summary>
        internal static void Place(Window window, System.Drawing.Rectangle near)
        {
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || near.IsEmpty) return;
            double scale = System.Windows.Interop.HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice.M11;
            int width = (int)((window.Width - 2 * Edge) * scale), height = (int)Math.Ceiling((window.ActualHeight - 2 * Edge) * scale), edge = (int)(Edge * scale), gap = (int)(8 * scale);
            System.Drawing.Rectangle area = System.Windows.Forms.Screen.FromPoint(near.Location).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(near.Left - (int)(20 * scale), area.Right - width));
            int y = near.Bottom + gap;
            if (y + height > area.Bottom) y = near.Top - gap - height;
            if (y < area.Top) y = Math.Max(area.Top, area.Bottom - height);
            Native.SetWindowPos(handle, IntPtr.Zero, x - edge, y - edge, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        internal static string Read(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (StreamReader reader = new StreamReader(stream)) return reader.ReadToEnd();
        }

        internal static void Paint(Window window, Theme theme)
        {
            bool dark = theme.Back.GetBrightness() < 0.5f;
            Set(window, "Back", Convert(theme.Back));
            Set(window, "Base", (Color)ColorConverter.ConvertFromString(dark ? "#101118" : "#E6E7F0"));
            Set(window, "Field", (Color)ColorConverter.ConvertFromString(dark ? "#292B3A" : "#EEEFF5"));
            Set(window, "Line", (Color)ColorConverter.ConvertFromString(dark ? "#3A3C4F" : "#D3D5E2"));
            Set(window, "Off", (Color)ColorConverter.ConvertFromString(dark ? "#62657A" : "#8B8EA3"));
            Set(window, "Hover", (Color)ColorConverter.ConvertFromString(dark ? "#14FFFFFF" : "#0F000000"));
            window.Resources["Wash"] = dark ? 0.55 : 0.28;
            Set(window, "Text", Convert(theme.Text));
            Set(window, "Muted", Convert(theme.Muted));
            Set(window, "Accent", Convert(theme.Accent));
            Color mark = Convert(theme.Accent);
            Set(window, "Mark", Color.FromArgb((byte)(dark ? 90 : 48), mark.R, mark.G, mark.B));
            Set(window, "OnAccent", Convert(theme.OnAccent));
            Color top = Convert(theme.Accent);
            window.Resources["AccentWash"] = new LinearGradientBrush(top, Color.FromArgb(0, top.R, top.G, top.B), 90);
        }

        /// <summary>Shows a picture made with System.Drawing, transparency included.</summary>
        internal static BitmapSource Picture(System.Drawing.Bitmap image, float scale)
        {
            System.Drawing.Rectangle all = new System.Drawing.Rectangle(0, 0, image.Width, image.Height);
            System.Drawing.Imaging.BitmapData data = image.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try { return BitmapSource.Create(image.Width, image.Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, data.Scan0, data.Stride * data.Height, data.Stride); }
            finally { image.UnlockBits(data); }
        }

        private static Color Convert(System.Drawing.Color c) { return Color.FromArgb(c.A, c.R, c.G, c.B); }
        private static void Set(Window window, string name, Color color) { window.Resources[name] = new SolidColorBrush(color); }
    }
}
