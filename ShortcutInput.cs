using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace InterviewCorgi
{
    public static class ShortcutKeys
    {
        public const int WheelUp=256,WheelDown=257;
        public static readonly int[] MouseKeys={1,2,4,5,6,WheelUp,WheelDown};
        public static bool IsMouse(int key){return MouseKeys.Contains(key);}
        public static int MouseCode(MouseButton button){switch(button){case MouseButton.Left:return 1;case MouseButton.Right:return 2;case MouseButton.Middle:return 4;case MouseButton.XButton1:return 5;case MouseButton.XButton2:return 6;default:return 0;}}
        public static readonly string[] Actions = {"Service","Pause","Capture","ToggleInterview","TogglePractice","ToggleMain","ScrollUp","ScrollDown","Retry","Cycle","Double","Copy","Help"};
        public static readonly string[] Labels = {"开启 / 关闭语音监听","暂停 / 继续语音监听","截图并回答","面试悬浮窗","笔试悬浮窗","显示 / 隐藏主窗口","答案向上滚动","答案向下滚动","重新回答最近问题","切换回答风格","切换单图 / 双图","复制完整笔试答案","查看快捷键设置"};
        public static int Normalize(int key) { if(key==160||key==161)return 16;if(key==162||key==163)return 17;if(key==164||key==165)return 18;if(key==92)return 91;return key; }
        public static int[] Canonical(IEnumerable<int> keys)
        {
            var result=(keys??new int[0]).Where(k=>k!=0).Select(Normalize).Distinct().OrderBy(k=>k).ToArray();
            if(result.Length>3||result.Any(k=>(k<8||k>254)&&!IsMouse(k)))throw new ArgumentException("快捷键支持 1～3 个键或鼠标操作。");
            if(result.Count(IsMouse)>1)throw new ArgumentException("一个组合最多包含一个鼠标操作，可搭配键盘键。");
            return result;
        }
        public static int[] FromLegacy(int modifiers,int key)
        {
            if(key==0)return new int[0];var keys=new List<int>();
            if((modifiers&2)!=0)keys.Add(17);if((modifiers&1)!=0)keys.Add(18);if((modifiers&4)!=0)keys.Add(16);if((modifiers&8)!=0)keys.Add(91);keys.Add(key);
            return keys.Select(Normalize).Distinct().ToArray();
        }
        public static int[] Default(string action)
        {
            int key=0;switch(action){case "Capture":key=32;break;case "ToggleInterview":key=73;break;case "TogglePractice":key=80;break;case "ToggleMain":key=72;break;case "Pause":key=76;break;case "ScrollUp":key=38;break;case "ScrollDown":key=40;break;case "Service":key=83;break;}
            return key==0?new int[0]:new[]{17,18,key};
        }
        public static string Name(int key)
        {
            switch(key){case 1:return "鼠标左键";case 2:return "鼠标右键";case 4:return "鼠标中键";case 5:return "鼠标侧键1";case 6:return "鼠标侧键2";case WheelUp:return "滚轮向上";case WheelDown:return "滚轮向下";}
            key=Normalize(key);if(key==0)return "未定义";if(key==17)return "Ctrl";if(key==18)return "Alt";if(key==16)return "Shift";if(key==91)return "Win";
            if(key>=48&&key<=57)return ((char)key).ToString();if(key>=65&&key<=90)return ((char)key).ToString();
            switch(key){case 186:return ";";case 187:return "=";case 188:return ",";case 189:return "-";case 190:return ".";case 191:return "/";case 192:return "`";case 219:return "[";case 220:return "\\";case 221:return "]";case 222:return "'";}
            return KeyInterop.KeyFromVirtualKey(key).ToString();
        }
        public static string Label(int[] keys) { return keys==null||keys.All(k=>k==0)?"未设置":string.Join(" + ",keys.Where(k=>k!=0).Select(Name)); }
        public static void Upgrade(AppSettings settings)
        {
            if(settings.ShortcutKeys==null)settings.ShortcutKeys=new Dictionary<string,int[]>();
            foreach(string action in Actions)if(!settings.ShortcutKeys.ContainsKey(action)){
                int[] legacy;int[] binding=Default(action);
                if(settings.Hotkeys.TryGetValue(action,out legacy)&&legacy!=null&&legacy.Length>=2&&!(action=="Service"&&legacy[1]==0))binding=FromLegacy(legacy[0],legacy[1]);
                settings.ShortcutKeys[action]=binding;
            }
            if(settings.InputSettingsVersion<2){settings.WheelInterview=true;settings.WheelPractice=true;settings.InputSettingsVersion=2;}
        }
    }

    // Observes key state only; it never reserves, suppresses, or re-injects input.
    public sealed class ShortcutEngine
    {
        readonly Dictionary<string,int[]> bindings=new Dictionary<string,int[]>();
        readonly HashSet<int> down=new HashSet<int>();
        readonly Dictionary<string,long> active=new Dictionary<string,long>();
        public event Action<string,bool?> Triggered;
        public bool Uses(int key){return bindings.Values.Any(keys=>keys.Contains(key));}
        public void Reset(){down.Clear();active.Clear();}
        public void Set(string action,int[] keys)
        {
            if(!ShortcutKeys.Actions.Contains(action))throw new ArgumentException("未知快捷键操作。");
            var normalized=ShortcutKeys.Canonical(keys);
            foreach(var pair in bindings)if(pair.Key!=action&&normalized.Length>0&&pair.Value.SequenceEqual(normalized))throw new InvalidOperationException("这个组合已用于软件中的另一个操作。");
            bindings[action]=normalized;Reset();
        }
        public void Key(int physicalKey,bool pressed,long now)
        {
            if(pressed){if(!down.Add(physicalKey))return;}else down.Remove(physicalKey);
            var held=new HashSet<int>(down.Select(ShortcutKeys.Normalize));
            foreach(string action in active.Keys.ToArray())if(!bindings[action].All(held.Contains)){
                long since=active[action];active.Remove(action);
                if(action=="Capture")Fire(action,now-since>=1000?(bool?)true:null);
            }
            if(!pressed)return;
            foreach(var pair in bindings)if(pair.Value.Length>0&&!active.ContainsKey(pair.Key)&&held.SetEquals(pair.Value)){
                active[pair.Key]=now;if(pair.Key!="Capture")Fire(pair.Key,null);
            }
        }
        void Fire(string action,bool? thinking){var h=Triggered;if(h!=null)h(action,thinking);}
    }
}
