using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using InterviewCorgi;

class GlobalInputProbe
{
    static readonly string Dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verification");
    static readonly string Stop=Path.Combine(Dir,"input-probe.stop");
    static readonly string Report=Path.Combine(Dir,"input-probe.txt");
    static readonly string InputReport=Path.Combine(Dir,"input-probe-target.txt");
    [STAThread]static void Main(string[] args)
    {
        Native.EnableDpiAwareness();Directory.CreateDirectory(Dir);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        if(args.Contains("--observe")){Observe(app);return;}
        if(File.Exists(Stop))File.Delete(Stop);
        var w=new Window{Title="输入验证 · 其他软件窗口",Width=1120,Height=600,Left=30,Top=50,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Background=Brushes.White};
        var canvas=new Canvas();w.Content=canvas;
        Add(canvas,new TextBlock{Text="外部输入窗口：中键点击触发测试切换，原事件仍由此窗口接收；滚轮同步答案。\n仅使用样例，不调用模型。",FontSize=16},20,15);
        var input=new TextBox{Width=360,Height=50,FontSize=22,VerticalContentAlignment=VerticalAlignment.Center};Add(canvas,input,40,85);
        var list=new StackPanel();for(int i=1;i<=80;i++)list.Children.Add(new TextBlock{Text="外部列表第 "+i+" 行",FontSize=17,Height=32});
        var scroller=new ScrollViewer{Width=360,Height=285,Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Visible};Add(canvas,scroller,40,165);
        var report=new TextBlock{FontSize=13,TextWrapping=TextWrapping.Wrap,Width=1060};Add(canvas,report,25,465);
        var done=new Button{Content="完成验证并关闭",Width=190,Height=40};done.Click+=(s,e)=>w.Close();Add(canvas,done,40,550);
        int middleClicks=0;Action save=()=>File.WriteAllText(InputReport,"外部输入="+input.Text+"\n外部列表偏移="+scroller.VerticalOffset.ToString("0.0")+"\n外部中键次数="+middleClicks);input.TextChanged+=(s,e)=>save();scroller.ScrollChanged+=(s,e)=>save();w.PreviewMouseDown+=(s,e)=>{if(e.ChangedButton==System.Windows.Input.MouseButton.Middle){middleClicks++;save();}};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};timer.Tick+=(s,e)=>{try{if(File.Exists(Report))report.Text=File.ReadAllText(Report);}catch(IOException){}};
        w.Loaded+=(s,e)=>{save();Process.Start(new ProcessStartInfo{FileName=Process.GetCurrentProcess().MainModule.FileName,Arguments="--observe",WindowStyle=ProcessWindowStyle.Hidden});timer.Start();};
        w.Closed+=(s,e)=>{timer.Stop();File.WriteAllText(Stop,"stop");app.Shutdown();};app.Run(w);
    }
    static void Add(Canvas canvas,UIElement element,double left,double top){Canvas.SetLeft(element,left);Canvas.SetTop(element,top);canvas.Children.Add(element);}
    static ScrollViewer Scroller(OverlayWindow w){return (ScrollViewer)typeof(OverlayWindow).GetField("scroll",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);}
    static void Observe(Application app)
    {
        var settings=new AppSettings{InterviewWidth=260,InterviewHeight=320,PracticeWidth=260,PracticeHeight=320};
        var voice=new OverlayWindow("滚轮验证面试",false,settings){Left=650,Top=100};var practice=new OverlayWindow("滚轮验证笔试",true,settings){Left=950,Top=100};
        string answer=string.Join("\n",Enumerable.Range(1,100).Select(i=>"样例答案第 "+i+" 行：滚轮测试内容"));voice.Show();practice.Show();voice.SetContent("面试样例",answer,"完成");practice.SetContent("笔试样例",answer,"完成");
        int switched=0,service=0,pause=0,wheels=0;bool listening=false;int[] binding={4};
        var input=new GlobalInput{WheelInterview=true,WheelPractice=true,MouseTriggerEnabled=false};input.SetHotkey("Double",binding);
        input.DoubleRequested+=()=>switched++;input.ServiceRequested+=()=>{service++;listening=!listening;};input.PauseRequested+=()=>pause++;
        input.WheelScroll+=delta=>{wheels++;voice.ScrollWheel(delta);practice.ScrollWheel(delta);};input.Start();
        var control=new Window{Title="输入验证 · 三格快捷键设置",Width=670,Height=170,Left=430,Top=490,ResizeMode=ResizeMode.NoResize,Background=Brushes.White};
        var panel=new StackPanel{Margin=new Thickness(12)};control.Content=panel;
        panel.Children.Add(new ShortcutEditor("切换单图 / 双图",binding,keys=>{input.SetHotkey("Double",keys);binding=keys;},s=>input.ShortcutsSuspended=s));
        panel.Children.Add(new TextBlock{Text="本窗口只修改测试快捷键，不保存用户设置。Ctrl+Alt+S 测试启停，Ctrl+Alt+L 测试暂停。",TextWrapping=TextWrapping.Wrap,FontSize=12});control.Show();
        app.Dispatcher.BeginInvoke(new Action(()=>{Scroller(voice).ScrollToVerticalOffset(600);Scroller(practice).ScrollToVerticalOffset(600);}),DispatcherPriority.ApplicationIdle);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};DateTime start=DateTime.UtcNow;
        timer.Tick+=(s,e)=>{
            string status="切换次数="+switched+"; 启停次数="+service+"; 监听="+listening+"; 暂停次数="+pause+"; 滚轮事件="+wheels+"\n面试偏移="+Scroller(voice).VerticalOffset.ToString("0.0")+"; 笔试偏移="+Scroller(practice).VerticalOffset.ToString("0.0")+"; 当前快捷键="+ShortcutKeys.Label(binding);
            try{File.WriteAllText(Report,status);}catch(IOException){}
            if(File.Exists(Stop)||(DateTime.UtcNow-start).TotalMinutes>15){timer.Stop();input.Dispose();voice.AllowClose=true;practice.AllowClose=true;voice.Close();practice.Close();control.Close();app.Shutdown();}
        };timer.Start();app.Run();
    }
}
