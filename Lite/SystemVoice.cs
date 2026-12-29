using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

sealed partial class App {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    static bool FreeModifiers()=>GetAsyncKeyState(17)>=0 && GetAsyncKeyState(18)>=0 && GetAsyncKeyState(16)>=0 &&
        GetAsyncKeyState(91)>=0 && GetAsyncKeyState(92)>=0;
    Form receiver;
    TextBox receiverField,systemInput; // receiver persists; systemInput is a managed Hold/Toggle session.
    bool awaitingFocus,oneShotPending,autoReception,finishingInput,receiverWakePending;
    float focusSince,focusRequestedAt,lostSince=-1,lastInputText,finishAt;
    Func<int[],int> voiceDispatch=VoiceKeySender.Send;
    string autoFieldLast="",autoLastDelivered="",autoSegment="",autoBase="",autoExpectedDraft="";
    int autoAnchor,autoLength,autoExpectedCursor=-1;
    VoiceShortcut externalVoice;
    VoiceTrigger TriggerMode=>Options.VoiceMode(options.ThirdParty,options.VoiceTriggerMode);
    bool PushToTalk=>TriggerMode==VoiceTrigger.Hold;
    bool OneShotVoice=>options.ThirdParty && TriggerMode==VoiceTrigger.Automatic;
    bool Listening=>mic!=null || (systemInput!=null && !finishingInput);
    const int MouseVoice=-1;
    int voiceSource;
    void VoicePress(int source){
        if(OneShotVoice){StartOneShot();return;}
        if(!PushToTalk){Feature(false);return;}
        if(source==0 || dictating)return;
        Feature(false);
        if(Listening)voiceSource=source;
    }
    void ReleaseVoice(){
        voiceSource=0;
        if(mic!=null)ReadVoice(true);
        else if(systemInput!=null)FinishInput();
    }
    void CheckVoiceRelease(int keys){
        if(voiceSource>0 && (keys&voiceSource)==0)ReleaseVoice();
    }
    void EnsureReceiver(){
        if(receiver!=null && !receiver.IsDisposed)return;
        using(var pixels=PanelPixels.Enter())CreateReceiver(pixels);
    }
    void CreateReceiver(PanelPixels pixels){
        var area=Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        var popup=new InputPanel{Text="雀语输入法 · 输入面板",TopMost=true,ShowInTaskbar=false,
            FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Font=Font,
            BackColor=Ink,AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(394,104),Cursor=Cursors.SizeAll,KeyPreview=true};
        receiver=popup;
        popup.Location=new Point(area.Right-popup.Width-18,area.Bottom-popup.Height-18);
        for(int i=0;i<3;i++){
            var key=new PanelKey(i);
            key.Click+=(s,e)=>PressPanelKey(key.Index);
            popup.Controls.Add(key);
        }
        popup.KeyDown+=(s,e)=>{
            if(e.KeyCode==Keys.Escape && CancelReceiverVoice())e.SuppressKeyPress=true;
        };
        popup.FormClosing+=(s,e)=>{
            if(receiver==popup && e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;CancelReceiverVoice();
            }
        };
        int dpi=pixels.Dpi(popup.Handle);
        popup.LayoutPixels(dpi,popup.Location);
        int margin=(18*dpi+48)/96;
        popup.Location=new Point(area.Right-popup.Width-margin,area.Bottom-popup.Height-margin);
        receiverField=AddPanelField();
        receiver.ActiveControl=receiverField;
        receiverField.TextChanged+=(s,e)=>{
            if(s!=receiverField)return;
            string value=receiverField.Text.Trim();
            if(receiverField==systemInput && !awaitingFocus)UpdateVoice(value);
            else if(autoReception && OneShotVoice)ReceiveAutoText(value);
        };
    }
    bool CancelReceiverVoice(){
        if(systemInput==null && !oneShotPending && mic==null && !dictating)return false;
        StopFeatures();return true;
    }
    // Voice keeps its original edit handle for the life of the desktop panel.
    TextBox AddPanelField(){
        var field=new TextBox{Multiline=true,BackColor=receiver.BackColor,ForeColor=receiver.BackColor,
            BorderStyle=BorderStyle.None,ShortcutsEnabled=true};
        field.SetBounds(1,receiver.ClientSize.Height-2,1,1);
        receiver.Controls.Add(field);
        return field;
    }
    void DisposeReceiver(){
        var old=receiver;receiver=null;receiverField=null;
        old?.Dispose();
    }
    bool ReceiverHasFocus()=>FieldHasFocus(receiver,receiverField);
    static bool WantsReceiverFocus(bool wasRequested,bool requested,bool dashboardReturned)
        =>requested && (!wasRequested || dashboardReturned);
    void RequestReceiver(){
        VoiceAltFallback none=default;
        RequestReceiver(ref none,false,false);
    }
    bool RequestReceiver(ref VoiceAltFallback alt,bool allowAlt,bool vr){
        alt.End();
        var original=testing?default:NativeVoiceFocus.Read();
        EnsureReceiver();
        if(testing){
            // The offline panel stays hidden and cannot receive desktop focus.
            receiver.ActiveControl=receiverField;
            return false;
        }
        if(!receiver.Visible)receiver.Show();
        if(vr)allowAlt=allowAlt && VrAltAllowed(true,steam.ForegroundIsScene(original.Pid),false);
        RequestForeground(receiver,receiverField,original,allowAlt,ref alt);
        // A denied foreground request can use the fallback on this very frame.
        PollReceiverFocus(ref alt,0);
        return ReceiverHasFocus();
    }
    VoiceAltFallback vrFocusAlt;
    float vrFocusAt,receiverWakeAt;
    bool wakeAltAllowed,vrObserving;
    static bool VrAltAllowed(bool edge,bool scene,bool voicePending)=>edge && scene && !voicePending;
    void CancelVrFocusAttempt(){vrObserving=receiverWakePending=false;vrFocusAlt.End();}
    void FocusReceiverForVr(bool wasRequested){
        if(steam==null || !steam.Requested){CancelVrFocusAttempt();return;}
        float now=Time;
        if(WantsReceiverFocus(wasRequested,steam.Requested,steam.DashboardReturned)){
            vrObserving=false;receiverWakePending=true;receiverWakeAt=now;wakeAltAllowed=!configuring;
            vrFocusAlt.End();
        }
        if(configuring || steam.Suspended){
            // Keep an ordinary short-lived wake request across modal teardown
            // or reacquiring poses, but never Alt-retry from that interruption.
            vrObserving=wakeAltAllowed=false;vrFocusAlt.End();return;
        }
        if(awaitingFocus || Listening){CancelVrFocusAttempt();return;}
        if(receiverWakePending){
            receiverWakePending=false;
            if(now-receiverWakeAt<1.5f){
                vrFocusAt=now;
                vrObserving=!RequestReceiver(ref vrFocusAlt,wakeAltAllowed,true) && !testing;
                if(!vrObserving && !testing && Options.PreviewBuild)Log("VR receiver focused ms="+(int)((Time-vrFocusAt)*1000));
            }
            return;
        }
        // Keep observing asynchronous activation even after the one Alt was used.
        if(!vrObserving)return;
        if(now-vrFocusAt>=1.5f){CancelVrFocusAttempt();return;}
        PollReceiverFocus(ref vrFocusAlt,now-vrFocusAt);
        if(ReceiverHasFocus()){
            if(Options.PreviewBuild)Log("VR receiver focused ms="+(int)((Time-vrFocusAt)*1000));
            CancelVrFocusAttempt();
        }
    }
    string voiceFeedback="";
    float voiceFeedbackUntil;
    void ShowVoiceFeedback(string text,float seconds){
        voiceFeedback=text;voiceFeedbackUntil=Time+seconds;panelDirty=true;
    }
    void ClearVoiceFeedback(){
        if(voiceFeedback=="")return;
        voiceFeedback="";voiceFeedbackUntil=0;panelDirty=true;
    }
    void UpdateVoiceFeedback(){
        if(voiceFeedback!="" && Time>=voiceFeedbackUntil)ClearVoiceFeedback();
    }
    void VoiceShortcutDelivered()=>ShowVoiceFeedback("正在语音输入...",2.8f);
    void ResetAutoVoice(){
        if(oneShotPending){awaitingFocus=false;voiceAlt.End();}
        oneShotPending=autoReception=false;
        autoFieldLast=autoLastDelivered=autoSegment=autoBase=autoExpectedDraft="";
        autoLength=0;autoExpectedCursor=-1;
    }
    static bool CompatibleAutoDraft(string expected,int cursor,string current,int currentCursor)
        =>current==expected && currentCursor==cursor;
    void ReceiveAutoText(string value){
        if(value.IndexOf('\0')>=0)return;
        if(value.Length==0){autoFieldLast="";autoLength=0;autoExpectedCursor=-1;return;}
        if(value==autoFieldLast || autoFieldLast=="" && value==autoLastDelivered)return;
        string older=autoFieldLast;
        autoFieldLast=value;
        bool replace=autoLength>0 && CompatibleAutoDraft(autoExpectedDraft,autoExpectedCursor,doc.Text,doc.Cursor);
        string insert=value;
        if(replace){
            // Replace only the part that we own, not the old receiver prefix
            // we deliberately skipped after a user edit.
            if(!value.StartsWith(autoBase,StringComparison.Ordinal)){autoExpectedCursor=-1;return;}
            insert=value.Substring(autoBase.Length);
        }else if(older!=""){
            // A user edit invalidates the old transcript range. Only append
            // genuinely new suffixes; do not replay or overwrite past text.
            if(!value.StartsWith(older,StringComparison.Ordinal)){autoExpectedCursor=-1;return;}
            insert=value.Substring(older.Length);
        }
        if(insert.Length==0)return;
        if(doc.Text.Length+insert.Length-(replace?autoSegment.Length:0)>PhraseLimit){
            Tip("已达字数限制，语音未写入");return;
        }
        if(!replace){ClearCode();doc.Dismiss();autoAnchor=doc.Cursor;autoBase=older;}
        doc.ReplaceDictation(autoAnchor,replace?autoLength:0,insert);
        autoLength=doc.Cursor-autoAnchor;autoSegment=insert;autoLastDelivered=value;
        autoExpectedDraft=doc.Text;autoExpectedCursor=doc.Cursor;AutomaticTyping();
        Change();
    }
    void StartOneShot(){
        if(scan!=null || Submenu || !KeyboardOpen || waiting || drawing || oneShotPending || Listening || dictating)return;
        if(!VoiceShortcut.Valid((Keys)options.VoiceKeyCode)){Tip("请先设置有效的第三方语音快捷键");return;}
        panelIme?.Pause();ResetAutoVoice();EnsureReceiver();receiverField.Clear();
        oneShotPending=true;
        BeginReceiverFocus();
    }
    // Automatic providers have no stop callback. Pulse on dispatch and renew on accepted edits.
    void AutomaticTyping(bool starting=false){
        if(!KeyboardOpen || !OneShotVoice || !autoReception)return;
        // Wait longer for the initial transcript. Normal edits resume the short timeout.
        typing.Edit(Time,starting?10:4);
        Sync(true);
    }
    void SendOneShot(Keys shortcut){
        oneShotPending=false;
        autoReception=true;
        var chord=new VoiceShortcut(shortcut,VoiceTrigger.Automatic,voiceDispatch);
        if(chord.Start()){VoiceShortcutDelivered();AutomaticTyping(true);}
        else{ResetAutoVoice();ClearVoiceFeedback();Tip("无法发送快捷键，请检查窗口焦点和权限");}
        // The provider handles its own stop; this object is not retained.
    }
    void BeginReceiverFocus(){
        focusRequestedAt=Time;focusSince=-1;awaitingFocus=true;lostSince=-1;
        CancelVrFocusAttempt();
        ShowVoiceFeedback("正在准备",1.5f);
        RequestReceiver(ref voiceAlt,!options.Cloud,false);
    }
    void StartSystemInput(){
        if(options.ThirdParty && !VoiceShortcut.Valid((Keys)options.VoiceKeyCode)){Tip("请先设置有效的第三方语音快捷键");return;}
        panelIme?.Pause();ResetAutoVoice();EnsureReceiver();receiverField.Clear();systemInput=receiverField;
        finishingInput=false;lastInputText=Time;
        if(testing)return;
        BeginReceiverFocus();
    }
    static bool StableFocus(bool ready,float now,ref float since){
        if(!ready){since=-1;return false;}
        if(since<0)since=now;
        return now-since>=.06f;
    }
    bool CanInject(Keys shortcut)=>ReceiverHasFocus() && FreeModifiers() &&
        (!options.ThirdParty || GetAsyncKeyState((int)(shortcut&Keys.KeyCode))>=0);
    static bool VoiceFocusFailureHint(bool voiceRequested,bool receiverFocused)=>voiceRequested && !receiverFocused;
    void PollVoiceActivation(){
        float now=Time;
        var shortcut=(Keys)options.VoiceKeyCode;
        if(now-focusRequestedAt>=1.5f){
            bool hint=VoiceFocusFailureHint(awaitingFocus,ReceiverHasFocus());
            if(oneShotPending)ResetAutoVoice();else CancelWork();
            ClearVoiceFeedback();
            if(!hint && Quick)Tip("语音快捷键被占用，请松开后重试");
            if(hint)Tip("语音接收未获焦点：请从托盘菜单聚焦输入面板，再按语音键");
            return;
        }
        if(!options.Cloud && (oneShotPending || systemInput!=null))
            PollReceiverFocus(ref voiceAlt,now-focusRequestedAt);
        if(!StableFocus(CanInject(shortcut),now,ref focusSince) || !CanInject(shortcut))return;
        voiceAlt.End();
        if(Options.PreviewBuild && !testing)Log("Voice receiver stable ms="+(int)((now-focusRequestedAt)*1000));
        awaitingFocus=false;lastInputText=now;
        if(options.ThirdParty){
            if(oneShotPending){SendOneShot(shortcut);return;}
            var chord=new VoiceShortcut(shortcut,TriggerMode,voiceDispatch);
            externalVoice=chord;
            if(!chord.Start()){CancelWork();Tip("无法发送快捷键，请检查窗口焦点和权限");return;}
            Activity(PushToTalk?"第三方语音 · 松开结束":"第三方语音");
            VoiceShortcutDelivered();
            return;
        }
        Activity("Windows 听写");
        var keys=new[]{91,72,-72,-91};
        int n=VoiceKeySender.Send(keys);
        if(n<4){
            if(n==2)VoiceKeySender.Send(new[]{-72,-91});
            else if(n>0)VoiceKeySender.Send(new[]{-91});
            CancelWork();Tip("无法激活 Windows 听写，请检查输入面板焦点和权限");
        }else VoiceShortcutDelivered();
    }
    bool StopShortcut(){
        var active=externalVoice;externalVoice=null;
        return active==null || active.Stop(testing || CanInject((Keys)options.VoiceKeyCode));
    }
    void FinishInput(){
        voiceSource=0;ClearVoiceFeedback();
        if(awaitingFocus){CancelWork();return;}
        if(finishingInput)return;
        if(Quick && OneShotVoice){dictating=false;EndSystemInput(true);return;}
        if(externalVoice!=null){
            if(StopShortcut()){
                finishingInput=true;finishAt=Time;Activity("等待语音输入最后结果");return;
            }
            dictating=false;EndSystemInput(false);Tip("请在第三方输入法中停止听写");return;
        }
        if(!options.ThirdParty && (!testing || Quick) && systemInput!=null){
            finishingInput=true;finishAt=Time;Activity("等待 Windows 听写最后结果");return;
        }
        dictating=false;EndSystemInput(true);
    }
    void PollSystemInput(){
        if(awaitingFocus){PollVoiceActivation();return;}
        if(systemInput==null || testing && !Quick)return;
        if(finishingInput){
            float elapsed=Time-finishAt,textQuiet=Time-lastInputText;
            bool settled=Quick || options.ThirdParty?VoiceShortcut.Settled(spoken.Length>0,elapsed,textQuiet):
                elapsed>=1.2f || (elapsed>=.45f && spoken.Length>0 && textQuiet>=.30f);
            if(settled){dictating=false;EndSystemInput(true);}
            return;
        }
        if(testing)return;
        if(!ReceiverHasFocus()){
            if(lostSince<0)lostSince=Time;
            if(Time-lostSince<.35f)return;
            dictating=false;EndSystemInput(false);if(Quick)Tip("语音接收失去焦点");return;
        }
        lostSince=-1;
    }
    void EndSystemInput(bool accept){
        voiceSource=0;ClearVoiceFeedback();
        if(oneShotPending)ResetAutoVoice();
        var field=systemInput;
        if(field==null)return;
        bool stopped=StopShortcut();
        systemInput=null;finishingInput=awaitingFocus=false;voiceAlt.End();
        string value=field.Text.Trim();
        // End Windows dictation by taking focus off its target, keeping its HWND alive.
        if(field!=receiverField)field.Dispose();
        else if(!options.ThirdParty && receiver.ActiveControl==field)receiver.ActiveControl=null;
        Activity("");
        if(!stopped){Tip("请在第三方输入法中停止听写");return;}
        if(accept && value.Length==0)Tip("未收到语音文字");
    }
}
