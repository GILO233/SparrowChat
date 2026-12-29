using Valve.VR;

internal sealed partial class SteamInput {
    ulong voiceToggle;
    readonly ActionEdge voiceEdge=new ActionEdge();
    bool QuickActive;
    internal bool VoiceStart,VoiceEdit;
    internal volatile bool ToggleHeld,VoiceHeld;
    void InitVoiceActions(){voiceToggle=Handle("/actions/global/in/voice");}
    internal void EnableVoice(){QuickActive=true;}
    internal void EndVoice(bool edit){
        QuickActive=false;
        if(edit){requested=true;armed=false;handoff.Clear();fastUntil=App.Time+2;}
    }
    // Quick voice uses only the normal-priority global shortcuts.
    void PollVoiceActions(float now){
        var data=new InputDigitalActionData_t();
        bool valid=input.GetDigitalActionData(voiceToggle,ref data,ButtonSize,0)==0 && data.bActive;
        VoiceHeld=valid && data.bState;
        VoiceStart=voiceEdge.Step(valid,VoiceHeld,now,data.bChanged,data.fUpdateTime);
        if(data.bChanged || VoiceStart)App.Log("Quick voice down="+data.bState+" accepted="+VoiceStart+" active="+QuickActive);
    }
}
