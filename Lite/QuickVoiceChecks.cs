using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;

sealed partial class App {
    void VerifyQuickVoice(){
        var swapped=PadMap.Upgrade(new[]{2,14,3,4,13,0});
        if(swapped[3]!=PadMap.Delete || swapped[0]!=PadMap.Back)throw new Exception("X remap");
        var edge=new ActionEdge();
        if(!edge.Step(true,true,1) || edge.Step(true,true,3) || edge.Step(true,false,4) || !edge.Step(true,true,5))
            throw new Exception("Long press toggled twice");
        bool oldOsc=osc;var oldSend=sendChat;var oldDispatch=voiceDispatch;var oldOptions=options;
        var keys=new List<int>();string sent="";
        try{
            sendChat=text=>sent+=text;
            voiceDispatch=events=>{keys.AddRange(events);return events.Length;};
            foreach(var mode in new[]{VoiceTrigger.Hold,VoiceTrigger.Toggle,VoiceTrigger.Automatic}){
                options=new Options{ThirdParty=true,VoiceKeyCode=(int)Keys.F2,VoiceTriggerMode=(int)mode};
                foreach(string action in new[]{"send","edit","lateEdit"}){
                    if(mode==VoiceTrigger.Automatic && action.StartsWith("late"))continue;
                    doc.Clear();doc.Literal("稿");keys.Clear();sent="";
                    BeginQuick();
                    externalVoice=new VoiceShortcut(Keys.F2,mode,voiceDispatch);
                    if(!externalVoice.Start())throw new Exception("Voice shortcut");
                    systemInput.Text="开头";
                    AdvanceQuick(false,false);
                    if(!Quick || !Listening || sent!="" || keys.Count!=(mode==VoiceTrigger.Hold?1:2))
                        throw new Exception("Early quick release");
                    AdvanceQuick(action=="edit",true);
                    var expected=mode==VoiceTrigger.Toggle?"113,-113,113,-113":"113,-113";
                    if(string.Join(",",keys)!=expected)throw new Exception("Shortcut stop "+mode);
                    if(mode==VoiceTrigger.Automatic){
                        if(Quick || sent!=(action=="send"?"开头":"") || doc.Text!=(action=="edit"?"稿开头":"稿"))
                            throw new Exception("Automatic must finish immediately");
                        continue;
                    }
                    {
                        if(!Quick || !finishingInput || sent!="")throw new Exception("Did not drain");
                        systemInput.Text="最后结果";
                        AdvanceQuick(false,false);
                        if(!Quick || sent!="")throw new Exception("Premature send");
                        finishAt=Time-2;lastInputText=Time-1;
                        AdvanceQuick(action=="lateEdit",false);
                    }
                    if(Quick || dictating || sent!=(action=="send"?"最后结果":"") ||
                        doc.Text!=(action=="edit" || action=="lateEdit"?"稿最后结果":"稿"))
                        throw new Exception("Quick voice "+mode+" "+action+" "+sent+" "+doc.Text);
                }
            }
            doc.Clear();sent="";
            BeginQuick();AdvanceQuick(false,true);
            if(!Quick || !quickFailed || !QuickPrompt.Contains("空消息"))throw new Exception("Empty message prompt");
            AdvanceQuick(false,true);
            if(!Listening || quickFailed)throw new Exception("Immediate retry");
            systemInput.Text="重试";AdvanceQuick(false,true);
            if(sent!="重试" || Quick)throw new Exception("Retry send");
            sent="";osc=false;
            BeginQuick();systemInput.Text="待发送";AdvanceQuick(false,true);
            tipUntil=0;tip="";PauseQuick();
            for(int i=0;i<300;i++)AdvanceQuick(false,false);
            if(!Quick || !quickFailed || !QuickPrompt.Contains("OSC") || doc.Text!="待发送" || Listening)
                throw new Exception("Offline message lost");
            osc=true;sendChat=_=>throw new System.IO.IOException();
            AdvanceQuick(false,true);
            if(!Quick || !quickFailed || doc.Text!="待发送" || Listening)throw new Exception("Socket error lost draft");
            sendChat=text=>sent+=text;
            AdvanceQuick(false,true);
            if(Quick || sent!="待发送")throw new Exception("Failed draft did not retry");
            sent="";
            BeginQuick();systemInput.Text=new string('语',150);AdvanceQuick(false,true);
            if(!Quick || sent.Length!=144 || doc.Text!=new string('语',6) || !QuickPrompt.Contains("分段发送"))
                throw new Exception("Voice segment lost");
            AdvanceQuick(false,true);
            if(Quick || sent.Length!=150)throw new Exception("Voice segment retry");
            doc.Clear();doc.Literal("前");doc.Literal("后");doc.Position(1);
            osc=false;BeginQuick();systemInput.Text="保留";AdvanceQuick(false,true);
            AdvanceQuick(true,false);
            if(Quick || doc.Text!="前保留后")throw new Exception("Quick voice edit at original cursor");
            BackAction();
            if(doc.Text!="前后" || doc.Cursor!=1)throw new Exception("Undo must preserve draft and cursor");
            BeginQuick();systemInput.Text="插入";AdvanceQuick(true,false);
            Command("空格");BackAction();
            if(doc.Text!="前插入 后")throw new Exception("Undo after typing lost edits");
            Log("Quick voice persistence, OSC off, send error, retry and manual edit/cancel passed");
            doc.Clear();osc=true;
            sent="";options=new Options();
            BeginQuick();systemInput.Text="前";AdvanceQuick(false,true);
            systemInput.Text="前后";finishAt=Time-5;AdvanceQuick(false,false);
            if(Quick || sent!="前后")throw new Exception("Windows delayed text");
            sent="";options=new Options{Cloud=true,VoiceKey="fake"};
            BeginQuick();
            var result=new TaskCompletionSource<string>();
            job=result.Task;cancel=new CancellationTokenSource();translating=false;
            AdvanceQuick(false,true);
            if(!Quick || mic!=null || sent!="")throw new Exception("ASR wait");
            result.SetResult("完成");AdvanceQuick(false,false);
            if(Quick || sent!="完成")throw new Exception("ASR completion");
            sent="";BeginQuick();
            var late=new TaskCompletionSource<string>();
            job=late.Task;cancel=new CancellationTokenSource();translating=false;
            AdvanceQuick(false,true);AdvanceQuick(true,false);
            late.SetResult("改为编辑");AdvanceQuick(false,false);
            if(Quick || sent!="" || doc.Text!="改为编辑")throw new Exception("ASR edit override");
            BackAction();
            if(doc.Count!=0)throw new Exception("ASR undo");
            Log("Quick voice: toggle, empty retry, all external modes, keyboard undo, edit, late overrides, Windows and cloud passed");
        }finally{
            if(Quick)ExitQuick(false);
            osc=oldOsc;options=oldOptions;sendChat=oldSend;voiceDispatch=oldDispatch;doc.Clear();
        }
    }
}
