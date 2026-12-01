using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace InterviewCorgi
{
    public static class BackendSelfTest
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("后端自检失败：" + message);
        }

        public static string Run()
        {
            string path = Path.Combine(Path.GetTempPath(), "InterviewCorgi-selftest-" + Guid.NewGuid().ToString("N"));
            string secret = "test-secret-" + Guid.NewGuid().ToString("N");
            try
            {
                AppStore store = new AppStore(path);
                store.Settings.Answer.ApiKey = secret;
                store.Settings.Answer.Model = "test-model";
                store.Settings.Answer.BaseUrl = "http://127.0.0.1/v1";
                store.Settings.Materials = "隔离测试材料";
                store.SaveSettings();
                string persisted = File.ReadAllText(Path.Combine(path, "settings.json"));
                Check(!persisted.Contains(secret) && persisted.Contains("dpapi:"), "密钥必须加密保存");
                Check(store.Settings.Answer.ApiKey == secret, "保存不能修改内存中的密钥");
                AppStore reloaded = new AppStore(path);
                Check(reloaded.Settings.Answer.ApiKey == secret, "密钥解密和重新加载");
                Check(reloaded.Settings.Materials == "隔离测试材料", "中文设置持久化");
                InterviewSession session = new InterviewSession { Name = "重命名后的面试", EndedAt = "2026-01-01 10:00:00" };
                session.Records.Add(new QaRecord { Question = "问题", Answer = "答案", Status = "完成" });
                reloaded.Sessions.Add(session);
                reloaded.Practice.Add(new QaRecord { Question = "截图题", Status = "失败", Answer = "测试错误" });
                reloaded.SaveRecords();
                AppStore records = new AppStore(path);
                Check(records.Sessions.Count == 1 && records.Sessions[0].Name == "重命名后的面试", "面试重命名持久化");
                Check(records.Sessions[0].Records[0].Answer == "答案" && records.Practice[0].Status == "失败", "问答和失败记录持久化");
                reloaded.SaveSettings();
                File.WriteAllText(Path.Combine(path, "settings.json"), "{invalid");
                AppStore recovered = new AppStore(path);
                Check(recovered.Settings.Answer.ApiKey == secret && !string.IsNullOrEmpty(recovered.LoadWarning), "损坏设置备份恢复");
                Check(Directory.GetFiles(path, "*.corrupt-*").Length == 1, "保留损坏原文件");
                Check(AiClient.NormalizeEndpoint("https://example.com", "chat/completions") == "https://example.com/v1/chat/completions", "根地址规范化");
                Check(AiClient.NormalizeEndpoint("https://example.com/v1/", "chat/completions") == "https://example.com/v1/chat/completions", "v1 不重复");
                Check(AiClient.NormalizeEndpoint("https://example.com/compatible-mode/v1/chat/completions", "audio/transcriptions") == "https://example.com/compatible-mode/v1/audio/transcriptions", "完整接口路径转换");
                Check(RealtimeSpeech.SpeechAddress("https://dashscope.aliyuncs.com/compatible-mode/v1").AbsoluteUri == "wss://dashscope.aliyuncs.com/api-ws/v1/inference", "实时语音地址");
                byte[] wav = AiClient.CreateWav(new byte[32000]);
                Check(wav.Length == 32044 && Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && BitConverter.ToInt32(wav, 24) == 16000, "WAV 音频封装");
                RunNetworkTests().GetAwaiter().GetResult();
                return "后端通过：密钥加密与恢复、中文配置、重命名与记录、损坏文件恢复、接口地址、WAV、SSE 流式/普通 JSON/错误脱敏/语音上传。";
            }
            finally
            {
                string full = Path.GetFullPath(path);
                string root = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(full).StartsWith("InterviewCorgi-selftest-", StringComparison.Ordinal) && Directory.Exists(full)) Directory.Delete(full, true);
            }
        }

        private static async Task RunNetworkTests()
        {
            using (MockServer server = new MockServer("text/event-stream", "data: {\"choices\":[{\"delta\":{\"content\":\"你好\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"世界\"}}]}\n\ndata: [DONE]\n\n", 200))
            {
                StringBuilder received = new StringBuilder();
                string answer = await AiClient.AnswerAsync(Config(server.Address), "规则", "问题", null, delegate(string delta) { received.Append(delta); }, CancellationToken.None);
                Check(answer == "你好世界" && received.ToString() == answer, "SSE 中文增量结果");
                await server.Done;
                Check(server.Request.Contains("/v1/chat/completions") && server.Request.Contains("test-model"), "请求路径和模型参数");
            }
            using (MockServer server = new MockServer("application/json", "{\"choices\":[{\"message\":{\"content\":\"普通答案\"}}]}", 200))
            {
                string answer = await AiClient.AnswerAsync(Config(server.Address), "规则", "问题", new List<byte[]> { new byte[] { 1, 2, 3 } }, null, CancellationToken.None);
                Check(answer == "普通答案", "普通 JSON 回答兼容");
                await server.Done;
                Check(server.Request.Contains("data:image/png;base64,AQID"), "多模态图片发送");
            }
            using (MockServer server = new MockServer("application/json", "{\"error\":{\"message\":\"bad mock-key-private\"}}", 401))
            {
                bool failed = false;
                try { await AiClient.AnswerAsync(Config(server.Address), "", "test", null, null, CancellationToken.None); }
                catch (InvalidOperationException ex) { failed = ex.Message.Contains("401") && !ex.Message.Contains("mock-key-private"); }
                Check(failed, "HTTP 错误包含状态但隐藏密钥");
                await server.Done;
            }
            using (MockServer server = new MockServer("application/json", "{\"text\":\"识别测试\"}", 200))
            {
                string text = await AiClient.TranscribeAsync(Config(server.Address), new byte[3200], CancellationToken.None);
                Check(text == "识别测试", "语音转写结果");
                await server.Done;
                Check(server.Request.Contains("/v1/audio/transcriptions") && server.Request.Contains("RIFF") && server.Request.Contains("system-audio.wav"), "音频表单上传");
            }
        }

        private static ModelConfig Config(string address) { return new ModelConfig { BaseUrl = address, Model = "test-model", ApiKey = "mock-key-private" }; }

        private sealed class MockServer : IDisposable
        {
            private readonly TcpListener listener;
            public string Address;
            public string Request;
            public Task Done;
            public MockServer(string contentType, string body, int status)
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Address = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                Done = Task.Run(async delegate
                {
                    using (TcpClient client = await listener.AcceptTcpClientAsync())
                    using (NetworkStream stream = client.GetStream())
                    {
                        client.ReceiveTimeout = 10000;
                        MemoryStream input = new MemoryStream();
                        byte[] buffer = new byte[8192];
                        int headerEnd = -1;
                        int contentLength = 0;
                        while (true)
                        {
                            int read = await stream.ReadAsync(buffer, 0, buffer.Length);
                            if (read == 0) break;
                            input.Write(buffer, 0, read);
                            string current = Encoding.UTF8.GetString(input.ToArray());
                            if (headerEnd < 0)
                            {
                                int split = current.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                                if (split >= 0)
                                {
                                    headerEnd = Encoding.UTF8.GetByteCount(current.Substring(0, split + 4));
                                    foreach (string line in current.Substring(0, split).Split(new string[] { "\r\n" }, StringSplitOptions.None))
                                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) contentLength = int.Parse(line.Substring(15).Trim());
                                    if (current.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        byte[] interim = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                                        await stream.WriteAsync(interim, 0, interim.Length);
                                    }
                                }
                            }
                            if (headerEnd >= 0 && input.Length >= headerEnd + contentLength) { Request = current; break; }
                        }
                        byte[] bytes = Encoding.UTF8.GetBytes(body);
                        byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + (status == 200 ? " OK" : " Unauthorized") + "\r\nContent-Type: " + contentType + "; charset=utf-8\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(header, 0, header.Length);
                        await stream.WriteAsync(bytes, 0, bytes.Length);
                    }
                });
            }
            public void Dispose() { listener.Stop(); }
        }
    }
}
