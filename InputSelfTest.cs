using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace InterviewCorgi
{
    public static class InputSelfTest
    {
        static void Check(bool value,string message){if(!value)throw new Exception("输入自检失败："+message);}
        public static string Run()
        {
            var engine=new ShortcutEngine();var actions=new List<string>();var modes=new List<bool?>();
            engine.Triggered+=(a,m)=>{actions.Add(a);modes.Add(m);};
            engine.Set("Double",new[]{50});engine.Key(50,true,0);engine.Key(50,true,200);engine.Key(50,true,500);engine.Key(50,false,600);
            Check(actions.SequenceEqual(new[]{"Double"}),"数字单键按住不反复切换");
            engine.Key(17,true,700);engine.Key(50,true,710);engine.Key(50,false,720);engine.Key(17,false,730);
            Check(actions.Count==1,"Ctrl+2 不误触发单独的 2");
            engine.Key(50,true,800);engine.Key(50,false,810);Check(actions.Count==2,"再次按键再次切换");
            engine.Set("Service",new[]{17,18,83});engine.Key(162,true,1000);engine.Key(164,true,1010);engine.Key(83,true,1020);engine.Key(83,true,1050);engine.Key(83,false,1100);engine.Key(164,false,1110);engine.Key(162,false,1120);
            Check(actions.Last()=="Service"&&actions.Count==3,"启停键组合、左右修饰键和重复按下");
            engine.Set("Pause",new[]{78,77});engine.Key(77,true,1200);engine.Key(78,true,1210);engine.Key(77,false,1220);engine.Key(78,false,1230);Check(actions.Last()=="Pause","两个字母任意按下顺序");
            bool duplicate=false;try{engine.Set("Retry",new[]{77,78});}catch(InvalidOperationException){duplicate=true;}Check(duplicate,"本软件内部重复组合拒绝保存");
            engine.Set("Capture",new[]{17,32});engine.Key(162,true,2000);engine.Key(32,true,2010);engine.Key(32,true,2500);engine.Key(162,false,3010);engine.Key(32,false,3020);
            Check(actions.Last()=="Capture"&&modes.Last()==true,"长按一秒、先松修饰键只触发一次");
            engine.Key(17,true,4000);engine.Key(32,true,4010);engine.Key(32,false,4020);engine.Key(17,false,4030);Check(modes.Last()==null,"下一题短按恢复默认");
            int before=actions.Count;engine.Key(17,true,4100);engine.Key(32,true,4110);engine.Reset();engine.Key(32,false,5200);Check(actions.Count==before,"编辑快捷键期间取消待触发操作");
            engine.Set("Double",new int[0]);engine.Key(50,true,6000);engine.Key(50,false,6010);Check(actions.Count==before,"清空后不再触发");
            var old=new AppSettings{WheelInterview=false,WheelPractice=false};old.Hotkeys["Double"]=new[]{0,50};old.Hotkeys["Service"]=new[]{0,0};ShortcutKeys.Upgrade(old);
            Check(old.WheelInterview&&old.WheelPractice&&old.ShortcutKeys["Double"].SequenceEqual(new[]{50})&&old.ShortcutKeys["Service"].SequenceEqual(new[]{17,18,83}),"升级启用全局滚轮、迁移数字单键、设置监听启停默认键");
            old.WheelInterview=false;ShortcutKeys.Upgrade(old);Check(!old.WheelInterview,"升级后尊重用户关闭滚轮的选择");
            string path=Path.Combine(Path.GetTempPath(),"Corgi-input-test-"+Guid.NewGuid().ToString("N"));
            try{
                var store=new AppStore(path);store.Settings.ShortcutKeys["Double"]=new[]{0,50,0};store.Settings.WheelPractice=false;store.SaveSettings();var loaded=new AppStore(path);
                Check(loaded.Settings.ShortcutKeys["Double"].SequenceEqual(new[]{0,50,0})&&!loaded.Settings.WheelPractice,"三格位置和滚轮开关重启后保存");
                loaded.Settings.ShortcutKeys["Pause"]=new[]{17,5,0};loaded.SaveSettings();Check(new AppStore(path).Settings.ShortcutKeys["Pause"].SequenceEqual(new[]{17,5,0}),"鼠标侧键组合重启后保存");
            }finally{
                string full=Path.GetFullPath(path),root=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                if(full.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(full).StartsWith("Corgi-input-test-",StringComparison.Ordinal)&&Directory.Exists(full))Directory.Delete(full,true);
            }
            return "输入操作通过：单键/两字母/三键组合、按住去重、监听启停路由、识题长按、编辑取消、旧快捷键迁移、全局滚轮默认开启和设置持久化。";
        }
    }
}
