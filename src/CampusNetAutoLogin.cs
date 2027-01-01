// CampusNetAutoLogin — 成都信息工程大学校园网自动认证守护
// Version 1.3: single executable, first-run WinForms setup, selectable provider,
// DPAPI-protected credentials, configurable local logs/ZIP export and silent automatic reconnect.
// SPDX-License-Identifier: MIT

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("CampusNetAutoLogin")]
[assembly: AssemblyProduct("CampusNetAutoLogin")]
[assembly: AssemblyDescription("Windows 校园网自动认证：首次设置向导 + 静默自动重连")]
[assembly: AssemblyCompany("CampusNetAutoLogin contributors")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace CampusNetAutoLogin
{
    internal sealed class HttpResult
    {
        public int Status;
        public string Body;
        public string Location;
    }

    internal sealed class PortalSession : IDisposable
    {
        public void Dispose() { }
        public const string Portal = "http://10.254.241.66";
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        private readonly CookieContainer _cookies = new CookieContainer();

        public string SessionId = "";
        public string UserIp = "";
        public string NasIp = "";
        public string CustomPageId = "";

        private HttpWebRequest Make(string url, string method, string referer)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.CookieContainer = _cookies;
            req.AllowAutoRedirect = false;
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.Proxy = null;
            req.UserAgent = UserAgent;
            req.Accept = "*/*";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
            return req;
        }

        private static HttpResult ReadResponse(HttpWebResponse r)
        {
            using (r)
            using (Stream s = r.GetResponseStream())
            using (var sr = new StreamReader(s, Encoding.UTF8))
            {
                var result = new HttpResult();
                result.Status = (int)r.StatusCode;
                result.Location = r.Headers["Location"];
                result.Body = sr.ReadToEnd();
                return result;
            }
        }

        private HttpResult Send(HttpWebRequest req, string body, string contentType)
        {
            if (body != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                req.ContentLength = bytes.Length;
                req.ContentType = contentType;
                using (Stream s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            }
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse()) return ReadResponse(resp);
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp == null) throw new Exception("HTTP request failed: " + ex.Status + ": " + ex.Message, ex);
                return ReadResponse(resp);
            }
        }

        public HttpResult Get(string urlOrPath, string referer)
        {
            string url = urlOrPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? urlOrPath : Portal + urlOrPath;
            return Send(Make(url, "GET", referer), null, null);
        }

        public HttpResult PostJson(string path, string json, string referer)
        {
            return Send(Make(Portal + path, "POST", referer), json, "application/json; charset=UTF-8");
        }

        public HttpResult PostForm(string url, string form, string referer)
        {
            return Send(Make(url, "POST", referer), form, "application/x-www-form-urlencoded; charset=UTF-8");
        }
    }

    internal sealed class ProviderOption
    {
        public string Value;
        public string Name;
        public ProviderOption(string value, string name)
        {
            Value = value ?? "";
            Name = string.IsNullOrWhiteSpace(name) ? Value : name.Trim();
        }
        public override string ToString() { return Name; }
    }

    internal sealed class AppSettings
    {
        public const int DefaultLogRetentionDays = 7;
        public const int DefaultLogMaxTotalMB = 20;
        public string Service { get; set; }
        public string ServiceName { get; set; }
        public int LogRetentionDays { get; set; }
        public int LogMaxTotalMB { get; set; }
        // Empty means the default logs folder beside the executable.
        public string LogDirectory { get; set; }
        // Null = legacy settings without autoStart; infer from existing registrations without deleting.
        public bool? AutoStart { get; set; }

        public AppSettings()
        {
            LogRetentionDays = DefaultLogRetentionDays;
            LogMaxTotalMB = DefaultLogMaxTotalMB;
            LogDirectory = "";
            AutoStart = null;
        }
    }

    internal static class AppPaths
    {
        private static string _dataDir;
        public static string OverrideDataDir;

        public static string ExePath
        {
            get { return Assembly.GetExecutingAssembly().Location; }
        }
        public static string ExeDirectory
        {
            get { return Path.GetDirectoryName(ExePath); }
        }
        public static string DataDir
        {
            get
            {
                if (_dataDir == null) _dataDir = ResolveDataDir();
                return _dataDir;
            }
        }
        public static string CredPath { get { return Path.Combine(DataDir, "credentials.dat"); } }
        public static string SettingsPath { get { return Path.Combine(DataDir, "settings.json"); } }
        public static string LogPath { get { return Path.Combine(DataDir, "campusnet.log"); } }

        public static void ConfigureFromArgs(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--data-dir" && i + 1 < args.Length)
                {
                    OverrideDataDir = Path.GetFullPath(args[i + 1]);
                    _dataDir = null;
                    i++;
                }
                else if (args[i].StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
                {
                    OverrideDataDir = Path.GetFullPath(args[i].Substring("--data-dir=".Length));
                    _dataDir = null;
                }
            }
        }

        private static string ResolveDataDir()
        {
            if (!string.IsNullOrEmpty(OverrideDataDir)) return OverrideDataDir;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string standard = string.IsNullOrEmpty(local) ? "" : Path.Combine(local, "CampusNetAutoLogin");
            if (standard.Length > 0 && (File.Exists(Path.Combine(standard, "credentials.dat")) || File.Exists(Path.Combine(standard, "settings.json"))))
                return standard;

            // v1.0 stored its files beside the EXE; keep using that folder after an upgrade.
            string legacy = ExeDirectory;
            if (File.Exists(Path.Combine(legacy, "credentials.dat")) || File.Exists(Path.Combine(legacy, "settings.json")))
                return legacy;
            return standard.Length > 0 ? standard : ExeDirectory;
        }
    }

    internal static class ConfigStore
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public static bool HasCredentials { get { return File.Exists(AppPaths.CredPath); } }

        public static bool TryLoadCredentials(out string username, out string password)
        {
            username = ""; password = "";
            try
            {
                if (!File.Exists(AppPaths.CredPath)) return false;
                byte[] enc = File.ReadAllBytes(AppPaths.CredPath);
                byte[] raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                try
                {
                    string text = Encoding.UTF8.GetString(raw);
                    var d = Json.Deserialize<Dictionary<string, object>>(text);
                    if (d == null || !d.ContainsKey("username") || !d.ContainsKey("password")) return false;
                    username = Convert.ToString(d["username"]);
                    password = Convert.ToString(d["password"]);
                    return !string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password);
                }
                finally { Array.Clear(raw, 0, raw.Length); }
            }
            catch { username = ""; password = ""; return false; }
        }

        public static void SaveCredentials(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                throw new ArgumentException("账号和密码不能为空");
            var d = new Dictionary<string, object>();
            d["username"] = username.Trim();
            d["password"] = password;
            string text = Json.Serialize(d);
            byte[] raw = Encoding.UTF8.GetBytes(text);
            byte[] blob = null;
            try
            {
                blob = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
                WriteBytesAtomic(AppPaths.CredPath, blob);
            }
            finally
            {
                Array.Clear(raw, 0, raw.Length);
                if (blob != null) Array.Clear(blob, 0, blob.Length);
            }
        }

        // Returns null when setup has not written settings yet. Malformed settings throw.
        public static AppSettings LoadSettings()
        {
            if (!File.Exists(AppPaths.SettingsPath)) return null;
            string text = File.ReadAllText(AppPaths.SettingsPath, Utf8NoBom);
            var d = Json.Deserialize<Dictionary<string, object>>(text);
            if (d == null || !d.ContainsKey("service")) throw new InvalidDataException("settings.json 缺少 service 字段");
            string service = Convert.ToString(d["service"]);
            if (string.IsNullOrWhiteSpace(service)) throw new InvalidDataException("settings.json 的 service 字段为空");
            string name = d.ContainsKey("serviceName") ? Convert.ToString(d["serviceName"]) : "";
            var s = new AppSettings();
            s.Service = service.Trim();
            s.ServiceName = string.IsNullOrWhiteSpace(name) ? s.Service : name.Trim();
            s.LogRetentionDays = ReadIntSetting(d, "logRetentionDays", AppSettings.DefaultLogRetentionDays, 1, 365);
            s.LogMaxTotalMB = ReadIntSetting(d, "logMaxTotalMB", AppSettings.DefaultLogMaxTotalMB, 1, 1024);
            object rawDir;
            s.LogDirectory = d.TryGetValue("logDirectory", out rawDir) && rawDir != null ? Convert.ToString(rawDir).Trim() : "";
            object rawAutoStart;
            if (d.TryGetValue("autoStart", out rawAutoStart) && rawAutoStart != null)
            {
                if (rawAutoStart is bool) s.AutoStart = (bool)rawAutoStart;
                else
                {
                    bool parsed;
                    if (bool.TryParse(Convert.ToString(rawAutoStart), out parsed)) s.AutoStart = parsed;
                }
            }
            return s;
        }

        private static int ReadIntSetting(Dictionary<string, object> d, string key, int fallback, int min, int max)
        {
            object raw;
            if (!d.TryGetValue(key, out raw) || raw == null) return fallback;
            int value;
            try { value = Convert.ToInt32(raw, CultureInfo.InvariantCulture); }
            catch { return fallback; }
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static void SaveSettings(AppSettings settings)
        {
            if (settings == null || string.IsNullOrWhiteSpace(settings.Service)) throw new ArgumentException("必须指定运营商");
            var d = new Dictionary<string, object>();
            d["service"] = settings.Service.Trim();
            d["serviceName"] = string.IsNullOrWhiteSpace(settings.ServiceName) ? settings.Service.Trim() : settings.ServiceName.Trim();
            d["logRetentionDays"] = settings.LogRetentionDays;
            d["logMaxTotalMB"] = settings.LogMaxTotalMB;
            d["logDirectory"] = settings.LogDirectory == null ? "" : settings.LogDirectory.Trim();
            if (settings.AutoStart.HasValue) d["autoStart"] = settings.AutoStart.Value;
            byte[] bytes = Utf8NoBom.GetBytes(Json.Serialize(d));
            WriteBytesAtomic(AppPaths.SettingsPath, bytes);
        }

        private static void WriteBytesAtomic(string path, byte[] bytes)
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                File.Move(temp, path);
            }
        }
    }

    internal enum StartupEntryState
    {
        Missing,
        Enabled,
        DisabledByWindows,
        Invalid,
        Unreadable
    }

    internal sealed class StartupEntryStatus
    {
        public StartupEntryState State;
        public bool Exists;
        public bool ApprovedDisabled;
        public string Detail = "";

        public bool IsEffective { get { return State == StartupEntryState.Enabled; } }

        public string StateName
        {
            get
            {
                switch (State)
                {
                    case StartupEntryState.Enabled: return "enabled";
                    case StartupEntryState.DisabledByWindows: return "disabled";
                    case StartupEntryState.Invalid: return "invalid";
                    case StartupEntryState.Unreadable: return "unreadable";
                    default: return "missing";
                }
            }
        }

        public string Brief()
        {
            string s = StateName;
            if ((State == StartupEntryState.Invalid || State == StartupEntryState.Unreadable) && !string.IsNullOrEmpty(Detail))
                s += "(" + StartupManager.SafeInline(Detail, 80) + ")";
            return s;
        }
    }

    internal sealed class StartupStatus
    {
        public StartupEntryStatus Task;
        public StartupEntryStatus Run;
        public StartupEntryStatus Shortcut;

        public bool AnyRegistered { get { return Task.Exists || Run.Exists || Shortcut.Exists; } }
        public bool AnyEnabled { get { return Task.IsEffective || Run.IsEffective || Shortcut.IsEffective; } }
        public string AuditSummary() { return "task=" + Task.Brief() + " run=" + Run.Brief() + " shortcut=" + Shortcut.Brief(); }
    }

    internal sealed class StartupEnableResult
    {
        public bool TaskOk;
        public bool RunOk;
        public bool ShortcutOk;
        public string TaskError = "";
        public string RunError = "";
        public string ShortcutError = "";
        public string ApprovalResetError = "";
        public StartupStatus Status;

        public string WarningText
        {
            get
            {
                var parts = new List<string>();
                if (!TaskOk) parts.Add("登录计划任务失败：" + TaskError);
                else if (Status == null || !Status.Task.IsEffective) parts.Add("计划任务未生效：" + (Status == null ? "无状态" : Status.Task.Brief()));
                if (!RunOk) parts.Add("HKCU Run 失败：" + RunError);
                else if (Status == null || !Status.Run.IsEffective) parts.Add("HKCU Run 未生效：" + (Status == null ? "无状态" : Status.Run.Brief()));
                if (!ShortcutOk) parts.Add("启动快捷方式失败：" + ShortcutError);
                else if (Status == null || !Status.Shortcut.IsEffective) parts.Add("启动快捷方式未生效：" + (Status == null ? "无状态" : Status.Shortcut.Brief()));
                if (string.IsNullOrEmpty(ApprovalResetError) == false) parts.Add("清除旧禁用标记提示：" + ApprovalResetError);
                return string.Join("；", parts.ToArray());
            }
        }
    }

    internal sealed class StartupRepairResult
    {
        public bool EffectiveAutoStart;
        public bool InferredFromExisting;
        public string TaskAction = "none";
        public string RunAction = "none";
        public string ShortcutAction = "none";
        public StartupStatus Status;

        public string AuditSummary()
        {
            string auto = EffectiveAutoStart ? "true" : "false";
            if (InferredFromExisting) auto += "(inferred)";
            return "autoStart=" + auto
                + " task=" + StartupManager.SafeInline(TaskAction, 90)
                + " run=" + StartupManager.SafeInline(RunAction, 90)
                + " shortcut=" + StartupManager.SafeInline(ShortcutAction, 90)
                + " final[" + Status.AuditSummary() + "]";
        }
    }

    internal static class StartupManager
    {
        internal const string RunValueName = "CampusNetAutoLogin";
        internal const string TaskName = "CampusNetAutoLogin";
        internal const string TaskPath = @"\CampusNetAutoLogin";
        internal const string ShortcutFileName = "CampusNetAutoLogin.lnk";
        private const string ProductionRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ProductionApprovalRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string ProductionApprovalShortcutSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

        // Constants from Task Scheduler 2.0 COM.
        private const int TaskActionExec = 0;
        private const int TaskTriggerLogon = 9;
        private const int TaskCreateOrUpdate = 6;
        private const int TaskLogonInteractiveToken = 3;
        private const int TaskRunLevelLeastPrivilege = 0;
        private const int TaskInstancesIgnoreNew = 2;

        // Isolated scope is used by --self-test so real task, Run, Startup folder and StartupApproved are never touched.
        internal sealed class Scope
        {
            public string TaskPath;
            public string RunSubKey;
            public string ApprovalRunSubKey;
            public string ApprovalShortcutSubKey;
            public string RunValueName;
            public string LinkPath;
            public string ExePath;
            public string DataDirOverride;

            public string ShortcutApprovalValueName { get { return Path.GetFileName(LinkPath); } }

            public static Scope Production()
            {
                string dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                return new Scope
                {
                    TaskPath = StartupManager.TaskPath,
                    RunSubKey = ProductionRunSubKey,
                    ApprovalRunSubKey = ProductionApprovalRunSubKey,
                    ApprovalShortcutSubKey = ProductionApprovalShortcutSubKey,
                    RunValueName = StartupManager.RunValueName,
                    LinkPath = Path.Combine(dir, ShortcutFileName),
                    ExePath = AppPaths.ExePath,
                    DataDirOverride = AppPaths.OverrideDataDir
                };
            }
        }

        internal static string SafeInline(string text, int maxLength)
        {
            string s = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            while (s.IndexOf("  ", StringComparison.Ordinal) >= 0) s = s.Replace("  ", " ");
            if (maxLength > 0 && s.Length > maxLength) s = s.Substring(0, maxLength);
            return s;
        }

        internal static string NormalizeAutostartSource(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim().ToLowerInvariant();
            if (s == "task" || s == "run" || s == "shortcut" || s == "ui" || s == "manual") return s;
            return null;
        }

        internal static string BuildDaemonArguments(string source, string dataDirOverride)
        {
            string normalized = NormalizeAutostartSource(source);
            if (normalized == null) normalized = "manual";
            string args = "--daemon --autostart=" + normalized;
            if (!string.IsNullOrEmpty(dataDirOverride))
                args += " --data-dir \"" + dataDirOverride.Replace("\"", "") + "\"";
            return args;
        }

        internal static string BuildRunCommand(string exePath, string dataDirOverride, string source)
        {
            return "\"" + exePath + "\" " + BuildDaemonArguments(source, dataDirOverride);
        }

        private static string ShortcutArguments(Scope scope)
        {
            return BuildDaemonArguments("shortcut", scope.DataDirOverride);
        }

        public static bool IsEnabled() { try { return GetStatus().AnyEnabled; } catch { return false; } }

        // Legacy settings without autoStart: pre-check if any registration exists so saving upgrades old lnk/Run to triple startup.
        // Explicit autoStart=false stays unchecked; explicit autoStart=true reflects actual effective (AnyEnabled) state.
        internal static bool ComputeInitialAutoStartCheck(bool? savedAutoStart, StartupStatus status)
        {
            if (status == null) return false;
            if (!savedAutoStart.HasValue) return status.AnyRegistered;
            if (!savedAutoStart.Value) return false;
            return status.AnyEnabled;
        }

        public static StartupStatus GetStatus() { return GetStatus(Scope.Production()); }

        internal static StartupStatus GetStatus(Scope scope)
        {
            return new StartupStatus { Task = ReadTaskEntry(scope), Run = ReadRunEntry(scope), Shortcut = ReadShortcutEntry(scope) };
        }

        private enum ApprovalFlagState { NotDisabled, Disabled, Unknown }

        private static StartupEntryStatus ReadRunEntry(Scope scope)
        {
            var st = new StartupEntryStatus();
            ApprovalFlagState approval = ReadApprovalState(scope.ApprovalRunSubKey, scope.RunValueName);
            object raw = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.RunSubKey, false))
                {
                    if (key != null) raw = key.GetValue(scope.RunValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                }
            }
            catch (Exception ex)
            {
                st.State = StartupEntryState.Unreadable;
                st.Detail = "read run failed: " + ex.Message;
                return st;
            }
            st.Exists = raw != null;
            st.ApprovedDisabled = approval == ApprovalFlagState.Disabled;
            if (approval == ApprovalFlagState.Unknown)
            {
                st.State = StartupEntryState.Unreadable;
                st.Detail = "StartupApproved Run flag read failed";
                return st;
            }
            if (st.ApprovedDisabled) { st.State = StartupEntryState.DisabledByWindows; return st; }
            if (raw == null) { st.State = StartupEntryState.Missing; return st; }
            string actual = raw as string;
            string expected = BuildRunCommand(scope.ExePath, scope.DataDirOverride, "run");
            if (actual == null)
            {
                st.State = StartupEntryState.Invalid;
                st.Detail = "run value is not REG_SZ string";
            }
            else if (string.Equals(actual, expected, StringComparison.Ordinal))
            {
                st.State = StartupEntryState.Enabled;
            }
            else
            {
                st.State = StartupEntryState.Invalid;
                st.Detail = "run command mismatch";
            }
            return st;
        }

        private static StartupEntryStatus ReadShortcutEntry(Scope scope)
        {
            var st = new StartupEntryStatus();
            ApprovalFlagState approval = ReadApprovalState(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName);
            st.Exists = File.Exists(scope.LinkPath);
            st.ApprovedDisabled = approval == ApprovalFlagState.Disabled;
            if (approval == ApprovalFlagState.Unknown)
            {
                st.State = StartupEntryState.Unreadable;
                st.Detail = "StartupApproved StartupFolder flag read failed";
                return st;
            }
            if (st.ApprovedDisabled) { st.State = StartupEntryState.DisabledByWindows; return st; }
            if (!st.Exists) { st.State = StartupEntryState.Missing; return st; }
            string target, args, workDir;
            string readError = ReadShortcut(scope.LinkPath, out target, out args, out workDir);
            if (readError != null)
            {
                st.State = StartupEntryState.Unreadable;
                st.Detail = readError;
                return st;
            }
            var problems = new List<string>();
            if (!string.Equals(target, scope.ExePath, StringComparison.OrdinalIgnoreCase)) problems.Add("target");
            if (!string.Equals(args, ShortcutArguments(scope), StringComparison.Ordinal)) problems.Add("args");
            if (!string.Equals(workDir, Path.GetDirectoryName(scope.ExePath), StringComparison.OrdinalIgnoreCase)) problems.Add("workdir");
            if (problems.Count == 0) st.State = StartupEntryState.Enabled;
            else { st.State = StartupEntryState.Invalid; st.Detail = string.Join(",", problems.ToArray()) + " mismatch"; }
            return st;
        }

        // Tri-state fail-safe: key/value absent => NotDisabled; value read/type/permission failure => Unknown (never treated as enabled).
        private static ApprovalFlagState ReadApprovalState(string approvalSubKey, string valueName)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(approvalSubKey, false))
                {
                    if (key == null) return ApprovalFlagState.NotDisabled;
                    object raw = key.GetValue(valueName, null);
                    if (raw == null) return ApprovalFlagState.NotDisabled;
                    byte[] bytes = raw as byte[];
                    if (bytes == null || bytes.Length == 0) return ApprovalFlagState.Unknown;
                    return (bytes[0] & 1) != 0 ? ApprovalFlagState.Disabled : ApprovalFlagState.NotDisabled;
                }
            }
            catch { return ApprovalFlagState.Unknown; }
        }

        // Explicit user Enable(): clear our own StartupApproved entries so re-enabling takes effect.
        public static StartupEnableResult Enable() { return Enable(Scope.Production()); }

        internal static StartupEnableResult Enable(Scope scope)
        {
            var result = new StartupEnableResult();
            try { ClearApprovalDisabled(scope); }
            catch (Exception ex) { result.ApprovalResetError = ex.Message; }

            try { WriteAndVerifyTask(scope); result.TaskOk = true; }
            catch (Exception ex) { result.TaskError = InnermostMessage(ex); }
            try { WriteAndVerifyRun(scope); result.RunOk = true; }
            catch (Exception ex) { result.RunError = InnermostMessage(ex); }
            try { WriteAndVerifyShortcut(scope); result.ShortcutOk = true; }
            catch (Exception ex) { result.ShortcutError = InnermostMessage(ex); }

            result.Status = GetStatus(scope);
            if (!result.TaskOk && !result.RunOk && !result.ShortcutOk)
                throw new Exception("三处自启全部失败：" + result.WarningText);
            return result;
        }

        private static void ClearApprovalDisabled(Scope scope)
        {
            var errors = new List<string>();
            DeleteApprovalValue(scope.ApprovalRunSubKey, scope.RunValueName, errors);
            DeleteApprovalValue(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName, errors);
            if (errors.Count > 0) throw new Exception(string.Join("; ", errors.ToArray()));
        }

        private static void DeleteApprovalValue(string subKey, string valueName, List<string> errors)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(subKey, true))
                {
                    if (key != null) key.DeleteValue(valueName, false);
                }
            }
            catch (Exception ex) { errors.Add(valueName + ": " + ex.Message); }
        }

        private static void WriteAndVerifyRun(Scope scope)
        {
            string expected = BuildRunCommand(scope.ExePath, scope.DataDirOverride, "run");
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(scope.RunSubKey))
            {
                if (key == null) throw new IOException("无法打开 HKCU Run 键：" + scope.RunSubKey);
                key.SetValue(scope.RunValueName, expected, RegistryValueKind.String);
                string readBack = key.GetValue(scope.RunValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if (!string.Equals(readBack, expected, StringComparison.Ordinal))
                    throw new IOException("Run 值写入后读回不一致");
            }
        }

        private static void WriteAndVerifyShortcut(Scope scope)
        {
            string dir = Path.GetDirectoryName(scope.LinkPath);
            if (string.IsNullOrEmpty(dir)) throw new Exception("无法定位启动快捷方式目录");
            Directory.CreateDirectory(dir);
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new Exception("WScript.Shell 不可用");
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { scope.LinkPath });
                if (shortcut == null) throw new Exception("无法创建启动快捷方式");
                Type st = shortcut.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { scope.ExePath });
                st.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { ShortcutArguments(scope) });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(scope.ExePath) });
                st.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, shortcut, new object[] { 7 });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "CampusNetAutoLogin - 校园网后台自动认证" });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { scope.ExePath + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
            if (!File.Exists(scope.LinkPath)) throw new Exception("启动快捷方式没有写入磁盘");
            string target, args, workDir;
            string error = ReadShortcut(scope.LinkPath, out target, out args, out workDir);
            if (error != null) throw new Exception("快捷方式读回失败：" + error);
            if (!string.Equals(target, scope.ExePath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(args, ShortcutArguments(scope), StringComparison.Ordinal)
                || !string.Equals(workDir, Path.GetDirectoryName(scope.ExePath), StringComparison.OrdinalIgnoreCase))
                throw new Exception("快捷方式写入后读回校验不一致");
        }

        private static string ReadShortcut(string linkPath, out string target, out string args, out string workDir)
        {
            target = ""; args = ""; workDir = "";
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return "WScript.Shell 不可用";
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
                if (shortcut == null) return "无法打开启动快捷方式";
                Type st = shortcut.GetType();
                target = Convert.ToString(st.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null));
                args = Convert.ToString(st.InvokeMember("Arguments", BindingFlags.GetProperty, null, shortcut, null));
                workDir = Convert.ToString(st.InvokeMember("WorkingDirectory", BindingFlags.GetProperty, null, shortcut, null));
                return null;
            }
            catch (Exception ex) { return ex.Message; }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        private static object ComCall(object target, string method, params object[] args)
        {
            return target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);
        }

        private static object ComGet(object target, string property)
        {
            return target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, null);
        }

        private static void ComSet(object target, string property, object value)
        {
            target.GetType().InvokeMember(property, BindingFlags.SetProperty, null, target, new object[] { value });
        }

        private static void ReleaseCom(ref object obj)
        {
            if (obj != null)
            {
                try { Marshal.FinalReleaseComObject(obj); } catch { }
                obj = null;
            }
        }

        private static string InnermostMessage(Exception ex)
        {
            if (ex == null) return "";
            Exception cur = ex;
            while (cur.InnerException != null) cur = cur.InnerException;
            return SafeInline(cur.Message, 160);
        }

        private static int FindHResult(Exception ex)
        {
            Exception cur = ex;
            int fallback = ex.HResult;
            while (cur != null)
            {
                COMException ce = cur as COMException;
                if (ce != null) return ce.ErrorCode;
                if (cur is FileNotFoundException) return unchecked((int)0x80070002);
                if (cur.GetType().FullName != "System.Reflection.TargetInvocationException") fallback = cur.HResult;
                cur = cur.InnerException;
            }
            return fallback;
        }

        private static bool IsTaskNotFound(Exception ex)
        {
            int hr = FindHResult(ex);
            return hr == unchecked((int)0x8004130F) || hr == unchecked((int)0x80070002);
        }

        private static string CurrentUserSid()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
            {
                if (id == null || id.User == null) throw new Exception("无法获取当前用户 SID");
                return id.User.Value;
            }
        }

        private static bool IsCurrentUserIdentity(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string sid = CurrentUserSid();
            if (string.Equals(value, sid, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(value, Environment.UserName, StringComparison.OrdinalIgnoreCase)) return true;
            string fullName;
            using (WindowsIdentity cur = WindowsIdentity.GetCurrent()) fullName = cur != null ? cur.Name : "";
            return string.Equals(value, fullName, StringComparison.OrdinalIgnoreCase);
        }

        private static object NewTaskService()
        {
            Type st = Type.GetTypeFromProgID("Schedule.Service");
            if (st == null) throw new Exception("Schedule.Service COM 不可用");
            object service = Activator.CreateInstance(st);
            try
            {
                ComCall(service, "Connect", Type.Missing, Type.Missing, Type.Missing, Type.Missing);
                return service;
            }
            catch { ReleaseCom(ref service); throw; }
        }

        private static void SplitTaskPath(string taskPath, out string folderPath, out string leafName)
        {
            string p = string.IsNullOrEmpty(taskPath) ? TaskPath : taskPath;
            int idx = p.LastIndexOf('\\');
            if (idx < 0) { folderPath = "\\"; leafName = p; }
            else
            {
                folderPath = p.Substring(0, idx + 1).TrimEnd('\\');
                if (folderPath.Length == 0) folderPath = "\\";
                leafName = p.Substring(idx + 1);
            }
        }

        private static bool SameDirectory(string a, string b)
        {
            string x = (a ?? "").TrimEnd('\\', '/');
            string y = (b ?? "").TrimEnd('\\', '/');
            return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }

        private static StartupEntryStatus ReadTaskEntry(Scope scope)
        {
            var st = new StartupEntryStatus();
            string folderPath, leafName;
            SplitTaskPath(scope.TaskPath, out folderPath, out leafName);
            object service = null, folder = null, task = null;
            try
            {
                service = NewTaskService();
                folder = ComCall(service, "GetFolder", folderPath);
                if (folder == null) { st.State = StartupEntryState.Unreadable; st.Detail = "task folder is null"; return st; }
                try { task = ComCall(folder, "GetTask", leafName); }
                catch (Exception ex)
                {
                    if (IsTaskNotFound(ex)) { st.State = StartupEntryState.Missing; return st; }
                    throw;
                }
                st.Exists = task != null;
                if (task == null) { st.State = StartupEntryState.Missing; return st; }

                bool userDisabled;
                List<string> problems;
                EvaluateTask(task, scope, out userDisabled, out problems);
                st.State = userDisabled ? StartupEntryState.DisabledByWindows
                    : (problems.Count == 0 ? StartupEntryState.Enabled : StartupEntryState.Invalid);
                if (problems.Count > 0) st.Detail = string.Join(",", problems.ToArray()) + " mismatch";
                return st;
            }
            catch (Exception ex)
            {
                st.State = StartupEntryState.Unreadable;
                st.Detail = "task read failed: " + InnermostMessage(ex);
                return st;
            }
            finally
            {
                ReleaseCom(ref task);
                ReleaseCom(ref folder);
                ReleaseCom(ref service);
            }
        }

        // Reads every field we rely on; any read exception bubbles up so caller marks Unreadable (fail-safe).
        private static void EvaluateTask(object task, Scope scope, out bool userDisabled, out List<string> problems)
        {
            userDisabled = false;
            problems = new List<string>();
            bool taskEnabled = Convert.ToBoolean(ComGet(task, "Enabled"));

            object def = null, triggers = null, trigger = null, principal = null, actions = null, action = null, settings = null;
            try
            {
                def = ComGet(task, "Definition");
                triggers = ComGet(def, "Triggers");
                int triggerCount = Convert.ToInt32(ComGet(triggers, "Count"));
                int logonTriggers = 0;
                bool anyLogonDisabled = false;
                string logonDelay = null;
                string logonUser = null;
                for (int i = 1; i <= triggerCount; i++)
                {
                    trigger = triggers.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, triggers, new object[] { i });
                    int type = Convert.ToInt32(ComGet(trigger, "Type"));
                    if (type == TaskTriggerLogon)
                    {
                        logonTriggers++;
                        bool tEnabled = Convert.ToBoolean(ComGet(trigger, "Enabled"));
                        if (!tEnabled) anyLogonDisabled = true;
                        logonDelay = Convert.ToString(ComGet(trigger, "Delay"));
                        logonUser = Convert.ToString(ComGet(trigger, "UserId"));
                    }
                    ReleaseCom(ref trigger);
                }
                if (logonTriggers == 0) problems.Add("logon-trigger");
                else
                {
                    if (!string.IsNullOrEmpty(logonDelay) && !string.Equals(logonDelay, "PT0S", StringComparison.OrdinalIgnoreCase))
                        problems.Add("trigger-delay=" + logonDelay); // Task Scheduler normalizes PT0S (zero delay) to "" on read
                    if (!IsCurrentUserIdentity(logonUser)) problems.Add("trigger-user=" + logonUser);
                }

                principal = ComGet(def, "Principal");
                if (Convert.ToInt32(ComGet(principal, "LogonType")) != TaskLogonInteractiveToken) problems.Add("logon-type");
                if (Convert.ToInt32(ComGet(principal, "RunLevel")) != TaskRunLevelLeastPrivilege) problems.Add("run-level");
                string principalUser = Convert.ToString(ComGet(principal, "UserId"));
                if (!IsCurrentUserIdentity(principalUser)) problems.Add("principal-user=" + principalUser);

                actions = ComGet(def, "Actions");
                int actionCount = Convert.ToInt32(ComGet(actions, "Count"));
                bool foundExec = false;
                for (int i = 1; i <= actionCount; i++)
                {
                    action = actions.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, actions, new object[] { i });
                    if (Convert.ToInt32(ComGet(action, "Type")) == TaskActionExec)
                    {
                        foundExec = true;
                        string path = Convert.ToString(ComGet(action, "Path"));
                        string args = Convert.ToString(ComGet(action, "Arguments"));
                        string workDir = Convert.ToString(ComGet(action, "WorkingDirectory"));
                        if (!string.Equals(path, scope.ExePath, StringComparison.OrdinalIgnoreCase)) problems.Add("action-path");
                        if (!string.Equals(args, BuildDaemonArguments("task", scope.DataDirOverride), StringComparison.Ordinal)) problems.Add("action-args");
                        if (!SameDirectory(workDir, Path.GetDirectoryName(scope.ExePath))) problems.Add("action-workdir");
                    }
                    ReleaseCom(ref action);
                }
                if (!foundExec) problems.Add("exec-action");

                settings = ComGet(def, "Settings");
                if (Convert.ToInt32(ComGet(settings, "MultipleInstances")) != TaskInstancesIgnoreNew) problems.Add("multiple-instances");
                if (Convert.ToBoolean(ComGet(settings, "DisallowStartIfOnBatteries"))) problems.Add("disallow-battery");
                if (Convert.ToBoolean(ComGet(settings, "StopIfGoingOnBatteries"))) problems.Add("stop-battery");
                if (!Convert.ToBoolean(ComGet(settings, "StartWhenAvailable"))) problems.Add("start-when-available");
                if (!string.Equals(Convert.ToString(ComGet(settings, "ExecutionTimeLimit")), "PT0S", StringComparison.OrdinalIgnoreCase)) problems.Add("exec-time-limit");

                if (!taskEnabled || anyLogonDisabled) userDisabled = true;
            }
            finally
            {
                ReleaseCom(ref settings);
                ReleaseCom(ref action);
                ReleaseCom(ref actions);
                ReleaseCom(ref principal);
                ReleaseCom(ref trigger);
                ReleaseCom(ref triggers);
                ReleaseCom(ref def);
            }
        }

        private static void WriteAndVerifyTask(Scope scope)
        {
            string folderPath, leafName;
            SplitTaskPath(scope.TaskPath, out folderPath, out leafName);
            string userSid = CurrentUserSid();
            object service = null, folder = null, taskDef = null, regInfo = null, triggers = null, trigger = null, principal = null, actions = null, action = null, settings = null, registered = null;
            try
            {
                service = NewTaskService();
                folder = ComCall(service, "GetFolder", folderPath);
                taskDef = ComCall(service, "NewTask", 0);

                regInfo = ComGet(taskDef, "RegistrationInfo");
                ComSet(regInfo, "Description", "CampusNetAutoLogin auto-start daemon");
                ReleaseCom(ref regInfo);

                triggers = ComGet(taskDef, "Triggers");
                trigger = ComCall(triggers, "Create", TaskTriggerLogon);
                ComSet(trigger, "Enabled", true);
                ComSet(trigger, "UserId", userSid);
                ComSet(trigger, "Delay", "PT0S");
                ReleaseCom(ref trigger);
                ReleaseCom(ref triggers);

                principal = ComGet(taskDef, "Principal");
                ComSet(principal, "UserId", userSid);
                ComSet(principal, "LogonType", TaskLogonInteractiveToken);
                ComSet(principal, "RunLevel", TaskRunLevelLeastPrivilege);
                ReleaseCom(ref principal);

                actions = ComGet(taskDef, "Actions");
                action = ComCall(actions, "Create", TaskActionExec);
                ComSet(action, "Path", scope.ExePath);
                ComSet(action, "Arguments", BuildDaemonArguments("task", scope.DataDirOverride));
                ComSet(action, "WorkingDirectory", Path.GetDirectoryName(scope.ExePath));
                ReleaseCom(ref action);
                ReleaseCom(ref actions);

                settings = ComGet(taskDef, "Settings");
                ComSet(settings, "Enabled", true);
                ComSet(settings, "MultipleInstances", TaskInstancesIgnoreNew);
                ComSet(settings, "DisallowStartIfOnBatteries", false);
                ComSet(settings, "StopIfGoingOnBatteries", false);
                ComSet(settings, "StartWhenAvailable", true);
                ComSet(settings, "ExecutionTimeLimit", "PT0S");
                ReleaseCom(ref settings);

                registered = ComCall(folder, "RegisterTaskDefinition", scope.TaskPath, taskDef, TaskCreateOrUpdate, userSid, (object)null, TaskLogonInteractiveToken, (object)null);
                ReleaseCom(ref registered);
            }
            finally
            {
                ReleaseCom(ref settings);
                ReleaseCom(ref action);
                ReleaseCom(ref actions);
                ReleaseCom(ref principal);
                ReleaseCom(ref trigger);
                ReleaseCom(ref triggers);
                ReleaseCom(ref regInfo);
                ReleaseCom(ref taskDef);
                ReleaseCom(ref folder);
                ReleaseCom(ref service);
            }

            StartupEntryStatus readBack = ReadTaskEntry(scope);
            if (!readBack.IsEffective)
                throw new IOException("计划任务写入后读回校验失败：" + readBack.Brief());
        }

        private static bool? ReadTaskExists(Scope scope)
        {
            string folderPath, leafName;
            SplitTaskPath(scope.TaskPath, out folderPath, out leafName);
            object service = null, folder = null, task = null;
            try
            {
                service = NewTaskService();
                folder = ComCall(service, "GetFolder", folderPath);
                try { task = ComCall(folder, "GetTask", leafName); }
                catch (Exception ex) { if (IsTaskNotFound(ex)) return false; return null; }
                return task != null;
            }
            catch { return null; }
            finally
            {
                ReleaseCom(ref task);
                ReleaseCom(ref folder);
                ReleaseCom(ref service);
            }
        }

        private static void DeleteTaskFromScheduler(Scope scope)
        {
            string folderPath, leafName;
            SplitTaskPath(scope.TaskPath, out folderPath, out leafName);
            object service = null, folder = null;
            try
            {
                service = NewTaskService();
                folder = ComCall(service, "GetFolder", folderPath);
                ComCall(folder, "DeleteTask", leafName, 0);
            }
            finally
            {
                ReleaseCom(ref folder);
                ReleaseCom(ref service);
            }
        }

        public static void Disable() { Disable(Scope.Production()); }

        // Disable order (3b): delete entry first and verify absence; only then clear its own disable marker.
        // If deletion fails (or readback cannot confirm), keep that entry's disable marker, continue others, and throw aggregate error.
        internal static void Disable(Scope scope)
        {
            var errors = new List<string>();

            // 1) Run value
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.RunSubKey, true))
                    if (key != null) key.DeleteValue(scope.RunValueName, false);
            }
            catch (Exception ex) { errors.Add("删除 Run 失败：" + InnermostMessage(ex)); }

            bool? runPresent = ReadRunValuePresent(scope);
            if (runPresent == false)
            {
                DeleteApprovalValue(scope.ApprovalRunSubKey, scope.RunValueName, errors);
            }
            else
            {
                errors.Add("Run 删除后未能确认已不存在，保留其 StartupApproved 标记");
            }

            // 2) Shortcut
            bool lnkGone = false;
            string lnkErr = null;
            try
            {
                if (File.Exists(scope.LinkPath)) File.Delete(scope.LinkPath);
                lnkGone = !File.Exists(scope.LinkPath);
            }
            catch (Exception ex) { lnkErr = InnermostMessage(ex); }
            if (lnkGone)
            {
                DeleteApprovalValue(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName, errors);
            }
            else
            {
                errors.Add("快捷方式未删除（" + (lnkErr ?? "回读仍存在") + "），保留其 StartupApproved 标记");
            }

            // 3) Scheduled task: never re-enable it on delete failure.
            bool? taskPresent = ReadTaskExists(scope);
            if (taskPresent == false)
            {
                // Already absent: nothing to delete, nothing to clear.
            }
            else if (taskPresent == true)
            {
                try { DeleteTaskFromScheduler(scope); }
                catch (Exception ex) { errors.Add("删除计划任务失败：" + InnermostMessage(ex)); }
                bool? after = ReadTaskExists(scope);
                if (after != false) errors.Add("计划任务删除后未能确认已移除");
            }
            else
            {
                errors.Add("计划任务状态不可读，跳过删除以避免误操作");
            }

            if (errors.Count > 0) throw new Exception(string.Join("；", errors.ToArray()));
        }

        private static bool? ReadRunValuePresent(Scope scope)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.RunSubKey, false))
                    return key != null && key.GetValue(scope.RunValueName, null) != null;
            }
            catch { return null; }
        }

        // Daemon self-heal: never deletes entries, never touches disabled markers, and only writes Missing/Invalid states.
        public static StartupRepairResult VerifyAndRepair(bool? autoStartSetting)
        {
            return VerifyAndRepair(Scope.Production(), autoStartSetting);
        }

        internal static StartupRepairResult VerifyAndRepair(Scope scope, bool? autoStartSetting)
        {
            StartupStatus before = GetStatus(scope);
            bool inferred = !autoStartSetting.HasValue;
            bool desired = autoStartSetting.HasValue ? autoStartSetting.Value : before.AnyRegistered;
            var result = new StartupRepairResult
            {
                EffectiveAutoStart = desired,
                InferredFromExisting = inferred
            };

            if (!desired)
            {
                result.TaskAction = "none";
                result.RunAction = "none";
                result.ShortcutAction = "none";
                result.Status = before;
                return result;
            }

            result.TaskAction = HealOneEntry(before.Task, delegate { WriteAndVerifyTask(scope); });
            result.RunAction = HealOneEntry(before.Run, delegate { WriteAndVerifyRun(scope); });
            result.ShortcutAction = HealOneEntry(before.Shortcut, delegate { WriteAndVerifyShortcut(scope); });
            try { result.Status = GetStatus(scope); }
            catch { result.Status = before; }
            return result;
        }

        private static string HealOneEntry(StartupEntryStatus before, Action writeAction)
        {
            if (before.ApprovedDisabled || before.State == StartupEntryState.DisabledByWindows) return "skipped-user-disabled";
            switch (before.State)
            {
                case StartupEntryState.Enabled:
                    return "ok";
                case StartupEntryState.Missing:
                case StartupEntryState.Invalid:
                    bool created = !before.Exists;
                    try
                    {
                        writeAction();
                        return created ? "created" : "repaired";
                    }
                    catch (Exception ex) { return "failed:" + InnermostMessage(ex); }
                default:
                    return "skipped-unreadable";
            }
        }

        // Isolated self-test: isolated HKCU key tree + private temp .lnk + unique SelfTest task (never run, always cleaned).
        internal static void RunSelfTest(string tempRoot)
        {
            string id = Guid.NewGuid().ToString("N");
            string regRoot = @"Software\CampusNetAutoLoginSelfTest_" + id;
            string dir = Path.Combine(tempRoot, "StartupSelfTest-" + id);
            Directory.CreateDirectory(dir);
            string tempTaskPath = @"\CampusNetAutoLoginSelfTest_" + id;
            Scope scope = new Scope
            {
                TaskPath = tempTaskPath,
                RunSubKey = regRoot + @"\Run",
                ApprovalRunSubKey = regRoot + @"\StartupApproved\Run",
                ApprovalShortcutSubKey = regRoot + @"\StartupApproved\StartupFolder",
                RunValueName = "CampusNetAutoLoginSelfTest",
                LinkPath = Path.Combine(dir, "CampusNetAutoLoginSelfTest.lnk"),
                ExePath = AppPaths.ExePath,
                DataDirOverride = AppPaths.OverrideDataDir
            };
            try
            {
                string realRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
                string realLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutFileName);
                if (string.Equals(scope.TaskPath, TaskPath, StringComparison.OrdinalIgnoreCase)
                    || scope.TaskPath.IndexOf("CampusNetAutoLoginSelfTest_", StringComparison.OrdinalIgnoreCase) < 0
                    || string.Equals(scope.RunSubKey, realRunSubKey, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(scope.LinkPath, realLnk, StringComparison.OrdinalIgnoreCase)
                    || scope.RunValueName.IndexOf("SelfTest", StringComparison.OrdinalIgnoreCase) < 0
                    || scope.ShortcutApprovalValueName.IndexOf("SelfTest", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new Exception("self-test startup scope is not isolated");

                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(scope.RunSubKey)) { if (k == null) throw new Exception("cannot create isolated test Run key"); }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(scope.ApprovalRunSubKey)) { if (k == null) throw new Exception("cannot create isolated approval key"); }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(scope.ApprovalShortcutSubKey)) { if (k == null) throw new Exception("cannot create isolated approval folder key"); }

                // Command/source formats.
                string pureRun = BuildRunCommand("C:\\Campus Net\\程序.exe", null, "run");
                if (pureRun != "\"C:\\Campus Net\\程序.exe\" --daemon --autostart=run") throw new Exception("run command format wrong: " + pureRun);
                if (BuildDaemonArguments("shortcut", null) != "--daemon --autostart=shortcut") throw new Exception("shortcut arguments wrong");
                if (BuildDaemonArguments("task", null) != "--daemon --autostart=task") throw new Exception("task arguments wrong");
                if (NormalizeAutostartSource("RUN") != "run" || NormalizeAutostartSource("Shortcut") != "shortcut"
                    || NormalizeAutostartSource("task") != "task" || NormalizeAutostartSource("TASK") != "task"
                    || NormalizeAutostartSource("ui") != "ui" || NormalizeAutostartSource("manual") != "manual"
                    || NormalizeAutostartSource("evil") != null || NormalizeAutostartSource("") != null)
                    throw new Exception("autostart source normalization failed");

                // Review boundary 1: WarningText must cover ApprovalResetError and post-write IsEffective verification (or null status).
                StartupStatus allEffectiveStatus = new StartupStatus
                {
                    Task = new StartupEntryStatus { State = StartupEntryState.Enabled, Exists = true },
                    Run = new StartupEntryStatus { State = StartupEntryState.Enabled, Exists = true },
                    Shortcut = new StartupEntryStatus { State = StartupEntryState.Enabled, Exists = true }
                };
                StartupEnableResult cleanEnable = new StartupEnableResult { TaskOk = true, RunOk = true, ShortcutOk = true, ApprovalResetError = "", Status = allEffectiveStatus };
                if (cleanEnable.WarningText.Length != 0) throw new Exception("clean enable should have empty WarningText");
                StartupEnableResult approvalWarn = new StartupEnableResult { TaskOk = true, RunOk = true, ShortcutOk = true, ApprovalResetError = "locked approval marker", Status = allEffectiveStatus };
                if (approvalWarn.WarningText.IndexOf("locked approval marker", StringComparison.Ordinal) < 0) throw new Exception("ApprovalResetError must surface in WarningText");
                StartupStatus taskInvalidStatus = new StartupStatus
                {
                    Task = new StartupEntryStatus { State = StartupEntryState.Invalid, Exists = true, Detail = "trigger mismatch" },
                    Run = new StartupEntryStatus { State = StartupEntryState.Enabled, Exists = true },
                    Shortcut = new StartupEntryStatus { State = StartupEntryState.Enabled, Exists = true }
                };
                StartupEnableResult statusWarn = new StartupEnableResult { TaskOk = true, RunOk = true, ShortcutOk = true, ApprovalResetError = "", Status = taskInvalidStatus };
                if (statusWarn.WarningText.Length == 0 || statusWarn.WarningText.IndexOf("计划任务未生效", StringComparison.Ordinal) < 0)
                    throw new Exception("post-write non-effective task status must surface in WarningText even when TaskOk=true");
                StartupEnableResult nullStatusWarn = new StartupEnableResult { TaskOk = true, RunOk = true, ShortcutOk = true, ApprovalResetError = "", Status = null };
                if (nullStatusWarn.WarningText.Length == 0) throw new Exception("null post-write status must not be treated as fully successful");

                // Review boundary 2: initial checkbox selection rules + realistic v1.4 legacy lnk (--daemon only) upgrade.
                if (ComputeInitialAutoStartCheck(null, taskInvalidStatus) != true)
                    throw new Exception("legacy autoStart=null must pre-check when AnyRegistered (even if invalid)");
                StartupStatus invalidShortcutOnly = new StartupStatus
                {
                    Task = new StartupEntryStatus { State = StartupEntryState.Missing, Exists = false },
                    Run = new StartupEntryStatus { State = StartupEntryState.Missing, Exists = false },
                    Shortcut = new StartupEntryStatus { State = StartupEntryState.Invalid, Exists = true, Detail = "args mismatch" }
                };
                if (!invalidShortcutOnly.AnyRegistered || invalidShortcutOnly.AnyEnabled) throw new Exception("test precondition: legacy lnk should be registered but not effective");
                if (ComputeInitialAutoStartCheck(null, invalidShortcutOnly) != true) throw new Exception("legacy autoStart=null must pre-check for invalid legacy lnk");
                if (ComputeInitialAutoStartCheck(false, allEffectiveStatus) != false) throw new Exception("saved autoStart=false must never pre-check");
                if (ComputeInitialAutoStartCheck(true, invalidShortcutOnly) != false) throw new Exception("saved autoStart=true with no effective entry must not pre-check");
                if (ComputeInitialAutoStartCheck(true, allEffectiveStatus) != true) throw new Exception("saved autoStart=true with effective entry must pre-check");
                if (ComputeInitialAutoStartCheck(null, new StartupStatus
                {
                    Task = new StartupEntryStatus { State = StartupEntryState.Missing },
                    Run = new StartupEntryStatus { State = StartupEntryState.Missing },
                    Shortcut = new StartupEntryStatus { State = StartupEntryState.Missing }
                }) != false) throw new Exception("legacy autoStart=null with nothing registered must not pre-check");

                // End-to-end scope simulation of v1.4 lnk (--daemon only): checkbox pre-checks true, Enable upgrades to 3-entry clean state.
                WriteLegacyShortcutForTest(scope);
                StartupStatus legacyLnkStatus = GetStatus(scope);
                if (!legacyLnkStatus.Shortcut.Exists || legacyLnkStatus.AnyEnabled || !ComputeInitialAutoStartCheck(null, legacyLnkStatus))
                    throw new Exception("real legacy lnk scope did not pre-check for upgrade");
                StartupEnableResult upgraded = Enable(scope);
                if (!string.IsNullOrEmpty(upgraded.WarningText) || !upgraded.Status.Task.IsEffective || !upgraded.Status.Run.IsEffective || !upgraded.Status.Shortcut.IsEffective
                    || !ComputeInitialAutoStartCheck(true, upgraded.Status))
                    throw new Exception("legacy lnk upgrade via Enable did not produce clean triple startup: " + upgraded.WarningText);
                Disable(scope);

                // Initial state is missing across all 3; self-heal with explicit true creates all 3, then is idempotent.
                StartupStatus s0 = GetStatus(scope);
                if (s0.Task.State != StartupEntryState.Missing || s0.AnyEnabled || s0.AnyRegistered) throw new Exception("expected empty isolated startup scope");
                StartupRepairResult r1 = VerifyAndRepair(scope, true);
                if (!r1.Status.Task.IsEffective || !r1.Status.Run.IsEffective || !r1.Status.Shortcut.IsEffective)
                    throw new Exception("initial self-heal did not create all 3 entries: " + r1.AuditSummary());
                StartupRepairResult r2 = VerifyAndRepair(scope, true);
                if (r2.TaskAction != "ok" || r2.RunAction != "ok" || r2.ShortcutAction != "ok")
                    throw new Exception("idempotent self-heal rewrote healthy entries: " + r2.AuditSummary());

                // Explicit Enable clears own StartupApproved flags and re-enables tasks.
                SetApprovalDisabledForTest(scope, true, true);
                WriteRawRunValueForTest(scope, "\"C:\\old\\path.exe\" --daemon");
                StartupEnableResult er = Enable(scope);
                if (!er.TaskOk || !er.RunOk || !er.ShortcutOk || !er.Status.AnyEnabled || er.WarningText.Length != 0)
                    throw new Exception("Enable with clean flags failed: " + er.WarningText);
                if (ReadApprovalState(scope.ApprovalRunSubKey, scope.RunValueName) != ApprovalFlagState.NotDisabled
                    || ReadApprovalState(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName) != ApprovalFlagState.NotDisabled)
                    throw new Exception("explicit Enable did not clear own StartupApproved disabled values");

                // StartupApproved 03 disables status; daemon self-heal must never override it, nor recreate a missing disabled entry.
                SetApprovalDisabledForTest(scope, true, false);
                if (GetStatus(scope).Run.State != StartupEntryState.DisabledByWindows) throw new Exception("Run approval disabled state not detected");
                string runCommandBefore = ReadRawRunValueForTest(scope);
                StartupRepairResult rDisRun = VerifyAndRepair(scope, true);
                if (rDisRun.RunAction != "skipped-user-disabled" || ReadRawRunValueForTest(scope) != runCommandBefore
                    || ReadApprovalState(scope.ApprovalRunSubKey, scope.RunValueName) != ApprovalFlagState.Disabled)
                    throw new Exception("self-heal overrode disabled Run entry");

                SetApprovalDisabledForTest(scope, false, true);
                File.Delete(scope.LinkPath);
                StartupRepairResult rDisLnk = VerifyAndRepair(scope, true);
                if (rDisLnk.ShortcutAction != "skipped-user-disabled" || File.Exists(scope.LinkPath)
                    || ReadApprovalState(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName) != ApprovalFlagState.Disabled)
                    throw new Exception("self-heal overrode disabled shortcut entry");
                ClearApprovalDisabled(scope);

                // Task disabled via Settings.Enabled=false or LogonTrigger.Enabled=false: heal skips, explicit Enable re-enables.
                SetTaskFlagsForTest(scope, false, true);
                StartupRepairResult rTaskDisabled = VerifyAndRepair(scope, true);
                if (GetStatus(scope).Task.State != StartupEntryState.DisabledByWindows || rTaskDisabled.TaskAction != "skipped-user-disabled")
                    throw new Exception("disabled task (Enabled=false) was not skipped by self-heal: " + rTaskDisabled.AuditSummary());
                StartupEnableResult reTask = Enable(scope);
                if (!reTask.TaskOk || !reTask.Status.Task.IsEffective) throw new Exception("explicit Enable did not re-enable task");

                SetTaskFlagsForTest(scope, true, false);
                StartupRepairResult rTrigDisabled = VerifyAndRepair(scope, true);
                if (GetStatus(scope).Task.State != StartupEntryState.DisabledByWindows || rTrigDisabled.TaskAction != "skipped-user-disabled")
                    throw new Exception("disabled LogonTrigger was not skipped by self-heal: " + rTrigDisabled.AuditSummary());
                StartupEnableResult reTrig = Enable(scope);
                if (!reTrig.TaskOk || !reTrig.Status.Task.IsEffective) throw new Exception("explicit Enable did not re-enable logon trigger");

                // (3a) Fail-safe: StartupApproved read/type failure => Unreadable + skip (never overwrites stale Run value or flag).
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.ApprovalRunSubKey, true))
                    key.SetValue(scope.RunValueName, "not-a-binary-flag", RegistryValueKind.String);
                WriteRawRunValueForTest(scope, "\"C:\\stale\\path.exe\" --daemon");
                StartupEntryStatus runUnknown = GetStatus(scope).Run;
                if (runUnknown.State != StartupEntryState.Unreadable) throw new Exception("non-binary StartupApproved value must be Unreadable, not fail-open");
                StartupRepairResult rRunUnknown = VerifyAndRepair(scope, true);
                if (rRunUnknown.RunAction != "skipped-unreadable" || ReadRawRunValueForTest(scope) != "\"C:\\stale\\path.exe\" --daemon")
                    throw new Exception("self-heal overwrote Run entry when StartupApproved was unreadable");
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.ApprovalRunSubKey, true))
                    key.DeleteValue(scope.RunValueName, false);

                Scope nullApprovalScope = new Scope
                {
                    TaskPath = scope.TaskPath, RunSubKey = scope.RunSubKey, ApprovalRunSubKey = scope.ApprovalRunSubKey,
                    ApprovalShortcutSubKey = null, RunValueName = scope.RunValueName, LinkPath = scope.LinkPath,
                    ExePath = scope.ExePath, DataDirOverride = scope.DataDirOverride
                };
                StartupRepairResult rLnkUnknown = VerifyAndRepair(nullApprovalScope, true);
                if (rLnkUnknown.ShortcutAction != "skipped-unreadable")
                    throw new Exception("self-heal overwrote shortcut when StartupApproved key could not be read: " + rLnkUnknown.AuditSummary());
                Enable(scope);

                // Task read failure (folder unreachable) => Unreadable + skip, never creates/registers over it.
                Scope badFolderScope = new Scope
                {
                    TaskPath = @"\CampusNetAutoLoginSelfTest_NoSuchFolder_" + id + @"\Task",
                    RunSubKey = scope.RunSubKey, ApprovalRunSubKey = scope.ApprovalRunSubKey, ApprovalShortcutSubKey = scope.ApprovalShortcutSubKey,
                    RunValueName = scope.RunValueName, LinkPath = scope.LinkPath, ExePath = scope.ExePath, DataDirOverride = scope.DataDirOverride
                };
                if (GetStatus(badFolderScope).Task.State != StartupEntryState.Unreadable) throw new Exception("unreachable task folder must be Unreadable");
                StartupRepairResult rBadFolder = VerifyAndRepair(badFolderScope, true);
                if (rBadFolder.TaskAction != "skipped-unreadable") throw new Exception("self-heal tried to write unreadable task: " + rBadFolder.AuditSummary());

                // autoStart=false never deletes or creates entries.
                Enable(scope);
                StartupRepairResult rOff = VerifyAndRepair(scope, false);
                if (rOff.EffectiveAutoStart || !GetStatus(scope).AnyEnabled) throw new Exception("self-heal with autoStart=false changed entries");
                Disable(scope);
                VerifyAndRepair(scope, false);
                if (GetStatus(scope).AnyRegistered) throw new Exception("self-heal with autoStart=false created entries");

                // Legacy autoStart=null: existing task only -> inferred true; legacy shortcut only -> upgrades task + Run + lnk.
                Enable(scope);
                Disable(scope);
                WriteAndVerifyTask(scope);
                StartupRepairResult rLegacyTaskOnly = VerifyAndRepair(scope, null);
                if (!rLegacyTaskOnly.EffectiveAutoStart || !rLegacyTaskOnly.Status.AnyEnabled || !rLegacyTaskOnly.Status.Run.IsEffective || !rLegacyTaskOnly.Status.Shortcut.IsEffective)
                    throw new Exception("legacy task-only inference failed: " + rLegacyTaskOnly.AuditSummary());

                Disable(scope);
                WriteAndVerifyShortcut(scope); // legacy shortcut only, no task and no Run
                StartupRepairResult rLegacyLnkOnly = VerifyAndRepair(scope, null);
                if (!rLegacyLnkOnly.EffectiveAutoStart || !rLegacyLnkOnly.Status.Task.IsEffective || !rLegacyLnkOnly.Status.Run.IsEffective || !rLegacyLnkOnly.Status.Shortcut.IsEffective)
                    throw new Exception("legacy shortcut-only upgrade (incl. task) failed: " + rLegacyLnkOnly.AuditSummary());

                Disable(scope);
                StartupRepairResult rLegacyEmpty = VerifyAndRepair(scope, null);
                if (!rLegacyEmpty.InferredFromExisting || rLegacyEmpty.EffectiveAutoStart || GetStatus(scope).AnyRegistered)
                    throw new Exception("legacy inference created entries with no existing registrations");

                // Path drift heals all 3 entries to the new EXE path.
                Scope moved = new Scope
                {
                    TaskPath = scope.TaskPath,
                    RunSubKey = scope.RunSubKey,
                    ApprovalRunSubKey = scope.ApprovalRunSubKey,
                    ApprovalShortcutSubKey = scope.ApprovalShortcutSubKey,
                    RunValueName = scope.RunValueName,
                    LinkPath = scope.LinkPath,
                    ExePath = Path.Combine(dir, "moved folder 测试", "CampusNetAutoLogin.exe"),
                    DataDirOverride = scope.DataDirOverride
                };
                Enable(scope);
                StartupRepairResult rMoved = VerifyAndRepair(moved, true);
                if (!rMoved.Status.Task.IsEffective || !rMoved.Status.Run.IsEffective || !rMoved.Status.Shortcut.IsEffective)
                    throw new Exception("path drift self-heal failed: " + rMoved.AuditSummary());
                if (ReadRawRunValueForTest(scope) != BuildRunCommand(moved.ExePath, scope.DataDirOverride, "run"))
                    throw new Exception("path drift Run value is not the new path");

                // Partial failure diagnostics (Task broken vs Run broken vs Shortcut broken).
                Scope taskBroken = new Scope
                {
                    TaskPath = @"\CampusNetAutoLoginSelfTest_NoFolder_" + id + @"\Task",
                    RunSubKey = scope.RunSubKey, ApprovalRunSubKey = scope.ApprovalRunSubKey, ApprovalShortcutSubKey = scope.ApprovalShortcutSubKey,
                    RunValueName = scope.RunValueName, LinkPath = scope.LinkPath, ExePath = scope.ExePath, DataDirOverride = scope.DataDirOverride
                };
                StartupEnableResult pTask = Enable(taskBroken);
                if (pTask.TaskOk || !pTask.RunOk || !pTask.ShortcutOk || pTask.WarningText.Length == 0) throw new Exception("partial failure (task broken) not diagnosed");
                Disable(scope);

                Scope runBroken = new Scope
                {
                    TaskPath = scope.TaskPath,
                    RunSubKey = regRoot + "\\" + new string('x', 300),
                    ApprovalRunSubKey = scope.ApprovalRunSubKey, ApprovalShortcutSubKey = scope.ApprovalShortcutSubKey,
                    RunValueName = scope.RunValueName, LinkPath = scope.LinkPath, ExePath = scope.ExePath, DataDirOverride = scope.DataDirOverride
                };
                StartupEnableResult partial1 = Enable(runBroken);
                if (partial1.RunOk || !partial1.TaskOk || !partial1.ShortcutOk || partial1.WarningText.Length == 0 || !partial1.Status.Task.IsEffective)
                    throw new Exception("partial failure (Run broken) was not reported/diagnosed correctly");
                File.Delete(runBroken.LinkPath);

                string blockerFile = Path.Combine(dir, "blocker-file");
                File.WriteAllText(blockerFile, "x");
                Scope lnkBroken = new Scope
                {
                    TaskPath = scope.TaskPath,
                    RunSubKey = scope.RunSubKey, ApprovalRunSubKey = scope.ApprovalRunSubKey, ApprovalShortcutSubKey = scope.ApprovalShortcutSubKey,
                    RunValueName = scope.RunValueName, LinkPath = Path.Combine(blockerFile, "child.lnk"),
                    ExePath = scope.ExePath, DataDirOverride = scope.DataDirOverride
                };
                StartupEnableResult partial2 = Enable(lnkBroken);
                if (!partial2.RunOk || partial2.ShortcutOk || !partial2.TaskOk || partial2.WarningText.Length == 0)
                    throw new Exception("partial failure (shortcut broken) was not reported/diagnosed correctly");
                Disable(scope);

                // (3b-a) Shortcut deletion fails (locked file): keep lnk approval marker, clear Run marker, still remove task, throw aggregate error.
                Enable(scope);
                SetApprovalDisabledForTest(scope, true, true);
                bool threwLock = false;
                using (FileStream hold = new FileStream(scope.LinkPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    try { Disable(scope); }
                    catch (Exception) { threwLock = true; }
                }
                if (!threwLock) throw new Exception("Disable should have thrown when locked lnk could not be deleted");
                if (ReadRunValuePresent(scope) != false || ReadApprovalState(scope.ApprovalRunSubKey, scope.RunValueName) != ApprovalFlagState.NotDisabled)
                    throw new Exception("Disable failed to clean Run + its marker when lnk failed");
                if (!File.Exists(scope.LinkPath) || ReadApprovalState(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName) != ApprovalFlagState.Disabled)
                    throw new Exception("Disable cleared lnk disable marker even though lnk deletion failed");
                if (ReadTaskExists(scope) != false) throw new Exception("Disable did not continue deleting task when lnk failed");
                Disable(scope); // retry after unlock cleans remaining lnk + marker
                if (File.Exists(scope.LinkPath) || ReadApprovalState(scope.ApprovalShortcutSubKey, scope.ShortcutApprovalValueName) == ApprovalFlagState.Disabled)
                    throw new Exception("retry Disable failed to clean lnk and marker");

                // (3b-b) Run deletion fails: keep its approval marker while deleting lnk and task.
                Enable(scope);
                SetApprovalDisabledForTest(scope, true, true);
                Scope runDeleteFail = new Scope
                {
                    TaskPath = scope.TaskPath,
                    RunSubKey = null, // null subkey makes OpenSubKey throw deterministically
                    ApprovalRunSubKey = scope.ApprovalRunSubKey, ApprovalShortcutSubKey = scope.ApprovalShortcutSubKey,
                    RunValueName = scope.RunValueName, LinkPath = scope.LinkPath, ExePath = scope.ExePath, DataDirOverride = scope.DataDirOverride
                };
                bool threwRun = false;
                try { Disable(runDeleteFail); }
                catch (Exception) { threwRun = true; }
                if (!threwRun) throw new Exception("Disable should have reported Run deletion failure");
                if (ReadApprovalState(scope.ApprovalRunSubKey, scope.RunValueName) != ApprovalFlagState.Disabled)
                    throw new Exception("Disable cleared Run approval marker after failed Run deletion");
                if (File.Exists(scope.LinkPath) || ReadTaskExists(scope) != false)
                    throw new Exception("Disable stopped cleaning other entries after Run failure");
                Disable(scope); // clean remaining approval marker
                if (ReadApprovalState(scope.ApprovalRunSubKey, scope.RunValueName) != ApprovalFlagState.NotDisabled)
                    throw new Exception("final Disable failed to clear Run marker");

                // Disable on a task disabled by both Task.Enabled=false and Trigger.Enabled=false deletes it without re-enabling.
                Enable(scope);
                SetTaskFlagsForTest(scope, false, false);
                Disable(scope);
                if (ReadTaskExists(scope) != false) throw new Exception("Disable failed to delete already-disabled task");

                // Clean Disable removes all 3 entries and approval values.
                Enable(scope);
                SetApprovalDisabledForTest(scope, true, true);
                Disable(scope);
                StartupStatus sAfterDisable = GetStatus(scope);
                if (sAfterDisable.AnyRegistered || sAfterDisable.Run.ApprovedDisabled || sAfterDisable.Shortcut.ApprovedDisabled)
                    throw new Exception("Disable did not remove all entries and approval values");
            }
            finally
            {
                // Always delete the temporary task if any step left it behind. Never call Run on it.
                try { if (ReadTaskExists(scope) == true) DeleteTaskFromScheduler(scope); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(regRoot, false); } catch { }
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
            bool regLeft;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(regRoot, false)) regLeft = k != null;
            if (regLeft) throw new Exception("self-test left isolated registry keys behind");
            if (Directory.Exists(dir)) throw new Exception("self-test left temp directory behind");
            if (ReadTaskExists(scope) == true) throw new Exception("self-test left temporary scheduled task behind");
        }

        private static void SetTaskFlagsForTest(Scope scope, bool? taskEnabled, bool? triggerEnabled)
        {
            string folderPath, leafName;
            SplitTaskPath(scope.TaskPath, out folderPath, out leafName);
            object service = null, folder = null, task = null, def = null, settings = null, triggers = null, trig = null, reg = null;
            try
            {
                service = NewTaskService();
                folder = ComCall(service, "GetFolder", folderPath);
                task = ComCall(folder, "GetTask", leafName);
                def = ComGet(task, "Definition");
                if (taskEnabled.HasValue)
                {
                    settings = ComGet(def, "Settings");
                    ComSet(settings, "Enabled", taskEnabled.Value);
                    ReleaseCom(ref settings);
                }
                if (triggerEnabled.HasValue)
                {
                    triggers = ComGet(def, "Triggers");
                    int count = Convert.ToInt32(ComGet(triggers, "Count"));
                    for (int i = 1; i <= count; i++)
                    {
                        trig = triggers.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, triggers, new object[] { i });
                        if (Convert.ToInt32(ComGet(trig, "Type")) == TaskTriggerLogon)
                        {
                            ComSet(trig, "Enabled", triggerEnabled.Value);
                            ReleaseCom(ref trig);
                            break;
                        }
                        ReleaseCom(ref trig);
                    }
                    ReleaseCom(ref triggers);
                }
                string userSid = CurrentUserSid();
                reg = ComCall(folder, "RegisterTaskDefinition", scope.TaskPath, def, TaskCreateOrUpdate, userSid, (object)null, TaskLogonInteractiveToken, (object)null);
            }
            finally
            {
                ReleaseCom(ref reg);
                ReleaseCom(ref trig);
                ReleaseCom(ref triggers);
                ReleaseCom(ref settings);
                ReleaseCom(ref def);
                ReleaseCom(ref task);
                ReleaseCom(ref folder);
                ReleaseCom(ref service);
            }
        }

        private static void SetApprovalDisabledForTest(Scope scope, bool runDisabled, bool shortcutDisabled)
        {
            byte[] enabled = new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            byte[] disabled = new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.ApprovalRunSubKey, true))
                key.SetValue(scope.RunValueName, runDisabled ? disabled : enabled, RegistryValueKind.Binary);
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.ApprovalShortcutSubKey, true))
                key.SetValue(scope.ShortcutApprovalValueName, shortcutDisabled ? disabled : enabled, RegistryValueKind.Binary);
        }

        private static string ReadRawRunValueForTest(Scope scope)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.RunSubKey, false))
                return key == null ? null : key.GetValue(scope.RunValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }

        private static void WriteLegacyShortcutForTest(Scope scope)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { scope.LinkPath });
                Type st = shortcut.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { scope.ExePath });
                st.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "--daemon" });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(scope.ExePath) });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        private static void WriteRawRunValueForTest(Scope scope, string command)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(scope.RunSubKey, true))
                key.SetValue(scope.RunValueName, command, RegistryValueKind.String);
        }
    }

    internal static class Program
    {
        internal const string AppVersion = "1.5.0";
        private const string Portal = PortalSession.Portal;
        private const string ConnectivityUrl = "http://www.msftconnecttest.com/connecttest.txt";
        private const string ConnectivityText = "Microsoft Connect Test";
        private const string FlowKey = "portal_auth";
        internal const string DaemonMutexName = "Local\\CampusNetAutoLogin";
        private const string ShutdownEventName = "Local\\CampusNetAutoLogin.Shutdown";
        private const string UiMutexName = "Local\\CampusNetAutoLogin.UI";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class LoginFailureException : Exception
        {
            public LoginFailureException(string message) : base(message) { }
            public LoginFailureException(string message, Exception inner) : base(message, inner) { }
        }

        internal static void Log(string message)
        {
            LocalLog.Write(message);
        }

        internal static bool IsInternetAvailable()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(ConnectivityUrl);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.Proxy = null;
                req.UserAgent = "CampusNetAutoLogin/" + AppVersion;
                req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode != 200) return false;
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        return sr.ReadToEnd().IndexOf(ConnectivityText, StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        private static string GetLocalPortalIp()
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect(IPAddress.Parse("10.254.241.66"), 80);
                    var ep = s.LocalEndPoint as IPEndPoint;
                    if (ep != null) return ep.Address.ToString();
                }
            }
            catch { }
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && a.Address.ToString().StartsWith("10."))
                            return a.Address.ToString();
                    }
                }
            }
            catch { }
            return null;
        }

        private static string UrlDecode(string s) { return Uri.UnescapeDataString(s.Replace('+', ' ')); }

        private static string QueryValue(Uri uri, string key)
        {
            string q = uri.Query;
            if (q.StartsWith("?")) q = q.Substring(1);
            foreach (string pair in q.Split('&'))
            {
                int p = pair.IndexOf('=');
                if (p > 0 && UrlDecode(pair.Substring(0, p)) == key) return UrlDecode(pair.Substring(p + 1));
            }
            return "";
        }

        private static string FindById(string html, string id)
        {
            Match m = Regex.Match(html, "id\\s*=\\s*[\"']" + Regex.Escape(id) + "[\"'][^>]*>([^<]*)<", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            return WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
        }

        private static string ExtractError(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            Match m = Regex.Match(html, "id\\s*=\\s*[\"'](?:login-error-msg|login-error-code|errorMessage|error-msg)[\"'][^>]*>([^<]{1,500})<", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) return "";
            string t = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            return Regex.Replace(t, "\\s+", " ");
        }

        private static string AesEncrypt(string plain, string croypto)
        {
            byte[] key = Convert.FromBase64String(croypto);
            if (key.Length != 16) throw new Exception("Unexpected AES key length");
            using (var aes = Aes.Create())
            {
                aes.KeySize = 128;
                aes.Key = key;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.PKCS7;
                using (var enc = aes.CreateEncryptor())
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(plain);
                    byte[] outBytes = enc.TransformFinalBlock(bytes, 0, bytes.Length);
                    Array.Clear(bytes, 0, bytes.Length);
                    return Convert.ToBase64String(outBytes);
                }
            }
        }

        private static void AddForm(StringBuilder sb, string key, string value)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        }

        private static Dictionary<string, object> AsDict(object value)
        {
            return value as Dictionary<string, object>;
        }

        private static Dictionary<string, object> ParseJson(string body)
        {
            return Json.Deserialize<Dictionary<string, object>>(body);
        }

        private static string DictString(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return "";
            return Convert.ToString(d[key], CultureInfo.InvariantCulture);
        }

        private static List<ProviderOption> ParseServiceOptions(Dictionary<string, object> servicesJson)
        {
            if (servicesJson == null) throw new LoginFailureException("门户没有返回运营商列表");
            string code = DictString(servicesJson, "code");
            if (code != "200") throw new LoginFailureException("读取运营商失败，门户返回 code " + (code.Length == 0 ? "?" : code));
            if (!servicesJson.ContainsKey("data")) throw new LoginFailureException("门户的运营商列表缺少 data 字段");
            IEnumerable arr = servicesJson["data"] as IEnumerable;
            if (arr == null)
            {
                object raw = servicesJson["data"];
                throw new LoginFailureException("门户的运营商列表格式异常（" + (raw == null ? "null" : raw.GetType().Name) + "）");
            }
            var list = new List<ProviderOption>();
            foreach (object item in arr)
            {
                Dictionary<string, object> d = AsDict(item);
                if (d == null) continue;
                string key = DictString(d, "key").Trim();
                string value = DictString(d, "value").Trim();
                if (value.Length == 0) continue;
                bool duplicate = false;
                foreach (ProviderOption old in list)
                    if (string.Equals(old.Value, value, StringComparison.OrdinalIgnoreCase)) { duplicate = true; break; }
                if (!duplicate) list.Add(new ProviderOption(value, key));
            }
            if (list.Count == 0) throw new LoginFailureException("门户没有返回可选的运营商");
            return list;
        }

        private static string DescribeOptions(List<ProviderOption> options)
        {
            var sb = new StringBuilder();
            foreach (ProviderOption o in options)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(o.Name).Append(" (").Append(o.Value).Append(")");
            }
            return sb.ToString();
        }

        // A portal login flow from a fresh browser-like session through the provider list.
        // Prepare() leaves the flow at serviceSelection; Complete() chooses the selected
        // provider and verifies real Internet access.  Set up a new flow for each attempt.
        internal sealed class LoginFlow : IDisposable
        {
            private PortalSession _ps = new PortalSession();
            private string _mainUri = "";
            private string _ticketUrl = "";
            private string _casUrl = "";
            internal List<ProviderOption> Options { get; private set; }
            private bool _completed;

            public List<ProviderOption> Prepare(string username, string password)
            {
                try { return PrepareCore(username, password); }
                catch (LoginFailureException) { throw; }
                catch (Exception ex) { throw new LoginFailureException("连接校园网门户时出错：" + ex.Message, ex); }
            }

            private List<ProviderOption> PrepareCore(string username, string password)
            {
                if (_completed) throw new LoginFailureException("这次认证会话已经完成，请重新读取运营商");
                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                    throw new LoginFailureException("账号和密码不能为空");
                string localIp = GetLocalPortalIp();
                if (string.IsNullOrEmpty(localIp)) throw new LoginFailureException("无法确定本机在校园网内的 IPv4 地址");
                string indexUrl = Portal + "/eportal/index.jsp?wlanuserip=" + Uri.EscapeDataString(localIp);
                HttpResult index = _ps.Get(indexUrl, null);
                if (index.Status != 302 || string.IsNullOrEmpty(index.Location))
                    throw new LoginFailureException("ePortal 入口返回 HTTP " + index.Status + "（未获取到认证会话）；请确认当前连接的是校园网");
                var mainUri = new Uri(new Uri(Portal), index.Location);
                _ps.SessionId = QueryValue(mainUri, "sessionId");
                _ps.UserIp = QueryValue(mainUri, "userIp");
                _ps.NasIp = QueryValue(mainUri, "nasIp");
                _ps.CustomPageId = QueryValue(mainUri, "customPageId");
                if (string.IsNullOrEmpty(_ps.SessionId) || string.IsNullOrEmpty(_ps.UserIp) || string.IsNullOrEmpty(_ps.NasIp) || string.IsNullOrEmpty(_ps.CustomPageId))
                    throw new LoginFailureException("校园网门户下发的会话参数不完整");
                _mainUri = mainUri.AbsoluteUri;

                HttpResult main = _ps.Get(_mainUri, indexUrl);
                if (main.Status != 200) throw new LoginFailureException("校园网门户首页返回 HTTP " + main.Status);

                string payload = Json.Serialize(new Dictionary<string, object> { { "sessionId", _ps.SessionId }, { "flowKey", FlowKey } });
                HttpResult node = _ps.PostJson("/eportal/workFlow/getCurrentNode", payload, _mainUri);
                if (node.Status != 200) throw new LoginFailureException("读取认证流程返回 HTTP " + node.Status);
                Dictionary<string, object> nodeJson = ParseJson(node.Body);
                if (DictString(nodeJson, "code") != "200") throw new LoginFailureException("读取认证流程失败，门户返回 code " + DictString(nodeJson, "code"));
                string nodePath = DictString(AsDict(nodeJson["data"]), "currentNodePath");
                if (!string.Equals(nodePath, "authenticate", StringComparison.OrdinalIgnoreCase))
                    throw new LoginFailureException("认证流程当前节点为“" + nodePath + "”，不是预期的登录页");

                string casUrl = Portal + "/cas-sso/login?flowSessionId=" + Uri.EscapeDataString(_ps.SessionId)
                    + "&customPageId=" + Uri.EscapeDataString(_ps.CustomPageId)
                    + "&preview=false&appType=normal&language=zh-CN&timer=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)
                    + "&nasIp=" + Uri.EscapeDataString(_ps.NasIp)
                    + "&userIp=" + Uri.EscapeDataString(_ps.UserIp)
                    + "&accept-language=zh-CN";
                HttpResult cas = _ps.Get(casUrl, _mainUri);
                if (cas.Status != 200) throw new LoginFailureException("打开统一认证页失败（HTTP " + cas.Status + "）");
                string croypto = FindById(cas.Body, "login-croypto");
                string flowkey = FindById(cas.Body, "login-page-flowkey");
                string captchaUrl = FindById(cas.Body, "captcha-url");
                if (string.IsNullOrEmpty(croypto) || string.IsNullOrEmpty(flowkey))
                {
                    string serverError = ExtractError(cas.Body);
                    throw new LoginFailureException("统一认证页缺少登录字段" + (serverError.Length > 0 ? "：" + serverError : ""));
                }
                if (!string.IsNullOrEmpty(captchaUrl))
                    throw new LoginFailureException("校园网门户要求图形验证码，当前无法自动处理；请先在浏览器中完成认证");
                _casUrl = casUrl;

                string encPassword = AesEncrypt(password, croypto);
                string encCaptcha = AesEncrypt("{}", croypto);
                StringBuilder form = new StringBuilder();
                AddForm(form, "username", username.Trim());
                AddForm(form, "password", encPassword);
                AddForm(form, "captcha_payload", encCaptcha);
                AddForm(form, "croypto", croypto);
                AddForm(form, "type", "UsernamePassword");
                AddForm(form, "_eventId", "submit");
                AddForm(form, "geolocation", "");
                AddForm(form, "execution", flowkey);
                AddForm(form, "captcha_code", "");
                HttpResult login = _ps.PostForm(casUrl, form.ToString(), casUrl);
                if (login.Status != 302 || string.IsNullOrEmpty(login.Location) || login.Location.IndexOf("ticket=", StringComparison.Ordinal) < 0)
                {
                    string em = ExtractError(login.Body);
                    throw new LoginFailureException("统一认证未通过（HTTP " + login.Status + "）" + (em.Length > 0 ? "：" + em : "；请检查账号和密码"));
                }

                string ticketUrl = new Uri(new Uri(Portal), login.Location).AbsoluteUri;
                HttpResult ticket = _ps.Get(ticketUrl, casUrl);
                if (ticket.Status != 200) throw new LoginFailureException("加载认证成功页返回 HTTP " + ticket.Status);
                _ticketUrl = ticketUrl;

                HttpResult node2 = _ps.PostJson("/eportal/workFlow/getCurrentNode", payload, ticketUrl);
                if (node2.Status != 200) throw new LoginFailureException("进入运营商选择失败（HTTP " + node2.Status + "）");
                Dictionary<string, object> node2Json = ParseJson(node2.Body);
                if (DictString(node2Json, "code") != "200") throw new LoginFailureException("进入运营商选择失败，门户返回 code " + DictString(node2Json, "code"));
                string node2Path = DictString(AsDict(node2Json["data"]), "currentNodePath");
                if (!string.Equals(node2Path, "serviceSelection", StringComparison.OrdinalIgnoreCase))
                    throw new LoginFailureException("认证已完成，但门户进入的节点是“" + node2Path + "”，预期是运营商选择");

                Thread.Sleep(200);
                string sidPayload = Json.Serialize(new Dictionary<string, object> { { "sessionId", _ps.SessionId } });
                HttpResult services = _ps.PostJson("/eportal/network/serviceSelection", sidPayload, _mainUri);
                if (services.Status != 200) throw new LoginFailureException("读取运营商列表返回 HTTP " + services.Status);
                Options = ParseServiceOptions(ParseJson(services.Body));
                return Options;
            }

            public void Complete(string serviceValue)
            {
                if (Options == null) throw new LoginFailureException("请先验证账号并读取运营商列表");
                if (_completed) throw new LoginFailureException("这次认证会话已经完成");
                try { CompleteCore(serviceValue); }
                catch (LoginFailureException) { throw; }
                catch (Exception ex) { throw new LoginFailureException("提交运营商认证时出错：" + ex.Message, ex); }
            }

            private void CompleteCore(string serviceValue)
            {
                ProviderOption chosen = null;
                foreach (ProviderOption o in Options)
                    if (string.Equals(o.Value, serviceValue, StringComparison.OrdinalIgnoreCase)) { chosen = o; break; }
                if (chosen == null) throw new LoginFailureException("所选运营商不在门户本次返回的列表中，请重新读取运营商列表");
                string slPayload = Json.Serialize(new Dictionary<string, object> { { "sessionId", _ps.SessionId }, { "service", chosen.Value } });
                HttpResult sl = _ps.PostJson("/eportal/network/serviceLogin", slPayload, _mainUri);
                if (sl.Status != 200) throw new LoginFailureException("提交运营商认证返回 HTTP " + sl.Status);
                Dictionary<string, object> slJson = ParseJson(sl.Body);
                if (DictString(slJson, "code") != "200") throw new LoginFailureException("提交运营商认证失败，门户返回 code " + DictString(slJson, "code"));
                Dictionary<string, object> slData = null;
                if (slJson.ContainsKey("data")) slData = AsDict(slJson["data"]);
                string authResult = DictString(slData, "authResult");
                if (!string.Equals(authResult, "success", StringComparison.OrdinalIgnoreCase))
                {
                    string authMessage = DictString(slData, "authMessage");
                    throw new LoginFailureException("运营商认证未成功：" + (authResult.Length == 0 ? "门户未返回成功状态" : authResult) + (authMessage.Length == 0 ? "" : " / " + authMessage));
                }
                for (int i = 0; i < 5; i++)
                {
                    if (IsInternetAvailable()) { _completed = true; return; }
                    Thread.Sleep(1000);
                }
                throw new LoginFailureException("认证请求已被接受，但互联网仍未通过验证（可能是运营商账户问题或切换延迟）");
            }

            public void Dispose()
            {
                if (_ps != null)
                {
                    try { _ps.Dispose(); } catch { }
                    _ps = null;
                }
            }
        }

        private static bool TryLoginOnce(string service, string serviceName, bool probeOnly)
        {
            string username = "";
            string password = "";
            try
            {
                if (!ConfigStore.TryLoadCredentials(out username, out password))
                {
                    Log("login skipped: credentials.dat missing or unreadable (open CampusNetAutoLogin.exe to run setup)");
                    return false;
                }
                using (var flow = new LoginFlow())
                {
                    List<ProviderOption> options = flow.Prepare(username, password);
                    Log("login: portal offered " + DescribeOptions(options));
                    if (probeOnly)
                    {
                        Log("probe: stopped at serviceSelection; serviceLogin was NOT called");
                        return false;
                    }
                    ProviderOption chosen = null;
                    foreach (ProviderOption o in options)
                        if (string.Equals(o.Value, service, StringComparison.OrdinalIgnoreCase)) { chosen = o; break; }
                    if (chosen == null)
                    {
                        Log("login failed: configured provider " + service + " is not offered; available: " + DescribeOptions(options));
                        return false;
                    }
                    flow.Complete(chosen.Value);
                    Log("login success: " + chosen.Name + " (" + chosen.Value + ") + internet verified");
                    return true;
                }
            }
            catch (LoginFailureException ex) { Log("login failed: " + ex.Message); return false; }
            catch (Exception ex) { Log("login failed: " + ex.GetType().Name + ": " + ex.Message); return false; }
        }

        private static int RunDaemon(EventWaitHandle stop)
        {
            AppSettings config = null;
            Exception settingsError = null;
            try { config = ConfigStore.LoadSettings(); }
            catch (Exception ex) { settingsError = ex; }
            if (config != null) LocalLog.Configure(config.LogRetentionDays, config.LogMaxTotalMB, config.LogDirectory);
            Log("startup: pid=" + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + " version=" + AppVersion);
            try { Log("autostart: state " + StartupManager.GetStatus().AuditSummary()); }
            catch (Exception ex) { Log("autostart: state check failed: " + ex.GetType().Name + ": " + ex.Message); }
            if (config != null && settingsError == null)
            {
                try { Log("autostart: heal " + StartupManager.VerifyAndRepair(config.AutoStart).AuditSummary()); }
                catch (Exception ex) { Log("autostart: heal failed: " + ex.GetType().Name + ": " + ex.Message); }
            }
            if (settingsError != null) { Log("settings invalid: " + settingsError.Message); return 1; }
            if (config == null)
            {
                if (!File.Exists(AppPaths.SettingsPath) && ConfigStore.HasCredentials)
                {
                    config = new AppSettings();
                    config.Service = "ctcc";
                    config.ServiceName = "电信";
                    Log("settings: missing; using compatibility default ctcc from v1.0 (open the EXE to choose a provider)");
                }
                else
                {
                    Log("daemon not configured: run CampusNetAutoLogin.exe to complete setup");
                    return 0;
                }
            }
            if (!ConfigStore.HasCredentials)
            {
                Log("daemon not configured: credentials.dat missing; run CampusNetAutoLogin.exe to complete setup");
                return 0;
            }
            Log("daemon config: service=" + config.Service + " (" + config.ServiceName + "); logs=" + LocalLog.DirectoryPath + "; keepDays=" + config.LogRetentionDays.ToString(CultureInfo.InvariantCulture) + "; maxMB=" + config.LogMaxTotalMB.ToString(CultureInfo.InvariantCulture));
            if (LocalLog.IsUsingFallback) Log("logs warning: configured directory unavailable; using fallback=" + LocalLog.DirectoryPath);
            bool knownOnline = false;
            bool first = true;
            int backoffSeconds = 10;
            int onlineChecks = 0;
            while (true)
            {
                try
                {
                    if (stop.WaitOne(0)) break;
                    bool internet = IsInternetAvailable();
                    if (!internet)
                    {
                        if (stop.WaitOne(2000)) break;
                        internet = IsInternetAvailable();
                    }
                    if (stop.WaitOne(0)) break;
                    if (internet)
                    {
                        if (!knownOnline) Log(first ? "startup: internet already online" : "state: internet online");
                        knownOnline = true;
                        first = false;
                        backoffSeconds = 10;
                        onlineChecks++;
                        if (onlineChecks >= 60) { Log("heartbeat: internet online"); onlineChecks = 0; }
                        if (stop.WaitOne(30000)) break;
                        continue;
                    }
                    if (!NetworkInterface.GetIsNetworkAvailable())
                    {
                        if (knownOnline || first) Log("network interface unavailable; waiting");
                        knownOnline = false;
                        first = false;
                        onlineChecks = 0;
                        if (stop.WaitOne(10000)) break;
                        continue;
                    }
                    if (knownOnline) Log("offline detected: trying automatic login");
                    else if (first) Log("startup: internet offline, trying automatic login");
                    knownOnline = false;
                    first = false;
                    onlineChecks = 0;
                    bool ok = TryLoginOnce(config.Service, config.ServiceName, false);
                    if (stop.WaitOne(0)) break;
                    if (ok)
                    {
                        knownOnline = true;
                        backoffSeconds = 10;
                        if (stop.WaitOne(30000)) break;
                    }
                    else
                    {
                        Log("retry in " + backoffSeconds.ToString(CultureInfo.InvariantCulture) + "s");
                        if (stop.WaitOne(backoffSeconds * 1000)) break;
                        backoffSeconds = Math.Min(backoffSeconds * 2, 300);
                    }
                }
                catch (Exception ex)
                {
                    Log("main loop exception: " + ex.GetType().Name + ": " + ex.Message);
                    if (stop.WaitOne(15000)) break;
                }
            }
            Log("shutdown: stop requested");
            return 0;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern ulong GetTickCount64();

        private static long GetSinceBootMs()
        {
            try { return (long)GetTickCount64(); }
            catch { return (long)Environment.TickCount & 0x7FFFFFFF; }
        }

        private static int RunDaemonMode(string autostartSource)
        {
            string source = StartupManager.NormalizeAutostartSource(autostartSource) ?? "manual";
            bool acquired = false;
            using (var mutex = new Mutex(false, DaemonMutexName))
            {
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }

                // Configure log settings best-effort before audit so busy/acquired lines land in the configured folder.
                try
                {
                    AppSettings pre = ConfigStore.LoadSettings();
                    if (pre != null) LocalLog.Configure(pre.LogRetentionDays, pre.LogMaxTotalMB, pre.LogDirectory);
                }
                catch { }
                int pid = Process.GetCurrentProcess().Id;
                long sinceBootMs = GetSinceBootMs();
                Log("autostart: launch source=" + source
                    + " pid=" + pid.ToString(CultureInfo.InvariantCulture)
                    + " sinceBootMs=" + sinceBootMs.ToString(CultureInfo.InvariantCulture)
                    + " mutex=" + (acquired ? "acquired" : "busy")
                    + (acquired ? "" : " duplicate=true"));
                if (!acquired) return 0;

                try
                {
                    using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, ShutdownEventName))
                    {
                        stop.Reset();
                        try { return RunDaemon(stop); }
                        catch (Exception ex)
                        {
                            Log("fatal: " + ex.GetType().Name + ": " + ex.Message);
                            return 1;
                        }
                    }
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        internal static bool IsDaemonRunning()
        {
            try
            {
                using (Mutex.OpenExisting(DaemonMutexName)) { }
                return true;
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return true; }
        }

        // Ask a v1.1 daemon to exit and wait until its mutex disappears.
        internal static bool StopDaemonForRestart(int timeoutMs)
        {
            if (!IsDaemonRunning()) return true;
            try
            {
                using (var ev = new EventWaitHandle(false, EventResetMode.ManualReset, ShutdownEventName))
                {
                    ev.Set();
                    var watch = Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < timeoutMs)
                    {
                        if (!IsDaemonRunning()) return true;
                        Thread.Sleep(200);
                    }
                }
            }
            catch { }
            return false;
        }

        internal static string StartDaemonAndVerify(int timeoutMs)
        {
            try
            {
                if (IsDaemonRunning()) return "已有一个后台服务实例在运行";
                var psi = new ProcessStartInfo();
                psi.FileName = AppPaths.ExePath;
                psi.Arguments = StartupManager.BuildDaemonArguments("ui", AppPaths.OverrideDataDir);
                psi.WorkingDirectory = AppPaths.ExeDirectory;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process p = Process.Start(psi);
                if (p == null) return "无法启动后台进程";
                var watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < timeoutMs)
                {
                    if (IsDaemonRunning()) return null;
                    Thread.Sleep(100);
                }
                return "后台进程已启动，但没有在限定时间内进入运行状态，请点击“打开日志文件夹”查看当天日志";
            }
            catch (Exception ex) { return "启动后台服务失败：" + ex.Message; }
        }

        internal static string KnownProviderName(string value)
        {
            if (string.Equals(value, "ctcc", StringComparison.OrdinalIgnoreCase)) return "电信";
            if (string.Equals(value, "cmcc", StringComparison.OrdinalIgnoreCase)) return "移动";
            if (string.Equals(value, "unicom", StringComparison.OrdinalIgnoreCase)) return "联通";
            return value;
        }

        // Maintenance entry point: export the configured folder without opening the UI.
        private static int RunExportLogs(string destination)
        {
            try
            {
                AppSettings cfg = ConfigStore.LoadSettings();
                if (cfg != null) LocalLog.Configure(cfg.LogRetentionDays, cfg.LogMaxTotalMB, cfg.LogDirectory);
                LogExportResult result = LocalLog.ExportToZip(destination);
                Log("export: success; files=" + result.FileCount.ToString(CultureInfo.InvariantCulture) + "; bytes=" + result.ArchiveBytes.ToString(CultureInfo.InvariantCulture) + "; destination=" + result.ArchivePath);
                return 0;
            }
            catch (Exception ex) { Log("export: failed: " + ex.Message); return 1; }
        }

        private static int RunSelfTest()
        {
            string resultPath = Path.Combine(AppPaths.DataDir, "selftest-result.txt");
            try
            {
                if (string.IsNullOrEmpty(AppPaths.OverrideDataDir) || Path.GetFileName(AppPaths.DataDir).IndexOf("CampusNetSelfTest", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new Exception("self-test requires --data-dir pointing to a fresh folder whose name contains CampusNetSelfTest");
                Directory.CreateDirectory(AppPaths.DataDir);
                string user = "selftest-user";
                string pass = "Selftest password ! 123";
                ConfigStore.SaveCredentials(user, pass);
                string gotUser, gotPass;
                if (!ConfigStore.TryLoadCredentials(out gotUser, out gotPass) || gotUser != user || gotPass != pass) throw new Exception("DPAPI credential roundtrip failed");
                string rawFile = Encoding.UTF8.GetString(File.ReadAllBytes(AppPaths.CredPath));
                if (rawFile.IndexOf("Selftest password", StringComparison.Ordinal) >= 0) throw new Exception("plaintext password appeared in credentials.dat");
                var s = new AppSettings(); s.Service = "cmcc"; s.ServiceName = "移动";
                s.LogRetentionDays = 3; s.LogMaxTotalMB = 1;
                ConfigStore.SaveSettings(s);
                AppSettings gotS = ConfigStore.LoadSettings();
                if (gotS.Service != "cmcc" || gotS.ServiceName != "移动" || gotS.LogRetentionDays != 3 || gotS.LogMaxTotalMB != 1 || gotS.LogDirectory != "") throw new Exception("settings roundtrip failed");
                // v1.1 settings did not contain log fields: defaults must remain compatible.
                string legacySettings = "{\"service\":\"ctcc\",\"serviceName\":\"\u7535\u4fe1\"}";
                File.WriteAllText(AppPaths.SettingsPath, legacySettings, Utf8NoBom);
                AppSettings legacy = ConfigStore.LoadSettings();
                if (legacy.LogRetentionDays != AppSettings.DefaultLogRetentionDays || legacy.LogMaxTotalMB != AppSettings.DefaultLogMaxTotalMB || legacy.LogDirectory != "" || legacy.AutoStart.HasValue) throw new Exception("legacy settings defaults failed");
                ConfigStore.SaveSettings(legacy);
                if (File.ReadAllText(AppPaths.SettingsPath, Utf8NoBom).IndexOf("\"autoStart\"", StringComparison.Ordinal) >= 0) throw new Exception("null autoStart should be omitted from settings.json");
                s.AutoStart = true;
                ConfigStore.SaveSettings(s);
                if (ConfigStore.LoadSettings().AutoStart != true) throw new Exception("autoStart=true did not persist");
                s.AutoStart = false;
                ConfigStore.SaveSettings(s);
                if (ConfigStore.LoadSettings().AutoStart != false) throw new Exception("autoStart=false did not persist");
                s.AutoStart = null;
                ConfigStore.SaveSettings(s);
                if (ConfigStore.LoadSettings().AutoStart.HasValue) throw new Exception("autoStart reset to null did not persist");
                StartupManager.RunSelfTest(AppPaths.DataDir);
                string normalized, dirError;
                if (LocalLog.TryNormalizeDirectory("relative-logs", out normalized, out dirError)) throw new Exception("relative log path should be rejected");
                string notADir = Path.Combine(AppPaths.DataDir, "not-a-directory.txt");
                File.WriteAllText(notADir, "file");
                if (LocalLog.TryNormalizeDirectory(notADir, out normalized, out dirError)) throw new Exception("existing file should be rejected as a log directory");
                ConfigStore.SaveSettings(s);
                LocalLog.Configure(s.LogRetentionDays, s.LogMaxTotalMB, s.LogDirectory);
                string expectedDir = Path.Combine(AppPaths.ExeDirectory, "logs");
                if (!string.Equals(LocalLog.DirectoryPath, expectedDir, StringComparison.OrdinalIgnoreCase)) throw new Exception("local logs directory is not beside the EXE: " + LocalLog.DirectoryPath);
                string expired = Path.Combine(LocalLog.DirectoryPath, "campusnet-2000-01-01.log");
                File.WriteAllText(expired, "expired");
                File.SetLastWriteTime(expired, DateTime.Now.AddDays(-30));
                string oldest = Path.Combine(LocalLog.DirectoryPath, "campusnet-selftest-oldest.log");
                string newer = Path.Combine(LocalLog.DirectoryPath, "campusnet-selftest-newer.log");
                byte[] blobData = new byte[700000];
                File.WriteAllBytes(oldest, blobData); File.SetLastWriteTime(oldest, DateTime.Now.AddHours(-2));
                File.WriteAllBytes(newer, blobData); File.SetLastWriteTime(newer, DateTime.Now.AddHours(-1));
                Log("selftest: local log policy check");
                if (!File.Exists(LocalLog.CurrentFilePath)) throw new Exception("daily log file was not created");
                if (File.Exists(expired)) throw new Exception("expired log was not deleted");
                if (File.Exists(oldest)) throw new Exception("size cap did not delete the oldest log");
                if (!File.Exists(newer)) throw new Exception("size cap deleted too much");
                string written = File.ReadAllText(LocalLog.CurrentFilePath, Utf8NoBom);
                if (written.IndexOf("selftest: local log policy check", StringComparison.Ordinal) < 0) throw new Exception("daily log content missing");
                if (written.IndexOf("Selftest password", StringComparison.Ordinal) >= 0) throw new Exception("plaintext password appeared in log");
                Log("selftest: log path=" + LocalLog.DirectoryPath + "; files=" + Directory.GetFiles(LocalLog.DirectoryPath, "campusnet-*.log").Length.ToString(CultureInfo.InvariantCulture));
                // ZIP export must include only managed logs plus its manifest, never credentials or settings.
                string exportZip = Path.Combine(AppPaths.DataDir, "export-test.zip");
                LogExportResult exported = LocalLog.ExportToZip(exportZip);
                if (!File.Exists(exportZip) || exported.FileCount < 1 || exported.ArchiveBytes != new FileInfo(exportZip).Length) throw new Exception("log export result invalid");
                using (ZipArchive archive = ZipFile.OpenRead(exportZip))
                {
                    bool hasInfo = false, hasDaily = false;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (entry.FullName.IndexOf("credentials", StringComparison.OrdinalIgnoreCase) >= 0 || entry.FullName.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0) throw new Exception("sensitive file included in export");
                        if (entry.FullName == "export-info.txt") hasInfo = true;
                        if (entry.FullName.StartsWith("campusnet-", StringComparison.OrdinalIgnoreCase) && entry.FullName.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) hasDaily = true;
                        using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                        {
                            string contents = reader.ReadToEnd();
                            if (contents.IndexOf("Selftest password", StringComparison.Ordinal) >= 0) throw new Exception("plaintext password appeared in exported log");
                        }
                    }
                    if (!hasInfo || !hasDaily) throw new Exception("export archive is missing its manifest or logs");
                }
                // Save an explicit folder and confirm both persistence and actual writes there.
                string customLogDir = Path.Combine(AppPaths.DataDir, "custom-logs");
                if (!LocalLog.TryNormalizeDirectory(((char)34).ToString() + customLogDir + ((char)34).ToString(), out normalized, out dirError) || !string.Equals(normalized, customLogDir, StringComparison.OrdinalIgnoreCase)) throw new Exception("custom log directory normalization failed: " + dirError);
                s.LogDirectory = customLogDir;
                ConfigStore.SaveSettings(s);
                AppSettings customSettings = ConfigStore.LoadSettings();
                if (!string.Equals(customSettings.LogDirectory, customLogDir, StringComparison.OrdinalIgnoreCase)) throw new Exception("custom log directory did not persist");
                LocalLog.Configure(customSettings.LogRetentionDays, customSettings.LogMaxTotalMB, customSettings.LogDirectory);
                Log("selftest: custom log directory check");
                if (!string.Equals(LocalLog.DirectoryPath, customLogDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(LocalLog.CurrentFilePath)) throw new Exception("custom log directory was not used");
                if (File.ReadAllText(LocalLog.CurrentFilePath, Utf8NoBom).IndexOf("selftest: custom log directory check", StringComparison.Ordinal) < 0) throw new Exception("custom log content missing");
                string customZip = Path.Combine(AppPaths.DataDir, "custom-export-test.zip");
                LogExportResult customExport = LocalLog.ExportToZip(customZip);
                using (ZipArchive archive = ZipFile.OpenRead(customZip))
                {
                    string activeName = Path.GetFileName(LocalLog.CurrentFilePath);
                    bool foundActive = false;
                    foreach (ZipArchiveEntry entry in archive.Entries) if (entry.FullName == activeName) foundActive = true;
                    if (!foundActive || customExport.FileCount < 1) throw new Exception("custom folder export did not include its active log");
                }
                string sample = "{\"code\":200,\"message\":null,\"data\":[{\"key\":\"电信\",\"value\":\"ctcc\"},{\"key\":\"移动\",\"value\":\"cmcc\"},{\"key\":\"联通\",\"value\":\"unicom\"}]}";
                List<ProviderOption> opts = ParseServiceOptions(ParseJson(sample));
                if (opts.Count != 3 || opts[0].Value != "ctcc" || opts[1].Value != "cmcc" || opts[2].Value != "unicom") throw new Exception("provider list parser failed");
                string testKey = Convert.ToBase64String(new byte[] { 1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16 });
                string encrypted = AesEncrypt("selftest-加密", testKey);
                using (var aes = Aes.Create())
                {
                    aes.KeySize = 128; aes.Key = Convert.FromBase64String(testKey); aes.Mode = CipherMode.ECB; aes.Padding = PaddingMode.PKCS7;
                    using (var dec = aes.CreateDecryptor())
                    {
                        byte[] b = Convert.FromBase64String(encrypted);
                        string plain = Encoding.UTF8.GetString(dec.TransformFinalBlock(b, 0, b.Length));
                        if (plain != "selftest-加密") throw new Exception("AES roundtrip failed");
                    }
                }
                File.WriteAllText(resultPath, "PASS v" + AppVersion + " selftest done", Utf8NoBom);
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(resultPath, "FAIL " + ex.GetType().Name + ": " + ex.Message, Utf8NoBom); } catch { }
                return 1;
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            AppPaths.ConfigureFromArgs(args);
            bool daemon = false, probe = false, selfTest = false, preview = false, previewOptions = false;
            bool settings = false;
            bool loginOnce = false;
            bool exportLogs = false;
            string exportPath = null;
            string loginOnceService = "ctcc";
            string previewPath = null;
            string autostartSource = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--daemon") daemon = true;
                else if (args[i] == "--settings") settings = true;
                else if (args[i] == "--probe") probe = true;
                else if (args[i] == "--self-test") selfTest = true;
                else if (args[i] == "--ui-preview" && i + 1 < args.Length) { preview = true; previewPath = args[i + 1]; i++; }
                else if (args[i] == "--ui-preview-options") previewOptions = true;
                else if (args[i] == "--login-once" && i + 1 < args.Length) { loginOnce = true; loginOnceService = args[i + 1]; i++; }
                else if (args[i] == "--export-logs" && i + 1 < args.Length) { exportLogs = true; exportPath = args[i + 1]; i++; }
                else if (args[i].StartsWith("--autostart=", StringComparison.OrdinalIgnoreCase)) autostartSource = args[i].Substring("--autostart=".Length);
                else if (args[i] == "--data-dir") i++;
            }
            ServicePointManager.Expect100Continue = false;
            if (selfTest) return RunSelfTest();
            if (exportLogs) return RunExportLogs(exportPath);
            if (probe)
            {
                Log("probe: workflow check only; no serviceLogin will be called");
                AppSettings cfg = null;
                try { cfg = ConfigStore.LoadSettings(); } catch { }
                TryLoginOnce(cfg == null ? "ctcc" : cfg.Service, cfg == null ? "电信" : cfg.ServiceName, true);
                Log("probe: finished");
                return 0;
            }
            if (loginOnce)
            {
                // Maintenance / acceptance-test entry point: one real login using the saved provider and no daemon.
                Log("one-shot login test requested for provider=" + loginOnceService);
                return TryLoginOnce(loginOnceService, KnownProviderName(loginOnceService), false) ? 0 : 1;
            }
            if (daemon) return RunDaemonMode(autostartSource ?? "manual");
            // A no-argument launch is also how the existing Startup shortcut starts us.
            // With a complete saved setup and no daemon running, that launch must stay
            // silent instead of showing the settings window at every sign-in. When the
            // daemon is already running, opening the EXE still shows the settings window.
            if (!preview && !settings)
            {
                bool configured = false;
                try { configured = ConfigStore.HasCredentials && ConfigStore.LoadSettings() != null; }
                catch { configured = false; }
                if (configured && !IsDaemonRunning()) return RunDaemonMode(autostartSource ?? "manual");
            }
            try { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); }
            catch { }
            if (preview)
            {
                try { SettingsForm.RenderPreview(previewPath, previewOptions); return 0; }
                catch (Exception ex) { Log("ui preview failed: " + ex.Message); return 1; }
            }
            bool uiNew;
            using (var uiMutex = new Mutex(true, UiMutexName, out uiNew))
            {
                if (!uiNew)
                {
                    MessageBox.Show("设置窗口已经打开。\n\n请切换到任务栏上已有的“校园网自动登录 · 设置”窗口。", "校园网自动登录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                try
                {
                    Application.Run(new SettingsForm());
                    return 0;
                }
                catch (Exception ex)
                {
                    Log("ui fatal: " + ex.GetType().Name + ": " + ex.Message);
                    try { MessageBox.Show("设置界面遇到错误：\n" + ex.Message, "校园网自动登录", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
                    return 1;
                }
            }
        }
    }
}
