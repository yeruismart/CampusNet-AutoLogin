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
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("CampusNetAutoLogin")]
[assembly: AssemblyProduct("CampusNetAutoLogin")]
[assembly: AssemblyDescription("Windows 校园网自动认证：首次设置向导 + 静默自动重连")]
[assembly: AssemblyCompany("CampusNetAutoLogin contributors")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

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

        public AppSettings()
        {
            LogRetentionDays = DefaultLogRetentionDays;
            LogMaxTotalMB = DefaultLogMaxTotalMB;
            LogDirectory = "";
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

    internal static class StartupManager
    {
        private const string LinkName = "CampusNetAutoLogin.lnk";

        private static string LinkPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), LinkName); }
        }

        public static bool IsEnabled() { try { return File.Exists(LinkPath); } catch { return false; } }

        public static void Enable()
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (string.IsNullOrEmpty(dir)) throw new Exception("无法定位当前用户的启动文件夹");
            Directory.CreateDirectory(dir);
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new Exception("WScript.Shell 不可用");
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { LinkPath });
                if (shortcut == null) throw new Exception("无法创建启动快捷方式");
                Type st = shortcut.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { AppPaths.ExePath });
                st.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { DaemonArguments() });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { AppPaths.ExeDirectory });
                st.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, shortcut, new object[] { 7 });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "CampusNetAutoLogin - 校园网后台自动认证" });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { AppPaths.ExePath + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                if (!File.Exists(LinkPath)) throw new Exception("启动快捷方式没有写入磁盘");
            }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        public static void Disable()
        {
            if (File.Exists(LinkPath)) File.Delete(LinkPath);
        }

        internal static string DaemonArguments()
        {
            string args = "--daemon";
            if (!string.IsNullOrEmpty(AppPaths.OverrideDataDir))
                args += " --data-dir \"" + AppPaths.OverrideDataDir.Replace("\"", "") + "\"";
            return args;
        }
    }

    internal static class Program
    {
        internal const string AppVersion = "1.4.0";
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

        private static int RunDaemonMode()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, DaemonMutexName, out createdNew))
            {
                if (!createdNew) return 0;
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
                psi.Arguments = "--daemon" + (!string.IsNullOrEmpty(AppPaths.OverrideDataDir)
                    ? " --data-dir \"" + AppPaths.OverrideDataDir.Replace("\"", "") + "\"" : "");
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
                if (legacy.LogRetentionDays != AppSettings.DefaultLogRetentionDays || legacy.LogMaxTotalMB != AppSettings.DefaultLogMaxTotalMB || legacy.LogDirectory != "") throw new Exception("legacy settings log defaults failed");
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
            if (daemon) return RunDaemonMode();
            // A no-argument launch is also how the existing Startup shortcut starts us.
            // With a complete saved setup and no daemon running, that launch must stay
            // silent instead of showing the settings window at every sign-in. When the
            // daemon is already running, opening the EXE still shows the settings window.
            if (!preview && !settings)
            {
                bool configured = false;
                try { configured = ConfigStore.HasCredentials && ConfigStore.LoadSettings() != null; }
                catch { configured = false; }
                if (configured && !IsDaemonRunning()) return RunDaemonMode();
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
