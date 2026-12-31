// Local, bounded, daily log storage for CampusNetAutoLogin.
// Logs stay local. v1.3 adds a configurable folder and explicit local ZIP export.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace CampusNetAutoLogin
{
    internal sealed class LogExportResult
    {
        public string ArchivePath = "";
        public int FileCount;
        public long ArchiveBytes;
    }

    internal static class LocalLog
    {
        private static readonly object Gate = new object();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private const long MaxFileBytes = 1024 * 1024;
        private const string MutexName = "Local\\CampusNetAutoLogin.Logging";
        private static int _retentionDays = AppSettings.DefaultLogRetentionDays;
        private static int _maxTotalMB = AppSettings.DefaultLogMaxTotalMB;
        private static string _configuredDirectory = "";
        private static string _directory;
        private static bool _usingFallback;
        private static bool _legacyChecked;

        // Default remains a logs folder next to the executable.
        public static string DefaultDirectoryPath
        {
            get { return Path.Combine(AppPaths.ExeDirectory, "logs"); }
        }

        // Resolved, writable location used for the next write. May be a safe fallback.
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

        public static bool IsUsingFallback
        {
            get
            {
                lock (Gate)
                {
                    EnsureDirectoryLocked();
                    return _usingFallback;
                }
            }
        }

        public static string ConfiguredDirectoryPath
        {
            get
            {
                lock (Gate) { return ResolveConfiguredDirectoryLocked(); }
            }
        }

        // The folder is persisted in settings.json. Pass an empty value for the default.
        public static void Configure(int retentionDays, int maxTotalMB)
        {
            Configure(retentionDays, maxTotalMB, "");
        }

        public static void Configure(int retentionDays, int maxTotalMB, string directory)
        {
            lock (Gate)
            {
                _retentionDays = Math.Max(1, Math.Min(365, retentionDays));
                _maxTotalMB = Math.Max(1, Math.Min(1024, maxTotalMB));
                _configuredDirectory = directory ?? "";
                _directory = null;
                _usingFallback = false;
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

        private static string ResolveConfiguredDirectoryLocked()
        {
            string chosen = _configuredDirectory;
            if (string.IsNullOrWhiteSpace(chosen)) return DefaultDirectoryPath;
            try
            {
                chosen = Environment.ExpandEnvironmentVariables(chosen.Trim().Trim('"').Trim());
                if (!Path.IsPathRooted(chosen)) return DefaultDirectoryPath;
                string full = Path.GetFullPath(chosen);
                if (full.Length > 3) full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return full;
            }
            catch { return DefaultDirectoryPath; }
        }

        // Used by the settings UI before persisting a new folder. Makes the folder if needed
        // and verifies that this Windows user can create (and remove) a file there.
        public static bool TryNormalizeDirectory(string input, out string normalized, out string error)
        {
            normalized = "";
            error = "";
            string probe = null;
            try
            {
                string text = string.IsNullOrWhiteSpace(input) ? DefaultDirectoryPath : input.Trim().Trim('"').Trim();
                text = Environment.ExpandEnvironmentVariables(text);
                if (!Path.IsPathRooted(text))
                {
                    error = "请填写完整的文件夹路径（例如 C:\\Logs\\CampusNet），或点击“浏览”选择。";
                    return false;
                }
                string full = Path.GetFullPath(text);
                if (full.Length > 3) full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (File.Exists(full))
                {
                    error = "这个路径指向一个现存的文件，请选择文件夹。";
                    return false;
                }
                Directory.CreateDirectory(full);
                probe = Path.Combine(full, ".write-test-" + Guid.NewGuid().ToString("N"));
                using (File.Create(probe)) { }
                File.Delete(probe);
                probe = null;
                normalized = full;
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { try { if (probe != null && File.Exists(probe)) File.Delete(probe); } catch { } }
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
            string preferred = ResolveConfiguredDirectoryLocked();
            string nearExe = DefaultDirectoryPath;
            string fallback = "";
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(local)) fallback = Path.Combine(local, "CampusNetAutoLogin", "logs");
            }
            catch { }
            if (CanWrite(preferred))
            {
                _directory = preferred;
                _usingFallback = false;
            }
            else if (CanWrite(nearExe))
            {
                _directory = nearExe;
                _usingFallback = !string.Equals(preferred, nearExe, StringComparison.OrdinalIgnoreCase);
            }
            else if (fallback.Length > 0 && CanWrite(fallback))
            {
                _directory = fallback;
                _usingFallback = !string.Equals(preferred, fallback, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                _directory = preferred;
                _usingFallback = true;
            }
            if (!_legacyChecked)
            {
                _legacyChecked = true;
                MigrateLegacyLocked();
            }
        }

        // v1.1 kept two files directly in the data folder. Move them into the active folder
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

        // Export only this program's managed campusnet-*.log files plus a small manifest.
        // Credentials, settings, unrelated files and the ZIP destination are never included.
        // The archive is written to a temporary sibling and renamed only after it is complete.
        public static LogExportResult ExportToZip(string destination)
        {
            if (string.IsNullOrWhiteSpace(destination)) throw new ArgumentException("请指定导出 ZIP 文件的完整路径。");
            lock (Gate)
            {
                EnsureDirectoryLocked();
                string directory = _directory;
                string dest = Path.GetFullPath(destination.Trim().Trim('"').Trim());
                string parent = Path.GetDirectoryName(dest);
                if (string.IsNullOrEmpty(parent)) throw new ArgumentException("导出路径无效：" + dest);
                Directory.CreateDirectory(parent);
                string temp = Path.Combine(parent, "." + Path.GetFileName(dest) + ".tmp-" + Guid.NewGuid().ToString("N"));
                Mutex mutex = null;
                bool acquired = false;
                try
                {
                    mutex = new Mutex(false, MutexName);
                    try { acquired = mutex.WaitOne(2500); }
                    catch (AbandonedMutexException) { acquired = true; }
                    var files = new List<FileInfo>();
                    foreach (string path in Directory.GetFiles(directory, "campusnet-*.log"))
                    {
                        try { var fi = new FileInfo(path); if (fi.Exists) files.Add(fi); } catch { }
                    }
                    files.Sort(delegate(FileInfo a, FileInfo b) { return string.CompareOrdinal(a.Name, b.Name); });
                    if (files.Count == 0) throw new InvalidOperationException("当前日志目录没有可导出的日志文件。");
                    foreach (FileInfo fi in files)
                        if (string.Equals(fi.FullName, dest, StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("导出文件不能覆盖正在使用的日志文件，请另选 ZIP 路径。");
                    var result = new LogExportResult();
                    result.ArchivePath = dest;
                    using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                    {
                        var infoEntry = zip.CreateEntry("export-info.txt", CompressionLevel.Optimal);
                        using (Stream s = infoEntry.Open())
                        using (var sw = new StreamWriter(s, Utf8NoBom))
                        {
                            var info = new StringBuilder();
                            info.AppendLine("CampusNetAutoLogin 本地日志导出");
                            info.AppendLine("导出时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                            info.AppendLine("程序版本: " + Program.AppVersion);
                            info.AppendLine("日志目录: " + directory);
                            info.AppendLine("保留设置: " + _retentionDays.ToString(CultureInfo.InvariantCulture) + " 天; 最多 " + _maxTotalMB.ToString(CultureInfo.InvariantCulture) + " MB");
                            info.AppendLine("导出文件数: " + files.Count.ToString(CultureInfo.InvariantCulture));
                            info.AppendLine("说明: 仅包含本机日志及此说明，不包含账号、密码、DPAPI 凭据、Cookie、票据或设置文件；不会自动上传。");
                            info.AppendLine("文件: " + string.Join(", ", files.ConvertAll(delegate(FileInfo f) { return f.Name; }).ToArray()));
                            sw.Write(info.ToString());
                        }
                        foreach (FileInfo fi in files)
                        {
                            if (!File.Exists(fi.FullName)) continue;
                            ZipArchiveEntry entry = zip.CreateEntry(fi.Name, CompressionLevel.Optimal);
                            using (Stream output = entry.Open())
                            using (var input = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                                input.CopyTo(output, 81920);
                            result.FileCount++;
                        }
                    }
                    if (result.FileCount == 0) throw new IOException("导出时日志文件已不存在，请重试。");
                    result.ArchiveBytes = new FileInfo(temp).Length;
                    if (File.Exists(dest)) File.Replace(temp, dest, null);
                    else File.Move(temp, dest);
                    temp = null;
                    return result;
                }
                finally
                {
                    try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch { }
                    if (mutex != null)
                    {
                        try { if (acquired) mutex.ReleaseMutex(); } catch { }
                        try { mutex.Dispose(); } catch { }
                    }
                }
            }
        }
    }
}
