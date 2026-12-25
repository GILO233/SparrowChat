using System;
using System.Threading;
using System.Threading.Tasks;
using VRPinyin.Kuaizi;

sealed partial class App {
    // The send belongs to the tray application. Closing a surface only stops interactive jobs.
    Task<string> outgoing;
    CancellationTokenSource outgoingCancel;
    bool Sending=>outgoing!=null;
    string outgoingPrompt,backgroundNotice;
    bool editAfterSend;
    Func<Options,string,CancellationToken,Task<string>> translateOutgoing=
        (o,text,token)=>Task.Run(()=>CloudApi.Run(o,text,null,token),token);

    // UI thread only. Workers receive a snapshot, never the live queue.
    readonly System.Collections.Generic.Queue<string> recentChat=new System.Collections.Generic.Queue<string>(5);
    Options ChatOptions(string target){
        var request=options.ForTarget(target);
        if(!options.DisableChatHistory && recentChat.Count>0)request.ChatContext=recentChat.ToArray();
        return request;
    }
    void RememberSent(string source){
        if(options.DisableChatHistory || string.IsNullOrWhiteSpace(source))return;
        if(recentChat.Count>=5)recentChat.Dequeue();
        recentChat.Enqueue(source);
    }
    string translatedOriginal;
    Composition translatedOwner;
    string translatedTail;
    bool TranslatedRemainderOwner=>translatedOwner==doc;
    bool TranslatedRemainder=>TranslatedRemainderOwner && translatedTail==doc.Text;
    void MarkRemainder(bool retain=true){
        translatedOwner=retain && doc.Count>0?doc:null;
        translatedTail=translatedOwner?.Text;
        if(translatedOwner==null)translatedOriginal=null;
    }
    bool SendPart(Composition message,out string notice,string original=null){
        int n=0,length=0;
        while(n<message.Count && length+message.At(n).Length<=Chatbox.MessageLimit)
            length+=message.At(n++).Length;
        if(n==0){notice="首个字符过长，请编辑后发送";return false;}
        string part=message.Text.Substring(0,length);
        if(message==doc && TranslatedRemainder)original=translatedOriginal;
        try{sendChat(part);}
        catch(Exception){notice="发送失败，请检查长度与连接";return false;}
        // A partial translation has no reliable source boundary. Remember its original
        // once, after the final segment succeeds, never include an unsent suffix.
        if(original==null || n==message.Count)RememberSent(original??part);
        if(n==message.Count){notice="已发出 OSC 请求";message.Clear();}
        else{
            int cursor=message.Cursor;
            message.ReplaceDictation(0,n,"");
            message.Position(Math.Max(0,cursor-n));
            notice="超出允许的最大长度，已分段发送并保留剩余文本";
        }
        return true;
    }
    void StartOutgoing(){
        var o=ChatOptions(SessionTarget(options));
        string source=doc.Text;
        if(string.IsNullOrWhiteSpace(source)){Tip("尚未输入");return;}
        if(string.IsNullOrWhiteSpace(o.Key)){Tip("请填写翻译 API Key");return;}
        doc.Dismiss();Change();repeat.Stop();
        outgoingPrompt="正在翻译为"+o.Target+"，完成后发送…";
        editAfterSend=false;
        outgoingCancel=new CancellationTokenSource();
        outgoing=PrepareOutgoing(o,source,outgoingCancel.Token);
        Sync(true);panelDirty=true;
    }
    async Task<string> PrepareOutgoing(Options o,string source,CancellationToken token){
        var value=(await translateOutgoing(o,source,token).ConfigureAwait(false))?.Trim();
        if(string.IsNullOrEmpty(value) || value.IndexOf('\0')>=0)throw new FeatureError("未收到有效译文");
        return TranslationText(source,value,o.AppendTranslation);
    }
    void CancelOutgoing(){
        if(!Sending)return;
        outgoingCancel.Cancel();
        outgoing.ContinueWith(t=>{var ignored=t.Exception;},TaskScheduler.Default);
        outgoingCancel.Dispose();outgoing=null;Sync(false);
    }
    void PollOutgoing(){
        if(!Sending){
            if(backgroundNotice!=null && KeyboardOpen && !Quick){
                Tip(backgroundNotice);backgroundNotice=null;
            }
            return;
        }
        if(!outgoing.IsCompleted){Sync(true);return;}
        var done=outgoing;outgoing=null;
        outgoingCancel.Dispose();outgoingCancel=null;
        string notice;
        bool sent=false;
        try{
            string text=done.GetAwaiter().GetResult();
            var result=new Composition();
            result.ReplaceDictation(0,0,text);
            if(!osc)notice="OSC 已关闭，未发送";
            else if(sent=SendPart(result,out notice,doc.Text)){
                translatedOriginal=doc.Text;
                doc=result;MarkRemainder();Change();
            }
        }catch(FeatureError e){notice=e.Message;}
        catch(OperationCanceledException){notice="翻译超时，原文已保留";}
        catch(Exception e){notice=CloudApi.Describe(e);}
        Sync(false);panelDirty=true;
        if(Quick){
            if(sent && doc.Count==0 || editAfterSend){ExitQuick(editAfterSend);Tip(notice);}
            else FailQuick(notice);
        }else if(KeyboardOpen)Tip(notice);
        else if(!sent || doc.Count!=0)backgroundNotice=notice;
    }
}
