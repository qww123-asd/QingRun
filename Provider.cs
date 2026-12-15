using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RunSe
{
    internal static class Provider
    {
        static Provider() { }

        private static readonly ProviderStore Current = new ProviderStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QingRun", "provider.bin"));

        internal static string BaseUrl { get { return Current.BaseUrl; } }
        internal static string Model { get { return Current.Model; } }
        internal static bool HasKey { get { return Current.HasKey; } }
        internal static bool HasSavedKey { get { return Current.HasSavedKey; } }

        internal static void Save(string baseUrl, string model, string newKey, bool clearKey)
        {
            Current.Save(baseUrl, model, newKey, clearKey);
        }

        internal static HttpRequestMessage CreateRequest(ref string requestedModel)
        {
            return Current.CreateRequest(ref requestedModel);
        }
    }

    // An endpoint, its model and its credential are loaded and committed as one unit.
    internal sealed class ProviderStore
    {
        private const string Suffix = "/chat/completions";
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("QingRun.Provider.v1");
        private readonly string file;
        private readonly object gate = new object();
        private bool unreadable;
        private string url = "", model = "", saved = "";

        internal ProviderStore(string path)
        {
            file = path;
            try
            {
                byte[] cipher = File.ReadAllBytes(file);
                byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                try
                {
                    string[] data = new UTF8Encoding(false, true).GetString(plain).Split('\n');
                    // Only restore an address explicitly chosen by the user.
                    if (data.Length != 4 || data[0] != "1") return;
                    if (data[1] != Normalize(data[1]) || data[2] != CheckModel(data[2]) ||
                        data[3] != CheckKey(data[3])) throw new FormatException();
                    url = data[1];
                    model = data[2];
                    saved = data[3];
                }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            // Never silently send a draft to a fallback service after a decryption or I/O error.
            catch (Exception) { unreadable = true; }
        }

        internal string BaseUrl { get { lock (gate) return url; } }
        internal string Model { get { lock (gate) return model; } }
        internal bool HasSavedKey { get { lock (gate) return saved.Length > 0; } }
        internal bool HasKey
        {
            get
            {
                lock (gate)
                {
                    return !unreadable && url.Length > 0 && model.Length > 0 &&
                        (saved.Length > 0 || IsLocal(new Uri(url)));
                }
            }
        }

        internal static bool IsLocal(Uri uri)
        {
            if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress ip;
            return IPAddress.TryParse(uri.Host.Trim('[', ']'), out ip) && IPAddress.IsLoopback(ip);
        }

        internal static string Normalize(string input)
        {
            string raw = (input ?? "").Trim().TrimEnd('/');
            Uri uri;
            if (raw.Length > 2048 || Regex.IsMatch(raw, @"[\s\\?#@]") ||
                !Uri.TryCreate(raw, UriKind.Absolute, out uri) || !uri.IsWellFormedOriginalString() ||
                uri.Host.Length == 0 || uri.UserInfo.Length != 0 || uri.Port == 0 ||
                (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && IsLocal(uri))))
                throw new InvalidOperationException("请输入 HTTPS 接口地址，不含账号、查询参数或片段。本机回环地址可以使用 HTTP。");
            string result = uri.AbsoluteUri.TrimEnd('/');
            if (result.EndsWith(Suffix, StringComparison.Ordinal))
                result = result.Substring(0, result.Length - Suffix.Length).TrimEnd('/');
            return result;
        }

        private static string CheckModel(string input)
        {
            string id = (input ?? "").Trim();
            if (id.Length == 0 || id.Length > 256 || Regex.IsMatch(id, @"[\p{Cc}\p{Zl}\p{Zp}]"))
                throw new InvalidOperationException("请填写有效的模型名称，最多 256 个字符。");
            return id;
        }

        private static string CheckKey(string input)
        {
            string key = (input ?? "").Trim();
            if (key.Length > 8192 || Regex.IsMatch(key, @"[^!-~]"))
                throw new InvalidOperationException("密钥中含有空格、换行或无效字符，请重新填写。");
            return key;
        }

        internal void Save(string baseUrl, string model, string newKey, bool clearKey)
        {
            string nextUrl = Normalize(baseUrl);
            string nextModel = CheckModel(model);
            string key = CheckKey(newKey);
            lock (gate)
            {
                if (clearKey && key.Length != 0)
                    throw new InvalidOperationException("请取消清除密钥后再填写新密钥。");
                if (!clearKey && key.Length == 0 && nextUrl == url)
                    key = saved;
                string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    byte[] plain = Encoding.UTF8.GetBytes(String.Join("\n", "1", nextUrl, nextModel, key));
                    byte[] cipher;
                    try { cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser); }
                    finally { Array.Clear(plain, 0, plain.Length); }
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(temp, cipher);
                    if (File.Exists(file)) File.Replace(temp, file, null);
                    else File.Move(temp, file);
                }
                catch (Exception)
                {
                    try { File.Delete(temp); } catch { }
                    throw new InvalidOperationException("未能加密或保存接口设置，请检查当前 Windows 用户的本地应用数据目录。");
                }
                unreadable = false;
                url = nextUrl;
                this.model = nextModel;
                saved = key;
            }
        }

        internal HttpRequestMessage CreateRequest(ref string requestedModel)
        {
            lock (gate)
            {
                if (unreadable) throw new InvalidOperationException("无法读取已加密的接口设置，请重新设置后再试。");
                if (url.Length == 0 || model.Length == 0) throw new InvalidOperationException("请先填写接口地址和模型名称。");
                Uri endpoint = new Uri(url + Suffix);
                if (saved.Length == 0 && !IsLocal(endpoint)) throw new InvalidOperationException("请先填写接口密钥。");
                requestedModel = model;
                var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                if (saved.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", saved);
                return request;
            }
        }
    }
}
