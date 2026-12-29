using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Numerics;
using Valve.VR;

internal sealed partial class SteamInput : IDisposable {
    const ETrackingUniverseOrigin Space=ETrackingUniverseOrigin.TrackingUniverseStanding;
    readonly TrackedDevicePose_t[] poses=new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
    readonly VRActiveActionSet_t[] wake=new VRActiveActionSet_t[1], typing=new VRActiveActionSet_t[2];
    readonly CVRInput input;
    readonly CVRSystem system;
    readonly ulong toggle;
    public readonly Hand Left,Right;
    public Vector3 Eye,Forward;
    public bool Quit;
    public bool Requested=>requested;
    internal bool ForegroundIsScene(uint pid){
        if(pid==0 || OpenVR.Applications==null)return false;
        return OpenVR.Applications.GetCurrentSceneProcessId()==pid;
    }
    public bool DashboardReturned{get;private set;}
    bool dashboardShown,desktopShown;
    float dashboardFocusAt=-10;
    public bool WaitingForRelease=>handoff.Pending && handoff.ShowHint(App.Time);
    public bool Suspended=>paused;
    public bool Visible{get;private set;}
    public bool Ready{get;private set;}
    public string Status{get;private set;}
    bool requested,armed,paused,available,seenInput,everBound,wasTracking;
    readonly CloseHandoff closing=new CloseHandoff();
    readonly NeutralHandoff handoff=new NeutralHandoff();
    readonly ClaimRefresh refresh=new ClaimRefresh();
    readonly MotionResume motion=new MotionResume();
    int controllerMask;
    float lastPoll;
    bool alternate;
    public bool Refreshing{get;private set;}
    public bool FastPoll=>!paused && (requested || App.Time<fastUntil || controllerMask!=0);
    float fastUntil;
    void Resume(string reason,float now){
        fastUntil=now+2;
        if(requested && Capture)refresh.Schedule(now);
        if(Surface.Recording || reason=="unpaused" || reason=="startup")App.Log("Input resume "+reason+" open="+requested+" capture="+Capture);
    }
    readonly ActionEdge edge=new ActionEdge();
    public bool Bound{get;private set;}
    public int Adapter{get;private set;}
    internal static string Key=>Options.PreviewBuild?"local.sparrowchat.preview":"local.vrpinyin.lite";
    internal static string TogglePath=>Options.PreviewBuild?"/actions/global/in/leftclick":"/actions/global/in/toggle";
#if !SPARROW_PREVIEW
    static readonly string LocalManifest=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"keyboard.vrmanifest");
    static readonly string Manifest=PrimaryManifest(LocalManifest);
    static string PrimaryManifest(string local){
        var folder=Directory.GetParent(local);
        if(folder?.Parent==null || !folder.Name.Equals("BuildLiteNext",StringComparison.OrdinalIgnoreCase))return local;
        var main=Path.Combine(folder.Parent.FullName,"BuildLite","keyboard.vrmanifest");
        return MatchingPair(main,local)?main:local;
    }
    static bool MatchingPair(string main,string other){
        try{
            return File.Exists(Path.Combine(Path.GetDirectoryName(main),"SparrowChat.exe")) &&
                File.Exists(main) && File.Exists(other) && File.ReadAllText(main)==File.ReadAllText(other);
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    static string PendingDuplicate(){
        var dir=Directory.GetParent(Manifest);
        if(dir?.Parent==null || !dir.Name.Equals("BuildLite",StringComparison.OrdinalIgnoreCase))return null;
        var other=Path.Combine(dir.Parent.FullName,"BuildLiteNext","keyboard.vrmanifest");
        return File.Exists(other+".retire") && MatchingPair(Manifest,other)?other:null;
    }
#endif
    // Legacy development builds shared one app key. Removing a manifest can
    // also remove the shared key, so reassert the primary and its prior preference.
    internal static bool Reconcile(bool desired,Func<bool> auto,Action<bool> setAuto,
                                   Action ensureMain,Func<EVRApplicationError> removeOld){
        ensureMain();
        bool complete=true;
        if(removeOld!=null){
            var result=removeOld();
            complete=result==EVRApplicationError.None || result==EVRApplicationError.NoManifest;
            if(result==EVRApplicationError.None)ensureMain();
        }
        if(auto()!=desired)setAuto(desired);
        if(auto()!=desired)throw new Exception("SteamVR auto-launch preference not applied");
        return complete;
    }
#if SPARROW_PREVIEW
    internal static int Install(bool remove)=>2;
#else
    internal static void Register(bool enable){
        var apps=OpenVR.Applications;
        var oldError=EVRApplicationError.None;
        bool first=!apps.IsApplicationInstalled(Key) ||
            !apps.GetApplicationPropertyBool(Key,EVRApplicationProperty.IsDashboardOverlay_Bool,ref oldError);
        bool Auto()=>apps.GetApplicationAutoLaunch(Key);
        void SetAuto(bool value){
            var result=apps.SetApplicationAutoLaunch(Key,value);
            if(result!=0)throw new Exception("Auto launch "+result);
        }
        void EnsureMain(){
            var result=apps.AddApplicationManifest(Manifest,false);
            if(result!=0)throw new Exception("Manifest "+result);
            var err=EVRApplicationError.None;
            if(!apps.GetApplicationPropertyBool(Key,EVRApplicationProperty.IsDashboardOverlay_Bool,ref err))
                throw new Exception("Not a dashboard overlay "+err);
        }
        var other=PendingDuplicate();
        Func<EVRApplicationError> remove=null;
        if(other!=null)remove=()=>{
            var result=apps.RemoveApplicationManifest(other);
            App.Log("Legacy BuildLiteNext manifest removal: "+result);
            return result;
        };
        if(Reconcile(first || enable || Auto(),Auto,SetAuto,EnsureMain,remove) && other!=null){
            try{File.Delete(other+".retire");}
            catch(IOException){App.Log("Manifest cleanup marker still present");}
            catch(UnauthorizedAccessException){App.Log("Manifest cleanup marker read-only");}
        }
        App.Log("Registered SteamVR dashboard overlay. Auto-launch="+Auto());
    }
    internal static int Install(bool remove){
        var err=EVRInitError.None;
        var sys=OpenVR.Init(ref err,EVRApplicationType.VRApplication_Background);
        if(err!=0 || sys==null)throw new Exception("Register SteamVR "+err);
        try{
            if(remove){
                // A developer build can own the same key. Never disable another copy.
                var owner=new System.Text.StringBuilder(4096);
                var status=EVRApplicationError.None;
                OpenVR.Applications.GetApplicationPropertyString(Key,EVRApplicationProperty.BinaryPath_String,
                    owner,(uint)owner.Capacity,ref status);
                if(status!=EVRApplicationError.None || !Path.IsPathRooted(owner.ToString()) ||
                    !string.Equals(Path.GetFullPath(owner.ToString()),Path.Combine(Path.GetDirectoryName(Manifest),
                        "SparrowChat.exe"),StringComparison.OrdinalIgnoreCase))return 0;
                OpenVR.Applications.SetApplicationAutoLaunch(Key,false);
                var other=PendingDuplicate();
                if(other!=null)OpenVR.Applications.RemoveApplicationManifest(other);
                var result=OpenVR.Applications.RemoveApplicationManifest(Manifest);
                if(result!=0)throw new Exception("Unregister "+result);
            }else Register(true);
            return 0;
        }finally{OpenVR.Shutdown();}
    }
#endif
    static readonly uint SetSize=Size<VRActiveActionSet_t>(),ButtonSize=Size<InputDigitalActionData_t>(),
        AxisSize=Size<InputAnalogActionData_t>(),PoseSize=Size<InputPoseActionData_t>(),EventSize=Size<VREvent_t>();
    static uint Size<T>()=>(uint)Marshal.SizeOf(typeof(T));
    static void Check(EVRInputError e){if(e!=0)throw new Exception("SteamVR Input "+e);}
    ulong Handle(string path){
        ulong h=0;
        Check(input.GetActionHandle(path,ref h));
        return h;
    }
    VRActiveActionSet_t Set(string path,int priority){
        ulong h=0;
        Check(input.GetActionSetHandle(path,ref h));
        return new VRActiveActionSet_t{ulActionSet=h,nPriority=priority};
    }
    bool priorityAvailable;
    public bool Capture=true;
    public bool Capturing=>priorityAvailable && Capture && (Visible || closing.Pending) && !handoff.Pending && !Refreshing;
    internal static int Priority(bool enabled,bool global)=>
        (enabled?OpenVR.k_nActionSetOverlayGlobalPriorityMin:0)+(global?101:100);
    public bool PriorityOff{get;private set;}
    public bool CheckPriority(bool? desired=null){
        const string section=OpenVR.k_pch_SteamVR_Section,key=OpenVR.k_pch_SteamVR_AllowGlobalActionSetPriority;
        PriorityOff=priorityAvailable=false;
        var settings=OpenVR.Settings;
        if(settings==null){App.Log("SteamVR settings unavailable");return false;}
        var error=EVRSettingsError.None;
        bool enabled=settings.GetBool(section,key,ref error);
        if(error==EVRSettingsError.UnsetSettingHasNoDefault){enabled=false;error=0;}
        if(desired.HasValue && error==0 && enabled!=desired.Value){
            settings.SetBool(section,key,desired.Value,ref error);
            App.Log("SteamVR global input override request: "+error);
            if(error==0)enabled=settings.GetBool(section,key,ref error);
        }
        priorityAvailable=enabled && error==0;
        PriorityOff=!enabled && error==0;
        App.Log("SteamVR overlay priority enabled="+priorityAvailable+" read="+error);
        return priorityAvailable;
    }
    EVRInputError Activate(bool active){
        bool claim=active && Capture && priorityAvailable && !handoff.Pending;
        int offset=claim && alternate?2:0;
        // The wake set always stays at its normal priority, including preview.
        typing[0].nPriority=Priority(claim,true)+offset;
        typing[1].nPriority=Priority(claim,false)+offset;
        var result=input.UpdateActionState(active?typing:wake,SetSize);
        if(claim && result==EVRInputError.InvalidPriority){
            App.Log("SteamVR refused global priority, using local bindings");
            priorityAvailable=false;
            return Activate(active);
        }
        return result;
    }
    public SteamInput(){
        var error=EVRInitError.None;
        system=OpenVR.Init(ref error,EVRApplicationType.VRApplication_Overlay);
        if(error!=0 || system==null)throw new Exception("SteamVR "+error);
        try{
            int adapter=0;
            system.GetDXGIOutputInfo(ref adapter);Adapter=adapter;
#if SPARROW_PREVIEW
            // Standalone preview: runtime overlays and input only, no application identity.
            string dir=Path.Combine(App.Data,"SteamVR");
#else
            string dir=Path.Combine(Path.GetDirectoryName(Manifest),"Data","SteamVR");
            var apps=OpenVR.Applications;
            Register(false);
            uint me=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            if(apps.GetApplicationProcessId(Key)!=me){
                var identity=apps.IdentifyApplication(me,Key);
                if(identity!=0)throw new Exception("Identity "+identity);
            }
#endif
            input=OpenVR.Input;
            Check(input.SetActionManifestPath(Path.Combine(dir,"actions.json")));
            wake[0]=typing[0]=Set("/actions/global",101);
            typing[1]=Set("/actions/typing",100);
            CheckPriority();
            toggle=Handle(TogglePath);InitVoiceActions();
            Left=new Hand(this,"left");Right=new Hand(this,"right");
        }catch{OpenVR.Shutdown();throw;}
    }
    bool Button(ulong h){
        var d=new InputDigitalActionData_t();
        return input.GetDigitalActionData(h,ref d,ButtonSize,0)==0 && d.bActive && d.bState;
    }
    Vector2 Axis(ulong h,out bool bound){
        var d=new InputAnalogActionData_t();
        bound=input.GetAnalogActionData(h,ref d,AxisSize,0)==0 && d.bActive;
        return bound?new Vector2(d.x,d.y):Vector2.Zero;
    }
    internal sealed class Hand {
        readonly SteamInput host;
        readonly ulong trigger,grip,primary,secondary,click,stick,aim;
        readonly ETrackedControllerRole role;
        public Vector3 Position,Origin,Direction;
        public bool Valid,Grip,Primary,Secondary,Click,Bound;
        public float Trigger;
        public Vector2 Stick;
        public bool StickBound;
        public bool Released=>Neutral && Stick.LengthSquared()<=.0144f && Trigger<.10f;
        public bool ButtonsNeutral=>!Grip && !Primary && !Secondary && !Click && Trigger<.25f;
        public bool Neutral=>ButtonsNeutral && Stick.LengthSquared()<.09f;
        public Hand(SteamInput owner,string side){
            host=owner;
            role=side=="left"?ETrackedControllerRole.LeftHand:ETrackedControllerRole.RightHand;
            string p="/actions/typing/in/"+side;
            trigger=host.Handle(p+"trigger");grip=host.Handle(p+"grip");
            primary=host.Handle(p+"primary");secondary=host.Handle(p+"secondary");
            click=Options.PreviewBuild && side=="left"?0:host.Handle(p+"click");stick=host.Handle(p+"stick");aim=host.Handle(p+"aim");
        }
        // A missing action sample is not evidence that a held button was released.
        public bool ButtonsUp(int mask){
            bool Up(ulong handle){
                var data=new InputDigitalActionData_t();
                return host.input.GetDigitalActionData(handle,ref data,ButtonSize,0)==0 && data.bActive && !data.bState;
            }
            return ((mask&1)==0 || Up(primary)) && ((mask&2)==0 || Up(secondary)) && ((mask&4)==0 || Up(click));
        }
        public void Poll(){
            uint i=host.system.GetTrackedDeviceIndexForControllerRole(role);
            Valid=i<host.poses.Length && host.poses[i].bPoseIsValid;
            var m=Valid?host.poses[i].mDeviceToAbsoluteTracking:default;
            Position=m.Point();
            var d=new InputPoseActionData_t();
            if(host.input.GetPoseActionDataRelativeToNow(aim,Space,.01f,ref d,PoseSize,0)==0 && d.bActive && d.pose.bPoseIsValid)
                m=d.pose.mDeviceToAbsoluteTracking;
            Origin=m.Point();Direction=m.Forward();
            Trigger=host.Axis(trigger,out Bound).X;Stick=host.Axis(stick,out StickBound);
            Grip=host.Button(grip);Primary=host.Button(primary);Secondary=host.Button(secondary);Click=click!=0 && (host.Button(click) || Options.PreviewBuild && host.Button(host.voiceToggle));
        }
    }
    int ControllerBit(ETrackedControllerRole role,int bit,out Vector3 position){
        var i=system.GetTrackedDeviceIndexForControllerRole(role);
        bool valid=i<poses.Length && poses[i].bPoseIsValid && poses[i].bDeviceIsConnected;
        position=valid?poses[i].mDeviceToAbsoluteTracking.Point():Vector3.Zero;
        return valid?bit:0;
    }
    internal void HideKeyboard(int buttons=0){
        bool keepClaim=Capture && priorityAvailable && !handoff.Pending && !Refreshing;
        requested=Visible=Ready=armed=wasTracking=Refreshing=false;
        refresh.Cancel();handoff.Clear();
        if(keepClaim){
            closing.Begin(App.Time,buttons);
            RecoveryLog.Write("Input close: waiting mask="+buttons);
        }else Activate(false);
        Status=Bound?"已收起":"显隐未绑定";
    }
    public void Poll(){
        VoiceStart=VoiceEdit=false;
        float now=App.Time;
        bool reapplying=Refreshing;
        Refreshing=false;
        var ev=new VREvent_t();
        EVREventType signal=0;
        bool dashboardClosed=false;
        DashboardReturned=false;
        while(system.PollNextEvent(ref ev,EventSize)){
            var kind=(EVREventType)ev.eventType;
            switch(kind){
                case EVREventType.VREvent_Quit:
                    system.AcknowledgeQuit_Exiting();Quit=true;Ready=Visible=false;return;
                case EVREventType.VREvent_DashboardDeactivated:
                    dashboardClosed=true;signal=kind;break;
                case EVREventType.VREvent_DesktopMightBeVisible:
                    desktopShown=true;break;
                case EVREventType.VREvent_DesktopMightBeHidden:
                    dashboardClosed|=desktopShown;desktopShown=false;break;
                case EVREventType.VREvent_InputFocusReleased:
                case EVREventType.VREvent_InputFocusChanged:
                case EVREventType.VREvent_SceneApplicationChanged:
                case EVREventType.VREvent_ActionBindingReloaded:
                case EVREventType.VREvent_Input_BindingsUpdated:
                case EVREventType.VREvent_Input_BindingLoadSuccessful:
                case EVREventType.VREvent_Input_ActionManifestReloaded:
                case EVREventType.VREvent_TrackedDeviceRoleChanged:
                case EVREventType.VREvent_Compositor_ApplicationResumed:
                case EVREventType.VREvent_LeaveStandbyMode:
                    signal=kind;break;
            }
        }
        system.GetDeviceToAbsoluteTrackingPose(Space,.01f,poses);
        bool dashboard=OpenVR.Overlay.IsDashboardVisible();
        DashboardReturned=!dashboard && (dashboardShown || dashboardClosed) && now-dashboardFocusAt>.35f;
        if(DashboardReturned)dashboardFocusAt=now;
        dashboardShown=dashboard;
        bool suspend=dashboard || !poses[0].bPoseIsValid;
        bool inputAvailable=system.IsInputAvailable();
        int mask=ControllerBit(ETrackedControllerRole.LeftHand,1,out var leftPos)|
            ControllerBit(ETrackedControllerRole.RightHand,2,out var rightPos);
        bool resumedMotion=motion.Step(now,!suspend && mask==3,leftPos,rightPos);
        if(!suspend){
            if(paused || !seenInput)Resume(paused?"unpaused":"startup",now);
            else if((mask & ~controllerMask)!=0)Resume("controller",now);
            else if(inputAvailable && !available)Resume("input available",now);
            else if(resumedMotion)Resume("poses resumed",now);
            else if(signal!=0)Resume(signal.ToString(),now);
            else if(now-lastPoll>.35f)Resume("poll gap",now);
        }else if(!paused)App.Log("Input pause dashboard="+dashboard+" open="+requested);
        seenInput=true;paused=suspend;controllerMask=mask;available=inputAvailable;lastPoll=now;
        bool active=requested && !suspend;
        if(suspend || !Capture || !priorityAvailable)closing.Clear();
        if(!active || !Capture || !priorityAvailable)handoff.Clear();
        else if(!armed && !handoff.Started)handoff.Begin(now);
        if(handoff.Expire(now))App.Log("Input handoff: 500 ms timeout");
        // A neutral wake-only update forces a real action-set transition after a
        // runtime rebind. Keep the overlay, composition and global toggle alive.
        Refreshing=refresh.Take(now,active && Capture && priorityAvailable && !handoff.Pending,
            mask==3 && Left.Neutral && Right.Neutral && armed);
        if(Refreshing){
            alternate=!alternate;
            if(Surface.Recording)App.Log("Input reclaim: wake only");
        }
        var error=Activate(closing.Pending || active && !Refreshing);
        if(reapplying && Surface.Recording)
            App.Log("Input reclaim: typing="+active+" priority="+typing[1].nPriority+" result="+error);
        bool wasReady=Ready;
        Visible=Ready=false;
        if(error!=0 || suspend){
            armed=false;
            handoff.Clear();
            if(error!=0){paused=true;Refreshing=false;closing.Clear();Activate(false);}
            Status=error!=0?error.ToString():"已暂停 · 等待头显或关闭仪表盘";return;
        }
        var h=poses[0].mDeviceToAbsoluteTracking;
        Eye=h.Point();Forward=h.Forward();
        var action=new InputDigitalActionData_t();
        bool before=Bound;
        Bound=input.GetDigitalActionData(toggle,ref action,ButtonSize,0)==0 && action.bActive;
        if(Bound && !before){
            if(everBound)Resume("toggle available",now);
            everBound=true;
        }
        bool down=Bound && action.bState;
        ToggleHeld=down;
        bool toggleNow=edge.Step(Bound,down,now,action.bChanged,action.fUpdateTime);
        PollVoiceActions(now);
        if(QuickActive && toggleNow){VoiceEdit=true;toggleNow=false;}
        if(before!=Bound || action.bChanged || toggleNow)
            App.Log("Toggle active="+Bound+" down="+down+" changed="+action.bChanged+" ageMs="+(int)(-action.fUpdateTime*1000)+" accepted="+toggleNow+" wasOpen="+requested);
        if(closing.Pending){
            int maskHeld=closing.Buttons;
            bool up=maskHeld==0 ? Bound && !down :
                Right.ButtonsUp(maskHeld) && Left.ButtonsUp(maskHeld>>3);
            if(toggleNow)closing.Clear();
            else if(closing.Observe(now,up)){
                Activate(false);
                RecoveryLog.Write("Input close: released ms="+(int)((now-closing.Start)*1000)+" timeout="+closing.TimedOut);
            }
        }
        if(toggleNow && requested){HideKeyboard();return;}
        if(toggleNow){
            requested=true;armed=false;refresh.Cancel();Refreshing=false;
            handoff.Clear();
            if(Capture && priorityAvailable)handoff.Begin(now);
            fastUntil=now+2;
        }
        if(toggleNow && requested){
            // Do not wait another timer tick or require neutral to display the board.
            // Only command dispatch must wait for release.
            Visible=true;
            Status="正在展开";
            return;
        }
        if(!active || !requested){
            armed=false;wasTracking=false;
            Status=!Bound?"显隐未绑定":requested?"正在展开":"已收起";
            return;
        }
        if(Refreshing){Visible=true;Ready=wasReady;return;}
        Left.Poll();Right.Poll();
        bool tracked=Left.Valid && Right.Valid && Left.Bound && Right.Bound;
        if(tracked && !wasTracking && armed)Resume("hand actions",now);
        wasTracking=tracked;
        if(!Right.Valid || !Right.Bound)armed=false;
        Visible=true;
        if(handoff.Pending){
            // The game still receives controller updates at normal priority.
            // Wait for release plus a few game frames, then claim on the next poll.
            bool released=!down && Right.Valid && Right.Bound && Right.Released &&
                (!Left.Valid || Left.Released);
            if(handoff.Observe(now,released)){
                App.Log("Input handoff: neutral for 100 ms");
            }
            Status="请松开按键并回中摇杆";
            return;
        }
        if(!armed){
            armed=!down && Right.Valid && Right.Bound && (handoff.Started && !handoff.Pending
                ? Left.ButtonsNeutral && Right.ButtonsNeutral : Left.Neutral && Right.Neutral);
            if(armed)App.Log("Keyboard ready");
        }
        Ready=armed;
        Status=!Right.Valid?"等待右手柄":!Right.Bound?"手柄未绑定":!armed?"请松开按键并回中摇杆":Capturing?"已展开 · 接管":Capture?"已展开 · 未接管":"已展开";
    }
    internal EVRInputError OpenBindings(){
        if(Options.PreviewBuild)return EVRInputError.InvalidParam;
        // Prefer the global set containing the keyboard toggle. Request the in-headset UI.
        var result=input.OpenBindingUI(Key,wake[0].ulActionSet,0,false);
        return result==0?result:input.OpenBindingUI(Key,0,0,false);
    }
    public void Dispose(){OpenVR.Shutdown();}
}

// Keep the typing set active while the overlay fades. Never dispatch typing
// commands after closing. A dropped release cannot lock the player out forever.
internal sealed class CloseHandoff {
    internal const float Fade=.14f,Stable=.05f,Limit=2f;
    internal bool Pending{get;private set;}
    internal bool TimedOut{get;private set;}
    internal int Buttons{get;private set;}
    internal float Start{get;private set;}
    float since;
    internal void Begin(float now,int buttons){
        Start=now;Buttons=buttons;since=-1;TimedOut=false;Pending=true;
    }
    internal void Clear(){Pending=false;}
    internal bool Observe(float now,bool up){
        if(!Pending)return false;
        if(!up)since=-1;
        else if(since<0)since=now;
        TimedOut=now>=Start+Limit;
        if(!TimedOut && (now<Start+Fade || since<0 || now<since+Stable))return false;
        Pending=false;return true;
    }
}

internal sealed class NeutralHandoff {
    public bool Started{get;private set;}
    public bool Pending{get;private set;}
    float since,last,started;
    public bool TimedOut{get;private set;}
    public bool ShowHint(float now)=>now-started>.2f;
    public void Clear(){TimedOut=Started=Pending=false;}
    public void Begin(float now){TimedOut=false;Started=Pending=true;since=-1;started=last=now;}
    // Expire before UpdateActionState so this poll already uses overlay priority.
    public bool Expire(float now){
        if(!Pending || now-started<.5f)return false;
        Pending=false;TimedOut=true;return true;
    }
    public bool Observe(float now,bool released){
        if(!Pending)return false;
        if(Expire(now))return true;
        if(now-last>.08f || !released)since=-1;
        last=now;
        if(!released)return false;
        if(since<0)since=now;
        if(now-since<.10f)return false;
        Pending=false;
        return true;
    }
}

internal sealed class ActionEdge {
    bool held,gap;
    float lastFire=-1;
    internal bool Step(bool active,bool down,float now,bool changed=false,float updateTime=0){
        // A short-press binding can disappear without ever reporting button-up.
        // Only re-arm on a distinct, newer down event after such a gap.
        if(!active){gap=held;return false;}
        bool newer=gap && changed && now+updateTime>lastFire+.22f;
        bool fire=down && (!held || newer) && now-lastFire>=.22f;
        if(fire)lastFire=now;
        gap=false;held=down;
        return fire;
    }
}

internal sealed class ClaimRefresh {
    float due=-1,quietUntil;
    public void Schedule(float now){
        if(due<0 && now>=quietUntil)due=now+.12f;
    }
    public void Cancel(){due=-1;}
    public bool Take(float now,bool enabled,bool neutral){
        if(!enabled){Cancel();return false;}
        if(due<0 || now<due || !neutral)return false;
        Cancel();quietUntil=now+.55f;return true;
    }
}

// Some streaming clients keep reporting valid but identical controller poses
// while showing their desktop. Require exact equality on both hands.
internal sealed class MotionResume {
    Vector3 left,right;
    bool tracking;
    float lastMotion;
    public bool Step(float now,bool valid,Vector3 l,Vector3 r){
        if(!valid){tracking=false;return false;}
        if(tracking && l==left && r==right)return false;
        bool resumed=tracking && now-lastMotion>.45f;
        tracking=true;lastMotion=now;left=l;right=r;
        return resumed;
    }
}
