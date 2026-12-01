using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace InterviewCorgi
{
    public static class AiClient
    {
        private static readonly HttpClient Http = CreateHttpClient();
        private static HttpClient CreateHttpClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 16;
            HttpClient client = new HttpClient();
            client.Timeout = Timeout.InfiniteTimeSpan;
            return client;
        }

        internal static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024, RecursionLimit = 80 }; }
        internal static Dictionary<string, object> Dict(object value) { return value as Dictionary<string, object> ?? new Dictionary<string, object>(); }
        internal static object Get(object obj, string key) { object result; return Dict(obj).TryGetValue(key, out result) ? result : null; }
        internal static string Str(object value) { return value == null ? "" : Convert.ToString(value); }
        internal static bool Bool(object value) { return value is bool && (bool)value; }

        public static string NormalizeEndpoint(string address, string route)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
                throw new ArgumentException("请填写有效的 HTTP(S) 接口地址。");
            if (!string.IsNullOrEmpty(uri.UserInfo)) throw new ArgumentException("接口地址不能包含账号密码，请使用 API Key 字段。");
            UriBuilder builder = new UriBuilder(uri);
            string path = builder.Path.TrimEnd('/');
            string target = "/" + route.Trim('/');
            string[] known = { "/chat/completions", "/audio/transcriptions", "/responses" };
            foreach (string suffix in known)
                if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { path = path.Substring(0, path.Length - suffix.Length); break; }
            if (string.IsNullOrEmpty(path)) path = "/v1";
            builder.Path = path + target;
            builder.Fragment = "";
            return builder.Uri.AbsoluteUri;
        }

        public static void Validate(ModelConfig config)
        {
            if (config == null || string.IsNullOrWhiteSpace(config.BaseUrl)) throw new ArgumentException("请先配置接口地址。");
            if (string.IsNullOrWhiteSpace(config.Model)) throw new ArgumentException("请先配置模型名称。");
            if (string.IsNullOrWhiteSpace(config.ApiKey)) throw new ArgumentException("请先配置 API Key。");
        }

        internal static string SafeError(string text, string key)
        {
            string result = text ?? "未知错误";
            if (!string.IsNullOrEmpty(key)) result = result.Replace(key, "[已隐藏密钥]");
            result = Regex.Replace(result, @"(?i)Bearer\s+[^\s\""<>]+", "Bearer [已隐藏]");
            result = Regex.Replace(result, @"(?i)sk-[a-z0-9_-]{8,}", "[已隐藏密钥]");
            return result.Length > 1200 ? result.Substring(0, 1200) + "…" : result;
        }

        private static async Task EnsureSuccess(HttpResponseMessage response, string key)
        {
            if (response.IsSuccessStatusCode) return;
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            throw new InvalidOperationException("模型请求失败（HTTP " + (int)response.StatusCode + "）：" + SafeError(body, key));
        }

        internal static bool SupportsThinking(ModelConfig config)
        {
            Uri uri;
            string model=(config.Model??"").ToLowerInvariant();
            return Uri.TryCreate(config.BaseUrl,UriKind.Absolute,out uri) &&
                (uri.Host=="dashscope.aliyuncs.com" || uri.Host.EndsWith(".aliyuncs.com",StringComparison.OrdinalIgnoreCase)) &&
                (model.StartsWith("qwen3.5-") || model.StartsWith("qwen3.6-") || model.StartsWith("qwen3.7-") || model.StartsWith("qwen3.8-") || model=="qwen3-vl-plus" || model=="qwen3-vl-flash" || model.StartsWith("qwen4-max"));
        }
        internal static Dictionary<string,object> BuildAnswerPayload(ModelConfig config,string system,object content,bool? thinking)
        {
            var payload=new Dictionary<string,object> {
                {"model",config.Model.Trim()}, {"stream",true},
                {"messages",new object[]{new{role="system",content=system??""},new{role="user",content=content}}}
            };
            if(thinking.HasValue)
            {
                if(SupportsThinking(config)) payload["enable_thinking"]=thinking.Value;
                else if(thinking.Value) throw new InvalidOperationException("当前图片模型或接口尚未支持切换思考模式。可使用阿里云 Qwen3.5–3.8 / Qwen3-VL 等支持 enable_thinking 的模型，或关闭本次思考模式后重试。");
            }
            return payload;
        }
        public static async Task<string> AnswerAsync(ModelConfig config, string system, string question, List<byte[]> images, Action<string> onDelta, CancellationToken token, bool? thinking = null)
        {
            Validate(config);
            object content = question ?? "";
            if (images != null && images.Count > 0)
            {
                List<object> parts = new List<object>();
                parts.Add(new { type = "text", text = question ?? "请识别图片中的题目并作答。" });
                foreach (byte[] image in images)
                {
                    if (image == null || image.Length == 0) continue;
                    parts.Add(new { type = "image_url", image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(image) } });
                }
                content = parts;
            }
            object payload = BuildAnswerPayload(config,system,content,thinking);
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, NormalizeEndpoint(config.BaseUrl, "chat/completions")))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey.Trim());
                request.Content = new StringContent(Json().Serialize(payload), Encoding.UTF8, "application/json");
                try
                {
                    using (HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        using(timeout.Token.Register(delegate{response.Dispose();}))
                            await EnsureSuccess(response, config.ApiKey).ConfigureAwait(false);
                        string media = response.Content.Headers.ContentType == null ? "" : response.Content.Headers.ContentType.MediaType;
                        if (media.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            using (timeout.Token.Register(delegate { response.Dispose(); }))
                            {
                                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                                string answer = ExtractAnswer(Json().DeserializeObject(body), false);
                                if (string.IsNullOrWhiteSpace(answer)) throw new InvalidOperationException("模型返回了空答案，请检查所选模型是否支持此接口和输入类型。");
                                if (onDelta != null) onDelta(answer);
                                return answer;
                            }
                        }
                        StringBuilder output = new StringBuilder();
                        using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                        using (timeout.Token.Register(delegate { stream.Dispose(); }))
                        {
                            StringBuilder eventData = new StringBuilder();
                            bool finished = false;
                            while (!finished)
                            {
                                timeout.Token.ThrowIfCancellationRequested();
                                string line = await reader.ReadLineAsync().ConfigureAwait(false);
                                if (line == null)
                                {
                                    if (eventData.Length > 0) ProcessEvent(eventData.ToString(), output, onDelta);
                                    break;
                                }
                                if (line.Length == 0)
                                {
                                    if (eventData.Length > 0)
                                    {
                                        finished = ProcessEvent(eventData.ToString(), output, onDelta);
                                        eventData.Clear();
                                    }
                                }
                                else if (line.StartsWith("data:", StringComparison.Ordinal))
                                {
                                    if (eventData.Length > 0) eventData.Append('\n');
                                    eventData.Append(line.Substring(5).TrimStart());
                                    if (eventData.Length > 4 * 1024 * 1024) throw new InvalidOperationException("模型流事件过大，已停止接收。");
                                }
                            }
                        }
                        if (output.Length == 0) throw new InvalidOperationException("模型没有返回可显示的答案。请检查模型、图片能力和接口协议。");
                        return output.ToString();
                    }
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                    if (timeout.IsCancellationRequested) throw new TimeoutException("模型请求超过 3 分钟，已停止。可更换模型或缩短输入后重试。");
                    if (ex is ArgumentException || ex is InvalidOperationException || ex is HttpRequestException || ex is IOException)
                        throw new InvalidOperationException(SafeError(ex.Message, config.ApiKey), ex);
                    throw;
                }
            }
        }

        private static bool ProcessEvent(string data, StringBuilder output, Action<string> onDelta)
        {
            if (data.Trim() == "[DONE]") return true;
            object obj = Json().DeserializeObject(data);
            object error = Get(obj, "error");
            if (error != null) throw new InvalidOperationException("模型返回错误：" + Str(Get(error, "message")));
            string delta = ExtractAnswer(obj, true);
            if (!string.IsNullOrEmpty(delta))
            {
                output.Append(delta);
                if (output.Length > 2 * 1024 * 1024) throw new InvalidOperationException("答案过长，已停止生成。");
                if (onDelta != null) onDelta(delta);
            }
            return false;
        }

        private static string ExtractAnswer(object root, bool streaming)
        {
            IList choices = Get(root, "choices") as IList;
            if (choices == null || choices.Count == 0) return "";
            object part = Get(choices[0], streaming ? "delta" : "message");
            object content = Get(part, "content");
            if (content is string) return (string)content;
            IList pieces = content as IList;
            if (pieces != null)
            {
                StringBuilder text = new StringBuilder();
                foreach (object piece in pieces) text.Append(Str(Get(piece, "text")));
                return text.ToString();
            }
            return Str(Get(choices[0], "text"));
        }

        public static byte[] CreateWav(byte[] pcm)
        {
            if (pcm == null || pcm.Length == 0 || pcm.Length % 2 != 0) throw new ArgumentException("音频必须为非空的 16 位单声道 PCM。");
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + pcm.Length);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(16000); writer.Write(32000);
                writer.Write((short)2); writer.Write((short)16); writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(pcm.Length); writer.Write(pcm); writer.Flush();
                return stream.ToArray();
            }
        }

        public static async Task<string> TranscribeAsync(ModelConfig config, byte[] pcm16Mono16k, CancellationToken token)
        {
            Validate(config);
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, NormalizeEndpoint(config.BaseUrl, "audio/transcriptions")))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(90));
                MultipartFormDataContent form = new MultipartFormDataContent();
                form.Add(new StringContent(config.Model.Trim()), "model");
                form.Add(new StringContent("json"), "response_format");
                ByteArrayContent file = new ByteArrayContent(CreateWav(pcm16Mono16k));
                file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                form.Add(file, "file", "system-audio.wav");
                request.Content = form;
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey.Trim());
                try
                {
                    using (HttpResponseMessage response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false))
                    {
                        await EnsureSuccess(response, config.ApiKey).ConfigureAwait(false);
                        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return Str(Get(Json().DeserializeObject(body), "text")).Trim();
                    }
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                    if (timeout.IsCancellationRequested) throw new TimeoutException("语音识别请求超时，请检查网络或语音模型。");
                    throw new InvalidOperationException(SafeError(ex.Message, config.ApiKey), ex);
                }
            }
        }
    }

    public sealed class RealtimeSpeech : IDisposable
    {
        private ClientWebSocket socket;
        private CancellationTokenSource lifetime;
        private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim available = new SemaphoreSlim(0);
        private readonly Queue<byte[]> audio = new Queue<byte[]>();
        private int queuedBytes;
        private Task receiveTask;
        private Task pumpTask;
        private TaskCompletionSource<bool> ready;
        private TaskCompletionSource<bool> finished;
        private Action<string, bool> onText;
        private Action<string> onError;
        private string taskId;
        private string key;
        private volatile bool stopping;
        private int faulted;
        public string Hotwords = "";
        public double SilenceSeconds = 0.7;

        public async Task StartAsync(ModelConfig config, Action<string, bool> textCallback, Action<string> errorCallback, CancellationToken token)
        {
            AiClient.Validate(config);
            if (socket != null) throw new InvalidOperationException("语音识别已启动，请先停止。");
            onText = textCallback; onError = errorCallback; key = config.ApiKey;
            stopping = false; faulted = 0;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            ready = new TaskCompletionSource<bool>(); finished = new TaskCompletionSource<bool>();
            socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", "Bearer " + config.ApiKey.Trim());
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            taskId = Guid.NewGuid().ToString("N");
            Uri address = SpeechAddress(config.BaseUrl);
            using (CancellationTokenSource connect = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                connect.CancelAfter(TimeSpan.FromSeconds(20));
                try
                {
                    await socket.ConnectAsync(address, connect.Token).ConfigureAwait(false);
                    receiveTask = ReceiveLoop(lifetime.Token);
                    Dictionary<string, object> input = new Dictionary<string, object>();
                    if (!string.IsNullOrWhiteSpace(Hotwords) && config.Model.StartsWith("fun-asr-realtime", StringComparison.OrdinalIgnoreCase))
                    {
                        string hint = Hotwords.Length > 400 ? Hotwords.Substring(0, 400) : Hotwords;
                        input["context"] = new object[] { new { role = "user", content = new object[] { new { type = "input_text", text = hint } } } };
                    }
                    await SendJson(new
                    {
                        header = new { action = "run-task", task_id = taskId, streaming = "duplex" },
                        payload = new
                        {
                            task_group = "audio", task = "asr", function = "recognition", model = config.Model.Trim(),
                            parameters = new { format = "pcm", sample_rate = 16000, heartbeat = true, max_sentence_silence = Math.Max(200, Math.Min(6000, (int)(SilenceSeconds * 1000))) },
                            input = input
                        }
                    }, connect.Token).ConfigureAwait(false);
                    using (connect.Token.Register(delegate { ready.TrySetCanceled(); })) await ready.Task.ConfigureAwait(false);
                    pumpTask = PumpAudio(lifetime.Token);
                }
                catch (Exception ex)
                {
                    Dispose();
                    if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                    throw new InvalidOperationException("实时语音连接失败：" + AiClient.SafeError(ex.Message, key), ex);
                }
            }
        }

        public static Uri SpeechAddress(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out uri)) throw new ArgumentException("实时语音地址无效。");
            if (uri.Scheme == "ws" || uri.Scheme == "wss") return uri;
            if (uri.Scheme != "https" && uri.Scheme != "http") throw new ArgumentException("实时语音地址必须为 WSS 或 HTTPS。");
            UriBuilder builder = new UriBuilder(uri);
            builder.Scheme = uri.Scheme == "https" ? "wss" : "ws";
            builder.Port = uri.IsDefaultPort ? -1 : uri.Port;
            builder.Path = "/api-ws/v1/inference"; builder.Query = ""; builder.Fragment = "";
            return builder.Uri;
        }

        public void SendAudio(byte[] pcm)
        {
            if (pcm == null || pcm.Length == 0 || stopping || lifetime == null || lifetime.IsCancellationRequested) return;
            bool overflow = false;
            lock (audio)
            {
                // At most ten seconds of PCM: fail visibly instead of accumulating stale speech.
                if (queuedBytes + pcm.Length > 320000) overflow = true;
                else { audio.Enqueue((byte[])pcm.Clone()); queuedBytes += pcm.Length; }
            }
            if (overflow) Fail("实时语音上传积压超过 10 秒，已停止；请检查网络后重新开启服务。");
            else available.Release();
        }

        private async Task PumpAudio(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await available.WaitAsync(token).ConfigureAwait(false);
                    byte[] pcm;
                    lock (audio)
                    {
                        if (audio.Count == 0) continue;
                        pcm = audio.Dequeue(); queuedBytes -= pcm.Length;
                    }
                    await sendLock.WaitAsync(token).ConfigureAwait(false);
                    try { await socket.SendAsync(new ArraySegment<byte>(pcm), WebSocketMessageType.Binary, true, token).ConfigureAwait(false); }
                    finally { sendLock.Release(); }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!stopping) Fail("实时语音上传失败：" + AiClient.SafeError(ex.Message, key)); }
        }

        private async Task SendJson(object obj, CancellationToken token)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(AiClient.Json().Serialize(obj));
            await sendLock.WaitAsync(token).ConfigureAwait(false);
            try { await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token).ConfigureAwait(false); }
            finally { sendLock.Release(); }
        }

        private async Task ReceiveLoop(CancellationToken token)
        {
            byte[] buffer = new byte[8192];
            try
            {
                while (!token.IsCancellationRequested)
                {
                    using (MemoryStream message = new MemoryStream())
                    {
                        WebSocketReceiveResult part;
                        do
                        {
                            part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
                            if (part.MessageType == WebSocketMessageType.Close)
                            {
                                if (!stopping) Fail("实时语音服务关闭了连接，请重新开启服务。");
                                return;
                            }
                            message.Write(buffer, 0, part.Count);
                            if (message.Length > 1024 * 1024) throw new InvalidOperationException("语音事件过大。");
                        } while (!part.EndOfMessage);
                        object root = AiClient.Json().DeserializeObject(Encoding.UTF8.GetString(message.ToArray()));
                        object header = AiClient.Get(root, "header");
                        string evt = AiClient.Str(AiClient.Get(header, "event"));
                        if (evt == "task-started") ready.TrySetResult(true);
                        else if (evt == "task-finished") { finished.TrySetResult(true); return; }
                        else if (evt == "task-failed")
                        {
                            Fail("语音服务错误：" + AiClient.SafeError(AiClient.Str(AiClient.Get(header, "error_code")) + " " + AiClient.Str(AiClient.Get(header, "error_message")), key));
                            return;
                        }
                        else if (evt == "result-generated")
                        {
                            object sentence = AiClient.Get(AiClient.Get(AiClient.Get(root, "payload"), "output"), "sentence");
                            if (AiClient.Bool(AiClient.Get(sentence, "heartbeat"))) continue;
                            string text = AiClient.Str(AiClient.Get(sentence, "text"));
                            if (!string.IsNullOrWhiteSpace(text) && onText != null) onText(text, AiClient.Bool(AiClient.Get(sentence, "sentence_end")));
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!stopping) Fail("实时语音接收失败：" + AiClient.SafeError(ex.Message, key)); }
        }

        private void Fail(string message)
        {
            if (Interlocked.Exchange(ref faulted, 1) != 0) return;
            if (ready != null) ready.TrySetException(new InvalidOperationException(message));
            if (lifetime != null) lifetime.Cancel();
            if (socket != null) socket.Abort();
            if (!stopping && onError != null) onError(message);
        }

        public async Task StopAsync()
        {
            stopping = true;
            try
            {
                if (socket != null && socket.State == WebSocketState.Open && ready != null && ready.Task.Status == TaskStatus.RanToCompletion)
                {
                    using (CancellationTokenSource timeout = new CancellationTokenSource(2000))
                    {
                        // Stop accepting audio, then finish. Shutdown is bounded even on a broken connection.
                        lock (audio) { audio.Clear(); queuedBytes = 0; }
                        await SendJson(new { header = new { action = "finish-task", task_id = taskId, streaming = "duplex" }, payload = new { input = new { } } }, timeout.Token).ConfigureAwait(false);
                        await Task.WhenAny(finished.Task, Task.Delay(1500)).ConfigureAwait(false);
                    }
                }
            }
            catch { }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            stopping = true;
            if (lifetime != null) lifetime.Cancel();
            if (ready != null) ready.TrySetCanceled();
            if (socket != null) { socket.Abort(); socket.Dispose(); }
            lock (audio) { audio.Clear(); queuedBytes = 0; }
            // Semaphores/CTS stay alive until asynchronous loops have observed cancellation.
        }
    }
}
