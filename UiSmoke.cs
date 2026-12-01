using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace InterviewCorgi
{
    public static class UiSmoke
    {
        public static void Run(string dir,bool checkNative=true)
        {
            Directory.CreateDirectory(dir);
            MainWindow main=null;
            var report=new StringBuilder();
            try
            {
                var store=new AppStore(Path.Combine(dir,"test-data"));
                store.Settings.InterviewWidth=420;store.Settings.InterviewHeight=520;store.Settings.PracticeWidth=540;store.Settings.PracticeHeight=620;
                var sample=new InterviewSession{Name="示例 · 后端开发面试",EndedAt=DateTime.Now.ToString("s")};sample.Records.Add(new QaRecord{Question="如何设计一个可靠的任务队列？",Answer="先明确投递语义，再考虑重试、幂等处理与监控。",Status="完成"});store.Sessions.Clear();store.Sessions.Add(sample);
                main=new MainWindow(store,true);main.Show();
                int index=0;
                foreach(string page in new[]{"面试助手","笔试模式","设置","悬浮窗设置","面试记录","使用教程"})
                {
                    typeof(MainWindow).GetMethod("Navigate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,new object[]{page});
                    Pump();Save(main,Path.Combine(dir,(++index)+"-"+page+".png"));report.AppendLine("PASS 页面渲染："+page);
                }
                var overlay=new OverlayWindow("笔试答案",true,store.Settings);overlay.Show();overlay.SetContent("输出 2 到 100 之间的素数","## 答案\n```python\ndef is_prime(n):\n    return n > 1 and all(n % i for i in range(2, int(n ** 0.5) + 1))\n\nprint([n for n in range(2, 101) if is_prime(n)])\n```\n## 解析\n1. 排除小于 2 的整数。\n2. 检查到平方根，保留没有因子的数。","完成");Pump();Save(overlay,Path.Combine(dir,"7-overlay.png"));report.AppendLine("PASS 代码块与答案悬浮窗渲染；系统捕获排除设置="+overlay.CaptureProtected);
                CheckOverlay(main,overlay,dir,report);
                overlay.AllowClose=true;overlay.Close();Pump();report.AppendLine("PASS 关闭悬浮窗及标题栏");
                var interviewOverlay=new OverlayWindow("面试答案",false,store.Settings);interviewOverlay.Show();
                CheckOverlay(main,interviewOverlay,dir,report);interviewOverlay.AllowClose=true;interviewOverlay.Close();Pump();
                CheckSizes(main,store,report);
                CheckPreferences(main,store,report);
                CheckConversation(main,store,dir,report);
                var shortcutCard=(FrameworkElement)typeof(MainWindow).GetMethod("ShortcutsCard",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(main,null);
                main.Content=shortcutCard;Pump();Save(main,Path.Combine(dir,"9-shortcuts.png"));
                Require(Children<ShortcutEditor>(shortcutCard).Count()==13,"快捷键编辑行缺失");
                Require(Children<ShortcutEditor>(shortcutCard).All(row=>Children<TextBox>(row).Count()==3),"每行应有三个按键格子");
                report.AppendLine("PASS 十三项快捷键均提供三格输入、录制和清空");
                if(checkNative){string native=NativeSelfTest.Run(dir);report.AppendLine(native);if(native.Contains("FAIL"))Environment.ExitCode=1;}
            }
            catch(Exception e){report.AppendLine("FAIL "+e);Environment.ExitCode=1;}
            finally{File.WriteAllText(Path.Combine(dir,checkNative?"ui-smoke.txt":"render-pages.txt"),report.ToString(),Encoding.UTF8);if(main!=null)typeof(MainWindow).GetMethod("Exit",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(main,null);}
        }
        static void Pump(){Application.Current.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));}
        static void Save(Window w,string path){w.UpdateLayout();var visual=(FrameworkElement)w.Content;var bmp=new RenderTargetBitmap((int)visual.ActualWidth,(int)visual.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(visual);var overlay=w as OverlayWindow;if(overlay!=null&&overlay.HeaderWindow!=null)bmp.Render((Visual)overlay.HeaderWindow.Content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(path))encoder.Save(f);}
        static void Require(bool value,string reason){if(!value)throw new Exception(reason);}
        static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
        {
            if(root is T)yield return (T)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var item in Children<T>(VisualTreeHelper.GetChild(root,i)))yield return item;
        }
        static void CheckOverlay(MainWindow main,OverlayWindow overlay,string dir,StringBuilder report)
        {
            overlay.Left=main.Left+80;overlay.Top=main.Top+100;overlay.Width=540;overlay.Height=420;
            string longWord=new string('W',240);
            overlay.SetContent("很长的问题 "+longWord,"```python\n    print(\""+longWord+"\")\n```\nhttps://example.com/"+longWord,"完成");Pump();
            var code=Children<TextBlock>((DependencyObject)overlay.Content).First(t=>t.FontFamily.Source=="Consolas");double wideHeight=code.ActualHeight;
            overlay.Width=260;Pump();overlay.UpdateLayout();
            Require(code.TextWrapping==TextWrapping.Wrap&&code.ActualHeight>wideHeight,"缩窄窗口后代码未自动换行");
            foreach(var text in Children<TextBlock>((DependencyObject)overlay.Content)){
                var position=text.TranslatePoint(new Point(0,0),overlay);
                Require(position.X>=-1&&position.X+text.ActualWidth<=overlay.ActualWidth+1,"内容超出悬浮窗宽度");
            }
            Require(Children<ScrollViewer>((DependencyObject)overlay.Content).All(s=>s.HorizontalScrollBarVisibility==ScrollBarVisibility.Disabled),"存在横向滚动");
            Require(overlay.ResizeMode==ResizeMode.NoResize&&overlay.HeaderWindow.ResizeMode==ResizeMode.NoResize&&!Children<System.Windows.Controls.Primitives.Thumb>((DependencyObject)overlay.Content).Any(),"仍有可交互的缩放手柄");
            Save(overlay,Path.Combine(dir,"8-"+overlay.Title+"-wrap.png"));report.AppendLine("PASS "+overlay.Title+" 260px 窄窗：代码、长链接、问题自动换行且无横向溢出、无缩放手柄");
            IntPtr body=new WindowInteropHelper(overlay).Handle,title=new WindowInteropHelper(overlay.HeaderWindow).Handle;
            Require((GetWindowLongPtr(body,-20).ToInt64()&0x20)!=0&&(GetWindowLongPtr(title,-20).ToInt64()&0x20)==0,"正文/标题栏穿透样式错误");
            var inside=overlay.PointToScreen(new Point(120,100));var top=overlay.PointToScreen(new Point(120,15));
            IntPtr bodyTarget=WindowFromPoint(new POINT{X=(int)inside.X,Y=(int)inside.Y});
            IntPtr titleTarget=WindowFromPoint(new POINT{X=(int)top.X,Y=(int)top.Y});
            Require(bodyTarget==new WindowInteropHelper(main).Handle,"正文未穿透到预期的底层窗口");
            Require(titleTarget==title,"标题栏不可命中");
            var corner=overlay.PointToScreen(new Point(overlay.ActualWidth-12,overlay.ActualHeight-12));
            Require(WindowFromPoint(new POINT{X=(int)corner.X,Y=(int)corner.Y})==bodyTarget,"右下角仍拦截鼠标");
            report.AppendLine("PASS "+overlay.Title+" Windows 命中检查：正文和右下角穿透到底层窗口、标题栏可操作");
            overlay.Hide();Pump();Require(!overlay.HeaderWindow.IsVisible,"隐藏正文后标题栏残留");
            overlay.Show();Pump();Require(overlay.HeaderWindow.IsVisible&&Math.Abs(overlay.HeaderWindow.Width-overlay.Width)<1,"重新显示/尺寸同步失败");
            overlay.HeaderWindow.Left+=30;Pump();Require(Math.Abs(overlay.Left-overlay.HeaderWindow.Left)<1,"拖动标题栏未同步正文");
            report.AppendLine("PASS "+overlay.Title+" 标题栏随正文隐藏、恢复、缩放和移动");
        }
        static void CheckSizes(MainWindow main,AppStore store,StringBuilder report)
        {
            var ensure=typeof(MainWindow).GetMethod("EnsureOverlay",BindingFlags.NonPublic|BindingFlags.Instance);
            var voice=(OverlayWindow)ensure.Invoke(main,new object[]{false});var practice=(OverlayWindow)ensure.Invoke(main,new object[]{true});Pump();
            store.Settings.InterviewWidth=311;store.Settings.InterviewHeight=277;store.Settings.PracticeWidth=433;store.Settings.PracticeHeight=389;
            typeof(MainWindow).GetMethod("ApplyAppearance",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,null);Pump();
            // At 150% display scaling Windows rounds DIP dimensions to physical pixels.
            Require(Math.Abs(voice.Width-311)<1&&Math.Abs(voice.Height-277)<1&&Math.Abs(practice.Width-433)<1&&Math.Abs(practice.Height-389)<1,"同时调整宽高丢失高度或两窗互相影响：面试="+voice.Width+"x"+voice.Height+"；笔试="+practice.Width+"x"+practice.Height);
            var saved=new AppStore(store.DataDirectory);
            Require(Math.Abs(saved.Settings.InterviewWidth-311)<1&&Math.Abs(saved.Settings.InterviewHeight-277)<1&&Math.Abs(saved.Settings.PracticeWidth-433)<1&&Math.Abs(saved.Settings.PracticeHeight-389)<1,"两个窗口尺寸未分别持久化");
            typeof(MainWindow).GetMethod("Navigate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,new object[]{"悬浮窗设置"});Pump();
            var labels=Children<TextBlock>((DependencyObject)main.Content).Select(t=>t.Text).ToArray();
            Require(labels.Contains("面试悬浮窗尺寸与位置")&&labels.Contains("笔试悬浮窗尺寸与位置"),"悬浮窗设置页缺少尺寸入口");
            voice.Hide();practice.Hide();report.AppendLine("PASS 悬浮窗设置：两窗宽高独立调整、保存并恢复，宽高同时修改不丢失");
        }
        static void CheckPreferences(MainWindow main,AppStore store,StringBuilder report)
        {
            typeof(MainWindow).GetMethod("Navigate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,new object[]{"笔试模式"});Pump();
            string oldLanguage=store.Settings.CodeLanguage,oldPrompt=store.Settings.Prompt;
            string next=oldLanguage=="Java"?"Python":"Java";
            var picker=Children<ComboBox>((DependencyObject)main.Content).First(c=>c.Items.Contains("Python"));picker.SelectedItem=next;
            Require(store.Settings.CodeLanguage==oldLanguage,"修改偏好提前生效");
            typeof(MainWindow).GetMethod("SavePracticePreferences",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,null);Pump();
            Require(store.Settings.CodeLanguage==next&&new AppStore(store.DataDirectory).Settings.CodeLanguage==next&&store.Settings.Prompt==oldPrompt,"保存偏好或隔离失败");
            report.AppendLine("PASS 页面选择先暂存，保存后生效并持久化，不修改面试规则");
        }
        static void CheckConversation(MainWindow main,AppStore store,string dir,StringBuilder report)
        {
            var window=new OverlayWindow("连续问答验证",false,store.Settings){Width=320,Height=340};window.Show();Pump();
            try{
                string longAnswer=string.Join("\n",Enumerable.Range(1,70).Select(i=>"第一轮第 "+i+" 行，保留原答案内容。"));
                window.UpdateInterviewTurn("one","第一题",longAnswer,"完成");Pump();
                window.UpdateInterviewTurn("two","为什么这样设计？","第二轮内容","正在回答");Pump();
                var scroller=Children<ScrollViewer>((DependencyObject)window.Content).Single();window.ScrollWheel(1200);Pump();double offset=scroller.VerticalOffset;
                Require(offset<scroller.ScrollableHeight-35,"未滚动到阅读旧答案的位置");
                for(int i=0;i<8;i++){window.UpdateInterviewTurn("two","为什么这样设计？",new string('新',100+i*100),"正在回答");Pump();Require(Math.Abs(scroller.VerticalOffset-offset)<1,"流式回答抢占阅读位置");}
                window.UpdateInterviewTurn("three","新问题","第三轮答案","完成");Pump();Require(Math.Abs(scroller.VerticalOffset-offset)<1,"追加问答改变旧答案阅读位置");
                window.RemoveInterviewTurn("two");Pump();Require(Math.Abs(scroller.VerticalOffset-offset)<1,"忽略新输入后跳动阅读位置");
                var text=string.Join("\n",Children<TextBlock>((DependencyObject)window.Content).Select(t=>new System.Windows.Documents.TextRange(t.ContentStart,t.ContentEnd).Text));
                Require(text.Contains("第一轮第 1 行")&&text.Contains("第三轮答案")&&!text.Contains("为什么这样设计"),"旧答案丢失或忽略项未移除");
                window.ScrollWheel(-120000);Pump();window.UpdateInterviewTurn("four","最后一题",longAnswer,"完成");Pump();Require(scroller.ScrollableHeight-scroller.VerticalOffset<2,"在底部时未跟随新问答");
                window.Width=260;Pump();foreach(var block in Children<TextBlock>((DependencyObject)window.Content)){if(!block.IsVisible)continue;var position=block.TranslatePoint(new Point(0,0),window);Require(position.X+block.ActualWidth<=window.ActualWidth+1,"追加问答超出窗口宽度");}
                Save(window,Path.Combine(dir,"10-conversation.png"));
                window.SetContent("等待问题","新场次","正在监听");Pump();var panel=(StackPanel)typeof(OverlayWindow).GetField("conversationPanel",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(window);Require(panel.Children.Count==0,"新场次保留旧场次问答");
                var enqueue=typeof(MainWindow).GetMethod("EnqueueQuestion",BindingFlags.Instance|BindingFlags.NonPublic);var queue=(Queue<string>)typeof(MainWindow).GetField("questions",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(main);enqueue.Invoke(main,new object[]{"嗯，好的。"});Require(queue.Count==0,"应声进入请求队列");enqueue.Invoke(main,new object[]{"嗯，为什么？"});Require(queue.Count==1,"追问未入队");queue.Clear();
                report.AppendLine("PASS 连续问答追加、流式更新保留阅读位置、忽略项不覆盖旧答案、底部跟随、新场次重置、窄窗换行、应声入队前过滤");
            }finally{window.AllowClose=true;window.Close();Pump();}
        }
        [StructLayout(LayoutKind.Sequential)]struct POINT{public int X,Y;}
        [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr hwnd,int index);
    }
}
