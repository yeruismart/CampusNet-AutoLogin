// CampusNetAutoLogin — 成都信息工程大学校园网自动认证守护
// Windows logon helper for the Ruijie ePortal + CAS username/password flow.
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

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

    internal static class Program
    {
        private const string AppVersion = "1.0.0";
        private const string Portal = PortalSession.Portal;
        private const string ConnectivityUrl = "http://www.msftconnecttest.com/connecttest.txt";
        private const string ConnectivityText = "Microsoft Connect Test";
        private const string FlowKey = "portal_auth";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly string BaseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        private static readonly string CredPath = Path.Combine(BaseDir, "credentials.dat");
        private static readonly string LogPath = Path.Combine(BaseDir, "campusnet.log");
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static void Log(string message)
        {
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 2 * 1024 * 1024)
                {
                    string old = LogPath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogPath, old);
                }
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + "\r\n",
                    Utf8NoBom);
            }
            catch { }
        }

        private static bool IsInternetAvailable()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(ConnectivityUrl);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.Proxy = null;
                req.UserAgent = "CampusNetAutoLogin/1.0";
                req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode != 200) return false;
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd().IndexOf(ConnectivityText, StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        private static bool LoadCredentials(out string username, out string password)
        {
            username = ""; password = "";
            try
            {
                byte[] enc = File.ReadAllBytes(CredPath);
                byte[] raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                string text = Encoding.UTF8.GetString(raw);
                Array.Clear(raw, 0, raw.Length);
                var d = Json.Deserialize<Dictionary<string, object>>(text);
                username = Convert.ToString(d["username"]);
                password = Convert.ToString(d["password"]);
                return !string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password);
            }
            catch
            {
                return false;
            }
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

        private static string UrlDecode(string s)
        {
            return Uri.UnescapeDataString(s.Replace('+', ' '));
        }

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

        private static bool TryLoginOnce(bool probeOnly = false)
        {
            string username = "";
            string password = "";
            try
            {
                if (!LoadCredentials(out username, out password))
                {
                    Log("login skipped: credentials.dat missing or unreadable (run Install.ps1 to configure)");
                    return false;
                }
                string localIp = GetLocalPortalIp();
                if (string.IsNullOrEmpty(localIp))
                {
                    Log("login failed: no usable local IPv4 address");
                    return false;
                }
                using (var ps = new PortalSession())
                {
                    string indexUrl = Portal + "/eportal/index.jsp?wlanuserip=" + Uri.EscapeDataString(localIp);
                    HttpResult index = ps.Get(indexUrl, null);
                    if (index.Status != 302 || string.IsNullOrEmpty(index.Location))
                    {
                        Log("login: eportal index unexpected HTTP " + index.Status);
                        return false;
                    }
                    var mainUri = new Uri(new Uri(Portal), index.Location);
                    ps.SessionId = QueryValue(mainUri, "sessionId");
                    ps.UserIp = QueryValue(mainUri, "userIp");
                    ps.NasIp = QueryValue(mainUri, "nasIp");
                    ps.CustomPageId = QueryValue(mainUri, "customPageId");
                    if (string.IsNullOrEmpty(ps.SessionId) || string.IsNullOrEmpty(ps.UserIp) || string.IsNullOrEmpty(ps.NasIp) || string.IsNullOrEmpty(ps.CustomPageId))
                    {
                        Log("login: portal session parameters missing");
                        return false;
                    }

                    HttpResult main = ps.Get(mainUri.AbsoluteUri, indexUrl);
                    if (main.Status != 200) Log("login: portal main HTTP " + main.Status);

                    string payload = Json.Serialize(new Dictionary<string, object> { { "sessionId", ps.SessionId }, { "flowKey", FlowKey } });
                    HttpResult node = ps.PostJson("/eportal/workFlow/getCurrentNode", payload, mainUri.AbsoluteUri);
                    if (node.Status != 200) { Log("login: getCurrentNode HTTP " + node.Status); return false; }
                    Dictionary<string, object> nodeJson = ParseJson(node.Body);
                    if (Convert.ToInt32(nodeJson["code"]) != 200) { Log("login: getCurrentNode code " + Convert.ToString(nodeJson["code"])); return false; }
                    Dictionary<string, object> nodeData = AsDict(nodeJson["data"]);
                    string nodePath = nodeData != null && nodeData.ContainsKey("currentNodePath") ? Convert.ToString(nodeData["currentNodePath"]) : "";
                    if (!string.Equals(nodePath, "authenticate", StringComparison.OrdinalIgnoreCase))
                    {
                        Log("login: expected authenticate node but got '" + nodePath + "'");
                        return false;
                    }

                    string casUrl = Portal + "/cas-sso/login?flowSessionId=" + Uri.EscapeDataString(ps.SessionId)
                        + "&customPageId=" + Uri.EscapeDataString(ps.CustomPageId)
                        + "&preview=false&appType=normal&language=zh-CN&timer=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)
                        + "&nasIp=" + Uri.EscapeDataString(ps.NasIp)
                        + "&userIp=" + Uri.EscapeDataString(ps.UserIp)
                        + "&accept-language=zh-CN";
                    HttpResult cas = ps.Get(casUrl, mainUri.AbsoluteUri);
                    if (cas.Status != 200) { Log("login: CAS page HTTP " + cas.Status); return false; }
                    string croypto = FindById(cas.Body, "login-croypto");
                    string flowkey = FindById(cas.Body, "login-page-flowkey");
                    string captchaUrl = FindById(cas.Body, "captcha-url");
                    if (string.IsNullOrEmpty(croypto) || string.IsNullOrEmpty(flowkey))
                    {
                        Log("login: CAS page missing login fields" + (ExtractError(cas.Body).Length > 0 ? " (" + ExtractError(cas.Body) + ")" : ""));
                        return false;
                    }
                    if (!string.IsNullOrEmpty(captchaUrl))
                    {
                        Log("login paused: CAS page is requesting a captcha");
                        return false;
                    }

                    string encPassword = AesEncrypt(password, croypto);
                    string encCaptcha = AesEncrypt("{}", croypto);
                    StringBuilder form = new StringBuilder();
                    AddForm(form, "username", username);
                    AddForm(form, "password", encPassword);
                    AddForm(form, "captcha_payload", encCaptcha);
                    AddForm(form, "croypto", croypto);
                    AddForm(form, "type", "UsernamePassword");
                    AddForm(form, "_eventId", "submit");
                    AddForm(form, "geolocation", "");
                    AddForm(form, "execution", flowkey);
                    AddForm(form, "captcha_code", "");
                    HttpResult login = ps.PostForm(casUrl, form.ToString(), casUrl);
                    if (login.Status != 302 || string.IsNullOrEmpty(login.Location) || login.Location.IndexOf("ticket=", StringComparison.Ordinal) < 0)
                    {
                        string em = ExtractError(login.Body);
                        Log("login: CAS POST unexpected HTTP " + login.Status + (em.Length > 0 ? " (" + em + ")" : ""));
                        return false;
                    }

                    string ticketUrl = login.Location.StartsWith("/") ? Portal + login.Location : login.Location;
                    HttpResult ticket = ps.Get(ticketUrl, casUrl);
                    if (ticket.Status != 200) { Log("login: auth-success page HTTP " + ticket.Status); return false; }

                    HttpResult node2 = ps.PostJson("/eportal/workFlow/getCurrentNode", payload, ticketUrl);
                    if (node2.Status != 200) { Log("login: post-CAS getCurrentNode HTTP " + node2.Status); return false; }
                    Dictionary<string, object> node2Json = ParseJson(node2.Body);
                    if (Convert.ToInt32(node2Json["code"]) != 200) { Log("login: post-CAS getCurrentNode code " + Convert.ToString(node2Json["code"])); return false; }
                    Dictionary<string, object> node2Data = AsDict(node2Json["data"]);
                    string node2Path = node2Data != null && node2Data.ContainsKey("currentNodePath") ? Convert.ToString(node2Data["currentNodePath"]) : "";
                    if (!string.Equals(node2Path, "serviceSelection", StringComparison.OrdinalIgnoreCase))
                    {
                        Log("login: expected serviceSelection node but got '" + node2Path + "'");
                        return false;
                    }
                    Thread.Sleep(200);
                    if (probeOnly) Log("probe: node2=serviceSelection");

                    string sidPayload = Json.Serialize(new Dictionary<string, object> { { "sessionId", ps.SessionId } });
                    HttpResult services = ps.PostJson("/eportal/network/serviceSelection", sidPayload, mainUri.AbsoluteUri);
                    if (services.Status != 200) { Log("login: serviceSelection HTTP " + services.Status); return false; }
                    Dictionary<string, object> servicesJson = ParseJson(services.Body);
                    if (Convert.ToInt32(servicesJson["code"]) != 200) { Log("login: serviceSelection code " + Convert.ToString(servicesJson["code"])); return false; }
                    object rawData = servicesJson["data"];
                    var arr = rawData as System.Collections.IEnumerable;
                    if (arr == null)
                    {
                        Log("login: serviceSelection data unexpected type " + (rawData == null ? "null" : rawData.GetType().FullName));
                        return false;
                    }
                    string service = null;
                    int optionCount = 0;
                    foreach (object item in arr)
                    {
                        optionCount++;
                        var d = AsDict(item);
                        if (d == null) continue;
                        string k = Convert.ToString(d["key"]);
                        string v = Convert.ToString(d["value"]);
                        if (string.Equals(v, "ctcc", StringComparison.OrdinalIgnoreCase) || k.Contains("电信")) { service = v; break; }
                    }
                    if (string.IsNullOrEmpty(service)) { Log("login: telecom (ctcc) option not offered (optionCount=" + optionCount.ToString(CultureInfo.InvariantCulture) + ")"); return false; }
                    if (probeOnly)
                    {
                        Log("probe: telecom option available; stopping before serviceLogin");
                        return false;
                    }
                    string slPayload = Json.Serialize(new Dictionary<string, object> { { "sessionId", ps.SessionId }, { "service", service } });
                    HttpResult sl = ps.PostJson("/eportal/network/serviceLogin", slPayload, mainUri.AbsoluteUri);
                    if (sl.Status != 200) { Log("login: serviceLogin HTTP " + sl.Status); return false; }
                    Dictionary<string, object> slJson = ParseJson(sl.Body);
                    if (Convert.ToInt32(slJson["code"]) != 200) { Log("login: serviceLogin code " + Convert.ToString(slJson["code"])); return false; }
                    Dictionary<string, object> slData = AsDict(slJson["data"]);
                    string authResult = slData != null && slData.ContainsKey("authResult") ? Convert.ToString(slData["authResult"]) : "";
                    if (!string.Equals(authResult, "success", StringComparison.OrdinalIgnoreCase))
                    {
                        string am = slData != null && slData.ContainsKey("authMessage") ? Convert.ToString(slData["authMessage"]) : "";
                        Log("login: serviceLogin did not succeed: " + authResult + (string.IsNullOrEmpty(am) ? "" : " / " + am));
                        return false;
                    }

                    for (int i = 0; i < 5; i++)
                    {
                        if (IsInternetAvailable())
                        {
                            Log("login success: CAS + telecom (ctcc) + internet verified");
                            return true;
                        }
                        Thread.Sleep(1000);
                    }
                    Log("login: serviceLogin returned success but internet is not verified yet");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log("login exception: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private static void Run()
        {
            Log("startup: pid=" + Process.GetCurrentProcess().Id + " version=" + AppVersion);
            bool knownOnline = false;
            bool first = true;
            int backoffSeconds = 10;
            int onlineChecks = 0;
            while (true)
            {
                try
                {
                    bool internet = IsInternetAvailable();
                    if (!internet)
                    {
                        Thread.Sleep(2000);
                        internet = IsInternetAvailable();
                    }
                    if (internet)
                    {
                        if (!knownOnline) Log(first ? "startup: internet already online" : "state: internet online");
                        knownOnline = true;
                        first = false;
                        backoffSeconds = 10;
                        onlineChecks++;
                        if (onlineChecks >= 60) { Log("heartbeat: internet online"); onlineChecks = 0; }
                        Thread.Sleep(30000);
                        continue;
                    }

                    if (!NetworkInterface.GetIsNetworkAvailable())
                    {
                        if (knownOnline || first) Log("network interface unavailable; waiting");
                        knownOnline = false;
                        first = false;
                        onlineChecks = 0;
                        Thread.Sleep(10000);
                        continue;
                    }

                    if (knownOnline) Log("offline detected: trying automatic login");
                    else if (first) Log("startup: internet offline, trying automatic login");
                    knownOnline = false;
                    first = false;
                    onlineChecks = 0;
                    bool ok = TryLoginOnce();
                    if (ok)
                    {
                        knownOnline = true;
                        backoffSeconds = 10;
                        Thread.Sleep(30000);
                    }
                    else
                    {
                        Log("retry in " + backoffSeconds.ToString(CultureInfo.InvariantCulture) + "s");
                        Thread.Sleep(backoffSeconds * 1000);
                        backoffSeconds = Math.Min(backoffSeconds * 2, 300);
                    }
                }
                catch (Exception ex)
                {
                    Log("main loop exception: " + ex.GetType().Name + ": " + ex.Message);
                    Thread.Sleep(15000);
                }
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\CampusNetAutoLogin", out createdNew))
            {
                if (!createdNew) return 0;
                try
                {
                    ServicePointManager.Expect100Continue = false;
                    if (args.Length > 0 && args[0] == "--probe")
                    {
                        Log("probe: online login workflow check, no serviceLogin");
                        TryLoginOnce(true);
                        Log("probe: finished");
                        return 0;
                    }
                    Run();
                }
                catch (Exception ex)
                {
                    Log("fatal: " + ex.GetType().Name + ": " + ex.Message);
                    return 1;
                }
            }
            return 0;
        }
    }
}
