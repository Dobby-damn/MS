using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using InterviewCorgi;

class LiveSpeechTest
{
    static readonly List<string> Report = new List<string>();
    static string secret;
    static int Main(string[] args)
    {
        secret=Environment.GetEnvironmentVariable("CORGI_TEST_KEY");
        try { Run(args).GetAwaiter().GetResult(); return 0; }
        catch(Exception ex) { Log("FAIL "+ex.GetType().Name+": "+ex.Message);return 1; }
        finally {Directory.CreateDirectory("dist/verification");File.WriteAllLines("dist/verification/live-speech-test.txt",Report,Encoding.UTF8);Environment.SetEnvironmentVariable("CORGI_TEST_KEY",null);secret=null;}
    }
    static void Log(string message) {if(!string.IsNullOrEmpty(secret))message=message.Replace(secret,"[已隐藏]");lock(Report){Report.Add(message);Console.WriteLine(message);}}
    static async Task Run(string[] args)
    {
        string address=Environment.GetEnvironmentVariable("CORGI_TEST_BASE");
        var cfg=new ModelConfig {BaseUrl=address,Model="qwen-audio-3.0-asr-flash-streaming",ApiKey=secret,Protocol="DashScope"};
        if(string.IsNullOrEmpty(secret)||string.IsNullOrEmpty(address))throw new Exception("Missing test environment variables");
        byte[] pcm;string prompt;
        using(var synth=new SpeechSynthesizer())
        using(var audio=new MemoryStream())
        {
            var voices=synth.GetInstalledVoices().Where(v=>v.Enabled).ToArray();
            var zh=voices.FirstOrDefault(v=>v.VoiceInfo.Culture.Name.StartsWith("zh"));
            if(zh!=null){synth.SelectVoice(zh.VoiceInfo.Name);prompt="请介绍一下什么是数据库事务，以及事务的四个特性。";}
            else {prompt="What is a database transaction? Please explain its four properties.";}
            synth.Rate=-1;
            synth.SetOutputToAudioStream(audio,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            synth.Speak(prompt);pcm=audio.ToArray();
        }
        Log("测试内容（本机合成语音）："+prompt);
        Log("音频长度："+(pcm.Length/32000.0).ToString("0.00")+" 秒；未打开麦克风或桌面声音采集。");
        var answerConfig=new ModelConfig{BaseUrl=address,Model="qwen3.8-max-0902",ApiKey=secret,Protocol="OpenAI"};
        var final=new TaskCompletionSource<string>();int partials=0;string failure=null;string recognized="";
        using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(50)))
        using(var recognizer=new RealtimeSpeech {SilenceSeconds=.7})
        {
            await recognizer.StartAsync(cfg,(segment,end)=>{Interlocked.Increment(ref partials);if(end)final.TrySetResult(segment);},error=>{failure=error;final.TrySetException(new Exception(error));},cts.Token);
            Log("PASS 实时连接和模型任务启动");
            for(int offset=0;offset<pcm.Length;offset+=3200)
            {
                if(failure!=null)throw new Exception(failure);
                byte[] chunk=new byte[Math.Min(3200,pcm.Length-offset)];Array.Copy(pcm,offset,chunk,0,chunk.Length);recognizer.SendAudio(chunk);await Task.Delay(100,cts.Token);
            }
            for(int i=0;i<25&&!final.Task.IsCompleted;i++){recognizer.SendAudio(new byte[3200]);await Task.Delay(100,cts.Token);}
            var completed=await Task.WhenAny(final.Task,Task.Delay(8000,cts.Token));
            if(completed!=final.Task)throw new Exception("未在时限内收到完整识别结果");
            string text=await final.Task;recognized=text;
            Log("识别结果："+text);Log("收到识别事件："+partials);
            if(!(text.Contains("事务")||text.IndexOf("transaction",StringComparison.OrdinalIgnoreCase)>=0))throw new Exception("识别结果缺少测试关键词");
            Log("PASS 语音识别内容校验");
            await recognizer.StopAsync();
        }
        Log("开始文字回答测试：qwen3.8-max-0902（仅发送上面的合成测试问题）");
        using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(80)))
        {
            int chunks=0;
            string answer=await AiClient.AnswerAsync(answerConfig,"这是软件集成测试。请用中文简明回答问题，不超过150字。",recognized,null,delta=>Interlocked.Increment(ref chunks),cts.Token);
            if(string.IsNullOrWhiteSpace(answer))throw new Exception("文字模型返回空答案");
            Log("回答结果："+answer);Log("PASS 文字回答请求，流式片段数："+chunks);
        }
        if(args.Contains("--save"))
        {
            var store=new AppStore();store.Settings.Speech=cfg;store.Settings.Answer=answerConfig;store.SaveSettings();
            var loaded=new AppStore();if(loaded.Settings.Speech.ApiKey!=secret)throw new Exception("加密保存校验失败");
            Log("PASS 语音和文字配置已使用 Windows 用户加密保存；图片模型未修改");
        }
    }
}
