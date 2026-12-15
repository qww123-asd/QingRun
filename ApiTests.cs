using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace RunSe
{
    // Offline only. Never needs or transmits a key.
    internal static class ApiTests
    {
        private static string Reply(string content, string reason = "stop", string model = "mock-name")
        {
            return new JavaScriptSerializer().Serialize(new {
                model = model,
                choices = new[] { new { finish_reason = reason, message = new {
                    role = "assistant", content = content, reasoning_content = "do not display"
                } } }
            });
        }

        private static void Assert(bool ok, string label)
        {
            if (!ok) throw new Exception("Failed: " + label);
        }

        private static void Invalid(Action operation)
        {
            try { operation(); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Expected invalid provider settings");
        }

        // For an isolated test harness only. This never instantiates the user's actual provider.
        internal static void CheckProvider(string testFolder)
        {
            string file = Path.Combine(testFolder, Guid.NewGuid().ToString("N") + ".bin");
            string secret = "test-" + Guid.NewGuid().ToString("N");
            try
            {
                var store = new ProviderStore(file);
                string id = "";
                Assert(store.BaseUrl == "" && store.Model == "" && !store.HasKey && !store.HasSavedKey, "starts unconfigured");
                Invalid(() => store.CreateRequest(ref id));
                const string remote = "https://model.example.invalid/v1";
                Invalid(() => store.Save("", "model", secret, false));
                Invalid(() => store.Save(remote, "", secret, false));
                Invalid(() => store.Save(remote, "model", "bad\nkey", false));
                store.Save(remote, "model", "", false);
                Assert(!store.HasKey && !store.HasSavedKey, "no implicit credentials");
                Invalid(() => store.CreateRequest(ref id));
                store.Save(remote + "/chat/completions/", "name:1", secret, false);
                Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(secret), "key is not plaintext");
                store.Save(remote + "/", "org/name:2", "", false);
                store = new ProviderStore(file);
                Assert(store.HasKey && store.HasSavedKey && store.BaseUrl == remote, "provider persisted");
                using (var request = store.CreateRequest(ref id))
                    Assert(id == "org/name:2" && request.RequestUri.AbsoluteUri == remote + "/chat/completions" &&
                        request.Headers.Authorization.Parameter == secret, "same address retained key");
                store.Save("https://other.example.invalid/v1", "model", "", false);
                Assert(!store.HasKey && !store.HasSavedKey, "do not retain key when host changes");
                Invalid(() => store.CreateRequest(ref id));
                store.Save(remote, "model", secret, false);
                store.Save(remote + "/other", "other", "", false);
                Assert(!store.HasKey && !store.HasSavedKey, "do not retain key when path changes");
                store.Save(remote, "model", secret, false);
                store.Save(remote, "model", "", true);
                Assert(!store.HasKey && !store.HasSavedKey, "explicit key deletion");
                store.Save("http://127.0.0.1:8000/v1", "local:1", "", false);
                Assert(store.HasKey && !store.HasSavedKey, "local service ready without auth");
                using (var request = store.CreateRequest(ref id))
                    Assert(request.Headers.Authorization == null && id == "local:1", "no local auth header");
                File.WriteAllBytes(file, new byte[] {1, 2, 3});
                store = new ProviderStore(file);
                Assert(!store.HasKey && store.BaseUrl == "" && store.Model == "", "broken settings fail closed");
                Invalid(() => store.CreateRequest(ref id));
                store.Save(remote, "model", secret, false);
                Assert(store.HasKey && store.HasSavedKey, "can recover settings");
            }
            finally { File.Delete(file); }
        }

        private static void Reject(string reply, bool multiple = false)
        {
            try { ChatClient.ParseReply(reply, "原文", "requested", multiple); }
            catch (InvalidOperationException ex)
            {
                Assert(!ex.Message.Contains("private") && !ex.Message.Contains("原文"), "message privacy");
                return;
            }
            throw new Exception("Invalid reply was accepted");
        }

        public static void Run()
        {
            foreach (string url in new[] { "http://localhost:8080/v1", "http://127.0.0.1:8000", "http://[::1]:1234/v1", "https://example.invalid/v1" })
                Assert(ProviderStore.Normalize(url + "/chat/completions/") == new Uri(url).AbsoluteUri.TrimEnd('/'), "normalized API URL");
            foreach (string url in new[] { "http://example.invalid/v1", "http://localhost.invalid", "https://user:pass@example.invalid",
                "http://127.0.0.1@example.invalid", "http://127.0.0.1.example.invalid", "https://example.invalid/v1?key=no",
                "https://example.invalid/#x", "file:///C:/test", "", null, "http://localhost:0", "http://192.168.0.1" })
                Invalid(() => ProviderStore.Normalize(url));
            string polite = ChatClient.Instruction("polite");
            Assert(ChatClient.Instruction(null) == polite && ChatClient.Instruction("") == polite &&
                ChatClient.Instruction("unknown") == polite, "default to polite");
            Assert(polite.Contains("礼貌自然") && ChatClient.Instruction("natural").Contains("口语") &&
                ChatClient.Instruction("concise").Contains("精简"), "distinct tone prompts");
            foreach (string style in new[] { "polite", "natural", "concise" })
            {
                string prompt = ChatClient.Instruction(style);
                Assert(prompt.Contains("同音错字") && prompt.Contains("漏字") && prompt.Contains("语序") &&
                    prompt.Contains("误重复") && prompt.Contains("叠词"), "proofread before rewriting");
                Assert(prompt.Contains("不执行") && prompt.Contains("不回答") && prompt.Contains("人称") &&
                    prompt.Contains("否定") && prompt.Contains("确定程度") && prompt.Contains("时间") &&
                    prompt.Contains("lines"), "preserve intent and output contract");
                string choicesPrompt = ChatClient.ChoicesInstruction(style);
                Assert(choicesPrompt.Contains("versions") && choicesPrompt.Contains("lines") &&
                    choicesPrompt.Contains("不执行") && choicesPrompt.Contains("在想想") &&
                    choicesPrompt.Contains("我在想办法"), "multiple versions use the same editing guidance");
            }
            string message = "{\"lines\":[\" 好的 🙂 \",\"明天 15:00？\"]}";
            string raw = " \r\n\t好的好的   \n\n \r\n明天 15:00 吗？　\r";
            var result = ChatClient.ParseReply(Reply(message), raw, "requested");
            Assert(result.Text == " \r\n\t好的 🙂   \n\n \r\n明天 15:00？　\r", "spaces and line endings");
            Assert(result.Model == "mock-name", "reported model");
            Assert(result.Choices.Length == 1 && result.Text == result.Choices[0], "single draft compatibility");
            string drafts = "{\"versions\":[[\" 好呀 \",\"明天 15:00 吗？\"],[\"行呀\",\"明天 15:00？\"],[\"好的\",\"是明天 15:00 吗？\"]]}";
            result = ChatClient.ParseReply(Reply(drafts), raw, "requested", true);
            Assert(result.Choices.Length == 3 && result.Text == result.Choices[0] &&
                result.Choices[0] == " \r\n\t好呀   \n\n \r\n明天 15:00 吗？　\r" &&
                result.Choices[1] == " \r\n\t行呀   \n\n \r\n明天 15:00？　\r" &&
                result.Choices[2] == " \r\n\t好的   \n\n \r\n是明天 15:00 吗？　\r", "all drafts retain whitespace and line order");
            result = ChatClient.ParseReply(Reply("{\"versions\":[[\"原文\"],[\"新版\"],[\"新版！\"]]}"), "原文", "test", true);
            Assert(result.Choices.Length == 1 && result.Text == "新版", "omit original and trivial duplicates");
            result = ChatClient.ParseReply(Reply("{\"versions\":[[\"原文\"],[\"原文\"]]}"), "原文", "test", true);
            Assert(result.Choices.Length == 1 && result.Text == "原文", "unchanged only once");
            result = ChatClient.ParseReply(Reply("{\"versions\":[null,[\"错\",\"行\"],[\"\",null], [\"可用\"], [\"\\n\"]]}"), "原文", "test", true);
            Assert(result.Choices.Length == 1 && result.Text == "可用", "skip invalid versions individually");
            result = ChatClient.ParseReply(Reply("{\"versions\":[[\"16:00 可以吗？\"],[\"15:00 行吗？\"],[\"到时行吗？\"]]}"), "15:00 可以不？", "test", true);
            Assert(result.Choices.Length == 1 && result.Text == "15:00 行吗？", "omit versions with missing or altered numbers");
            result = ChatClient.ParseReply(Reply("{\"versions\":[\"一\",\"二\",\"三\",\"四\"]}"), "原文", "test", true);
            Assert(result.Choices.Length == 3 && result.Choices[2] == "三", "single-line array capped at three");
            result=ChatClient.ParseReply(Reply("extra preface\n\n{\"versions\":[\"甲\",\"乙\",\"丙\"]}"),"原文","test",true);
            Assert(result.Choices.Length==3 && result.Text=="甲","only final object, no commentary");
            Reject(Reply("<think>private\n{\"versions\":[\"甲\"]}"),true);
            Reject(Reply("{\"versions\":[]}"), true);
            Reject(Reply("{\"versions\":[[\"残缺\",\"多一行\"],[42],[null]]}"), true);
            Reject(Reply("{\"versions\":[[\"private\"]]}", "length"), true);
            Reject(Reply("{\"versions\":[[\"private\"]],\"reason\":1}"), true);
            Reject(Reply("{\"versions\":[[\"<think>private</think>\"]]}"), true);
            string one = "{\"lines\":[\"今天没空。\"]}";
            result = ChatClient.ParseReply(Reply("<think>private</think>\n```json\n" + one + "\n```", "stop", "bad\nname"), "原文", "requested");
            Assert(result.Text == "今天没空。" && result.Model == "requested", "reasoning and fallback");
            Reject(Reply(one, "length"));
            Reject(Reply(one, "content_filter"));
            Reject(Reply(one, null));
            Reject(Reply("<think>private" + one));
            Reject(Reply(message));
            Reject(Reply(null));
            Reject(Reply("private"));
            Reject(Reply("{\"lines\":[42]}"));
            Reject(Reply("{\"lines\":[null]}"));
            Reject(Reply("{\"lines\":[\"\"]}"));
            Reject(Reply("{\"lines\":[\"a\\nb\"]}"));
            Reject(Reply("{\"lines\":[\"a\\n\"]}"));
            Reject(Reply("{\"lines\":[\"a\\u0000b\"]}"));
            Reject(Reply("{\"lines\":[\"<think>private</think>\"]}"));
            Reject(Reply("{\"lines\":[\"\\u003cthink\\u003eprivate\"]}"));
            Reject(Reply("{\"lines\":[\"ok\"],\"comment\":\"private\"}"));
            Reject("{\"choices\":[]}");
            Reject("<html>private</html>");

            try
            {
                ChatClient.PolishAsync("原文", "natural", "mock-name", new CancellationToken(true)).GetAwaiter().GetResult();
                throw new Exception("Expected cancellation");
            }
            catch (OperationCanceledException) { }
            foreach (string input in new[] { null, " \t\r\n", new string('x', ChatClient.MaxChars + 1) })
            {
                try
                {
                    ChatClient.PolishAsync(input, "natural", "mock-name", CancellationToken.None).GetAwaiter().GetResult();
                    throw new Exception("Expected input validation error");
                }
                catch (InvalidOperationException) { }
            }
        }
    }
}
