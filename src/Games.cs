using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Endless
{
    /// <summary>
    /// Notices a full-screen game, so that suggestions can rest during it. Other full-screen windows do not count,
    /// because people also write in a full-screen browser or document.
    /// </summary>
    internal static class Games
    {
        private const string List = @"System\GameConfigStore\Children";
        private const int Style = -16, Caption = 0xC00000, ExclusiveFullScreen = 3;

        private static IntPtr lastWindow;
        private static int lastPid, lastLook;
        private static bool lastKnown;

        /// <summary>Looks twice a second on its own thread, and calls back there when the answer changes.</summary>
        internal static void Watch(Func<bool> wanted, Action<bool> changed)
        {
            Thread thread = new Thread(delegate()
            {
                bool playing = false;
                while (true)
                {
                    try
                    {
                        bool now = wanted() && InFront();
                        if (now != playing) { playing = now; changed(now); }
                    }
                    catch (Exception error) { Log.Error("games", error); }
                    Thread.Sleep(500);
                }
            });
            thread.IsBackground = true;
            thread.Name = "Games";
            thread.Start();
        }

        internal static bool InFront()
        {
            IntPtr window = Native.GetForegroundWindow();
            Native.RECT area;
            Native.MonitorInfo monitor = new Native.MonitorInfo();
            monitor.Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MonitorInfo));
            if (window == IntPtr.Zero || !Native.GetWindowRect(window, out area)) return false;
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(window, 2), ref monitor) || !Covers(area, monitor.Whole)) return false;
            int state;
            if (Native.SHQueryUserNotificationState(out state) == 0 && state == ExclusiveFullScreen) return true;
            // A maximised window also covers the screen when the taskbar hides itself, but it keeps its title bar.
            if ((Native.GetWindowLong(window, Style) & Caption) == Caption) return false;
            return IsKnown(window);
        }

        internal static bool Covers(Native.RECT window, Native.RECT screen)
        {
            return window.Left <= screen.Left && window.Top <= screen.Top && window.Right >= screen.Right && window.Bottom >= screen.Bottom;
        }

        /// <summary>Remembers the answer for the window in front. A "no" is checked again, because Windows may list a new game only after it started.</summary>
        private static bool IsKnown(IntPtr window)
        {
            int pid;
            Native.GetWindowThreadProcessId(window, out pid);
            bool same = window == lastWindow && pid == lastPid;
            if (same && (lastKnown || unchecked(Environment.TickCount - lastLook) < 5000)) return lastKnown;
            string path = PathOf(pid);
            lastKnown = path.Length > 0 && IsGame(path, Listed());
            lastWindow = window;
            lastPid = pid;
            lastLook = Environment.TickCount;
            return lastKnown;
        }

        internal static bool IsGame(string path, ICollection<string> listed)
        {
            return path.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) >= 0 || listed.Contains(path);
        }

        /// <summary>
        /// The games that Windows itself recognised, for its Game Bar. Entries without a game number are left out:
        /// they can be any program that the Game Bar was once used in, such as Discord.
        /// </summary>
        internal static HashSet<string> Listed()
        {
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (RegistryKey list = Registry.CurrentUser.OpenSubKey(List))
            {
                if (list == null) return paths;
                foreach (string name in list.GetSubKeyNames())
                    using (RegistryKey entry = list.OpenSubKey(name))
                    {
                        string path = entry == null ? null : entry.GetValue("MatchedExeFullPath") as string;
                        if (!String.IsNullOrEmpty(path) && !String.IsNullOrEmpty(entry.GetValue("GameDVR_GameGUID") as string)) paths.Add(path);
                    }
            }
            return paths;
        }

        private static string PathOf(int pid)
        {
            IntPtr process = Native.OpenProcess(0x1000, false, pid); // Limited rights, which games with cheat protection allow too.
            if (process == IntPtr.Zero) return "";
            try
            {
                StringBuilder path = new StringBuilder(1024);
                int size = path.Capacity;
                return Native.QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : "";
            }
            finally { Native.CloseHandle(process); }
        }
    }
}
