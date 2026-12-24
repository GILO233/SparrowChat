using System;
using System.Numerics;

sealed partial class App {
    // Keep an unsent keyboard draft out of a quick voice message.
    Composition savedDraft;
    string quickInsertedText;
    int quickInsertStart,quickInsertCount;
    bool UndoQuickInsert(){
        if(quickInsertedText==null || doc.Text!=quickInsertedText)return false;
        quickInsertedText=null;
        doc.ReplaceDictation(quickInsertStart,quickInsertCount,"");
        Change();Tip("已撤回本次语音");return true;
    }
    bool Quick=>savedDraft!=null;
    enum QuickEnd { None, Send, Edit }
    QuickEnd quickEnd;
    bool quickFailed;
    string quickMessage;
    string QuickPrompt=>quickFailed?quickMessage:awaitingFocus?"正在准备":
        quickEnd!=QuickEnd.None?"等待语音输入最后结果":"正在语音输入...";
    void BeginQuick(){
        quickInsertedText=null;savedDraft=doc;doc=new Composition();
        steam?.EnableVoice();
        StartQuickAttempt();
    }
    void StartQuickAttempt(){
        quickMessage=null;quickFailed=false;quickEnd=QuickEnd.None;
        tip="";tipUntil=0;ClearVoiceFeedback();panelDirty=true;
        // Start even automatic shortcuts as managed sessions. Automatic stop
        // emits no key and uses the current transcript immediately.
        Feature(false);
    }
    void ExitQuick(bool edit){
        if(!Quick)return;
        ResetAutoVoice();CancelWork();ClearVoiceFeedback();Sync(false);
        bool alreadyTranslated=TranslatedRemainder;
        string text=doc.Text;
        doc=savedDraft;savedDraft=null;
        if(edit && !string.IsNullOrWhiteSpace(text)){
            quickInsertStart=doc.Cursor;
            doc.ReplaceDictation(quickInsertStart,0,text);
            quickInsertCount=doc.Cursor-quickInsertStart;
            quickInsertedText=doc.Text;
            if(alreadyTranslated && text==doc.Text)MarkRemainder();
        }
        steam?.EndVoice(edit);
        panel.Draw(false);panel.DropTextures();panel.ReleaseBitmap();
        redraw=repaint=panelDirty=true;
        if(edit)Change();
        else if(!Visible){tipUntil=0;tip="";}
    }
    void FinishQuick(bool edit){
        if(quickEnd!=QuickEnd.None){
            if(edit)quickEnd=QuickEnd.Edit;
            return;
        }
        quickEnd=edit?QuickEnd.Edit:QuickEnd.Send;
        panelDirty=true;
        ReleaseVoice();
    }
    void FailQuick(string message){
        CancelWork();Sync(false);
        quickFailed=true;quickEnd=QuickEnd.None;quickMessage=message;panelDirty=true;
    }
    bool QuickEmpty=>string.IsNullOrWhiteSpace(doc.Text);
    void SendQuick(){
        tip="";tipUntil=0;
        Command("发送");
        if(Sending)return;
        if(doc.Count==0){ExitQuick(false);return;}
        FailQuick(!osc?"OSC 已关闭，开启后再按语音键发送":
            tip!=""?tip:"发送失败，再按语音键重试");
    }
    void AdvanceQuick(bool edit,bool toggle){
        if(Sending){if(edit)editAfterSend=true;return;}
        if(quickFailed){
            if(edit){ExitQuick(true);return;}
            if(!toggle)return;
            if(!QuickEmpty){SendQuick();return;}
            doc.Clear();StartQuickAttempt();
        }else if(edit || toggle)FinishQuick(edit);
        FeatureFrame();
        if(dictating)return;
        if(quickEnd==QuickEnd.Edit){ExitQuick(true);return;}
        if(quickEnd==QuickEnd.Send && !QuickEmpty && tip==""){SendQuick();return;}
        bool empty=quickEnd==QuickEnd.Send && QuickEmpty &&
            (tip=="" || tip=="未收到语音文字" || tip=="没有听清，请重试");
        FailQuick(empty?"不能发送空消息，再按语音键重试":tip!=""?tip:"未收到语音文字");
    }
    void PauseQuick(){
        if(!Sending && !quickFailed)FailQuick(QuickEmpty?"语音已暂停，再按语音键重新输入":"语音已暂停，再按语音键发送");
        panel.Draw(false);
    }
    void QuickFrame(bool starting=false){
        if(steam.Suspended || configuring){PauseQuick();return;}
        AdvanceQuick(steam.VoiceEdit,!starting && steam.VoiceStart);
        if(!Quick || !device && !PrepareRecoveryDevice())return;
        var dir=Tracking.Unit(new Vector3(steam.Forward.X,0,steam.Forward.Z));
        PlacePreview(steam.Eye+dir*.77f+Vector3.UnitY*.17f,steam.Eye);
        if(panelDirty || panel.GpuPlane && !panel.GpuReady){PaintPanel();panelDirty=false;}
        panel.Draw(true);
    }
}
