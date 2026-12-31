// Local, bounded, daily log storage for CampusNetAutoLogin.
// Files stay beside the EXE under logs\; nothing is uploaded.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace CampusNetAutoLogin
{
    internal static class LocalLog
    {
        private static readonly object Gate = new object();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private const long MaxFileBytes = 1024 * 1024;
        private const string MutexName = "Local\\CampusNetAutoLogin.Logging";
        private static int _retentionDays = AppSettings.DefaultLogRetentionDays;
        private static int _maxTotalMB = AppSettings.DefaultLogMaxTotalMB;
        private static string _directory;
        private static bool _legacyChecked;

        // Preferred location: a logs folder next to the executable. If that location is
        // read-only, keep diagnostics working by falling back to the per-user data area.
        public static string DirectoryPath
        {
            get
            {
                lock (Gate)
                {
                    EnsureDirectoryLocked();
                    return _directory;
                }
            }
        }

        public static void Configure(int retentionDays, int maxTotalMB)
        {
            lock (Gate)
            {
                _retentionDays = Math.Max(1, Math.Min(365, retentionDays));
                _maxTotalMB = Math.Max(1, Math.Min(1024, maxTotalMB));
            }
        }

        public static string CurrentFilePath
        {
            get
            {
                lock (Gate)
                {
                    EnsureDirectoryLocked();
                    return CurrentPathFor(DateTime.Now);
                }
            }
        }

        private static string CurrentPathFor(DateTime localNow)
        {
            return Path.Combine(_directory, "campusnet-" + localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");
        }

        private static bool CanWrite(string directory)
        {
            string probe = null;
            try
            {
                Directory.CreateDirectory(directory);
                probe = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
                using (File.Create(probe)) { }
                return true;
            }
            catch { return false; }
            finally { try { if (probe != null && File.Exists(probe)) File.Delete(probe); } catch { } }
        }

        private static void EnsureDirectoryLocked()
        {
            if (_directory != null) return;
            string preferred = Path.Combine(AppPaths.ExeDirectory, "logs");
            string fallback = "";
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(local)) fallback = Path.Combine(local, "CampusNetAutoLogin", "logs");
            }
            catch { }
            if (CanWrite(preferred)) _directory = preferred;
            else if (fallback.Length > 0 && CanWrite(fallback)) _directory = fallback;
            else _directory = preferred;
            if (!_legacyChecked)
            {
                _legacyChecked = true;
                MigrateLegacyLocked();
            }
        }

        // v1.1 kept two files directly in the data folder. Move them into the new folder
        // without treating their old name as a permanently retained exception.
        private static void MigrateLegacyLocked()
        {
            try
            {
                string data = Path.GetFullPath(AppPaths.DataDir);
                string logs = Path.GetFullPath(_directory);
                string[] names = { "campusnet.log", "campusnet.log.old" };
                string[] targets = { "campusnet-legacy.log", "campusnet-legacy-old.log" };
                for (int i = 0; i < names.Length; i++)
                {
                    string oldPath = Path.Combine(data, names[i]);
                    if (!File.Exists(oldPath)) continue;
                    if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(oldPath)), logs, StringComparison.OrdinalIgnoreCase)) continue;
                    string name = targets[i];
                    string target = Path.Combine(_directory, name);
                    int suffix = 1;
                    while (File.Exists(target))
                    {
                        suffix++;
                        target = Path.Combine(_directory, "campusnet-legacy-" + suffix.ToString(CultureInfo.InvariantCulture) + ".log");
                    }
                    try { File.Move(oldPath, target); }
                    catch
                    {
                        try { File.Copy(oldPath, target, false); File.Delete(oldPath); }
                        catch { try { if (File.Exists(target)) File.Delete(target); } catch { } }
                    }
                }
            }
            catch { }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    EnsureDirectoryLocked();
                    DateTime now = DateTime.Now;
                    string current = CurrentPathFor(now);
                    Mutex mutex = null;
                    bool acquired = false;
                    try
                    {
                        mutex = new Mutex(false, MutexName);
                        try { acquired = mutex.WaitOne(500); }
                        catch (AbandonedMutexException) { acquired = true; }
                        if (!acquired) return;
                        try { File.AppendAllText(current, now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + "\r\n", Utf8NoBom); }
                        catch { return; }
                        RotateOversizedLocked(current);
                        PruneLocked(now, current);
                    }
                    finally
                    {
                        if (mutex != null)
                        {
                            try { if (acquired) mutex.ReleaseMutex(); } catch { }
                            try { mutex.Dispose(); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static void RotateOversizedLocked(string current)
        {
            try
            {
                if (!File.Exists(current) || new FileInfo(current).Length < MaxFileBytes) return;
                string stem = Path.GetFileNameWithoutExtension(current);
                string directory = Path.GetDirectoryName(current);
                for (int part = 1; part < 1000; part++)
                {
                    string name = stem + "-part" + part.ToString("000", CultureInfo.InvariantCulture) + ".log";
                    string target = Path.Combine(directory, name);
                    if (File.Exists(target)) continue;
                    File.Move(current, target);
                    return;
                }
            }
            catch { }
        }

        private static void PruneLocked(DateTime localNow, string activePath)
        {
            try
            {
                DateTime cutoff = localNow.Date.AddDays(-(_retentionDays - 1));
                string activeFull = Path.GetFullPath(activePath);
                var files = new List<FileInfo>();
                foreach (string path in Directory.GetFiles(_directory, "campusnet-*.log"))
                {
                    try
                    {
                        var info = new FileInfo(path);
                        if (info.LastWriteTime < cutoff)
                        {
                            if (!string.Equals(info.FullName, activeFull, StringComparison.OrdinalIgnoreCase)) TryDelete(path);
                        }
                        else if (info.Exists) files.Add(info);
                    }
                    catch { }
                }
                long total = 0;
                foreach (FileInfo f in files) total += f.Length;
                long limit = (long)_maxTotalMB * 1024L * 1024L;
                files.Sort(delegate(FileInfo a, FileInfo b)
                {
                    int c = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                    return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
                });
                foreach (FileInfo f in files)
                {
                    if (total <= limit) break;
                    if (string.Equals(f.FullName, activeFull, StringComparison.OrdinalIgnoreCase)) continue;
                    long length = f.Length;
                    if (TryDelete(f.FullName)) total -= length;
                }
            }
            catch { }
        }

        private static bool TryDelete(string path)
        {
            try { File.Delete(path); return true; } catch { return false; }
        }
    }
}