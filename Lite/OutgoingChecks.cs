using System;
using System.Threading.Tasks;

sealed partial class App {
    void VerifyOutgoing(){
        var original=options;var transport=translateOutgoing;var emit=sendState;var chat=sendChat;
        bool enabled=osc;
        try{
            options=new Options{AutoTranslate=true,Key="mock",Target="意大利语"};
            osc=true;doc.Clear();Change();
            OpenLanguages();
            if(spiral.Index!=0 || targets.Length!=8 || targets[6]!="西班牙语" || targets[7]!="意大利语" ||
               LanguageChoices(new Options{Target="西班牙语"})[7]!="德语" || LanguageChoices(new Options())[7]!="德语")
                throw new Exception("Unexpected wheel layout");
            StepWheel(-.7f,.7f);
            if(spiral.Index!=7)throw new Exception("Custom language unreachable");
            TranslateTo(7);OpenLanguages();
            if(spiral.Index!=7 || job!=null)throw new Exception("Automatic language selection");
            TranslateTo(1);
            string events="",output="",input="",language="";
            int count=0;
            sendState=b=>events+=b?"1":"0";
            sendChat=t=>output+=t;
            var delayed=new TaskCompletionSource<string>();
            translateOutgoing=(o,source,token)=>{count++;input=source;language=o.Target;return delayed.Task;};
            doc.Literal("字");Command("发送");Command("发送");StopFeatures();PollOutgoing();
            if(!Sending || events!="1" || input!="字" || language!="日语" || count!=1 || output!="")
                throw new Exception("Pending send, typing, duplicate or target");
            delayed.SetResult("訳");outgoing.GetAwaiter().GetResult();PollOutgoing();PollOutgoing();
            if(Sending || events!="10" || output!="訳" || doc.Count!=0)throw new Exception("Hidden send");
            options.AppendTranslation=true;
            translateOutgoing=(o,source,token)=>{count++;return Task.FromResult(new string('a',150));};
            doc.Literal("原");Command("发送");PollOutgoing();
            if(output!="訳原 "+new string('a',142) || doc.Text!="aaaaaaaa")throw new Exception("Append and split");
            Command("发送");
            if(doc.Count!=0 || count!=2 || output!="訳原 "+new string('a',150))throw new Exception("Repeated translation");
            translateOutgoing=(o,source,token)=>Task.FromException<string>(new FeatureError("模拟失败"));
            doc.Literal("留");Command("发送");PollOutgoing();
            if(doc.Text!="留" || Sending || events!="101010")throw new Exception("Lost failed draft");
            options.AppendTranslation=false;
            translateOutgoing=(o,source,token)=>Task.FromResult("quick");
            savedDraft=doc;doc=new Composition();doc.Literal("声");SendQuick();
            AdvanceQuick(false,true);PollOutgoing();
            if(Quick || doc.Text!="留" || !output.EndsWith("quick"))throw new Exception("Voice auto-send");
            Log("Input panel, language wheel, hidden OSC send, split, failure and quick translation passed");
        }finally{
            CancelOutgoing();if(Quick)ExitQuick(false);
            options=original;translateOutgoing=transport;sendState=emit;sendChat=chat;osc=enabled;
            doc.Clear();sessionLanguage=StandardTargets[0];backgroundNotice=null;Change();
        }
    }
}
