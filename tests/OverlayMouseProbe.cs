using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using InterviewCorgi;

class OverlayMouseProbe
{
    static readonly string Result=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verification","mouse-probe.txt");
    static readonly string Stop=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verification","mouse-probe.stop");
    [STAThread]static void Main(string[] args)
    {
        Native.EnableDpiAwareness();
        Directory.CreateDirectory(Path.GetDirectoryName(Result));
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        if(args.Contains("--overlays")){ShowOverlays(app);return;}
        if(File.Exists(Stop))File.Delete(Stop);
        int[] count=new int[4];
        var window=new Window{Title="鼠标穿透验证 · 底层测试窗口",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            Left=100,Top=100,Width=1000,Height=600,Background=Brushes.White};
        var canvas=new Canvas();window.Content=canvas;
        var label=new TextBlock{Text="仅测试样例窗口，不读取设置、不截图、不调用模型。\n请点击覆盖区域内的按钮，检查两个悬浮窗是否穿透。",FontSize=18,Margin=new Thickness(25)};canvas.Children.Add(label);
        string[] names={"面试正文下方按钮","笔试正文下方按钮","面试右下角","笔试右下角"};
        for(int i=0;i<4;i++){
            int slot=i;var button=new Button{Content=names[i]+"：0",Width=i<2?260:140,Height=55,FontSize=17};
            Canvas.SetLeft(button,i<2?70+i*500:200+(i-2)*500);Canvas.SetTop(button,i<2?180:360);
            button.Click+=(s,e)=>{count[slot]++;button.Content=names[slot]+"："+count[slot];File.WriteAllText(Result,string.Join("\n",names.Select((n,j)=>n+"="+count[j])));};canvas.Children.Add(button);
        }
        var done=new Button{Content="完成测试并关闭",Width=220,Height=50,FontSize=17};Canvas.SetLeft(done,390);Canvas.SetTop(done,520);
        done.Click+=(s,e)=>window.Close();canvas.Children.Add(done);
        window.Closed+=(s,e)=>{File.WriteAllText(Stop,"stop");app.Shutdown();};
        window.Loaded+=(s,e)=>{File.WriteAllText(Result,string.Join("\n",names.Select(n=>n+"=0")));Process.Start(new ProcessStartInfo{FileName=Process.GetCurrentProcess().MainModule.FileName,Arguments="--overlays",WindowStyle=ProcessWindowStyle.Hidden});};
        app.Run(window);
    }
    static void ShowOverlays(Application app)
    {
        var settings=new AppSettings{InterviewWidth=300,InterviewHeight=350,PracticeWidth=300,PracticeHeight=350,FontSize=15};
        var voice=new OverlayWindow("验证面试悬浮窗",false,settings){Left=150,Top=180};
        var practice=new OverlayWindow("验证笔试悬浮窗",true,settings){Left=650,Top=180};
        string answer="```python\nresult = [process_interview_question(question, context, include_examples=True) for question in questions if question.is_available()]\n```\n答案区域应穿透，只有标题栏接收鼠标。";
        voice.Show();practice.Show();voice.SetContent("示例问题",answer,"完成");practice.SetContent("示例题目",answer,"完成");
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};DateTime started=DateTime.UtcNow;
        timer.Tick+=(s,e)=>{if(File.Exists(Stop)||(DateTime.UtcNow-started).TotalMinutes>10){timer.Stop();voice.AllowClose=true;practice.AllowClose=true;voice.Close();practice.Close();app.Shutdown();}};
        timer.Start();app.Run();
    }
}
