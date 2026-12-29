using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class TypingState {
    float until,refresh;
    bool sent;
    public void Edit(float now,float duration=4){until=now+duration;}
    public void Tick(float now,bool enabled,bool busy,Action<bool> emit){
        if(!enabled)until=0;
        bool next=enabled && (busy || now<until);
        if(next==sent && (!sent || now<refresh))return;
        emit(next);sent=next;refresh=now+2;
    }
}
sealed partial class App {
    readonly TypingState typing=new TypingState();
    IVoiceCapture mic;
    CancellationTokenSource cancel;
    Task<string> job;
    bool translating;
    string activity="";
    bool KeyboardOpen=>!configuring && (Quick || DesktopInput || awake && steam!=null && steam.Visible);
    void Activity(string message){
        bool finished=activity!="" && message=="";
        activity=message;panelDirty=wheelDirty=true;
        if(finished)MemoryEvent("feature-ended");
        tools[VoiceSlot]=Listening?(PushToTalk?"松开结束":"结束"):"语音";
    }
    void Sync(bool open){
        typing.Tick(Time,(open || Sending) && osc && options.Typing,Sending || dictating || job!=null,sendState);
    }
    Action<bool> sendState;
    void Emit(bool active){
        try{Chatbox.Typing(active,options.OscPort);RecoveryLog.Write("OSC typing="+active);}
        catch(Exception e){RecoveryLog.Write("OSC typing failed hr=0x"+e.HResult.ToString("X8"));}
    }
    readonly System.Collections.Generic.Queue<byte[]> audioQueue=new System.Collections.Generic.Queue<byte[]>();
    int voiceAt,voiceLength,voiceLimit;
    string spoken="";
    bool inVoice;
    bool dictating{
        get=>inVoice;
        set{
            if(inVoice==value)return;
            inVoice=value;
            // Signal before a recognizer returns its first partial result, even for a short press.
            Sync(value && KeyboardOpen);
        }
    }
    void BeginVoice(){
        quickInsertedText=null;
        doc.Dismiss();Change();
        voiceAt=doc.Cursor;voiceLength=0;voiceLimit=PhraseLimit-doc.Text.Length;
        spoken="";dictating=true;lastInputText=Time;
    }
    void UpdateVoice(string value){
        if(!dictating || value==spoken)return;
        if(value.Length>voiceLimit || value.IndexOf('\0')>=0){
            CancelWork();Tip("已达字数限制，保留已识别文字");return;
        }
        if(value.Length>0)lastInputText=Time;
        previewFirst=-1;
        doc.ReplaceDictation(voiceAt,voiceLength,value);
        voiceLength=doc.Cursor-voiceAt;spoken=value;panelDirty=true;
    }
    void StopFeatures(){
        if(Quick && !Sending)ExitQuick(false);
        ResetAutoVoice();
        ParkScan();
        CloseSubmenu();
        if(dictating && voiceLength>0)UpdateVoice("");
        CancelWork();Sync(false);
    }
    void CancelWork(){
        dictating=false;audioQueue.Clear();
        EndSystemInput(false);
        if(mic==null && job==null && activity=="")return;
        mic?.Dispose();mic=null;
        if(job!=null){
            var source=cancel;
            source.Cancel();
            job.ContinueWith(t=>{var ignored=t.Exception;source.Dispose();},TaskScheduler.Default);
            job=null;cancel=null;
        }
        Activity("");
    }
    // The live transcript is already in doc. Drop pending audio and callbacks
    // without undoing the displayed text as an explicit Cancel would.
    void CommitDictation(){
        ResetAutoVoice();
        if(!dictating)return;
        CancelWork();
        voiceLength=0;spoken="";voiceSource=0;
        panelDirty=wheelDirty=true;
    }
    void Feature(bool translate){
        if(Sending)return;
        if(scan!=null)return;
        if(Submenu){CloseSubmenu();return;}
        ClearCode();
        if(!KeyboardOpen || waiting || drawing){Tip("请先打开键盘并完成输入");return;}
        if(translate && options.AutoTranslate){OpenLanguages();return;}
        if(translate && doc.NeedsSelection){Tip("请先完成拼音选词");return;}
        if(translate)CommitDictation();
        if(systemInput!=null){FinishInput();return;}
        if(mic!=null){
            ReadVoice(true);return;
        }
        if(job!=null && dictating && !translate){Tip("正在完成听写");return;}
        if(job!=null){StopFeatures();Tip("已取消");return;}
        if(translate && string.IsNullOrWhiteSpace(doc.Text)){Tip("请先输入要翻译的文字");return;}
        if(translate ? !options.TranslationReady() : options.Cloud && !options.GoogleSpeech && string.IsNullOrWhiteSpace(options.VoiceKey)){
            Tip(translate?"请填写翻译 API Key":"请填写语音 API Key");return;
        }
        if(translate){OpenLanguages();return;}
        if(doc.Text.Length>=PhraseLimit){Tip("已达字数限制");return;}
        BeginVoice();
        if(options.Cloud){ResetAutoVoice();CancelVrFocusAttempt();if(!Quick)RequestReceiver();}
        if(!options.Cloud){StartSystemInput();if(systemInput==null)dictating=false;return;}
        try{mic=testing?(IVoiceCapture)new SilentCapture():new Microphone();Activity("正在语音输入...");}
        catch{CancelWork();Tip("无法录音，请检查默认麦克风及权限");}
    }
    void ReadVoice(bool finish){
        try{mic.Read(audioQueue,finish);}
        catch{CancelWork();Tip("录音失败");return;}
        if(finish){mic.Dispose();mic=null;voiceSource=0;}
        PumpVoice();
    }
    void PumpVoice(){
        if(!dictating || systemInput!=null)return;
        if(job==null && audioQueue.Count>0)RunJob(audioQueue.Dequeue());
        if(mic!=null)return;
        if(job!=null){if(activity!="正在完成听写")Activity("正在完成听写");return;}
        dictating=false;Activity("");if(spoken=="")Tip("没有听清，请重试");
    }
    void RunJob(byte[] wav,string target=null){
        translating=wav==null;
        var o=translating?ChatOptions(target??SessionTarget(options)):options;var text=translating?doc.Text:null;
        cancel=new CancellationTokenSource();
        var token=cancel.Token;
        job=Task.Run(()=>CloudApi.Run(o,text,wav,token),token);
        if(translating)Activity("翻译中");
    }
    void InsertResult(string value,bool replace){
        if(replace)doc.Clear();else doc.Dismiss();
        var it=StringInfo.GetTextElementEnumerator(value);
        while(it.MoveNext())doc.Literal(it.GetTextElement());
        Change();typing.Edit(Time);
    }
    internal static string TranslationText(string original,string translated,bool append){
        return append?original+" "+translated:translated;
    }
    void FeatureFrame(){
        if(!KeyboardOpen){StopFeatures();return;}
        if(autoReception && !OneShotVoice)ResetAutoVoice();
        // A foreground switch can prevent MouseUp reaching the original control.
        if(voiceSource==MouseVoice && GetAsyncKeyState(SystemInformation.MouseButtonsSwapped?2:1)>=0)ReleaseVoice();
        PollSystemInput();
        if(job!=null && job.IsCompleted){
            var done=job;job=null;cancel.Dispose();cancel=null;
            if(translating)Activity("");
            try{
                string value=done.GetAwaiter().GetResult()?.Trim();
                if(!translating){
                    if(!string.IsNullOrEmpty(value)){
                        bool space=spoken.Length>0 && spoken[spoken.Length-1]<128 && value[0]<128 && char.IsLetterOrDigit(value[0]);
                        UpdateVoice(spoken+(space?" ":"")+value);
                    }
                    PumpVoice();
                }else if(string.IsNullOrEmpty(value))Tip("未收到译文");
                else if(value.IndexOf('\0')>=0)Tip("结果无效，保留原文");
                else{
                    string source=doc.Text;
                    string result=TranslationText(source,value,options.AppendTranslation);
                    InsertResult(result,true);
                    translatedOriginal=source;MarkRemainder();Tip("已翻译 · 尚未发送");
                }
            }catch(FeatureError e){CancelWork();Tip(e.Message);}
            catch(OperationCanceledException){CancelWork();Tip("请求超时");}
            catch(Exception err){CancelWork();Tip(CloudApi.Describe(err));}
        }
        if(mic!=null)ReadVoice(false);
        Sync(true);
    }
}
