using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace InterviewCorgi
{
    public static class ImprovementSelfTest
    {
        static void Check(bool value,string message){if(!value)throw new Exception("优化自检失败："+message);}
        static void Click(PracticeGesture g,long down,long up){g.Down(down,100,100);g.Up(up);}
        public static string Run()
        {
            var events=new List<bool?>();
            var g=new PracticeGesture();g.Triggered+=mode=>events.Add(mode);
            Click(g,0,40);Click(g,400,450);Click(g,950,1000);
            g.Tick(1000);Check(events.Count==0,"三击等待四击判定");
            g.Tick(1001);Check(events.Count==1&&events[0]==null,"1 秒边界三击使用默认模式");
            g.Reset();events.Clear();
            Click(g,2000,2040);Click(g,2300,2340);Click(g,2600,2640);Click(g,2960,3000);g.Tick(5000);
            Check(events.Count==1&&events[0]==true,"1 秒边界四击只触发一次思考");
            g.Reset();events.Clear();
            Click(g,0,20);Click(g,100,120);Click(g,200,220);Click(g,300,320);
            Click(g,400,420);Click(g,500,520);Click(g,600,620);g.Tick(2000);
            Check(events.Count==1,"同一秒连续七击只提交一次");
            g.Reset();events.Clear();
            Click(g,6000,6040);Click(g,6400,6440);Click(g,6980,7001);g.Tick(9000);
            Check(events.Count==0,"超过 1 秒不识别三击");
            g.Reset();events.Clear();
            Click(g,10000,10030);Click(g,10300,10330);g.Tick(12000);Check(events.Count==0,"双击不触发");
            g.Down(13000,100,100);g.Tick(17000);Check(events.Count==0,"按住时不截图");g.Up(17999);
            Check(events.Count==1&&events[0]==false,"鼠标不足 5 秒快速模式");
            g.Down(18000,100,100);g.Tick(23000);Check(events.Count==1,"满 5 秒仍等待松开");g.Up(23000);
            Check(events.Count==2&&events[1]==true,"鼠标 5 秒边界思考模式");
            g.Down(24000,100,100);g.Move(140,130);g.Up(30000);Check(events.Count==2,"拖动不触发长按截图");
            g.Down(31000,100,100);g.Up(32999);Check(events.Count==2,"不足 2 秒不触发鼠标长按");
            g.Down(34000,100,100);g.Up(36000);Check(events.Count==3&&events[2]==false,"鼠标 2 秒边界快速模式");
            var keys=new PracticeKeyGesture();events.Clear();keys.Triggered+=mode=>events.Add(mode);
            keys.Down(0);keys.Down(500);keys.Down(999);keys.Up(1000);keys.Up(1005);
            Check(events.Count==1&&events[0]==true,"键盘重复按下不重置计时且释放只触发一次");
            keys.Down(2000);keys.Up(2999);Check(events.Count==2&&events[1]==null,"下一次短按恢复默认");
            var gate=new PracticeCancelGate();Check(!gate.RequestStop()&&gate.RequestStop(),"第一次警告、第二次停止");
            gate.Reset();Check(!gate.RequestStop(),"下一题重置停止判定");

            string path=Path.Combine(Path.GetTempPath(),"Corgi-improvement-test-"+Guid.NewGuid().ToString("N"));
            try {
                var store=new AppStore(path);store.Settings.DoubleShot=true;store.Settings.Thinking=false;
                store.Settings.Materials="面试资料保持不变";store.Settings.Answer.Model="interview-only";
                var probe=new VisionProbe();Check(probe.Image.Length>0&&probe.Accepts(probe.Expected.ToString())&&!probe.Accepts((probe.Expected+1).ToString())&&!probe.Accepts(""),"图片检测必须核对答案");
                var draft=PracticePreferences.From(store.Settings);draft.AnswerStyle="详细";
                Check(store.Settings.AnswerStyle=="简洁","未保存偏好不生效");
                draft.Apply(store.Settings);store.SaveSettings();
                Check(new AppStore(path).Settings.AnswerStyle=="详细"&&store.Settings.Answer.Model=="interview-only"&&store.Settings.Materials=="面试资料保持不变","偏好保存且面试配置独立");
                var journal=new PracticeJournal(store);var first=journal.AddCapture(probe.Image,true);
                Check(first.Status=="等待第二张"&&File.Exists(first.ScreenshotPath),"第 1 张立即存盘");
                store=new AppStore(path);journal=new PracticeJournal(store);
                Check(journal.Pending!=null&&journal.Pending.Thinking,"重启恢复等待第 2 张与临时思考");
                store.Settings.AnswerStyle="仅答案";
                var pair=journal.AddCapture(probe.Image,null);
                Check(store.Practice.Count==1&&pair.Status=="生成中"&&File.Exists(pair.SecondScreenshotPath)&&pair.Preferences.AnswerStyle=="详细"&&pair.Thinking,"双图同一记录、沿用第 1 张偏好");
                journal.Finish(pair,"已终止","已生成的一部分","用户停止");
                var loaded=new AppStore(path);
                Check(loaded.Practice[0].Answer=="已生成的一部分"&&loaded.Practice[0].Error=="用户停止"&&loaded.Practice[0].Status=="已终止","终止保留部分答案和原因");
                store.Settings.DoubleShot=false;var single=journal.AddCapture(probe.Image,null);
                Check(single.Status=="生成中"&&!single.Thinking&&!store.Settings.Thinking,"下一题恢复默认、单图立即生成");
                journal.Finish(single,"超时","部分答案","请求超时");
                Check(new AppStore(path).Practice[0].Status=="超时","超时单独保存");
                var failed=journal.AddCapture(probe.Image,null);journal.Finish(failed,"失败","保留部分内容","HTTP 401");
                Check(new AppStore(path).Practice[0].Error=="HTTP 401","失败原因独立保存");
                store.Settings.DoubleShot=true;journal.AddCapture(probe.Image,null);journal.AbandonPending("用户切换模式");
                Check(new AppStore(path).Practice[0].Status=="已终止"&&File.Exists(store.Practice[0].ScreenshotPath),"切换模式保留首张与原因");
                store.Settings.DoubleShot=false;var interrupted=journal.AddCapture(probe.Image,null);
                Check(new AppStore(path).Practice[0].Status=="已中断（程序退出）","未完成任务在重启后标记中断");
                journal.Finish(interrupted,"完成","完整答案","");Check(new AppStore(path).Practice[0].Answer=="完整答案","成功答案保存");
            } finally {
                string full=Path.GetFullPath(path),root=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                if(full.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(full).StartsWith("Corgi-improvement-test-",StringComparison.Ordinal)&&Directory.Exists(full))Directory.Delete(full,true);
            }
            var model=new ModelConfig{BaseUrl="https://test.cn-beijing.maas.aliyuncs.com/compatible-mode/v1",Model="qwen3.8-max-0902"};
            var normal=AiClient.BuildAnswerPayload(model,"s","q",false);var thinking=AiClient.BuildAnswerPayload(model,"s","q",true);
            Check((bool)thinking["enable_thinking"]&&!(bool)normal["enable_thinking"],"思考参数按单次请求切换");
            Check(!AiClient.BuildAnswerPayload(model,"s","q",null).ContainsKey("enable_thinking"),"语音面试请求不附加笔试参数");
            model.BaseUrl="https://example.com/v1";bool unsupported=false;
            try{AiClient.BuildAnswerPayload(model,"s","q",true);}catch(InvalidOperationException){unsupported=true;}
            Check(unsupported,"未知服务商明确提示不支持思考开关");
            return "优化逻辑通过：三击/四击边界、鼠标长按、快捷键长按与重复按键、二次停止、保存偏好、图片答案校验、双图重启恢复、各状态历史、思考参数与面试隔离。";
        }
    }
}
