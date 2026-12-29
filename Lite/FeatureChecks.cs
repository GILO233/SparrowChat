using System;
using System.Net.Http;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

sealed partial class App {
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern IntPtr PanelMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetWindowRgn(IntPtr hwnd,IntPtr region);
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern IntPtr PanelDpiMessage(IntPtr hwnd,int msg,IntPtr w,ref Rectangle suggestedRect);
    static void VerifyPanelScales(InputPanel panel){
        using(var pixels=PanelPixels.Enter()){
            int dpi=panel.PanelDpi;
            var original=panel.Location;
            try{
                foreach(int percent in new[]{100,125,150,175,200,225,250,100}){
                    int target=96*percent/100;
                    var origin=Screen.FromHandle(panel.Handle).WorkingArea.Location;
                    // The four native RECT fields are left, top, right, bottom.
                    var rect=new Rectangle(origin.X,origin.Y,origin.X+(394*percent+50)/100,origin.Y+104*percent/100);
                    PanelDpiMessage(panel.Handle,0x02E0,(IntPtr)(target|(target<<16)),ref rect);
                    int w=panel.Width,h=panel.Height;
                    if(panel.PanelDpi!=target || w!=(394*percent+50)/100 || h!=104*percent/100)throw new Exception("Panel DPI size "+percent);
                    using(var frame=new Bitmap(w,h))
                    using(var shot=new Bitmap(w,h))
                    using(var g=Graphics.FromImage(shot))
                    using(var empty=new Region(Rectangle.Empty)){
                        panel.DrawToBitmap(frame,panel.ClientRectangle);
                        var handle=empty.GetHrgn(g);
                        try{
                            if(GetWindowRgn(panel.Handle,handle)!=3)throw new Exception("Missing rounded window region");
                            using(var mask=Region.FromHrgn(handle)){
                                foreach(var key in panel.Controls.OfType<PanelKey>())
                                    if(!panel.ClientRectangle.Contains(key.Bounds) || key.Width<110*percent/100)
                                        throw new Exception("Button scaling "+percent);
                                g.Clear(Color.FromArgb(34,34,34));g.Clip=mask;g.DrawImageUnscaled(frame,0,0);
                                int r=22*percent/100;
                                for(int y=0;y<r;y++)for(int x=0;x<r;x++)for(int corner=0;corner<4;corner++){
                                    int i=(corner&1)==0?x:w-1-x,j=corner<2?y:h-1-y;
                                    if(!mask.IsVisible(i,j)){
                                        if(x==r-1 && y==r-1)throw new Exception("Excessive clipping");
                                        continue;
                                    }
                                    // Farther in, the key's own antialiased corner may start.
                                    if(x>=r/2 && y>=r/2)continue;
                                    if((x==0 && y==0) || frame.GetPixel(i,j).ToArgb()!=Ink.ToArgb())
                                        throw new Exception($"Panel rim {percent}% at {i},{j}: {frame.GetPixel(i,j)}");
                                }
                                SnapshotImage(shot,"panel-"+percent+".png");
                            }
                        }finally{empty.ReleaseHrgn(handle);}
                    }
                }
            }finally{panel.LayoutPixels(dpi,original);}
        }
    }
    sealed class MockApi:HttpMessageHandler {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken token){
            if(msg.Method==HttpMethod.Get){
                if(msg.RequestUri.AbsolutePath!="/v1/models" || msg.Headers.Authorization?.Parameter!="mock")
                    throw new Exception("Model endpoint or authentication");
                return new HttpResponseMessage{Content=new StringContent("{\"data\":[{\"id\":\"z\"},{\"id\":\"a\"},{\"id\":\"a\"}]}")};
            }
            var body=await msg.Content.ReadAsStringAsync().ConfigureAwait(false);
            if(msg.RequestUri.Host=="index-translate.bilibili.com"){
                if(msg.RequestUri.AbsolutePath!="/v1/chat/completions" || msg.Headers.Authorization!=null ||
                   msg.Headers.UserAgent.ToString()!="Index-Translate-Client/1.0" || body.Contains("never-forward"))
                    throw new Exception("Public translation request");
                if(!body.Contains(body.Contains("image_url")?Options.IndexVision:Options.IndexChat))
                    throw new Exception("Public model ID");
                return new HttpResponseMessage{Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}")};
            }
            bool glm=msg.RequestUri.Host=="open.bigmodel.cn";
            string root=glm?"/api/paas/v4":"/v1";
            bool audio=msg.RequestUri.AbsolutePath==root+"/audio/transcriptions";
            if(body.Contains("image_url") || body.Contains("只翻译提供的 OCR 文字")){
                if(!body.Contains("VRChat") || !body.Contains(Options.DefaultPhotoStyle) || body.Contains(Options.DefaultChatStyle))
                    throw new Exception("Photo context");
            }
            if(body.Contains("image_url")){
                if(!body.Contains("<<<SOURCE>>>") || !body.Contains("[NO_TEXT]") || body.Contains("line breaks"))
                    throw new Exception("Vision response format");
                if(msg.RequestUri.Host!="vision.example.org" || msg.Headers.Authorization.Parameter!="vision-key" || !body.Contains("vision-fixture") || !body.Contains("简体中文") || body.Contains("null") || !body.Contains("base64,"))
                    throw new Exception("Vision request");
                string encoded=body.Split(new[]{"base64,"},StringSplitOptions.None)[1].Split('"')[0].Replace("\\/","/");
                using(var ms=new System.IO.MemoryStream(Convert.FromBase64String(encoded)))
                using(var pic=new System.Drawing.Bitmap(ms)){
                    if(pic.Width>=1280 || pic.Height>=400)throw new Exception("Uncropped picture");
                }
                return new HttpResponseMessage{Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"视觉译文\"}}]}")};
            }
            if(body.Contains("只翻译提供的 OCR 文字")){
                if(!body.Contains("HELLO") || body.Contains("OUTSIDE") || !body.Contains("简体中文") ||
                   msg.Content.Headers.ContentType.MediaType!="application/json" || !body.Contains("不确定的片段或占位符照原样保留"))
                    throw new Exception("OCR request");
                return new HttpResponseMessage{Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"你好，世界！\"}}]}")};
            }
            if(glm && !(audio?body.Contains("glm-asr-2512") && body.Contains("false"):
                body.Contains("glm-4-flash") && body.Contains("0.3")))throw new Exception("GLM payload");
            if(msg.Headers.Authorization.ToString()!=(audio?"Bearer voice-test":"Bearer example") || msg.Method!=HttpMethod.Post ||
               (audio?!body.Contains("voice.wav") || !body.Contains("RIFF") || !glm && !body.Contains("gpt-4o-mini-transcribe"):
                msg.RequestUri.AbsolutePath!=root+"/chat/completions" || !body.Contains("你好") || !body.Contains("英语")))
                throw new Exception("Request format");
            return new HttpResponseMessage{Content=new StringContent(audio?"{\"text\":\"世界\"}":"{\"choices\":[{\"message\":{\"content\":\"Hello\"}}]}")};
        }
    }
    void VerifyVoiceShortcut(){
        int before=layout;
        OnKeyDown(new KeyEventArgs(Keys.F2));
        if(before!=layout)throw new Exception("F2 changed layout");
        var chord=Keys.Shift|Keys.A;
        if(!VoiceShortcut.Valid(chord) || !VoiceShortcut.Valid(Keys.F2) ||
            VoiceShortcut.Valid(Keys.Alt|Keys.F4) || VoiceShortcut.Valid(Keys.None))
            throw new Exception("Shortcut validation");
        var events=new System.Collections.Generic.List<int>();
        int Send(int[] keys){events.AddRange(keys);return keys.Length;}
        foreach(VoiceTrigger mode in new[]{VoiceTrigger.Hold,VoiceTrigger.Toggle}){
            events.Clear();
            var session=new VoiceShortcut(chord,mode,Send);
            if(!session.Start() || session.Start())throw new Exception("Shortcut start");
            if(events.Count!=(mode==VoiceTrigger.Hold?2:4))throw new Exception("Shortcut down");
            if(!session.Stop(true) || !session.Stop(true))throw new Exception("Shortcut end");
            var expected="16,65,-65,-16";
            if(mode==VoiceTrigger.Toggle)expected+=","+expected;
            if(string.Join(",",events)!=expected)throw new Exception("Shortcut key order");
        }
        events.Clear();
        var toggle=new VoiceShortcut(Keys.F2,VoiceTrigger.Toggle,Send);
        if(!toggle.Start() || toggle.Stop(false) || string.Join(",",events)!="113,-113")
            throw new Exception("Shortcut focus loss");
        events.Clear();
        var partial=new VoiceShortcut(chord,VoiceTrigger.Toggle,keys=>{
            if(events.Count==0){events.Add(keys[0]);return 1;}
            return Send(keys);
        });
        if(partial.Start() || string.Join(",",events)!="16,-16")throw new Exception("Partial shortcut cleanup");
        events.Clear();
        doc.Clear();doc.Literal("前");doc.Literal("后");doc.Position(1);BeginVoice();
        systemInput=new TextBox();
        externalVoice=new VoiceShortcut(chord,VoiceTrigger.Hold,Send);
        externalVoice.Start();UpdateVoice("测试");StopFeatures();StopFeatures();
        if(doc.Text!="前后" || doc.Cursor!=1 || string.Join(",",events)!="16,65,-65,-16")
            throw new Exception("Hold cancellation");
        if(VoiceShortcut.AutoDone(VoiceTrigger.Automatic,10,5) || VoiceShortcut.AutoDone(VoiceTrigger.Toggle,2,3)
            || VoiceShortcut.AutoDone(VoiceTrigger.Automatic,3,2) || !VoiceShortcut.AutoDone(VoiceTrigger.Automatic,3,3)
            || VoiceShortcut.Settled(false,3,3) || VoiceShortcut.Settled(true,2,.1f)
            || !VoiceShortcut.Settled(true,2,.8f) || !VoiceShortcut.Settled(false,4,5))
            throw new Exception("Voice final text window");
        doc.Clear();
        Log("F2 unbound, Shift+A, hold, toggle, auto finish, partial input and cancel passed (simulated)");
    }
    sealed class SilentCapture:IVoiceCapture {
        public void Read(System.Collections.Generic.Queue<byte[]> queue,bool finish){}
        public bool SilentFor(float seconds)=>false;
        public void Dispose(){}
    }
    void VerifyVoiceAltSafety(){
        var baseWindow=new ForegroundStamp(new IntPtr(10),20,30,100);
        var receiverWindow=new IntPtr(11);
        var moved=new ForegroundStamp(new IntPtr(12),21,31,100);
        var reused=new ForegroundStamp(baseWindow.Window,77,30,100);
        var desktopInput=new ForegroundStamp(baseWindow.Window,20,30,101);
        var receiverFront=new ForegroundStamp(receiverWindow,20,30,100);
        void Run(string label,bool begin,ForegroundStamp first,ForegroundStamp current,bool safe,int tapResult,
                 bool movedAfterTap,int expectedRequests,string expectedKeys,bool tryBeforeGrace=false){
            VoiceAltFallback fallback=default;
            if(begin)fallback.Begin(first,tryBeforeGrace);
            var sent=new System.Collections.Generic.List<int>();
            int requests=0;
            ForegroundStamp Read()=>current;
            int Send(int[] keys){
                sent.AddRange(keys);
                if(keys.Length==2 && movedAfterTap)current=moved;
                return keys.Length==2?tapResult:keys.Length;
            }
            if(tryBeforeGrace){
                fallback.Poll(.299f,receiverWindow,Read,_=>safe,Send,()=>requests++);
                if(requests!=0 || sent.Count!=0)throw new Exception("Alt ran before grace");
            }
            fallback.Poll(tryBeforeGrace ? .30f : 0f,receiverWindow,Read,_=>safe,Send,()=>requests++);
            if(requests!=expectedRequests || string.Join(",",sent)!=expectedKeys)
                throw new Exception("Alt timing "+label);
            fallback.Poll(.75f,receiverWindow,Read,_=>safe,Send,()=>requests++);
            if(requests!=expectedRequests || string.Join(",",sent)!=expectedKeys)
                throw new Exception("Voice Alt "+label);
        }
        Run("not a voice start",false,baseWindow,baseWindow,true,2,false,0,"");
        Run("ordinary focus succeeded",true,baseWindow,receiverFront,true,2,false,0,"");
        Run("changed foreground before tap",true,baseWindow,moved,true,2,false,0,"");
        Run("reused HWND",true,baseWindow,reused,true,2,false,0,"");
        Run("new desktop input",true,baseWindow,desktopInput,true,2,false,0,"");
        Run("unknown foreground",true,default,baseWindow,true,2,false,0,"");
        Run("unsafe desktop or integrity",true,baseWindow,baseWindow,false,2,false,0,"");
        Run("immediate denial",true,baseWindow,baseWindow,true,2,false,1,"18,-18");
        Run("single attempt",true,baseWindow,baseWindow,true,2,false,1,"18,-18",true);
        Run("denied injection",true,baseWindow,baseWindow,true,0,false,0,"18,-18");
        Run("partial injection cleanup",true,baseWindow,baseWindow,true,1,false,0,"18,-18,-18");
        Run("foreground changed after tap",true,baseWindow,baseWindow,true,2,true,0,"18,-18");
        foreach(bool interrupted in new[]{false,true}){
            var guard=new VoiceAltFallback();
            guard.Begin(baseWindow,false);
            int taps=0,retries=0;
            int Tap(int[] keys){taps++;return 2;}
            guard.Poll(0,receiverWindow,()=>baseWindow,_=>false,Tap,()=>retries++);
            if(!guard.Pending || taps!=0)throw new Exception("Held launch key");
            guard.Poll(.05f,receiverWindow,()=>interrupted?desktopInput:baseWindow,_=>true,Tap,()=>retries++);
            guard.Poll(.1f,receiverWindow,()=>baseWindow,_=>true,Tap,()=>retries++);
            if(taps!=(interrupted?0:1) || retries!=taps)throw new Exception("Release or input cancellation");
        }
        Log("Focus Alt: immediate denial, 300ms grace, held key, cancellation, partial and one retry passed (mock)");
    }
    void VerifyStatelessVoice(){
        var previousEmit=sendState;
        string pulses="";
        sendState=x=>pulses+=x?"T":"F";
        VerifyVoiceAltSafety();
        if(Options.VoiceMode(false,2)!=VoiceTrigger.Toggle || Options.VoiceMode(true,2)!=VoiceTrigger.Automatic ||
           new Options{Cloud=true,VoiceTriggerMode=2}.Upgrade().VoiceTriggerMode!=1 ||
           new Options{ThirdParty=true,VoiceTriggerMode=2}.Upgrade().VoiceTriggerMode!=2)
            throw new Exception("Legacy automatic migration");
        if(!WantsReceiverFocus(false,true,false) || !WantsReceiverFocus(true,true,true) ||
           WantsReceiverFocus(true,true,false) || WantsReceiverFocus(true,false,true))
            throw new Exception("Receiver focus edges");
        if(VoiceFocusFailureHint(false,false) || VoiceFocusFailureHint(false,true) ||
           VoiceFocusFailureHint(true,true) || !VoiceFocusFailureHint(true,false))
            throw new Exception("Only explicit voice focus failure gets a hint");
        if(!VrAltAllowed(true,true,false) || VrAltAllowed(false,true,false) ||
           VrAltAllowed(true,false,false) || VrAltAllowed(true,true,true))
            throw new Exception("VR Alt only on deliberate edge with the VR scene foreground and no voice request");
        var indicator=new WheelDirectionMark();
        indicator.Observe(0,1);
        if(!indicator.NeedsPaint(1) || !indicator.Paint(1,out double angle) || Math.Abs(angle)>.001)
            throw new Exception("Wheel indicator first visible");
        indicator.Observe(1,0);
        if(indicator.NeedsPaint(1.02f) || !indicator.NeedsPaint(1.04f) ||
           !indicator.Paint(1.04f,out angle) || Math.Abs(angle-Math.PI/2)>.001)
            throw new Exception("Wheel indicator coalesces angle-only paint");
        indicator.Observe(0,0);
        if(!indicator.NeedsPaint(1.045f) || indicator.Paint(1.045f,out _) || indicator.NeedsPaint(1.05f))
            throw new Exception("Wheel indicator clears exactly on neutral");
        VerifyDirectKeyPulses();
        var pulse=new WheelPressPulse();
        if(!WheelPressPulse.Action(6) || !WheelPressPulse.Action(7) || WheelPressPulse.Action(4) ||
           pulse.Poll(1))throw new Exception("Wheel press routing");
        pulse.Start(7,1);
        if(pulse.At(7,1.05f)<=0 || pulse.At(6,1.05f)!=0 ||
           !pulse.Poll(1.2f) || pulse.Poll(1.21f) || pulse.At(7,1.21f)!=0)
            throw new Exception("Wheel press cleanup");
        var realDispatch=voiceDispatch;
        var events=new System.Collections.Generic.List<int>();
        bool sent=false;var realSend=sendChat;sendChat=_=>sent=true;
        options=new Options{ThirdParty=true,VoiceKeyCode=(int)Keys.F2,VoiceTriggerMode=2};
        EnsureReceiver();var form=receiver;var field=receiverField;
        var buttons=receiver.Controls.OfType<PanelKey>().OrderBy(k=>k.Index).ToArray();
        if(buttons.Length!=3 || buttons.Any(k=>k.CanSelect || k.TabStop) || CancelReceiverVoice())
            throw new Exception("Input panel must not take keyboard focus");
        var realPanel=panelDispatch;
        try{
            panelDispatch=keys=>{events.AddRange(keys);return keys.Length;};
            var center=(IntPtr)((30<<16)|52);
            var fg=GetForegroundWindow();
            if(form.Region==null || form.Region.IsVisible(0,0) || !form.Region.IsVisible(12,form.Height/2))
                throw new Exception("Panel rim");
            foreach(Control control in buttons.Cast<Control>().Concat(new Control[]{form})){
                if(PanelMessage(control.Handle,MouseActivate,form.Handle,IntPtr.Zero)!=(IntPtr)NoActivate)
                    throw new Exception("Panel mouse activation");
            }
            foreach(var button in buttons){
                PanelMessage(button.Handle,LeftDown,(IntPtr)1,center);
                PanelMessage(button.Handle,LeftUp,IntPtr.Zero,center);
            }
            var old=form.Location;
            PanelMessage(form.Handle,LeftDown,(IntPtr)1,(IntPtr)((9<<16)|32));
            PanelMessage(form.Handle,MouseMoveMessage,(IntPtr)1,(IntPtr)((9<<16)|12));
            PanelMessage(form.Handle,LeftUp,IntPtr.Zero,(IntPtr)((9<<16)|32));
            if(form.Left!=old.X-20 || form.Top!=old.Y || fg!=GetForegroundWindow())
                throw new Exception("Rim drag or key changed focus");
            form.Location=old;
            if(string.Join(",",events)!="17,67,-67,-17,17,86,-86,-17,8,-8" || form.ActiveControl!=field)
                throw new Exception("Panel key dispatch");
            events.Clear();
            var erase=buttons[2];
            PanelMessage(erase.Handle,LeftDown,(IntPtr)1,center);
            int delay=250*(1+SystemInformation.KeyboardDelay);
            double period=PanelKey.RepeatPeriod(SystemInformation.KeyboardSpeed);
            if(events.Count!=2 || Math.Abs(PanelKey.RepeatPeriod(31)*30-1000)>.01)throw new Exception("Backspace initial press or speed");
            erase.RepeatBackspace(new System.Drawing.Point(-9,30),true,delay-1);
            if(events.Count!=2)throw new Exception("Early backspace");
            erase.RepeatBackspace(new System.Drawing.Point(-9,30),true,delay);
            erase.RepeatBackspace(new System.Drawing.Point(erase.Width+8,30),true,delay+period);
            PanelMessage(erase.Handle,LeftUp,IntPtr.Zero,center);
            if(string.Join(",",events)!="8,-8,8,-8,8,-8")throw new Exception("Repeat drift or extra release");
            events.Clear();
            PanelMessage(erase.Handle,LeftDown,(IntPtr)1,center);
            events.Clear();
            erase.RepeatBackspace(new System.Drawing.Point(-erase.Width,30),true,delay);
            PanelMessage(erase.Handle,LeftUp,IntPtr.Zero,center);
            if(events.Count!=0)throw new Exception("Backspace did not stop");
        }finally{panelDispatch=realPanel;events.Clear();}
        doc.Clear();
        field.Text="before voice request";
        if(doc.Count!=0)throw new Exception("Receiver is dormant initially");
        voiceDispatch=keys=>{events.AddRange(keys);return keys.Length;};
        try{
            for(int i=0;i<2;i++){
                Sync(false);pulses="";
                StartOneShot();
                if(pulses!="")throw new Exception("OSC before shortcut dispatch");
                if(!oneShotPending || !awaitingFocus || Listening || dictating || systemInput!=null || mic!=null)
                    throw new Exception("One-shot must not start a session");
                if(voiceFeedback!="正在准备")throw new Exception("Preparing voice feedback");
                awaitingFocus=false;SendOneShot(Keys.F2); // Mock successful focus/dispatch; never inject in QA.
                if(pulses!="T")throw new Exception("Automatic OSC activation");
                typing.Tick(Time+5,true,false,sendState);
                if(pulses!="TT")throw new Exception("Automatic OSC refresh");
                typing.Tick(Time+11,true,false,sendState);
                if(pulses!="TTF")throw new Exception("Automatic OSC expiry");
                if(voiceFeedback!="正在语音输入...")
                    throw new Exception("External activation feedback after dispatch");
                if(Listening || dictating || externalVoice!=null || !autoReception || !ReferenceEquals(form,receiver))
                    throw new Exception("One-shot must remain stateless");
                if(i==0){
                    field.Text="first";
                    if(pulses!="TTFT")throw new Exception("Automatic OSC transcript");
                    field.Text="first.";field.Text="first.";
                    if(doc.Text!="first.")throw new Exception("Repeated/corrected transcript");
                    doc.Literal("!");field.Text="first. More";
                    if(doc.Text!="first.! More")throw new Exception("Draft edit protected");
                    field.Text="first. More here";
                    if(doc.Text!="first.! More here")throw new Exception("Continued transcript must not duplicate skipped prefix");
                    field.Clear();field.Text="first. More here";
                    if(doc.Text!="first.! More here")throw new Exception("Reset replay dedup");
                }
            }
            field.Text=" next";
            if(doc.Text!="first.! More herenext" || sent || string.Join(",",events)!="113,-113,113,-113")
                throw new Exception("Exactly one tap per click and draft only");
            options.VoiceTriggerMode=1;
            field.Text="ignored after mode switch";
            if(doc.Text!="first.! More herenext")throw new Exception("Mode switch disables auto reception");
            options.VoiceTriggerMode=2;
            Command("发送");field.Text=" next late";
            if(!sent || doc.Text!="" || autoReception)throw new Exception("Late auto text after send");
            StartOneShot();awaitingFocus=false;SendOneShot(Keys.F2);StopFeatures();field.Text="delayed";
            if(doc.Text!="" || autoReception)throw new Exception("Late auto text after stop");
        }finally{Sync(false);sendState=previousEmit;ResetAutoVoice();voiceDispatch=realDispatch;sendChat=realSend;doc.Clear();}
        Log("Persistent receiver, focus edges, two stateless shortcut taps, draft dedup and finite wheel press passed");
    }
    void VerifyDirectKeyPulses(){
        int oldLang=language,oldLayout=layout;
        try{
            doc.Clear();
            foreach(int lang in new[]{1,2,0}){
                language=lang;
                SetLayout(lang==0?3:Options.HoneycombLayout);
                int slot=Array.IndexOf(labels,lang==2?"1":"a");
                if(slot<0 || HexLayout)throw new Exception("Missing direct-layout test key");
                var loc=xy[slot];
                Pointer(loc,Surface.Miss,true);
                if(lang==0?firstCode!="a":doc.Text!=labels[slot])throw new Exception("Input missed on press lang="+lang+" count="+doc.Count+" code="+firstCode);
                if(BoardPressAt(slot)<=0 || BoardPressAt(slot+1)!=0)
                    throw new Exception("Direct key press must drive one shared pulse");
                Pointer(loc,Surface.Miss,false);
                if(hover!=slot || held || drawing)throw new Exception("Direct release must not flash off or retain trigger");
                doc.Clear();ClearCode();
            }
            language=0;SetLayout(Options.HoneycombLayout);
            if(BoardPressAt(0)!=0)throw new Exception("Direct press animation leaked to glide board");
        }finally{boardPress.Clear();language=oldLang;SetLayout(oldLayout);doc.Clear();}
        Log("English, number and Xiaohe keys use the same finite press pulse; glide unchanged");
    }
    void VerifyVoiceModes(){
        Sync(false);
        string sent="";
        sendState=value=>sent+=value?"T":"F";
        for(int type=0;type<3;type++)foreach(VoiceTrigger mode in new[]{VoiceTrigger.Hold,VoiceTrigger.Toggle}){
            options=new Options{ThirdParty=type==2,Cloud=type==1,VoiceKeyCode=(int)Keys.F2,
                VoiceTriggerMode=(int)mode,VoiceKey="mock",VoiceIdleSeconds=17};
            doc.Clear();sent="";VoicePress(1);
            if(sent!="T")throw new Exception("Voice OSC start "+type+" "+mode);
            if(type==1 && activity!="正在语音输入...")throw new Exception("API cue follows active microphone");

            if(!Listening || (mic!=null)!=options.Cloud || (voiceSource==1)!=(mode==VoiceTrigger.Hold))
                throw new Exception("Voice input start "+type+" "+mode);

            UpdateVoice("新文字");
            if(type==0 && mode==VoiceTrigger.Toggle){
                spiral.SelectTool(2);PaintWheel();
                SnapshotImage(wheel.Image,"listening.png");
            }
            CheckVoiceRelease(0);
            if(mode!=VoiceTrigger.Hold){
                if(!Listening)throw new Exception("Button release stopped toggle or automatic");
                VoicePress(1);
            }
            if(sent!="TF")throw new Exception("Voice OSC stop "+type+" "+mode+" "+sent);
            if(Listening || dictating || voiceSource!=0)throw new Exception("Voice end "+type+" "+mode);
        }
        VerifyStatelessVoice();
        sent="";
        var realSend=sendChat;
        string sentText=null;
        sendChat=value=>sentText=value;
        try{
            for(int type=0;type<3;type++)foreach(VoiceTrigger mode in new[]{VoiceTrigger.Hold,VoiceTrigger.Toggle}){
                options=new Options{ThirdParty=type==2,Cloud=type==1,VoiceKeyCode=(int)Keys.F2,
                    VoiceTriggerMode=(int)mode,VoiceKey="mock",Key="mock",Typing=false};
                doc.Clear();doc.Literal("前");VoicePress(1);
                UpdateVoice("发送内容");sentText=null;
                Command("发送");
                if(sentText!="前发送内容" || doc.Count!=0 || Listening || dictating || voiceSource!=0)
                    throw new Exception("Voice send "+type+" "+mode);
                VoicePress(1);UpdateVoice("翻译内容");
                Feature(true);
                if(!choosingLanguage || doc.Text!="翻译内容" || Listening || dictating || voiceSource!=0)
                    throw new Exception("Voice translate "+type+" "+mode);
                CloseSubmenu();doc.Clear();
            }
        }finally{sendChat=realSend;}
        if(sent!="")throw new Exception("Voice OSC disabled");
        sendState=_=>{};
        Log("All six managed voice modes preserve preview on mock send and translation selection");
        Log("All six managed voice modes, manual release and text reset passed (simulated)");
    }
    void VerifyVoicePress(){
        options=new Options{ThirdParty=true,VoiceKeyCode=(int)Keys.F2,VoiceTriggerMode=(int)VoiceTrigger.Hold};
        options.Buttons[0]=PadMap.Voice;
        Opacity=0;ShowInTaskbar=false;Show();
        var sent=new System.Collections.Generic.List<int>();
        foreach(int key in new[]{1,StickVoice}){
            lastActions=0;spiral.SelectTool(VoiceSlot);
            if(key==StickVoice){
                LeftGesture(System.Numerics.Vector2.Zero);
                LeftGesture(new System.Numerics.Vector2(1,1));
                micSince=Time-.3f;
                LeftGesture(new System.Numerics.Vector2(1,1));
            }else DispatchPad(PadMap.Actions(options.Buttons,key),false,key);
            if(systemInput==null || voiceSource!=key)throw new Exception("Hold source "+key);
            sent.Clear();
            externalVoice=new VoiceShortcut(Keys.F2,VoiceTrigger.Hold,keys=>{sent.AddRange(keys);return keys.Length;});
            externalVoice.Start();spiral.SelectTool(2);
            CheckVoiceRelease(key);
            if(sent.Count!=1 || finishingInput)throw new Exception("Premature key up");
            if(key==StickVoice)LeftGesture(System.Numerics.Vector2.Zero);
            else CheckVoiceRelease(8);
            CheckVoiceRelease(0);
            if(!finishingInput || voiceSource!=0 || string.Join(",",sent)!="113,-113")
                throw new Exception("Physical button release");
            systemInput.Text="松手结果";
            if(doc.Text!="松手结果")throw new Exception("Delayed text after release");
            StopFeatures();
        }
        lastActions=0;VoicePress(MouseVoice);awaitingFocus=true;
        FinishInput();
        if(systemInput!=null || voiceSource!=0 || awaitingFocus)throw new Exception("Released before focus");
        options.VoiceTriggerMode=(int)VoiceTrigger.Toggle;
        VoicePress(1);CheckVoiceRelease(0);
        if(systemInput==null || voiceSource!=0)throw new Exception("Toggle released early");
        StopFeatures();VerifyVoiceModes();Hide();spiral.Reset();
        Log("Direct voice, wheel hold, physical release, delayed text and toggle passed (simulated)");
    }
    static void VerifyRegistration(){
        var manifest=System.IO.Path.Combine(Root,"keyboard.vrmanifest");
        if(Options.PreviewBuild ? System.IO.File.Exists(manifest) : !System.IO.File.ReadAllText(manifest).Contains(SteamInput.Key))
            throw new Exception("Unexpected SteamVR app registration manifest");
        var data=System.IO.Path.Combine(Data,"SteamVR");
        var actions=System.IO.File.ReadAllText(System.IO.Path.Combine(data,"actions.json"));
        var touch=System.IO.File.ReadAllText(System.IO.Path.Combine(data,"touch.json"));
        if(!actions.Contains(SteamInput.TogglePath) ||
           touch.Contains(SteamInput.TogglePath)!=Options.PreviewBuild)
            throw new Exception("Wrong build input manifest");
        if(Options.PreviewBuild && (SteamInput.Key=="local.vrpinyin.lite" || Options.SingleInstance==@"Local\VRPinyinLite"
            || actions.Contains("/actions/global/in/toggle") || SteamInput.Install(true)!=2 || SteamInput.Install(false)!=2))
            throw new Exception("Preview identity or registration");
        Log("Build isolation passed "+SteamInput.Key+" "+SteamInput.TogglePath);
        foreach(bool initial in new[]{false,true}){
            bool auto=initial;
            int adds=0,removes=0;
            void Ensure(){adds++;}
            void Set(bool v){auto=v;}
            Valve.VR.EVRApplicationError Remove(){
                removes++;auto=!initial;
                return Valve.VR.EVRApplicationError.None;
            }
            if(!SteamInput.Reconcile(initial,()=>auto,Set,Ensure,Remove) || auto!=initial || adds!=2 || removes!=1)
                throw new Exception("SteamVR duplicate cleanup");
            if(!SteamInput.Reconcile(initial,()=>auto,Set,Ensure,null) || auto!=initial || adds!=3 || removes!=1)
                throw new Exception("SteamVR subsequent launch");
            if(SteamInput.Reconcile(initial,()=>auto,Set,Ensure,()=>Valve.VR.EVRApplicationError.IPCFailed))
                throw new Exception("SteamVR cleanup must retry");
        }
    }
    void VerifyReleaseSettings(){
        var dir=Path.Combine(Path.GetTempPath(),"SparrowAudit-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            var path=Path.Combine(dir,"options.json");
            var fresh=Options.Load(path,out _);
            if(!fresh.Vision || fresh.AutoTranslate || !fresh.TranslationReady() || fresh.Key!="" ||
               fresh.VisionKey!="" || !fresh.ForVision().TranslationReady())throw new Exception("Free defaults");
            fresh.AutoTranslate=true;
            if(!Options.Decode(Options.Encode(fresh)).Upgrade().AutoTranslate ||
               Options.PublicIndex(Options.IndexUrl+".invalid") || Options.PublicIndex(Options.IndexUrl+"?q=1"))
                throw new Exception("Public endpoint scope");
            fresh.Key=fresh.VisionKey="never-forward";
            using(var fake=new HttpClient(new MockApi())){
                foreach(var kind in new[]{"chat","ocr","image"}){
                    if(CloudApi.Run(fresh,"test",null,CancellationToken.None,fake,kind=="ocr",
                       kind=="image"?new byte[]{1,2}:null).GetAwaiter().GetResult()!="ok")
                        throw new Exception("Public translation test "+kind);
                }
            }
            File.WriteAllBytes(path,Options.Encode(new Options{Url="https://example.org/v1",Chat="custom",Key="mock"}));
            var old=Options.Load(path,out _);
            if(old.Url!="https://example.org/v1" || old.Chat!="custom" || old.Key!="mock" || old.Vision)
                throw new Exception("Preserve saved translation settings");
            File.WriteAllText(path,"{broken");
            var defaults=Options.Load(path,out string warning);
            if(warning==null || defaults.OscPort!=9000 || defaults.Layout!=Options.RadialLayoutId ||
                Directory.GetFiles(dir,"options.json.invalid-*").Length!=1 ||
                Options.Load(path,out warning).OscPort!=9000 || warning!=null)throw new Exception("Broken settings recovery");
            if(new Options().MuteChatSound || Options.Decode(Encoding.UTF8.GetBytes("{}")).Upgrade().MuteChatSound ||
               !Options.Decode(Options.Encode(new Options{MuteChatSound=true})).Upgrade().MuteChatSound)
                throw new Exception("Chatbox sound defaults or persistence");
            foreach(int n in new[]{0,-1,1,9000,9100,65535,65536}){
                var o=Options.Decode(Options.Encode(new Options{OscPort=n})).Upgrade();
                if(o.OscPort!=(n<1 || n>65535?9000:n))throw new Exception("OSC port validation");
            }
        }finally{foreach(var path in Directory.GetFiles(dir))File.Delete(path);Directory.Delete(dir);}
        using(var udp=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0))){
            int port=((System.Net.IPEndPoint)udp.Client.LocalEndPoint).Port;
            udp.Client.ReceiveTimeout=2000;
            var src=new System.Net.IPEndPoint(System.Net.IPAddress.Any,0);
            Chatbox.Send("test",port,true);Chatbox.Send("test",port,false);Chatbox.Typing(true,port);Chatbox.Typing(false,port);
            foreach(var packet in new[]{Chatbox.Packet("test"),Chatbox.Packet("test",false),Chatbox.TypingPacket(true),Chatbox.TypingPacket(false)})
                if(!udp.Receive(ref src).SequenceEqual(packet))throw new Exception("OSC custom endpoint");
        }
        int pending=3,attempts=0,closes=0;
        uint Step()=>Microphone.ReleaseStep(ref pending,()=>0u,
            index=>index==1 && attempts++==0?33u:0u,()=>++closes==1?33u:0u);
        if(Step()!=33 || pending!=2 || closes!=0 || Step()!=33 || pending!=0 || Step()!=0 || closes!=2)
            throw new Exception("Microphone retry");
        string seen="";
        ModelStore.WithFallback((url,p,ct)=>{
            if(url==ModelStore.Mirror){seen+="C";throw new InvalidDataException();}
            if(url==ModelStore.Address)seen+="G";
            return System.Threading.Tasks.Task.CompletedTask;
        },null,System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        if(seen!="CG")throw new Exception("Model fallback");
        Log("Custom port, broken profile, microphone retry and model fallback passed");
    }
    int VerifyFeatures(){
        var google=new Options{GoogleSpeech=true,Cloud=true,Key="mock",AppendTranslation=true,AutoTranslate=true,GoogleLanguage="en-US"};
        var restored=Options.Decode(Options.Encode(google)).Upgrade();
        if(!restored.GoogleSpeech || !restored.AutoTranslate || new Options().AutoTranslate || !restored.AppendTranslation || restored.GoogleLanguage!="en-US" ||
           new Options().AppendTranslation || TranslationText("你好","Hello",false)!="Hello" ||
           TranslationText("你好","Hello",true)!="你好 Hello")throw new Exception("Translation settings");
        if(CloudApi.ReadGoogle("{\"result\":[]}\n{\"result\":[{\"alternative\":[{\"transcript\":\"你好\"},{\"transcript\":\"错\"}]}]}")!="你好")
            throw new Exception("Google recognition");
        using(var catalog=new HttpClient(new MockApi()))
            foreach(var endpoint in new[]{"https://example.org/v1/","https://example.org/v1/chat/completions","https://example.org/v1/audio/transcriptions"})
                if(string.Join(",",CloudApi.Models(endpoint,"mock",CancellationToken.None,catalog).GetAwaiter().GetResult())!="a,z")
                    throw new Exception("Model list");
        VerifyReleaseSettings();
        VerifyRegistration();
        if(!CloudApi.HttpError("open.bigmodel.cn",429,"{\"error\":{\"code\":\"1305\"}}").Contains("模型繁忙") ||
           !CloudApi.HttpError("open.bigmodel.cn",429,"{\"code\":1113}").Contains("余额") ||
           CloudApi.HttpError("api.siliconflow.cn",429,"{\"code\":1305}").Contains("模型繁忙"))
            throw new Exception("Provider error mapping");
        testing=true;
        var codec=new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Options));
        using(var memory=new System.IO.MemoryStream()){
            var profile=new Options{Layout=3,ScanLanguage="es-MX",ScanTarget="日语"};profile.Buttons[0]=PadMap.Translate;
            codec.WriteObject(memory,profile);memory.Position=0;
            var readBack=((Options)codec.ReadObject(memory)).Upgrade();
            if(readBack.ScanLanguage!="es-MX" || readBack.ScanTarget!="日语" ||
                DefaultSource(new[]{"en-US","es-MX"},readBack.ScanLanguage)!=1 ||
                DefaultSource(new[]{"es-MX","en-US"},"missing")!=1 ||
                DefaultTarget("日语")<0 || StandardTargets[DefaultTarget("日语")]!="日语" ||
                new Options{Layout=1}.Upgrade().Layout!=0)throw new Exception("Photo defaults or layout migration");
            if(readBack.Layout!=3 || readBack.Buttons[0]!=PadMap.Translate)throw new Exception("Control profile");
        }
        using(var old=new System.IO.MemoryStream(Encoding.UTF8.GetBytes("{\"Layout\":2,\"Version\":2}"))){
            var migrated=((Options)codec.ReadObject(old)).Upgrade();
            if(migrated.Phrases.Length!=8 || migrated.CopyPhrase || migrated.Layout!=2 || migrated.VoiceIdleSeconds!=10 || migrated.VoiceTriggerMode!=1 || !migrated.Buttons.SequenceEqual(PadMap.Default()))throw new Exception("Profile migration");
        }
        var bindings=PadMap.Upgrade(new[]{4,14,3,2,13,0,1});
        if(!bindings.SequenceEqual(new[]{4,14,3,2,13,0}) || !bindings.SequenceEqual(PadMap.Default()) ||
           PadMap.Actions(bindings,64)!=0 || Has(PadMap.Actions(bindings,63),PadMap.Confirm))
            throw new Exception("Fixed trigger");
        for(int i=0;i<PadMap.Names.Length;i++)
            if(PadMap.Id(i)==PadMap.Confirm || PadMap.Index(PadMap.Id(i))!=i)throw new Exception("Selectable actions");
        Log("Controller settings and legacy profile migration passed");
        Settings();VerifyVoiceShortcut();
        float since=-1;
        if(StableFocus(false,0,ref since) || StableFocus(true,.12f,ref since) ||
           StableFocus(false,.16f,ref since) || StableFocus(true,.5f,ref since) ||
           !StableFocus(true,.58f,ref since))throw new Exception("Dictation focus delay");
        Log("Delayed dictation activation and focus interruption passed");
        foreach(bool third in new[]{false,true}){
            options.ThirdParty=third;options.VoiceKeyCode=(int)Keys.F2;
            BeginVoice();StartSystemInput();
            if(receiver==null || !receiver.TopMost || receiver.ShowInTaskbar || Visible || systemInput.Parent!=receiver)
                throw new Exception("Independent voice window");
            receiver.Opacity=0;receiver.Show();
            if(!third)VerifyPanelScales((InputPanel)receiver);
            var voiceHandle=receiverField.Handle;
            systemInput.Text="实时";systemInput.Text="实时听写";
            if(doc.Text!="实时听写")throw new Exception("Dictation preview");
            using(var preview=new System.Drawing.Bitmap(receiver.Width,receiver.Height)){
                receiver.DrawToBitmap(preview,new System.Drawing.Rectangle(0,0,receiver.Width,receiver.Height));
                SnapshotImage(preview,"voice-window.png");
            }
            var previous=receiver;
            StopFeatures();
            BeginVoice();StartSystemInput();awaitingFocus=true;
            FinishInput();
            if(awaitingFocus || dictating || systemInput!=null)throw new Exception("Cancel pending focus");
            if(voiceHandle!=receiverField.Handle)
                throw new Exception("Panel edit handle changed");
            if(previous.IsDisposed || receiver!=previous || doc.Count!=0)throw new Exception("Persistent voice popup cleanup");
        }
        VerifyVoicePress();VerifyQuickVoice();VerifyOutgoing();
        options=new Options();
        Log("Independent dictation window, text correction and disposal passed (no microphone)");
        var pending=new TaskCompletionSource<string>();
        job=pending.Task;cancel=new CancellationTokenSource();
        var stop=cancel.Token;
        Command("空格");pending.SetResult("late");
        if(!stop.IsCancellationRequested || job!=null || doc.Text!=" ")throw new Exception("Stale result");
        doc.Clear();
        var o=new Options{Key="example",VoiceKey="voice-test"};
        var profileCopy=o.ForTarget(o.Target);profileCopy.Vision=true;profileCopy.VisionModel="fixture";
        var saved=Options.Encode(profileCopy);var plain=Options.Decode(saved);
        if(!Encoding.UTF8.GetString(saved).Contains(o.Key) || plain.Key!=o.Key || !plain.Vision || plain.VisionModel!="fixture")
            throw new Exception("JSON settings");
        Log("Plain JSON and vision settings passed");
        var audio=Microphone.Wave(new byte[32000]);
        if(audio.Length!=32044 || BitConverter.ToInt32(audio,24)!=16000)throw new Exception("Wave");
        using(var http=new HttpClient(new MockApi())){
            Log("Checking translation");
            if(Task.Run(()=>CloudApi.Run(o,"你好",null,CancellationToken.None,http)).GetAwaiter().GetResult()!="Hello" ||
               Task.Run(()=>CloudApi.Run(o,null,audio,CancellationToken.None,http)).GetAwaiter().GetResult()!="世界")throw new Exception("API");
        }
        var t=new TypingState();string events="";Action<bool> emit=x=>events+=x?"T":"F";
        t.Tick(1,true,false,emit);t.Edit(2);t.Tick(2,true,false,emit);t.Tick(3,true,false,emit);
        t.Tick(4,true,false,emit);t.Tick(6,true,false,emit);t.Tick(7,true,true,emit);t.Tick(8,false,true,emit);
        if(events!="TTFTF" || Chatbox.TypingPacket(true).Length!=20 ||
            Encoding.ASCII.GetString(Chatbox.TypingPacket(false))!="/chatbox/typing\0,F\0\0" || Chatbox.TypingPacket(true)[17]!=84)
            throw new Exception("OSC");
        InsertResult("你好",true);doc.Position(1);InsertResult("世界",false);doc.Delete();
        if(doc.Text!="你世好")throw new Exception("Insert");
        InsertResult("Hello",true);if(doc.Text!="Hello")throw new Exception("Replace");
        Log("Translation and transcription mocks, OSC state and text editing passed");
        doc.Position(2);BeginVoice();UpdateVoice("我");UpdateVoice("我们");UpdateVoice("我门");UpdateVoice("我们");
        if(doc.Text!="He我们llo")throw new Exception("Live replacement");
        StopFeatures();if(doc.Text!="Hello")throw new Exception("Cancel voice");
        var queue=new System.Collections.Generic.Queue<byte[]>();var chunks=new SpeechChunks();
        for(int i=0;i<10;i++)chunks.Add(new byte[3200],queue);
        if(queue.Count!=0)throw new Exception("Silent upload");
        var sound=Enumerable.Repeat((byte)10,3200).ToArray();
        for(int i=0;i<10;i++)chunks.Add(sound,queue);
        for(int i=0;i<5;i++)chunks.Add(new byte[3200],queue);
        if(queue.Count!=1)throw new Exception("Pause");
        for(int i=0;i<40;i++)chunks.Add(sound,queue);
        if(queue.Count!=2)throw new Exception("Continuous speech");
        foreach(string url in new[]{"https://open.bigmodel.cn",Options.Zhipu+"/",Options.Zhipu+"/chat/completions"}){
            o.Url=url;o.VoiceUrl=Options.Zhipu+"/audio/transcriptions";
            if(o.Endpoint(false).AbsoluteUri!=Options.Zhipu+"/chat/completions" ||
                o.Endpoint(true).AbsoluteUri!=Options.Zhipu+"/audio/transcriptions")throw new Exception("GLM address");
        }
        var textOnly=new Options{VisionUrl=Options.Zhipu,VisionModel="glm-4-flash",VisionKey="test"};
        using(var stub=new HttpClient(new MockApi())){
            try{
                CloudApi.Run(textOnly,null,null,CancellationToken.None,stub,png:new byte[]{1}).GetAwaiter().GetResult();
                throw new Exception("Text model accepted for image");
            }catch(FeatureError e) when(e.Message.Contains("不支持读图")){}
        }
        o.Chat="glm-4-flash";o.Speech="glm-asr-2512";
        using(var http=new HttpClient(new MockApi())){
            if(Task.Run(()=>CloudApi.Run(o,"你好",null,CancellationToken.None,http)).GetAwaiter().GetResult()!="Hello" ||
               Task.Run(()=>CloudApi.Run(o,null,audio,CancellationToken.None,http)).GetAwaiter().GetResult()!="世界")throw new Exception("GLM");
        }
        using(var http=new HttpClient(new MockApi())){
            var samples=new System.Collections.Generic.Queue<byte[]>();
            if(!TestSpeech(o,samples,CancellationToken.None,http).Result.Contains("未上传"))throw new Exception("Silent test");
            samples.Enqueue(audio);samples.Enqueue(audio);
            if(!Task.Run(()=>TestSpeech(o,samples,CancellationToken.None,http)).Result.Contains("世界"))throw new Exception("ASR test");
            Log("Speech test: silence skipped and GLM mock passed");
        }
        foreach(int i in LayoutIds){SetLayout(i);if(layout!=i || slip.Hive!=(i==0 || i==4))throw new Exception("Layout");}
        Log("Live replacement, cancel, audio segmentation, independent keys and GLM endpoints passed");
        return 0;
    }
}
