using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Endless
{
    /// <summary>llama.cpp, the separate program that runs models: finding it, starting it, and downloading models for it.</summary>
    internal static class Llama
    {
        private static readonly object Gate = new object();

        internal static bool IsRuntime(string path)
        {
            string name = Path.GetFileName(path ?? "").ToLowerInvariant();
            return (name == "llama-server.exe" || name == "llama.exe") && File.Exists(path);
        }

        /// <summary>The llama.cpp to use: the chosen one, or the first one in the usual places. Null when there is none.</summary>
        internal static string FindRuntime(string chosen)
        {
            if (IsRuntime(chosen)) return chosen;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            List<string> folders = new List<string>();
            foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (part.Trim().Length > 0) folders.Add(part.Trim().Trim('"'));
            folders.Add(Path.Combine(local, @"Microsoft\WinGet\Links"));
            folders.Add(Path.Combine(home, @"scoop\shims"));
            folders.Add(Path.Combine(local, @"Programs\llama.cpp"));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "llama.cpp"));
            folders.Add(@"C:\llama.cpp");
            folders.Add(Path.Combine(home, "llama.cpp"));
            // Other programs that bring their own copy.
            folders.AddRange(Below(Path.Combine(local, @"hermes\runtimes\llamacpp")));
            folders.Add(Path.Combine(home, @".unsloth\llama.cpp\build\bin\Release"));
            foreach (string name in new string[] { "llama-server.exe", "llama.exe" })
                foreach (string place in folders)
                {
                    try { string path = Path.Combine(place, name); if (Path.IsPathRooted(path) && File.Exists(path)) return path; }
                    catch (ArgumentException) { } // PATH can contain anything.
                }
            return null;
        }

        /// <summary>Folders in a folder, the newest first.</summary>
        private static List<string> Below(string parent)
        {
            List<string> found = new List<string>();
            try
            {
                if (!Directory.Exists(parent)) return found;
                found.AddRange(Directory.GetDirectories(parent));
                found.Sort(delegate(string a, string b) { return Directory.GetLastWriteTimeUtc(b).CompareTo(Directory.GetLastWriteTimeUtc(a)); });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return found;
        }

        /// <summary>Downloads a model and checks that it is exactly the expected file. Throws with a readable message.</summary>
        /// <returns>False when it was stopped.</returns>
        internal static bool Fetch(string address, string target, long size, string expected, Action<int> progress, Func<bool> stop)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string fresh = target + ".new";
            HttpWebRequest request = null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                request = (HttpWebRequest)WebRequest.Create(address);
                request.UserAgent = "EndlessWrite";
                request.Timeout = request.ReadWriteTimeout = 30000;
                string hash;
                using (WebResponse response = request.GetResponse())
                using (Stream from = response.GetResponseStream())
                using (FileStream to = File.Create(fresh))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] buffer = new byte[1 << 17];
                    long done = 0;
                    int read, shown = -1;
                    while ((read = Read(from, buffer)) > 0)
                    {
                        if (stop()) { request.Abort(); return false; }
                        done += read;
                        if (done > size) { request.Abort(); break; }
                        to.Write(buffer, 0, read);
                        sha.TransformBlock(buffer, 0, read, null, 0);
                        int percent = (int)(done * 100 / size);
                        if (percent != shown) { shown = percent; progress(Math.Min(99, percent)); }
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
                if (hash != expected) throw new InvalidDataException("The downloaded file was not the expected one, so it was deleted. Try again later.");
                if (File.Exists(target)) File.Delete(target);
                File.Move(fresh, target);
                return true;
            }
            catch (WebException) { throw new InvalidDataException("Download failed. Check your internet connection and try again."); }
            finally
            {
                if (request != null) request.Abort();
                if (File.Exists(fresh)) File.Delete(fresh);
            }
        }

        private static int Read(Stream from, byte[] buffer)
        {
            try { return from.Read(buffer, 0, buffer.Length); }
            catch (IOException error) { throw new WebException(error.Message, error); }
        }

        /// <summary>Starts it on a port of its own, only for this computer and only for who knows the secret.</summary>
        internal static Process Start(string runtime, string arguments, string secret, out string address)
        {
            int port = FreePort();
            ProcessStartInfo start = new ProcessStartInfo(runtime);
            start.Arguments = (Path.GetFileName(runtime).ToLowerInvariant() == "llama.exe" ? "serve " : "") + arguments + " --host 127.0.0.1 --port " + port;
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            // Keeps web pages and other programs from asking it. In the environment, because command lines are visible.
            start.EnvironmentVariables["LLAMA_API_KEY"] = secret;
            Process process = Process.Start(start);
            Tie(process);
            address = "http://127.0.0.1:" + port;
            return process;
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        internal static void End(Process old)
        {
            if (old == null) return;
            try { if (!old.HasExited) { old.Kill(); old.WaitForExit(3000); } }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // ---- Never left behind -------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            internal long ProcessTime, JobTime;
            internal uint Flags;
            internal UIntPtr Smallest, Largest;
            internal uint Processes;
            internal UIntPtr Affinity;
            internal uint Priority, Scheduling;
            internal ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes;
            internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        private static IntPtr job;

        /// <summary>Windows ends it together with this app, even after a crash.</summary>
        private static void Tie(Process child)
        {
            lock (Gate) if (job == IntPtr.Zero)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                Limits limits = new Limits();
                limits.Flags = 0x2000; // End all when the last handle is closed.
                SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Limits)));
            }
            AssignProcessToJobObject(job, child.Handle);
        }
    }
}
