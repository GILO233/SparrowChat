using System;
using System.Threading.Tasks;

sealed partial class App {
    void VerifyOutgoing(){
        var original=options;var transport=translateOutgoing;var emit=sendState;var chat=sendChat;
        bool enabled=osc;
        try{
            options=new Options{AutoTranslate=true,Key="mock",Target="意大利语"};
            osc=true;doc.Clear();Change();
            var old=new Options{ChatStyle=null,PhotoStyle=null}.Upgrade();
            var blank=Options.Decode(Options.Encode(new Options{ChatStyle="",PhotoStyle=""})).Upgrade();
            if(old.ChatStyle!=Options.DefaultChatStyle || old.PhotoStyle!=Options.DefaultPhotoStyle ||
               blank.ChatStyle!="" || blank.PhotoStyle!="")throw new Exception("Preference defaults");
            recentChat.Clear();options.AutoTranslate=false;sendState=_=>{};sendChat=_=>{};
            for(int i=0;i<7;i++){doc.Literal("ctx"+i);Command("发送");}
            sendChat=_=>{throw new Exception("mock failure");};
            doc.Literal("failed");Command("发送");doc.Clear();Change();
            var snap=ChatOptions("英语");
            if(string.Join(",",recentChat)!="ctx2,ctx3,ctx4,ctx5,ctx6" ||
               System.Text.Encoding.UTF8.GetString(Options.Encode(snap)).Contains("ctx2"))
                throw new Exception("History retention");
            snap.ChatStyle="CHAT_ONLY";snap.PhotoStyle="PHOTO_ONLY";
            var prompts=CloudApi.TranslationMessages(snap,"LIVE",false);
            var scan=CloudApi.TranslationMessages(snap,"LIVE",true);
            if(!prompts[0].content.Contains("VRChat") || !prompts[0].content.Contains("CHAT_ONLY") ||
               prompts[0].content.Contains("PHOTO_ONLY") || !prompts[1].content.Contains("ctx2") ||
               !prompts[1].content.EndsWith("LIVE") || !scan[0].content.Contains("PHOTO_ONLY") ||
               scan[0].content.Contains("CHAT_ONLY") || scan[1].content!="LIVE")throw new Exception("Translation contexts");
            if(!prompts[0].content.Contains("翻译成英语") || !prompts[0].content.Contains("原文是单字或残句") ||
               !prompts[1].content.EndsWith("【当前原文】\nLIVE") || !scan[0].content.Contains("目标语言：英语") ||
               !scan[0].content.Contains("只有能根据原文确认时"))throw new Exception("Translation instructions");
            snap.ChatStyle="";snap.PhotoStyle="";
            if(CloudApi.TranslationMessages(snap,"字",false)[0].content.Contains("翻译偏好") ||
               CloudApi.TranslationMessages(snap,"字",true)[0].content.Contains("翻译偏好"))
                throw new Exception("Empty preferences");
            snap.DisableChatHistory=true;
            if(CloudApi.TranslationMessages(snap,"LIVE",false)[1].content!="LIVE")throw new Exception("History disabled");
            recentChat.Clear();options.AutoTranslate=true;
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
            if(string.Join(",",recentChat)!="字,原,声")throw new Exception("Originals or split messages");
            Log("Input panel, language wheel, hidden OSC send, split, failure and quick translation passed");
        }finally{
            recentChat.Clear();CancelOutgoing();if(Quick)ExitQuick(false);
            options=original;translateOutgoing=transport;sendState=emit;sendChat=chat;osc=enabled;
            doc.Clear();sessionLanguage=StandardTargets[0];backgroundNotice=null;Change();
        }
    }
}
