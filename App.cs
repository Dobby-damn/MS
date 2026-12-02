using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace InterviewCorgi
{
    public class Program
    {
        [STAThread] public static void Main(string[] args)
        {
            Native.EnableDpiAwareness();
            if (args.Contains("--self-test")) { SelfTest.Run(); return; }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s,e) => { MessageBox.Show(e.Exception.Message,"面试小柯基"); e.Handled=true; };
            if(args.Contains("--ui-smoke")||args.Contains("--render-pages")){UiSmoke.Run(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verification"),!args.Contains("--render-pages"));return;}
            app.Run(new MainWindow());
        }
    }

    public class MainWindow : Window
    {
        readonly AppStore store;
        readonly ContentControl content = new ContentControl();
        readonly Dictionary<string,Button> nav = new Dictionary<string,Button>();
        readonly TextBlock globalStatus = Ui.Text("准备就绪",12,"#64748B");
        readonly DispatcherTimer pulse = new DispatcherTimer();
        readonly DispatcherTimer overlayWatchdog = new DispatcherTimer();
        readonly object audioLock = new object();
        readonly List<byte> audioBuffer = new List<byte>();
        readonly Queue<string> questions = new Queue<string>();
        readonly PracticeCancelGate practiceCancel = new PracticeCancelGate();
        readonly PracticeJournal practiceJournal;
        QaRecord activePractice;
        PracticePreferences practiceDraft;
        string visionDiagnostic="尚未检测。请先运行一键检测。";
        bool testingVision;
        ModelConfig testedVision;
        GlobalInput input; LoopbackCapture capture; RealtimeSpeech realtime;
        CancellationTokenSource interviewCts, practiceCts;
        OverlayWindow interviewWindow, practiceWindow;
        Forms.NotifyIcon tray;
        InterviewSession current;
        string page="面试助手", lastQuestion="", lastTranscript="", pendingSpeech="", diagnostic="尚未检测", status="服务未启动";
        bool running, paused, starting, answering, transcribing, exiting, applyingAppearance;
        DateTime lastSound=DateTime.MinValue, pendingAt=DateTime.MinValue;
        int generation, practicePageIndex;
        int captureEnteredCount, captureScreenshotCount, captureRecordedCount, captureFailureCount;
        string lastCaptureStage="尚未触发识题", lastCaptureFailure="";

        public MainWindow(AppStore storeOverride = null, bool smokeMode = false)
        {
            store=storeOverride??new AppStore();
            practiceJournal=new PracticeJournal(store);
            Title=AppVersion.ProductName+" · AI 工作台"; Width=1180; Height=850; MinWidth=940; MinHeight=650;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Background=Ui.Brush("#F3F5F9"); FontFamily=new FontFamily("Microsoft YaHei UI");
            var layout=new Grid{Background=Background}; layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(226)}); layout.ColumnDefinitions.Add(new ColumnDefinition());
            var sidebar=new DockPanel { Background=Ui.Brush("#FFFFFF"), Margin=new Thickness(0,0,1,0) };
            var brand=Ui.Stack(Ui.Text("◕  面试小柯基",24,"#175CD3",true),Ui.Text("你的 AI 桌面工作台",12,"#94A3B8")); brand.Margin=new Thickness(22,28,10,24); DockPanel.SetDock(brand,Dock.Top); sidebar.Children.Add(brand);
            var foot=Ui.Stack(Ui.Text("仅采集电脑播放的声音\n不打开麦克风",12,"#64748B"),Ui.Text("软件版本 "+AppVersion.Label,12,"#175CD3",true), globalStatus,Ui.Button("退出程序",Exit)); foot.Margin=new Thickness(18); DockPanel.SetDock(foot,Dock.Bottom); sidebar.Children.Add(foot);
            var links=new StackPanel {Margin=new Thickness(12,4,12,0)};
            foreach(var name in new[]{"面试助手","笔试模式","设置","悬浮窗设置","面试记录","使用教程"}) { var n=name; var b=Ui.Button(n,()=>Navigate(n)); b.HorizontalContentAlignment=HorizontalAlignment.Left; b.Margin=new Thickness(0,4,0,4); links.Children.Add(b); nav[n]=b; }
            sidebar.Children.Add(links); layout.Children.Add(sidebar);
            var scroll=new ScrollViewer {Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(30,26,30,30)}; Grid.SetColumn(scroll,1); layout.Children.Add(scroll); Content=layout;
            SourceInitialized+=(s,e)=> { if(!Native.ProtectWindow(this)) globalStatus.Text="系统未确认共享排除"; };
            Closing+=(s,e)=> { if(!exiting) {e.Cancel=true; Hide(); tray.ShowBalloonTip(1500,"面试小柯基","程序仍在托盘运行，右键托盘可退出。",Forms.ToolTipIcon.Info); } };
            tray=new Forms.NotifyIcon {Icon=System.Drawing.SystemIcons.Application,Text=AppVersion.ProductName,Visible=true};
            var menu=new Forms.ContextMenuStrip(); menu.Items.Add("打开工作台",null,(s,e)=>Dispatcher.Invoke(new Action(()=>{Show();Activate();}))); menu.Items.Add("停止语音服务",null,(s,e)=>Dispatcher.Invoke(new Action(StopInterview))); menu.Items.Add("退出",null,(s,e)=>Dispatcher.Invoke(new Action(Exit))); tray.ContextMenuStrip=menu; tray.DoubleClick+=(s,e)=>{Show();Activate();};
            input=new GlobalInput(); input.CaptureRequested+=thinking=>CaptureQuestion(thinking); input.ToggleInterview+=()=>Dispatcher.BeginInvoke(new Action(()=>ToggleOverlay(false))); input.TogglePractice+=()=>Dispatcher.BeginInvoke(new Action(()=>ToggleOverlay(true))); input.ToggleMain+=()=>Dispatcher.BeginInvoke(new Action(()=>{if(IsVisible)Hide();else{Show();Activate();}})); input.PauseRequested+=()=>Dispatcher.BeginInvoke(new Action(TogglePause)); input.ScrollUp+=()=>Dispatcher.BeginInvoke(new Action(()=>ScrollOverlay(-1))); input.ScrollDown+=()=>Dispatcher.BeginInvoke(new Action(()=>ScrollOverlay(1)));
            input.MouseTriggerEnabled=store.Settings.MouseTriggerEnabled;
            input.WheelInterview=store.Settings.WheelInterview;input.WheelPractice=store.Settings.WheelPractice;
            input.RightDragEnabled=store.Settings.RightDragEnabled;
            input.RightDragScroll+=direction=>{if(practiceWindow!=null&&practiceWindow.IsVisible)practiceWindow.Scroll(direction);};
            input.ServiceRequested+=ToggleService;
            input.RetryRequested+=()=>{if(running&&!answering&&!string.IsNullOrEmpty(lastQuestion)){questions.Enqueue(lastQuestion);ProcessQuestions();}};
            input.CycleRequested+=()=>{var styles=new[]{"仅答案","简洁","标准","详细","自定义提示词"};store.Settings.AnswerStyle=styles[(Array.IndexOf(styles,store.Settings.AnswerStyle)+1)%styles.Length];Save();if(practiceWindow!=null)practiceWindow.SetStatus("下次回答："+store.Settings.AnswerStyle);};
            input.DoubleRequested+=()=>{practiceJournal.AbandonPending("用户切换截图模式，已保留第一张截图。");store.Settings.DoubleShot=!store.Settings.DoubleShot;Save();if(practiceWindow!=null)practiceWindow.SetStatus(store.Settings.DoubleShot?"双图模式":"单图模式");};
            input.CopyRequested+=()=>{var last=store.Practice.FirstOrDefault(r=>r.Status=="完成");if(last!=null)Clipboard.SetText(last.Answer);};
            input.HelpRequested+=()=>{Show();Activate();Navigate("设置");};
            input.WheelScroll+=delta=>{if(store.Settings.WheelInterview&&interviewWindow!=null&&interviewWindow.IsVisible)interviewWindow.ScrollWheel(delta);if(store.Settings.WheelPractice&&practiceWindow!=null&&practiceWindow.IsVisible)practiceWindow.ScrollWheel(delta);};
            input.Error+=message=>globalStatus.Text=message;
            foreach(string action in ShortcutKeys.Actions)input.SetHotkey(action,new int[0]);
            foreach(var binding in store.Settings.ShortcutKeys){try{input.SetHotkey(binding.Key,binding.Value);}catch{globalStatus.Text="部分快捷键未恢复，请在设置页调整。";}}
            if(!smokeMode)input.Start();
            pulse.Interval=TimeSpan.FromMilliseconds(200); pulse.Tick+=(s,e)=>AudioTick(); if(!smokeMode)pulse.Start();
            overlayWatchdog.Interval=TimeSpan.FromSeconds(3);
            overlayWatchdog.Tick+=(s,e)=>{
                if(interviewWindow!=null)Native.RestoreOverlayOrder(interviewWindow,interviewWindow.HeaderWindow);
                if(practiceWindow!=null)Native.RestoreOverlayOrder(practiceWindow,practiceWindow.HeaderWindow);
            };
            if(!smokeMode)overlayWatchdog.Start();
            Navigate(page);
        }
        void Navigate(string name) {page=name; foreach(var pair in nav){pair.Value.Background=Ui.Brush(pair.Key==name?"#EAF1FF":"#FFFFFF"); pair.Value.Foreground=Ui.Brush(pair.Key==name?"#175CD3":"#334155");} Render();}
        void Render() {switch(page){case "面试助手":content.Content=InterviewPage();break;case "笔试模式":content.Content=PracticePage();break;case "设置":content.Content=SettingsPage();break;case "悬浮窗设置":content.Content=AppearancePage();break;case "面试记录":content.Content=HistoryPage();break;default:content.Content=HelpPage();break;}}
        StackPanel Page(string title,string subtitle) {var p=Ui.Stack(Ui.Text(title,30,"#101828",true),Ui.Text(subtitle,13,"#667085"));p.Children[1].SetValue(FrameworkElement.MarginProperty,new Thickness(0,8,0,22));return p;}
        void Save() {try{store.SaveSettings();}catch(Exception e){Ui.Error("设置保存失败："+e.Message);}}
        void RefreshStatus(string value) {status=value;globalStatus.Text=value;if(page=="面试助手")Render();}
        StackPanel InterviewPage()
        {
            var p=Page("面试工作台","听见问题，整理思路。模型、资料与运行状态尽在这里。");
            p.Children.Add(Ui.Card(Ui.Row(Ui.Stack(Ui.Text("面试服务",12,"#667085"),Ui.Text(starting?"连接中":running?"● 运行中":"○ 已停止",19,"#175CD3",true)),Ui.Stack(Ui.Text("系统声音",12,"#667085"),Ui.Text(running?(paused?"已暂停":"● 正在监听"):"○ 已停止",19,"#175CD3",true)),Ui.Stack(Ui.Text("悬浮窗",12,"#667085"),Ui.Text(interviewWindow!=null&&interviewWindow.IsVisible?"已显示":"已隐藏",19,"#175CD3",true)))));
            p.Children.Add(Ui.Card(Ui.Row(Ui.Field("语音识别",Ui.Text(ConfigStatus(store.Settings.Speech))),Ui.Field("回答模型",Ui.Text(ConfigStatus(store.Settings.Answer))),Ui.Field("资料库",Ui.Text(store.Settings.Documents.Count+" 份文档")))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("运行控制",20,"#101828",true),Ui.Row(Ui.Button(running?"关闭语音监听":starting?"取消连接":"开启语音监听",ToggleService,true),Ui.Button("显示 / 隐藏悬浮窗",()=>ToggleOverlay(false)),Ui.Button(paused?"继续监听":"暂停监听",TogglePause)),Ui.Text(status,13,"#64748B"),Ui.Text("关闭主窗口后仍在托盘运行。结束后请关闭语音监听。",12,"#64748B"))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("语音监听快捷键",20,"#101828",true),ShortcutRow("Service","开启 / 关闭语音监听"),ShortcutRow("Pause","暂停 / 继续语音监听"),Ui.Text("启停键开启或结束整场面试；暂停键临时停止接收声音，当前回答继续。点击格子按键即可修改，自动保存。",12,"#64748B"))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("连续问答与追问",20,"#101828",true),Ui.Text("新问答追加在上一轮下方；单独的‘嗯、好的’会被过滤，‘嗯，为什么？’仍会回答。阅读旧答案时保持位置，点击悬浮窗标题栏‘最新’回到末尾并继续跟随。",13,"#64748B"),Ui.Text("追问参考本场最近问答和更早记录的原文摘录。历史答案是软件建议，不代表你实际说过的话；开启新场次会重新建立上下文。",12,"#64748B"))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("使用检测",20,"#101828",true),Ui.Text(diagnostic,13,"#64748B"),Ui.Row(Ui.Button("一键检测",()=>RunDiagnostics(),true),Ui.Button("播放测试音",()=>System.Media.SystemSounds.Asterisk.Play())))));
            p.Children.Add(Ui.Card(Ui.Row(Ui.Stack(Ui.Text("当前模型",20,"#101828",true),Ui.Text("语音："+Empty(store.Settings.Speech.Model)),Ui.Text("回答："+Empty(store.Settings.Answer.Model)),Ui.Text("笔试："+Empty(store.Settings.Vision.Model))),Ui.Stack(Ui.Text("语音回答节奏",20,"#101828",true),Ui.Text("停顿多久后合并为一个问题",12,"#64748B"),Ui.Select(new[]{"快 · 0.7 秒","平衡 · 1 秒","完整 · 1.5 秒"},store.Settings.AnswerDelay<.9?"快 · 0.7 秒":store.Settings.AnswerDelay>1.1?"完整 · 1.5 秒":"平衡 · 1 秒",v=>{store.Settings.AnswerDelay=v.StartsWith("快")?.7:v.StartsWith("平衡")?1:1.5;Save();})))));
            return p;
        }
        string Empty(string s){return string.IsNullOrWhiteSpace(s)?"尚未配置":s;}
        string ConfigStatus(ModelConfig c){return string.IsNullOrWhiteSpace(c.ApiKey)||string.IsNullOrWhiteSpace(c.Model)?"待配置":"已配置 · 需检测";}
        OverlayWindow EnsureOverlay(bool practice)
        {
            var w=practice?practiceWindow:interviewWindow;
            if(w==null){w=new OverlayWindow(practice?"笔试答案":"面试助手",practice,store.Settings);w.HiddenByUser+=()=>{if(page=="面试助手")Render();};if(practice)practiceWindow=w;else interviewWindow=w;
                double left=practice?store.Settings.PracticeLeft:store.Settings.InterviewLeft,top=practice?store.Settings.PracticeTop:store.Settings.InterviewTop;
                if(left>=0&&top>=0&&left<SystemParameters.VirtualScreenWidth-40&&top<SystemParameters.VirtualScreenHeight-40){w.Left=left;w.Top=top;}
                w.LayoutChanged+=(l,t,width,height)=>{if(applyingAppearance)return;if(practice){store.Settings.PracticeLeft=l;store.Settings.PracticeTop=t;store.Settings.PracticeWidth=width;store.Settings.PracticeHeight=height;}else{store.Settings.InterviewLeft=l;store.Settings.InterviewTop=t;store.Settings.InterviewWidth=width;store.Settings.InterviewHeight=height;}Save();};
            }
            if(!w.IsVisible)w.Show(); return w;
        }
        void ToggleOverlay(bool practice){var w=practice?practiceWindow:interviewWindow;if(w!=null&&w.IsVisible)w.Hide();else EnsureOverlay(practice);if(page=="面试助手")Render();}
        void ScrollOverlay(int direction){if(practiceWindow!=null&&practiceWindow.IsVisible)practiceWindow.Scroll(direction);else if(interviewWindow!=null)interviewWindow.Scroll(direction);}
        void ToggleService(){if(running||starting)StopInterview();else StartInterview();}
        async void StartInterview()
        {
            if(running||starting)return;
            if(ConfigStatus(store.Settings.Speech)=="待配置"||ConfigStatus(store.Settings.Answer)=="待配置"){Ui.Error("请先在设置页配置语音识别和回答模型。");return;}
            starting=true; interviewCts=new CancellationTokenSource();var token=interviewCts.Token; int run=++generation;RefreshStatus("正在连接语音服务…");
            try {
                if(store.Settings.Speech.Protocol=="DashScope") {realtime=new RealtimeSpeech {Hotwords=store.Settings.Hotwords,SilenceSeconds=store.Settings.AnswerDelay};await realtime.StartAsync(store.Settings.Speech,(text,final)=>Dispatcher.BeginInvoke(new Action(()=>{if(run!=generation||paused)return;lastTranscript=text;if(final){pendingSpeech+=(pendingSpeech.Length>0?" ":"")+text;pendingAt=DateTime.UtcNow;}if(interviewWindow!=null)interviewWindow.SetStatus("正在听："+text);})),err=>Dispatcher.BeginInvoke(new Action(()=>{if(run==generation){StopInterview();RefreshStatus("语音连接中断："+err);}})),token);}
                token.ThrowIfCancellationRequested();
                lastQuestion="";lastTranscript="";current=new InterviewSession {Id=Guid.NewGuid().ToString("N"),Name="模拟面试",StartedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),EndedAt="",Records=new List<QaRecord>()};store.Sessions.Insert(0,current);store.SaveRecords();
                capture=new LoopbackCapture(); capture.PcmAvailable+=OnAudio;capture.Error+=err=>Dispatcher.BeginInvoke(new Action(()=>{if(run==generation){StopInterview();RefreshStatus("采集失败："+err);}}));
                running=true;starting=false;paused=false;EnsureOverlay(false).SetContent("等待问题","电脑播放语音后，将在这里显示问题与回答。","正在监听");capture.Start();RefreshStatus("正在监听电脑输出声音");
            }catch(Exception e){if(run==generation){StopInterview();RefreshStatus("启动失败："+e.Message);}}
        }
        void StopInterview()
        {
            ++generation;running=false;starting=false;paused=false;answering=false;transcribing=false;
            if(interviewCts!=null){interviewCts.Cancel();interviewCts.Dispose();interviewCts=null;}
            if(capture!=null){capture.Dispose();capture=null;}if(realtime!=null){realtime.Dispose();realtime=null;}
            lock(audioLock){audioBuffer.Clear();}questions.Clear();pendingSpeech="";
            if(current!=null){foreach(var record in current.Records.Where(r=>r.Status=="生成中")){record.Status="已停止";if(interviewWindow!=null)interviewWindow.UpdateInterviewTurn(record.Id,record.Question,record.Answer,"已停止");}current.EndedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");store.SaveRecords();current=null;}
            if(interviewWindow!=null)interviewWindow.SetStatus("已停止");RefreshStatus("服务已停止");
        }
        void TogglePause(){if(!running)return;paused=!paused;lock(audioLock){audioBuffer.Clear();}pendingSpeech="";if(interviewWindow!=null)interviewWindow.SetStatus(paused?"监听已暂停":"正在监听");RefreshStatus(paused?"已暂停接收声音，当前回答继续":"正在监听电脑输出声音");}
        void OnAudio(byte[] bytes)
        {
            if(!running)return;
            var live=realtime;
            if(paused){if(live!=null)live.SendAudio(new byte[bytes.Length]);return;}
            if(live!=null){live.SendAudio(bytes);return;}
            double sum=0;for(int i=0;i+1<bytes.Length;i+=2){double v=(short)(bytes[i]|bytes[i+1]<<8)/32768.0;sum+=v*v;}
            bool voice=Math.Sqrt(sum/Math.Max(1,bytes.Length/2))>.009;
            lock(audioLock){if(voice)lastSound=DateTime.UtcNow;if(voice||audioBuffer.Count>0){if(audioBuffer.Count+bytes.Length<=16000*2*35)audioBuffer.AddRange(bytes);}}
        }
        void AudioTick()
        {
            Native.ProtectProcessWindows();
            if(!running||paused)return;
            if(pendingSpeech.Length>0&&(DateTime.UtcNow-pendingAt).TotalSeconds>=store.Settings.AnswerDelay){var text=pendingSpeech;pendingSpeech="";EnqueueQuestion(text);}
            if(realtime!=null||transcribing)return;
            byte[] part=null;lock(audioLock){if(audioBuffer.Count>8000&&((DateTime.UtcNow-lastSound).TotalSeconds>=store.Settings.AnswerDelay||audioBuffer.Count>=16000*2*20)){part=audioBuffer.ToArray();audioBuffer.Clear();}}
            if(part!=null)Transcribe(part,generation);
        }
        async void Transcribe(byte[] pcm,int run)
        {
            transcribing=true;try{var text=await AiClient.TranscribeAsync(store.Settings.Speech,pcm,interviewCts.Token);if(run==generation&&!paused)EnqueueQuestion(text);}catch(OperationCanceledException){}catch(Exception e){if(run==generation)RefreshStatus("转写失败："+e.Message);}finally{if(run==generation)transcribing=false;}
        }
        void EnqueueQuestion(string text){if(InterviewContext.IsAcknowledgement(text))return;text=text.Trim();if(questions.Count>=5){RefreshStatus("待回答问题过多，请暂停监听后继续。");return;}questions.Enqueue(text);ProcessQuestions();}
        string RelevantMaterial(string question)
        {
            if(store.Settings.MaterialMode!="检索文档")return store.Settings.Materials??"";
            var tokens=new List<string>();for(int i=0;i+1<question.Length;i++)tokens.Add(question.Substring(i,2));
            var chunks=store.Settings.Documents.SelectMany(d=>(d.Content??"").Split(new[]{"\n\n"},StringSplitOptions.RemoveEmptyEntries).Select(c=>new{Text="["+d.Name+"] "+c,Score=tokens.Count(t=>c.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0)})).Where(c=>c.Score>0).OrderByDescending(c=>c.Score).Take(6).Select(c=>c.Text);
            var found=string.Join("\n\n",chunks);return string.IsNullOrWhiteSpace(found)?(store.Settings.Materials??""):found.Substring(0,Math.Min(found.Length,18000));
        }
        string InterviewPrompt(string question)
        {
            return InterviewContext.BuildPrompt(store.Settings.Prompt,RelevantMaterial(question),current==null?null:current.Records,question);
        }
        async void ProcessQuestions()
        {
            if(answering||!running||questions.Count==0)return;answering=true;int run=generation;var session=current;var token=interviewCts.Token;string q=questions.Dequeue();lastQuestion=q;
            var rec=new QaRecord{Id=Guid.NewGuid().ToString("N"),Question=q,Answer="",Status="生成中",CreatedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")};
            string prompt=InterviewPrompt(q);session.Records.Add(rec);store.SaveRecords();var w=interviewWindow??EnsureOverlay(false);w.UpdateInterviewTurn(rec.Id,q,"","正在回答");
            var streamed=new StringBuilder();
            try{rec.Answer=await AiClient.AnswerAsync(store.Settings.Answer,prompt,q,null,delta=>{streamed.Append(delta);string snapshot=streamed.ToString();Dispatcher.BeginInvoke(new Action(()=>{if(run==generation&&rec.Status=="生成中"){rec.Answer=snapshot;if(!"[[SKIP]]".StartsWith(snapshot.Trim(),StringComparison.Ordinal))w.UpdateInterviewTurn(rec.Id,q,snapshot,"正在回答");}}));},token);rec.Status=rec.Answer.Trim()=="[[SKIP]]"?"已忽略":"完成";if(run==generation){if(rec.Status=="已忽略")w.RemoveInterviewTurn(rec.Id);else w.UpdateInterviewTurn(rec.Id,q,rec.Answer,"完成");}}
            catch(OperationCanceledException){rec.Status="已停止";if(run==generation)w.UpdateInterviewTurn(rec.Id,q,rec.Answer,"已停止");}catch(Exception e){rec.Status="失败";rec.Error=e.Message;if(run==generation)w.UpdateInterviewTurn(rec.Id,q,rec.Answer+"\n回答失败："+e.Message,"失败");}
            finally{store.SaveRecords();if(run==generation){answering=false;ProcessQuestions();}}
        }

        StackPanel PracticePage()
        {
            var p=Page("笔试模式","截取当前主屏幕上的题目，交给图片模型识别并回答。模型、规则和记录与语音面试独立。");
            if(practiceDraft==null)practiceDraft=PracticePreferences.From(store.Settings);
            var d=practiceDraft; var s=store.Settings;
            string check=testedVision!=null&&!SameModel(testedVision,s.Vision)?"模型配置已更改，请重新一键检测。":visionDiagnostic;
            var test=Ui.Button(testingVision?"正在检测…":"一键检测",TestVision,true);test.IsEnabled=!testingVision;
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("一键检测",20,"#101828",true),Ui.Text(check,13,"#64748B"),test)));
            string pending=practiceJournal.Pending==null?"单图立即回答；双图收齐后一起发送。":"第 1 张已保存到历史，再触发一次截取第 2 张。重启后也可继续。";
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("截图与回答",20,"#101828",true),
                Ui.Text("1 秒内三击按默认模式回答，四击临时思考。同组点击只触发一次，三击需等待本轮 1 秒判定结束。",13,"#64748B"),
                Ui.Text("左键长按 2～不足 5 秒为快速模式，至少 5 秒为思考模式；松开后截图。识题快捷键长按至少 1 秒，仅本题开启思考。",13,"#64748B"),
                Ui.Row(Ui.Button("识别题目并回答",()=>CaptureQuestion(),true),Ui.Button("显示 / 隐藏答案窗",()=>ToggleOverlay(true))),
                Ui.Text(pending,13,"#175CD3"))));
            var inputDiagnostic=Ui.Text(CaptureDiagnosticSummary(),13,"#475467");
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("快捷操作诊断 · 测试版",20,"#101828",true),
                Ui.Text("先重置计数，在考试窗口尝试三击和自定义识题键，离开考试窗口后点刷新。这里只统计事件次数和错误，不保存按键内容或截图。",12,"#64748B"),
                inputDiagnostic,
                Ui.Row(Ui.Button("刷新诊断",()=>inputDiagnostic.Text=CaptureDiagnosticSummary()),
                    Ui.Button("重置计数",()=>{input.ResetDiagnosticCounts();captureEnteredCount=0;captureScreenshotCount=0;captureRecordedCount=0;captureFailureCount=0;lastCaptureStage="尚未触发识题";lastCaptureFailure="";inputDiagnostic.Text=CaptureDiagnosticSummary();}),
                    Ui.Button("复制诊断",()=>Clipboard.SetText(CaptureDiagnosticSummary()))))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("答题偏好",20,"#101828",true),
                Ui.Text("修改后点击“保存答题偏好”才生效；已开始的题目沿用截图时的设置。",12,"#64748B"),
                Ui.Row(Ui.Field("编程语言",Ui.Select(new[]{"自动识别","Python","Java","C++","C#","JavaScript","Go","SQL"},d.CodeLanguage,v=>d.CodeLanguage=v)),
                    Ui.Field("作答语言",Ui.Select(new[]{"跟随题目","中文","English"},d.ResponseLanguage,v=>d.ResponseLanguage=v))),
                Ui.Row(Ui.Field("代码输出",Ui.Select(new[]{"完整可运行代码","关键代码","代码与说明"},d.CodeOutput,v=>d.CodeOutput=v)),
                    Ui.Field("数据库",Ui.Select(new[]{"自动识别","MySQL","PostgreSQL","SQL Server","SQLite"},d.Database,v=>d.Database=v))),
                Ui.Row(Ui.Field("回答方式",Ui.Select(new[]{"仅答案","简洁","标准","详细","自定义提示词"},d.AnswerStyle,v=>d.AnswerStyle=v)),
                    Ui.Field("回答范围",Ui.Select(new[]{"全部题目","仅第一题"},d.AnswerScope,v=>d.AnswerScope=v))),
                Ui.Row(Ui.Field("截图模式",Ui.Select(new[]{"单图","双图"},d.DoubleShot?"双图":"单图",v=>d.DoubleShot=v=="双图")),
                    Ui.Field("默认思考模式",Ui.Select(new[]{"关闭","开启"},d.Thinking?"开启":"关闭",v=>d.Thinking=v=="开启"))),
                Ui.Text(AiClient.SupportsThinking(s.Vision)?"当前图片模型支持请求级思考开关。":"思考开关支持阿里云 Qwen3.5–3.8 / Qwen3-VL 等模型；不支持的接口会明确提示。",12,"#64748B"),
                Ui.Row(Ui.Field("翻译目标语言",Ui.Select(new[]{"自动识别","中文","English","日本語"},d.TranslationLanguage,v=>d.TranslationLanguage=v)),
                    Ui.Field("表格平台",Ui.Select(new[]{"自动识别","Excel","WPS"},d.TablePlatform,v=>d.TablePlatform=v))),
                Ui.Field("笔试自定义规则",Ui.Input(d.Prompt,v=>d.Prompt=v,true)),
                Ui.Button("保存答题偏好",SavePracticePreferences,true))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("鼠标操作",20,"#101828",true),
                Ui.Field("左键长按 / 三击 / 四击触发",Ui.Select(new[]{"开启","关闭"},s.MouseTriggerEnabled?"开启":"关闭",v=>{s.MouseTriggerEnabled=v=="开启";input.MouseTriggerEnabled=s.MouseTriggerEnabled;Save();})),
                Ui.Field("滚轮同步笔试答案",Ui.Select(new[]{"关闭","开启"},s.WheelPractice?"开启":"关闭",v=>{s.WheelPractice=v=="开启";input.WheelPractice=s.WheelPractice;Save();})),
                Ui.Field("右键上下拖动滚动答案",Ui.Select(new[]{"关闭","开启"},s.RightDragEnabled?"开启":"关闭",v=>{s.RightDragEnabled=v=="开启";input.RightDragEnabled=s.RightDragEnabled;Save();})),
                Ui.Text("以上开关立即生效。正文始终鼠标穿透，滚轮和右键操作也会传递到底下的页面；标题栏可拖动、复制和关闭。",12,"#64748B"))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("笔试悬浮窗尺寸",20,"#101828",true),SliderField("宽度",260,1000,s.PracticeWidth,v=>{s.PracticeWidth=v;ApplyAppearance();}),SliderField("高度",180,1000,s.PracticeHeight,v=>{s.PracticeHeight=v;ApplyAppearance();}))));
            var records=Ui.Stack(Ui.Row(Ui.Text("答题历史",20,"#101828",true),Ui.Button("清空记录",()=>{
                if(practiceCts!=null){Ui.Error("请先等待回答结束。");return;}
                if(Confirm("清空全部笔试记录及关联截图？")){practiceJournal.AbandonPending("用户清空记录");foreach(var r in store.Practice)DeleteShots(r);store.Practice.Clear();store.SaveRecords();Render();}
            })));
            int pages=Math.Max(1,(store.Practice.Count+19)/20);practicePageIndex=Math.Min(practicePageIndex,pages-1);
            records.Children.Add(Ui.Row(Ui.Button("上一页",()=>{practicePageIndex=Math.Max(0,practicePageIndex-1);Render();}),Ui.Text("第 "+(practicePageIndex+1)+" / "+pages+" 页 · 共 "+store.Practice.Count+" 条",12),Ui.Button("下一页",()=>{practicePageIndex=Math.Min(pages-1,practicePageIndex+1);Render();})));
            foreach(var rec in store.Practice.Skip(practicePageIndex*20).Take(20))
            {
                var r=rec;var box=Ui.Stack(Ui.Text(r.CreatedAt+" · "+r.Status+" · "+(r.Thinking?"思考":"默认/快速"),12,"#64748B"),
                    Ui.Text(string.IsNullOrEmpty(r.Answer)?"暂无回答":r.Answer.Substring(0,Math.Min(420,r.Answer.Length)),13));
                if(!string.IsNullOrEmpty(r.Error))box.Children.Add(Ui.Text("详细原因："+r.Error,12,"#B42318"));
                box.Children.Add(Ui.Row(Ui.Button("查看全文",()=>EnsureOverlay(true).SetContent(r.Question,r.Answer+(string.IsNullOrEmpty(r.Error)?"":"\n\n详细原因："+r.Error),r.Status)),
                    Ui.Button("查看截图",()=>ShowScreenshot(r.ScreenshotPath)),Ui.Button("复制",()=>{if(!string.IsNullOrEmpty(r.Answer))Clipboard.SetText(r.Answer);}),
                    Ui.Button("删除",()=>{if(r.Status=="生成中"){Ui.Error("请先停止本次回答。");return;}if(Confirm("删除这条笔试记录？")){if(practiceJournal.Pending==r)practiceJournal.AbandonPending("用户删除记录");DeleteShots(r);store.Practice.Remove(r);store.SaveRecords();Render();}})));
                if(!string.IsNullOrEmpty(r.SecondScreenshotPath))box.Children.Add(Ui.Button("查看第二张截图",()=>ShowScreenshot(r.SecondScreenshotPath)));
                records.Children.Add(Ui.Card(box));
            }
            if(store.Practice.Count==0)records.Children.Add(Ui.Text("每次截图都会保存；双图模式的第一张也会立即写入历史。",13,"#94A3B8"));
            p.Children.Add(Ui.Card(records));return p;
        }
        string CaptureDiagnosticSummary()
        {
            int[] binding;
            string captureKey=store.Settings.ShortcutKeys.TryGetValue("Capture",out binding)?ShortcutKeys.Label(binding):"未设置";
            return "左键手势："+(input.MouseTriggerEnabled?"已开启":"已关闭")+"；识题键："+captureKey+"\n"+
                input.DiagnosticSummary()+
                "\n进入识题："+captureEnteredCount+"；截图成功："+captureScreenshotCount+"；写入历史："+captureRecordedCount+"；前置失败："+captureFailureCount+
                "\n最近阶段："+lastCaptureStage+(lastCaptureFailure.Length>0?"\n最近错误："+lastCaptureFailure:"");
        }
        void SavePracticePreferences()
        {
            if(practiceDraft==null)return;
            var previous=PracticePreferences.From(store.Settings);
            try {
                practiceDraft.Apply(store.Settings);
                store.SaveSettings();
                if(previous.DoubleShot!=store.Settings.DoubleShot)practiceJournal.AbandonPending("用户保存了新的截图模式，已保留第一张截图。");
                practiceDraft=null;globalStatus.Text="答题偏好已保存，下次截图生效。";Render();
            } catch(Exception e) {previous.Apply(store.Settings);Ui.Error("答题偏好保存失败："+e.Message);}
        }
        static ModelConfig CopyModel(ModelConfig c){return new ModelConfig{BaseUrl=c.BaseUrl,Model=c.Model,ApiKey=c.ApiKey,Protocol=c.Protocol};}
        static bool SameModel(ModelConfig a,ModelConfig b){return a.BaseUrl==b.BaseUrl&&a.Model==b.Model&&a.ApiKey==b.ApiKey;}
        async void CaptureQuestion(bool? thinkingOverride=null)
        {
            captureEnteredCount++;lastCaptureStage="已进入识题";lastCaptureFailure="";
            if(practiceCts!=null){
                lastCaptureStage="上一题正在生成";
                if(practiceCancel.RequestStop()){practiceCts.Cancel();EnsureOverlay(true).SetStatus("正在停止本次回答…");}
                else EnsureOverlay(true).SetStatus("上一题正在处理，再触发一次将停止本次回答");
                return;
            }
            var config=CopyModel(store.Settings.Vision);
            try{AiClient.Validate(config);}catch(Exception e){captureFailureCount++;lastCaptureStage="图片模型配置检查失败";lastCaptureFailure=e.Message;EnsureOverlay(true).SetContent("请先配置图片模型",e.Message,"未配置");return;}
            QaRecord record;
            try{
                lastCaptureStage="正在截图";
                byte[] shot=Native.CaptureDesktopPng(Application.Current.Windows.Cast<Window>().ToArray());
                captureScreenshotCount++;lastCaptureStage="截图成功，正在写入历史";
                record=practiceJournal.AddCapture(shot,thinkingOverride);
                captureRecordedCount++;lastCaptureStage="已写入历史";
            }catch(Exception e){captureFailureCount++;lastCaptureStage="截图或保存失败";lastCaptureFailure=e.GetType().Name+"："+e.Message;EnsureOverlay(true).SetContent("截图或保存失败",e.Message,"失败");Ui.Error("截图或保存失败："+e.Message);return;}
            if(record.Status=="等待第二张"){
                EnsureOverlay(true).SetContent("第一张已保存","切换到题目的剩余部分，再触发一次截图。","等待第二张");
                if(page=="笔试模式")Render();return;
            }
            practiceCancel.Reset();
            activePractice=record;
            var cts=new CancellationTokenSource();practiceCts=cts;
            var w=EnsureOverlay(true);w.CanCopy=false;w.SetContent("正在识别题目","",record.Thinking?"思考模式 · 正在生成":"正在生成");
            if(page=="笔试模式")Render();
            var streamed=new StringBuilder();
            string finalStatus="完成",finalAnswer="",reason="";
            try{
                var images=new List<byte[]>{File.ReadAllBytes(record.ScreenshotPath)};
                if(!string.IsNullOrEmpty(record.SecondScreenshotPath))images.Add(File.ReadAllBytes(record.SecondScreenshotPath));
                finalAnswer=await AiClient.AnswerAsync(config,record.Preferences.BuildPrompt(),"请解答截图中的题目。",images,delta=>{
                    lock(streamed){streamed.Append(delta);}
                    Dispatcher.BeginInvoke(new Action(()=>{
                        if(record.Status=="生成中"&&!cts.IsCancellationRequested){
                            lock(streamed){record.Answer=streamed.ToString();}
                            w.SetContent("截图题目",record.Answer,record.Thinking?"思考模式 · 正在生成":"正在生成");
                        }
                    }));
                },cts.Token,record.Thinking);
                cts.Token.ThrowIfCancellationRequested();
            }
            catch(OperationCanceledException){finalStatus="已终止";reason="用户再次触发识题操作，停止了本次回答。";}
            catch(TimeoutException e){finalStatus="超时";reason=e.Message;}
            catch(Exception e){finalStatus="失败";reason=AiClient.SafeError(e.Message,config.ApiKey);}
            finally{
                if(finalStatus!="完成")lock(streamed){finalAnswer=streamed.ToString();}
                record.Status=finalStatus;record.Answer=finalAnswer;record.Error=reason;
                try{practiceJournal.Finish(record,finalStatus,finalAnswer,reason);}
                catch(Exception e){globalStatus.Text="记录保存失败："+e.Message;}
                practiceCts=null;activePractice=null;cts.Dispose();practiceCancel.Reset();
                w.SetContent("截图题目",finalAnswer+(string.IsNullOrEmpty(reason)?"":"\n\n详细原因："+reason),finalStatus);
                if(page=="笔试模式")Render();
            }
        }
        StackPanel SettingsPage()
        {
            var p=Page("设置","连接你的模型，准备回答规则与面试资料。");
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("语音模型与回答模型配置",20,"#101828",true),Ui.Text("三个模型独立配置。密钥加密保存在当前 Windows 用户的本地目录，不回显旧密钥。",12,"#64748B"),Ui.Row(ModelCard("语音识别",store.Settings.Speech,true),Ui.Stack(ModelCard("AI 回答模型",store.Settings.Answer,false),ModelCard("笔试图片回答模型",store.Settings.Vision,false))))));
            var rules=Ui.Input(store.Settings.Prompt,null,true);rules.Height=170;
            var preview=Ui.Text("",12,"#64748B");
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("自定义回答规则",20,"#101828",true),Ui.Text("支持 {{material}}、{{history}}、{{question}}，留空使用内置规则。",12,"#64748B"),rules,Ui.Row(Ui.Button("保存规则",()=>{store.Settings.Prompt=rules.Text;Save();globalStatus.Text="回答规则已保存";},true),Ui.Button("预览发送内容",()=>{store.Settings.Prompt=rules.Text;preview.Text=InterviewPrompt("请介绍一个你参与过的项目。");})),preview)));
            var materials=Ui.Input(store.Settings.Materials,null,true);materials.Height=190;
            var docs=Ui.Stack();foreach(var doc in store.Settings.Documents){var d=doc;docs.Children.Add(Ui.Row(Ui.Text(d.Name+" · "+d.Content.Length+" 字",13),Ui.Button("移除",()=>{store.Settings.Documents.Remove(d);Save();Render();})));}
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("面试材料",20,"#101828",true),Ui.Field("资料使用方式",Ui.Select(new[]{"直接使用文字","检索文档"},store.Settings.MaterialMode,v=>{store.Settings.MaterialMode=v;Save();})),Ui.Text("文档模式采用本地关键词匹配选取相关段落；未命中时使用下面的文字材料。",12,"#64748B"),materials,Ui.Row(Ui.Button("保存材料",()=>{store.Settings.Materials=materials.Text;Save();globalStatus.Text="材料已保存";},true),Ui.Button("导入 Markdown / 文本",ImportDocuments)),docs)));
            var hotwords=Ui.Input(store.Settings.Hotwords,null,true);
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("专业词提示",20,"#101828",true),Ui.Text("用于 fun-asr-realtime 的上下文提示，最多 400 字；其他协议不发送该字段。",12,"#64748B"),hotwords,Ui.Button("保存热词",()=>{store.Settings.Hotwords=hotwords.Text.Substring(0,Math.Min(400,hotwords.Text.Length));Save();},true))));
            p.Children.Add(ShortcutsCard());
            return p;
        }
        FrameworkElement ShortcutsCard()
        {
            var panel=Ui.Stack(Ui.Text("自定义快捷键",20,"#101828",true),Ui.Text("点击格子按键，或录制 1～3 个键，松开自动保存；Esc 取消。点击‘鼠标’选择左/右/中键、侧键或滚轮，也可在录制时把鼠标停在这一行操作。每组可含一个鼠标操作与键盘键。原按键和鼠标事件仍传给其他软件。",12,"#64748B"),Ui.Text("自定义组合使用左键时，暂停固定的左键三击/四击/长按识题；使用右键时，暂停右键拖动滚动。清空对应绑定即可恢复原功能。滚轮快捷键仍会同步滚动已开启的答案窗。",12,"#64748B"));
            for(int i=0;i<ShortcutKeys.Actions.Length;i++)panel.Children.Add(ShortcutRow(ShortcutKeys.Actions[i],ShortcutKeys.Labels[i]));
            panel.Children.Add(Ui.Field("滚轮同步面试答案",Ui.Select(new[]{"关闭","开启"},store.Settings.WheelInterview?"开启":"关闭",v=>{store.Settings.WheelInterview=v=="开启";input.WheelInterview=store.Settings.WheelInterview;Save();})));
            panel.Children.Add(Ui.Field("滚轮同步笔试答案",Ui.Select(new[]{"关闭","开启"},store.Settings.WheelPractice?"开启":"关闭",v=>{store.Settings.WheelPractice=v=="开启";input.WheelPractice=store.Settings.WheelPractice;Save();})));
            panel.Children.Add(Ui.Field("右键拖动滚动笔试答案",Ui.Select(new[]{"关闭","开启"},store.Settings.RightDragEnabled?"开启":"关闭",v=>{store.Settings.RightDragEnabled=v=="开启";input.RightDragEnabled=store.Settings.RightDragEnabled;Save();})));
            panel.Children.Add(Ui.Text("滚轮同步默认开启：鼠标停在屏幕任意位置，都能滚动已显示的对应悬浮窗；两窗同时显示时同步滚动，原页面也会收到滚轮。",12,"#64748B"));return Ui.Card(panel);
        }
        FrameworkElement ShortcutRow(string action,string label)
        {
            int[] keys;if(!store.Settings.ShortcutKeys.TryGetValue(action,out keys))keys=ShortcutKeys.Default(action);
            return new ShortcutEditor(label,keys,updated=>{input.SetHotkey(action,updated);store.Settings.ShortcutKeys[action]=(int[])updated.Clone();Save();globalStatus.Text=label+"快捷键已保存";},suspended=>input.ShortcutsSuspended=suspended);
        }
        FrameworkElement ModelCard(string title,ModelConfig config,bool speech)
        {
            var url=Ui.Input(config.BaseUrl);var model=Ui.Input(config.Model);var key=new PasswordBox{Height=36,Padding=new Thickness(10),Margin=new Thickness(0,5,0,8)};
            var box=Ui.Stack(Ui.Row(Ui.Text(title,17,"#101828",true),Ui.Text(ConfigStatus(config),12,"#175CD3")));
            string protocol=config.Protocol;
            if(speech)box.Children.Add(Ui.Field("接口协议",Ui.Select(new[]{"OpenAI","DashScope"},protocol,v=>protocol=v)));
            box.Children.Add(Ui.Field("Base URL / 实时 WebSocket 地址",url));box.Children.Add(Ui.Field("模型名称",model));box.Children.Add(Ui.Field("新 API Key（留空保留原密钥）",key));
            if(speech)box.Children.Add(Ui.Text("OpenAI：分段 WAV → /audio/transcriptions；DashScope：实时 run-task 协议。\nDashScope 地址示例：wss://dashscope.aliyuncs.com/api-ws/v1/inference",12,"#64748B"));
            box.Children.Add(Ui.Row(Ui.Button("保存配置",()=>{config.BaseUrl=url.Text.Trim();config.Model=model.Text.Trim();config.Protocol=protocol;if(key.Password.Length>0)config.ApiKey=key.Password;Save();key.Clear();globalStatus.Text=title+"已保存，建议运行检测";},true),Ui.Button("清除配置",()=>{if(Confirm("清除"+title+"的模型、地址和密钥？")){config.BaseUrl="";config.Model="";config.ApiKey="";Save();Render();}})));
            return Ui.Card(box);
        }
        void ImportDocuments()
        {
            var dialog=new OpenFileDialog{Filter="资料文档|*.md;*.txt",Multiselect=true};if(dialog.ShowDialog()!=true)return;
            try{foreach(var path in dialog.FileNames){if(new FileInfo(path).Length>2*1024*1024)throw new Exception("单个文档不超过 2 MB："+Path.GetFileName(path));store.Settings.Documents.Add(new MaterialDocument{Name=Path.GetFileName(path),Content=File.ReadAllText(path)});}Save();Render();}catch(Exception e){Ui.Error(e.Message);}
        }
        StackPanel AppearancePage()
        {
            var s=store.Settings;var p=Page("悬浮窗设置","两个悬浮窗共用颜色与排版，尺寸分别保存。仅标题栏可操作，正文鼠标穿透；请在此调整尺寸。修改实时生效并自动保存。");
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("悬浮窗整体外观",20,"#101828",true),Ui.Row(Ui.Button("预览面试窗口",()=>EnsureOverlay(false)),Ui.Button("预览笔试窗口",()=>EnsureOverlay(true))),ColorField("背景颜色",s.BackgroundColor,v=>s.BackgroundColor=v),SliderField("背景不透明度",.05,1,s.BackgroundOpacity,v=>{s.BackgroundOpacity=v;ApplyAppearance();}),ColorField("答案文字颜色",s.TextColor,v=>s.TextColor=v),SliderField("文字不透明度",.2,1,s.TextOpacity,v=>{s.TextOpacity=v;ApplyAppearance();}),SliderField("答案字号",11,30,s.FontSize,v=>{s.FontSize=v;ApplyAppearance();}),SliderField("行距倍数",1,2.2,s.LineHeight,v=>{s.LineHeight=v;ApplyAppearance();}))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("问题块外观",20,"#101828",true),ColorField("问题背景颜色",s.QuestionBackground,v=>s.QuestionBackground=v),SliderField("问题背景不透明度",0,1,s.QuestionBackgroundOpacity,v=>{s.QuestionBackgroundOpacity=v;ApplyAppearance();}),ColorField("问题文字颜色",s.QuestionColor,v=>s.QuestionColor=v),SliderField("问题文字不透明度",.2,1,s.QuestionOpacity,v=>{s.QuestionOpacity=v;ApplyAppearance();}),SliderField("问题字号",11,30,s.QuestionFontSize,v=>{s.QuestionFontSize=v;ApplyAppearance();}),SliderField("正在听时背景不透明度",0,1,s.ListeningOpacity,v=>{s.ListeningOpacity=v;ApplyAppearance();}))));
            p.Children.Add(OverlaySizeCard(false));
            p.Children.Add(OverlaySizeCard(true));
            p.Children.Add(Ui.Card(Ui.Button("恢复外观默认",()=>{s.BackgroundColor="#172033";s.BackgroundOpacity=.85;s.TextColor="#F8FAFC";s.TextOpacity=1;s.FontSize=15;s.LineHeight=1.5;s.QuestionColor="#93C5FD";s.QuestionOpacity=1;ApplyAppearance();Render();})));
            return p;
        }
        FrameworkElement OverlaySizeCard(bool practice)
        {
            var s=store.Settings;
            return Ui.Card(Ui.Stack(Ui.Text((practice?"笔试":"面试")+"悬浮窗尺寸与位置",20,"#101828",true),
                SliderField("宽度（px）",260,1000,practice?s.PracticeWidth:s.InterviewWidth,v=>{if(practice)s.PracticeWidth=v;else s.InterviewWidth=v;ApplyAppearance();}),
                SliderField("高度（px）",180,1000,practice?s.PracticeHeight:s.InterviewHeight,v=>{if(practice)s.PracticeHeight=v;else s.InterviewHeight=v;ApplyAppearance();}),
                Ui.Row(Ui.Button("恢复默认尺寸",()=>{if(practice){s.PracticeWidth=540;s.PracticeHeight=620;}else{s.InterviewWidth=420;s.InterviewHeight=520;}ApplyAppearance();Render();}),
                    Ui.Button("移到主屏幕中央",()=>{var w=EnsureOverlay(practice);w.Left=(SystemParameters.WorkArea.Width-w.Width)/2+SystemParameters.WorkArea.Left;w.Top=(SystemParameters.WorkArea.Height-w.Height)/2+SystemParameters.WorkArea.Top;}))));
        }
        FrameworkElement ColorField(string label,string value,Action<string> setter){var b=Ui.Button(value,()=>{using(var d=new Forms.ColorDialog()){try{d.Color=System.Drawing.ColorTranslator.FromHtml(value);}catch{}if(d.ShowDialog()==Forms.DialogResult.OK){setter("#"+d.Color.R.ToString("X2")+d.Color.G.ToString("X2")+d.Color.B.ToString("X2"));ApplyAppearance();Render();}}});return Ui.Field(label,b);}
        FrameworkElement SliderField(string title,double min,double max,double value,Action<double> changed){var label=Ui.Text(title+"  "+value.ToString("0.##"),13);var slider=new Slider{Minimum=min,Maximum=max,Value=value,Margin=new Thickness(0,8,0,14)};slider.ValueChanged+=(s,e)=>{label.Text=title+"  "+e.NewValue.ToString("0.##");changed(e.NewValue);};return Ui.Stack(label,slider);}
        void ApplyAppearance(){applyingAppearance=true;try{if(interviewWindow!=null)interviewWindow.ApplySettings(store.Settings);if(practiceWindow!=null)practiceWindow.ApplySettings(store.Settings);}finally{applyingAppearance=false;}Save();}
        StackPanel HistoryPage()
        {
            var p=Page("面试记录","按场次保存问题与回答，点击名称旁的编辑按钮重命名。");
            p.Children.Add(Ui.Row(Ui.Text("共 "+store.Sessions.Count+" 场 · "+store.Sessions.Sum(s=>s.Records.Count)+" 轮问答",14,"#64748B"),Ui.Button("清空记录",()=>{if(running){Ui.Error("请先关闭语音服务。");return;}if(Confirm("清空全部面试记录？")){store.Sessions.Clear();store.SaveRecords();Render();}})));
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(310)});grid.ColumnDefinitions.Add(new ColumnDefinition());
            var list=new StackPanel();var detail=new StackPanel{Margin=new Thickness(15,0,0,0)};
            Action<InterviewSession> select=session=>{detail.Children.Clear();detail.Children.Add(Ui.Text(session.Name,20,"#101828",true));foreach(var r in session.Records){detail.Children.Add(Ui.Card(Ui.Stack(Ui.Text(r.Question,15,"#175CD3",true),Ui.Text(r.Answer??"",14),Ui.Text(r.CreatedAt+" · "+r.Status,11,"#94A3B8"),Ui.Button("复制回答",()=>Clipboard.SetText(r.Answer??"")))));}if(session.Records.Count==0)detail.Children.Add(Ui.Text("这场面试还没有问答。",13,"#94A3B8"));};
            foreach(var item in store.Sessions){var session=item;var name=Ui.Input(session.Name);name.Visibility=Visibility.Collapsed;
                var title=Ui.Button(session.Name,()=>select(session));
                Action commit=()=>{var n=name.Text.Trim();if(n.Length==0){Ui.Error("名称不能为空。");return;}session.Name=n.Substring(0,Math.Min(100,n.Length));title.Content=session.Name;name.Visibility=Visibility.Collapsed;store.SaveRecords();select(session);};
                name.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter)commit();if(e.Key==System.Windows.Input.Key.Escape)name.Visibility=Visibility.Collapsed;};
                list.Children.Add(Ui.Card(Ui.Stack(title,Ui.Text(session.StartedAt+"\n"+(string.IsNullOrEmpty(session.EndedAt)?"进行中":"结束于 "+session.EndedAt)+" · "+session.Records.Count+" 轮",11,"#64748B"),name,Ui.Row(Ui.Button("重命名",()=>{name.Visibility=Visibility.Visible;name.Text=session.Name;name.Focus();name.SelectAll();}),Ui.Button("保存",()=>{if(name.IsVisible)commit();}),Ui.Button("删除",()=>{if(session==current){Ui.Error("请先结束当前面试。");return;}if(Confirm("删除「"+session.Name+"」及其全部问答？")){store.Sessions.Remove(session);store.SaveRecords();Render();}})))));
            }
            var left=new ScrollViewer{Content=list,MaxHeight=620,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};var right=new ScrollViewer{Content=detail,MaxHeight=620,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};grid.Children.Add(left);Grid.SetColumn(right,1);grid.Children.Add(right);p.Children.Add(grid);if(store.Sessions.Count>0)select(store.Sessions[0]);else p.Children.Add(Ui.Card(Ui.Text("还没有面试记录。开启一次服务后，将自动创建一场面试。",14,"#94A3B8")));return p;
        }
        StackPanel HelpPage()
        {
            var p=Page("使用教程","先配置并检测，再开始使用。当前为 Windows 本地桌面版。");
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("01  连接你的模型",20,"#175CD3",true),Ui.Text("在设置页分别填写语音识别、回答、图片模型的地址、模型名和密钥。只有服务商确实支持对应协议时才可调用，名称相同不代表接口兼容。只使用语音时可不配图片模型。",14))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("02  检测并开启语音",20,"#175CD3",true),Ui.Text("一键检测会发送少量真实请求。开启服务后仅采集默认播放设备的声音；不会打开麦克风。OpenAI 协议按语音停顿上传 WAV，DashScope 协议持续传送实时音频。使用耳机不影响回环采集。",14))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("03  截图解题",20,"#175CD3",true),Ui.Text("先在笔试页运行一键检测。1 秒内三击按默认模式回答，四击临时思考；三击等待本轮 1 秒结束，避免四击重复触发。鼠标左键长按 2～不足 5 秒为快速模式，至少 5 秒为思考模式，松开后截图。识题快捷键短按按默认模式，长按至少 1 秒仅本题思考。双图模式第 1 张立即保存，第 2 张收齐后一起回答。生成中再次触发先提示，第二次主动触发停止本次回答。答题偏好修改后需点击保存。",14))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("04  窗口与共享",20,"#175CD3",true),Ui.Text("主窗口与两个悬浮窗均请求 Windows 排除屏幕捕获。截题时还会暂时隐藏自己的窗口。是否被腾讯会议或飞书共享取决于系统与会议软件的捕获方式，使用前应在接收端验证。半透明不等于共享不可见。关闭主窗口会隐藏到托盘，右键托盘可彻底退出。",14))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("05  资料与数据",20,"#175CD3",true),Ui.Text("少量资料直接粘贴；较多资料导入 Markdown 或文本，选择本地关键词检索。材料应保留真实经历，区分个人经历与岗位要求。音频发送到语音服务，问题与相关资料发送到回答服务，截图发送到图片服务。密钥使用 Windows 用户加密，历史与截图保存在本机。费用以服务商账单为准。",14),Ui.Text("数据目录："+store.DataDirectory,12,"#64748B"))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("06  连续面试与鼠标快捷键",20,"#175CD3",true),Ui.Text("面试问答逐轮追加，过滤单独的简短应声。回看旧答案时不会自动跳到底部，标题栏‘最新’可恢复跟随。追问参考本场最近问答及较早摘录，不把参考答案当成你已说过的事实。设置页每行的‘鼠标’按钮支持左/右/中键、两个侧键和滚轮方向，也可搭配键盘键；组合满三格时先清空再设置。自定义左键/右键会分别暂停原左键识题手势/右键拖动，清空对应绑定后恢复。",14))));
            p.Children.Add(Ui.Card(Ui.Stack(Ui.Text("当前实现范围",20,"#101828",true),Ui.Text("已包含核心工作台、笔试、配置、外观和本地记录。快捷键支持录制；暂未加入双端模式、自动更新、向量检索、行业词库管理。笔试支持阿里云 Qwen 混合思考模型的本题思考开关。数学公式保留原始文本，代码块支持基础高亮和自动换行。",13,"#64748B"))));return p;
        }
        async void RunDiagnostics()
        {
            diagnostic="正在检查本地读写与模型连接…";Render();var lines=new List<string>();
            try{store.SaveSettings();store.SaveRecords();lines.Add("✓ 本地存储");}catch(Exception e){lines.Add("✗ 本地存储："+e.Message);}
            try{using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(25))){await AiClient.AnswerAsync(store.Settings.Answer,"请仅回答 OK","连接测试",null,null,cts.Token);lines.Add("✓ 文字回答模型");}}catch(Exception e){lines.Add("✗ 回答模型："+e.Message);}
            try{using(var probe=new LoopbackCapture()){probe.Start();await Task.Delay(250);probe.Stop();lines.Add("✓ 默认播放设备已打开（请另行播放语音确认）");}}catch(Exception e){lines.Add("✗ 声音设备："+e.Message);}
            try{using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20))){if(store.Settings.Speech.Protocol=="DashScope"){using(var speech=new RealtimeSpeech()){await speech.StartAsync(store.Settings.Speech,(t,f)=>{},e=>{},cts.Token);await speech.StopAsync();}}else{await AiClient.TranscribeAsync(store.Settings.Speech,new byte[32000],cts.Token);}lines.Add("✓ 语音接口请求成功");}}catch(Exception e){lines.Add("✗ 语音接口："+e.Message);}
            lines.Add("图片模型请在笔试页单独检测。共享排除需在会议接收端验证。");diagnostic=string.Join("\n",lines);if(page=="面试助手")Render();
        }
        async void TestVision()
        {
            if(testingVision)return;
            testingVision=true;visionDiagnostic="正在验证图片输入与识题回答…";
            var config=CopyModel(store.Settings.Vision);testedVision=config;
            if(page=="笔试模式")Render();
            try {
                AiClient.Validate(config);
                var probe=new VisionProbe();
                using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(30))){
                    string result=await AiClient.AnswerAsync(config,"识别图片中的算式，计算结果。仅输出一个十进制整数，不要解释或代码块。","请计算图片中的算式。",new List<byte[]>{probe.Image},null,cts.Token,false);
                    if(!probe.Accepts(result))throw new InvalidOperationException("接口已返回，但未正确读出测试图片并计算结果。请检查模型的图片能力。返回："+AiClient.SafeError(result,config.ApiKey));
                    visionDiagnostic="模型可用，可以开始识题和回答";
                }
            }
            catch(OperationCanceledException){visionDiagnostic="检测超时（30 秒），请检查连接或稍后重试。";}
            catch(Exception e){visionDiagnostic="检测失败："+AiClient.SafeError(e.Message,config.ApiKey);}
            finally{testingVision=false;if(page=="笔试模式")Render();}
        }
        bool Confirm(string text){return MessageBox.Show(this,text,"面试小柯基",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
        void DeleteShots(QaRecord r){foreach(var path in new[]{r.ScreenshotPath,r.SecondScreenshotPath}){if(!string.IsNullOrEmpty(path)&&Path.GetFullPath(path).StartsWith(Path.GetFullPath(store.DataDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(path))File.Delete(path);}}
        void ShowScreenshot(string path){if(string.IsNullOrEmpty(path)||!File.Exists(path))return;var w=new Window{Title="截图预览",Width=900,Height=650,WindowStartupLocation=WindowStartupLocation.CenterOwner,Owner=this};w.SourceInitialized+=(s,e)=>Native.ProtectWindow(w);var image=new System.Windows.Controls.Image{Source=new System.Windows.Media.Imaging.BitmapImage(new Uri(path)),Stretch=Stretch.Uniform};w.Content=image;w.Show();}
        void Exit(){if(exiting)return;exiting=true;StopInterview();if(practiceCts!=null){practiceCts.Cancel();if(activePractice!=null)try{practiceJournal.Finish(activePractice,"已终止",activePractice.Answer,"用户退出程序，已保留截图和已有回答。");}catch{}}pulse.Stop();overlayWatchdog.Stop();input.Dispose();tray.Visible=false;tray.Dispose();if(interviewWindow!=null){interviewWindow.AllowClose=true;interviewWindow.Close();}if(practiceWindow!=null){practiceWindow.AllowClose=true;practiceWindow.Close();}Application.Current.Shutdown();}
    }
}





