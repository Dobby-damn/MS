using System;
using System.Linq;
using System.Collections.Generic;

namespace InterviewCorgi
{
    public static class InterviewSelfTest
    {
        static void Check(bool value,string reason){if(!value)throw new Exception("面试连续问答检查："+reason);}
        public static string Run()
        {
            foreach(string text in new[]{"嗯","嗯，嗯。","好的。","是的","哦，好的","OK","  "})Check(InterviewContext.IsAcknowledgement(text),"未过滤 "+text);
            foreach(string text in new[]{"嗯，为什么？","为什么","具体一点","举个例子","好在哪里","好的，那这个方案如何扩展","对吗？","嗯？","不对","继续","好复杂"})Check(!InterviewContext.IsAcknowledgement(text),"误过滤有效输入 "+text);
            Check(!InterviewContext.IsAcknowledgement(new string('好',10000)+"为什么"),"长输入不应按短应声处理");
            var records=new List<QaRecord>();for(int i=1;i<=12;i++)records.Add(new QaRecord{Question="第"+i+"轮问题",Answer="第"+i+"轮参考答案",Status="完成"});
            records.Add(new QaRecord{Question="失败问题",Answer="不可作为上下文的错误",Status="失败"});
            string history=InterviewContext.History(records,"为什么");
            Check(history.Contains("第1轮参考答案")&&history.Contains("第12轮参考答案")&&!history.Contains("不可作为上下文"),"早前摘录、最近回答和失败隔离");
            Check(history.IndexOf("第7轮问题")<history.IndexOf("第12轮问题"),"最近问答时间顺序");
            string prompt=InterviewContext.BuildPrompt("自定义规则：简洁回答","真实项目材料",records,"为什么？");
            Check(prompt.Contains("自定义规则")&&prompt.Contains("真实项目材料")&&prompt.Contains("第12轮参考答案")&&prompt.Contains("并非候选人实际口述")&&prompt.Contains("明确纠正"),"追问规则与资料进入系统提示");
            var payload=AiClient.BuildAnswerPayload(new ModelConfig{Model="local-test"},prompt,"为什么？",null);
            Check(AiClient.Json().Serialize(payload).Contains("第12轮参考答案"),"上下文进入实际请求结构");
            Check(!InterviewContext.BuildPrompt("","",new QaRecord[0],"新面试").Contains("第12轮"),"新会话串入历史");
            var longRecords=Enumerable.Range(0,100).Select(i=>new QaRecord{Question=new string('问',2000),Answer=new string('答',20000),Status="完成"});
            Check(InterviewContext.History(longRecords,"追问").Length<27000,"长会话上下文未限长");
            var custom=InterviewContext.BuildPrompt("{{material}}\n{{history}}\n{{question}}","材料",records,"追问");Check(!custom.Contains("{{")&&custom.Contains("第12轮参考答案"),"自定义变量未替换");
            var mouse=new ShortcutEngine();int fired=0;mouse.Triggered+=(a,m)=>fired++;
            mouse.Set("Pause",new[]{4});mouse.Key(4,true,0);mouse.Key(4,true,1);mouse.Key(4,false,2);Check(fired==1,"中键按住去重");
            mouse.Set("Service",new[]{17,5});mouse.Key(162,true,3);mouse.Key(5,true,4);mouse.Key(5,false,5);mouse.Key(162,false,6);Check(fired==2,"Ctrl+侧键组合");
            mouse.Set("Double",new[]{ShortcutKeys.WheelDown});for(int i=0;i<2;i++){mouse.Key(ShortcutKeys.WheelDown,true,10+i);mouse.Key(ShortcutKeys.WheelDown,false,10+i);}Check(fired==4,"滚轮重复独立触发");
            mouse.Set("Retry",new[]{1});Check(mouse.Uses(1),"左键自定义绑定标记");mouse.Set("Retry",new int[0]);Check(!mouse.Uses(1),"清空后恢复左键固定手势");
            bool invalid=false;try{mouse.Set("Copy",new[]{1,2});}catch(ArgumentException){invalid=true;}Check(invalid,"多个鼠标操作不可组成同一快捷键");
            return "连续面试通过：应声过滤/有效短追问、最近上下文/较早摘录/会话隔离/长度限制、请求提示词、鼠标按键/侧键组合/滚轮及固定手势冲突标记。";
        }
    }
}
