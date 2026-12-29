using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using System.Numerics;
using System.Runtime.InteropServices;
using VRPinyin.Kuaizi;

sealed partial class App:Form {
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Data=Path.Combine(Root,"Data");
    static readonly Stopwatch Clock=Stopwatch.StartNew();
    public static float Time=>(float)Clock.Elapsed.TotalSeconds;
    static string snapshotDir;
    static void SnapshotImage(Image image,string name){
        if(snapshotDir!=null)image.Save(Path.Combine(snapshotDir,name),System.Drawing.Imaging.ImageFormat.Png);
    }
    static readonly object logLock=new object();
    internal static volatile bool Logging;
    public static void Log(string s){
        if(RecoveryLog.Active){RecoveryLog.Existing(s);return;}
        if(!Logging)return;
        try{
            lock(logLock){
                if(!Logging)return;
                var file=new FileInfo(Path.Combine(Root,"Lite.log"));
                if(file.Exists && file.Length>=2*1024*1024){
                    var old=file.FullName+".previous";
                    if(File.Exists(old))File.Replace(file.FullName,old,null);
                    else file.MoveTo(old);
                }
                File.AppendAllText(Path.Combine(Root,"Lite.log"),DateTime.Now+" "+s+Environment.NewLine);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    readonly VoiceKeySender voiceKeys=new VoiceKeySender();
    readonly Timer timer=new Timer();
    readonly Rectangle boardRect=new Rectangle(298,190,702,445),wheelRect=new Rectangle(5,240,298,298),panelRect=new Rectangle(208,49-70,600,216+70);
    readonly ToolStripMenuItem link=new ToolStripMenuItem("连接 SteamVR"),send=new ToolStripMenuItem("OSC"){Checked=true};
    bool awake,testing,device,ticking;
    readonly NotifyIcon tray=new NotifyIcon();
    float reconnectAt;
    bool exiting;
    string status="桌面测试";
    [DllImport("winmm.dll")]static extern uint timeBeginPeriod(uint n);
    [DllImport("winmm.dll")]static extern uint timeEndPeriod(uint n);
    static Button Setup(Button b,string text,int x,int width){
        b.Text=text;b.SetBounds(x,9,width,33);b.FlatStyle=FlatStyle.Flat;b.BackColor=Slate;b.ForeColor=Teal;
        b.FlatAppearance.BorderSize=0;b.TabStop=false;return b;
    }
    static Icon BrandIcon(int size){
        using(var stream=typeof(App).Assembly.GetManifestResourceStream("SparrowChat.ico"))
        using(var icon=new Icon(stream,size,size))return (Icon)icon.Clone();
    }
    App(){
        sendState=Emit;sendChat=text=>Chatbox.Send(text,options.OscPort,!options.MuteChatSound);
        Text=Options.InstanceName+" 0.60.12";Icon=BrandIcon(32);
        ClientSize=new Size(1000,620);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        BackColor=Ink;ForeColor=Color.White;DoubleBuffered=true;KeyPreview=true;
        Font=new Font("Microsoft YaHei UI",10);
        surfaces=new[]{board,panel,wheel,oldWheel,beam,dot,rightWheel,rightPrevious};
        spiral.Reset();Arrange();
        timer.Interval=16;timer.Tick+=(s,e)=>{
            if(ticking || exiting || IsDisposed)return;
            ticking=true;
            try{Frame();Sample();MemoryTick();}finally{ticking=false;}
        };
        tray.Icon=Icon;tray.Text=Text;
        tray.DoubleClick+=(s,e)=>Settings();
        var menu=new ContextMenuStrip();
        menu.Items.Add(Options.PreviewBuild?"测试版设置":"设置",null,(s,e)=>Settings());
        menu.Items.Add("测试键盘",null,(s,e)=>RestoreWindow());
        menu.Items.Add("聚焦输入面板",null,(s,e)=>RequestReceiver());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(link);menu.Items.Add(send);menu.Items.Add(record);
        link.Click+=(s,e)=>{if(steam==null)Connect();else if(!Options.PreviewBuild)OpenBindings();};
        send.Click+=(s,e)=>{osc=!osc;send.Checked=osc;if(!osc)Sync(false);repaint=true;};
        record.Click+=(s,e)=>ToggleRecording();
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出输入法",null,(s,e)=>ExitApp());
        tray.ContextMenuStrip=menu;
        Resize+=(s,e)=>{if(!testing && WindowState==FormWindowState.Minimized)ClosePreview();};
        Application.AddMessageFilter(voiceKeys);
        FormClosing+=(s,e)=>{
            if(!exiting && e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;ClosePreview();return;
            }
            StopFeatures();
        };
        FormClosed+=(s,e)=>{
            timer.Stop();StopRecording(false);Disconnect();
            if(exiting || !testing)Application.ExitThread();
        };
    }
    void RunTray(){
        // A message target for BeginInvoke and timers, never a visible startup form.
        _=Handle;
        if(!testing){
            string warning;
            try{options=Options.Startup(out warning);}
            catch{options=new Options();warning="设置读取失败，已使用默认设置。";}
            SetLayout(options.Layout);
            tray.Visible=true;
            if(warning!=null)tray.ShowBalloonTip(6000,"雀语输入法",warning,ToolTipIcon.Warning);
            EnsureReceiver();receiver.Show();Connect();
        }
        timer.Interval=connecting==null?250:32;timer.Start();
        Application.Run();
    }
    void ExitApp(){exiting=true;Close();}
    bool DesktopInput=>Visible && (steam==null || !steam.Requested);
    void RestoreWindow(){
        if(configuring || exiting || Quick)return;
        EnsureKeyboard();
        timer.Interval=16;
        WindowState=FormWindowState.Normal;
        Show();Render();Activate();Invalidate();
    }
    void ClosePreview(){
        if(!Visible)return;
        Hide();mirror=Rectangle.Empty;
        BufferedGraphicsManager.Current.Invalidate();
        if(steam!=null && (steam.Visible || reveal.Active))return;
        if(dictating)CommitDictation();
        StopFeatures();held=false;repeat.Stop();ResetStroke();
        if(steam==null){
            ReleaseKeyboard();SleepEngine();timer.Interval=250;
        }else ParkKeyboard(Time);
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            Application.RemoveMessageFilter(voiceKeys);
            CancelOutgoing();StopRecording(false);Disconnect();CloseScan();CancelWork();ReleaseEngine();DisposeReceiver();
            tray.ContextMenuStrip?.Dispose();tray.Dispose();timer.Dispose();
            foreach(var t in surfaces)t.Dispose();
            ClearPixelFonts();
            foreach(var shape in glyphs.Values)shape.Dispose();glyphs.Clear();
        }
        base.Dispose(disposing);
    }
    static void PrepareRuntime(){
            string registry=Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")??"","openvr","openvrpaths.vrpath");
            if(Environment.GetEnvironmentVariable("VR_PATHREG_OVERRIDE")==null && File.Exists(registry) && !Valve.VR.OpenVR.IsRuntimeInstalled())
                Environment.SetEnvironmentVariable("VR_PATHREG_OVERRIDE",registry);
    }
    bool askedPriority;
    internal static bool NeedsPrompt(bool off,bool share,bool asked)=>off && !share && !asked;
    void QueuePriorityPrompt(){
        if(steam==null || !NeedsPrompt(steam.PriorityOff,options.ShareInput,askedPriority))return;
        BeginInvoke((Action)(()=>{
            if(IsDisposed || steam==null || !NeedsPrompt(steam.PriorityOff,options.ShareInput,askedPriority))return;
            if(steam.CheckPriority() || !steam.PriorityOff)return;
            askedPriority=true;
            var answer=MessageBox.Show("要开启 SteamVR 的「从叠加界面启用全局输入（实验）」吗？\n\n开启后，键盘展开时会屏蔽游戏中与输入法冲突的手柄操作，收起后恢复。此全局设置也适用于其他叠加层，重启后仍会保留。\n\n选择“否”将继续运行，下次启动时再检查。","SparrowChat · 手柄接管",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2,(MessageBoxOptions)0);
            if(answer!=DialogResult.Yes || IsDisposed || steam==null || options.ShareInput)return;
            if(!steam.CheckPriority(true))
                MessageBox.Show("未能确认开启。请前往 SteamVR 设置 → 开发者 → 从叠加界面启用全局输入（实验）。","SparrowChat");
        }));
    }
    System.Threading.Tasks.Task<SteamInput> connecting;
    float startedConnect;
    void Connect(){
        if(steam!=null)return;
        if(connecting==null){
            var ps=Process.GetProcessesByName("vrserver");
            foreach(var p in ps)p.Dispose();
            if(ps.Length==0){status="桌面测试 · 等待 SteamVR";reconnectAt=Time+4;Invalidate();return;}
            startedConnect=Time;reconnectAt=0;
            status="连接中";link.Text="正在连接";Invalidate();
            connecting=System.Threading.Tasks.Task.Run(()=>{
                PrepareRuntime();
                Log("Connecting to SteamVR");
                return new SteamInput();
            });
            return;
        }
        if(!connecting.IsCompleted){
            if(Time-startedConnect>6 && status=="连接中"){
                Log("SteamVR connection delayed; desktop remains available");
                status="等待 SteamVR";link.Text="等待 SteamVR";Invalidate();
            }
            return;
        }
        var pending=connecting;connecting=null;
        try{
            steam=pending.GetAwaiter().GetResult();
            StopFeatures();
            for(int i=0;i<surfaces.Length;i++)surfaces[i].Connect((uint)(i==0?0:i+1));
            link.Text=Options.PreviewBuild?"测试版 · 按下左摇杆显隐":"SteamVR 已连接 · 按键绑定";placed=false;hiddenSince=-1;timer.Interval=32;
            StartDashboard();
            Log("OpenVR connected");
            QueuePriorityPrompt();
        }catch(Exception e){Fail(e);}
    }
    void Fail(Exception e){RecoveryLog.Write("disconnect type="+e.GetType().Name+" hr=0x"+e.HResult.ToString("X8"));Log(e.ToString());Disconnect();link.Text="重试连接";reconnectAt=Time+8;status="连接失败  ·  "+e.Message;Invalidate();}
    void Disconnect(){ recovery=default; Surface.Shared=false;
        StopFeatures();
        if(steam==null)return;
        hiddenSince=-1;featuresWereOpen=false;
        reveal=default;releaseHint=false;StopDashboard();
        foreach(var t in surfaces)t.Disconnect();
        if(device){Surface.End();device=false;}
        steam.Dispose();steam=null;
        if(awake)timeEndPeriod(1);
        if(!Visible){ReleaseKeyboard();SleepEngine();}else Compact(false);awake=false;link.Text="连接 SteamVR";timer.Interval=16;
        CancelLeft();held=leftTrigger=false;lastActions=0;ClearCode();grip=0;lastTap=-10;repeat.Stop();ResetStroke();
    }
    float nextMirror;
    Rectangle mirror;
    bool compact;
    void Mirror(Rectangle rect){
        if(!Visible)return;
        if(DesktopInput){Invalidate(rect);return;}
        mirror=mirror.IsEmpty?rect:Rectangle.Union(mirror,rect);
    }
    void Compact(bool value){
        if(value==compact)return;
        compact=value;
        if(value){
            foreach(var t in surfaces)t.DropTextures();
            FinishWheel();ResetRadial();wheelPage=-1;ClearTrace();underHover=Rectangle.Empty;
        }
        repaint=redraw=true;
    }
    void Render(){
        FramePressFeedback();
        UpdateVoiceFeedback();
        long before=monitor!=null?Stopwatch.GetTimestamp():0;
        if(board.GpuPlane && !board.GpuReady)repaint=true;
        if((panel.GpuPlane && !panel.GpuReady)||(wheel.GpuPlane && !wheel.GpuReady))redraw=true;
        if(repaint || Time-pageAt<.19f || hoverDirty){
            if(repaint || Time-pageAt<.19f)PaintBoard();else PaintHover(1);
            repaint=hoverDirty=false;
            Mirror(boardRect);
        }
        // Rime clears its labels during a lookup. Keep the last complete page
        // until the result is available instead of rendering a transient tool menu.
        if(!waiting || Submenu || wheelPage<0){
            UpdateRows(Time);
            if(redraw || panelDirty){PaintPanel();Mirror(panelRect);}
            if(redraw || wheelDirty)UpdateWheel();
        }
        AnimateWheel(Time);RenderRadial();
        redraw=wheelDirty=panelDirty=false;
        if(!mirror.IsEmpty && Time>=nextMirror){
            if(Visible)Invalidate(mirror);
            mirror=Rectangle.Empty;
            nextMirror=Time+(ContainsFocus?.067f:.20f);
        }
        if(monitor!=null)paintTicks+=Stopwatch.GetTimestamp()-before;
    }
    struct Reveal {
        public bool Active=>from>0 && Time-start<.25f;
        float start,from;
        bool target;
        public float Step(bool show,bool suspended,float now){
            if(suspended){this=default;return 0;}
            if(show!=target){
                from=Value(now);start=now;target=show;
            }
            return Value(now);
        }
        float Value(float now){
            float t=Math.Max(0,Math.Min(1,(now-start)/(target?.18f:CloseHandoff.Fade)));
            float smooth=t*t*(3-2*t);
            return target?from+(1-from)*smooth:from*(1-smooth);
        }
    }
    Reveal reveal;
    bool releaseHint,featuresWereOpen;
    void Frame(){
        if(cooldown || RestartGuard.Pending)return;
        PollEngine();
        PollOutgoing();
        // OCR may still need to enqueue translation while all VR surfaces are parked.
        if(photoNotice?.work!=null)PollScan(photoNotice);
        if(steam==null){
            if(!testing && Time>=reconnectAt)Connect();
            if(steam!=null)return;
            if(!Visible){
                timer.Interval=connecting!=null?32:250;
                if(!compact)ReleaseKeyboard();
                if(HasEngine)SleepEngine();
                return;
            }
            timer.Interval=16;EnsureKeyboard();
            Repeat(false,false);FeatureFrame();Render();return;
        }
        try{
            // Poll bindings first even when the graphics device is unavailable.
            steam.Capture=!options.ShareInput;
            bool wasRequested=steam.Requested;
            steam.Poll();
            CloseDesktopSettingsOnWake(wasRequested,steam.Requested);
            if(steam.Quit){ExitApp();return;}
            FocusReceiverForVr(wasRequested);
            DashboardFrame();
            if(RestartGuard.Pending || cooldown)return;
            if(exitFromDash){Log("Exit requested from SteamVR");ExitApp();return;}
            if(status!=steam.Status){status=steam.Status;Invalidate();}
            if(releaseHint!=steam.WaitingForRelease){releaseHint=steam.WaitingForRelease;panelDirty=true;}
            if(steam.Ready!=awake){
                awake=steam.Ready;
                if(awake)timeBeginPeriod(1);else timeEndPeriod(1);
                CancelLeft();held=leftTrigger=false;lastActions=0;ClearCode();grip=0;lastTap=-10;repeat.Stop();ResetStroke();
            }
            int interval=awake?11:steam.FastPoll?15:24;
            if(timer.Interval!=interval)timer.Interval=interval;
            if(!Quick && !Sending && !steam.Requested && !configuring && !steam.Suspended && !Visible &&
                steam.VoiceStart){
                if(!device && !PrepareRecoveryDevice())return;
                if(hiddenSince<0){
                    reveal=default;
                    foreach(var surface in surfaces)surface.Draw(false);
                    ParkKeyboard(Time);
                }
                BeginQuick();QuickFrame(true);return;
            }
            if(Quick){QuickFrame();return;}
            if(steam.Visible && !device && !PrepareRecoveryDevice())return;
            if(steam.Visible || Visible)EnsureKeyboard();
            if(steam.Visible && !placed){
                var dir=Tracking.Unit(new Vector3(steam.Forward.X,0,steam.Forward.Z));
                board.Place(steam.Eye+dir*.56f-Vector3.UnitY*.12f,steam.Eye,.79f);placed=true;
                PlacePreview(steam.Eye+dir*.77f+Vector3.UnitY*.17f,steam.Eye);
            }
            if(steam.Visible && !awake && steam.Left.Valid)wheel.Place(steam.Left.Position+Vector3.UnitY*.13f,steam.Eye,.32f);
            float fade=reveal.Step(steam.Visible,steam.Suspended,Time);
            dot.Opacity=beam.Opacity=fade;
            if(StayHidden(steam.Visible,Visible,fade,Time))return;

            if(scan!=null){
                if(!KeyboardOpen || (wasRequested && !steam.Requested))ParkScan();
                else{
                    try{if(device)ScanFrame();}
                    catch(Exception error){
                        if(RecoveryPlan.IsGraphics(error)){
                            if(scan!=null && scan.frame==null && !scan.captureRetry.Schedule(error.HResult,error.HResult,Time)){
                                CloseScan();Tip("拍照设备未恢复，请重新拍照");
                            }
                            throw;
                        }
                        Log("OCR overlay: "+error.GetType().Name+" "+error.HResult);
                        CloseScan();Tip("无法读取 SteamVR 画面，请返回游戏后重试");
                    }
                    return;
                }
            }
            if(!steam.Refreshing){
                if(awake && !configuring)Track();else{dot.Draw(false);beam.Draw(false);}
            }
            if(DesktopInput)Repeat(false,false);
            if(!KeyboardOpen && featuresWereOpen && dictating)CommitDictation();
            if(KeyboardOpen || featuresWereOpen)FeatureFrame();
            featuresWereOpen=KeyboardOpen;
            if(steam.Visible || Visible || fade>0)Render();
            // Keep the last board pose when a controller briefly loses tracking.
            bool visible=fade>0 && placed && device;
            board.Draw(visible,fade);

            panel.Draw(visible,fade);
            DrawWheels(visible && steam.Left.Valid && wheel.Width>0,fade);
            DrawRadial(visible && steam.Right.Valid,fade);
            DrawNotice(visible && steam.Visible && steam.Left.Valid && wheel.Width>0,fade);
            if(!steam.Visible && !Visible && fade<=0 && !steam.Requested)ParkKeyboard(Time);
            if(device && recovery.Active && visible && board.Submitted && panel.Submitted && (!steam.Left.Valid || wheel.Width<=0 || wheel.Submitted)){
                recovery.Frame(Time);
            }
        }catch(Exception e){if(RecoveryPlan.IsGraphics(e))RecoverGraphics(e);else Fail(e);}
    }
    protected override void OnPaint(PaintEventArgs e){
        long before=monitor!=null?Stopwatch.GetTimestamp():0;
        var g=e.Graphics;
        if(steam!=null){
            g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
        }
        TextAt(g,status+"    |    "+Engine,500,12,940,14,Muted);
        if(e.ClipRectangle.IntersectsWith(boardRect)){
            g.DrawImage(board.Image,boardRect);
        }
        if(e.ClipRectangle.IntersectsWith(panelRect))g.DrawImage(panel.Image,panelRect);
        if(e.ClipRectangle.IntersectsWith(wheelRect))DrawWheelPreview(g,wheelRect,wheel,oldWheel,wheelZoom,oldZoom,1);
        if(radialVisible && e.ClipRectangle.IntersectsWith(rightRect))DrawWheelPreview(g,rightRect,rightWheel,rightPrevious,rightZoom,previousZoom,rightFade);
        if(monitor!=null){long elapsed=Stopwatch.GetTimestamp()-before;paintTicks+=elapsed;desktopTicks+=elapsed;}
    }
    static Vector2 Local(Point p,Rectangle r,Surface t)=>new Vector2((p.X-r.X)*t.Canvas.Width/(float)r.Width,(p.Y-r.Y)*t.Canvas.Height/(float)r.Height);
    void MouseInput(Point p,bool down){
        if(!DesktopInput)return;
        Pointer(Local(p,boardRect,board),Local(p,panelRect,panel),down);Render();
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(!DesktopInput || e.Button!=MouseButtons.Left)return;
        if(radial!=null && rightRect.Contains(e.Location)){
            var v=Local(e.Location,rightRect,rightWheel)-new Vector2(260);
            if(v.Length()>=RightInner+12 && v.Length()<=RightOuter){RightGesture(Vector2.Normalize(new Vector2(v.X,-v.Y)));RightGesture(Vector2.Zero);Render();}
            return;
        }
        if(wheelRect.Contains(e.Location)){
            var p=Local(e.Location,wheelRect,wheel)-new Vector2(260);
            if(p.Length()>85){
                spiral.Step(p.X/150,-p.Y/150,Count,Basic && Count<=8);
                if(spiral.Pointing)Choose(spiral.Index);return;
            }
        }
        MouseInput(e.Location,true);
    }
    protected override void OnMouseUp(MouseEventArgs e){MouseInput(e.Location,false);repeat.Stop();}
    protected override void OnMouseMove(MouseEventArgs e){MouseInput(e.Location,held);}
    protected override void OnMouseWheel(MouseEventArgs e){if((!Basic || Submenu) && DesktopInput){spiral.Scroll(Math.Sign(e.Delta),Count);redraw=true;}}
    bool desktopBack;
    protected override void OnKeyUp(KeyEventArgs e){
        if(e.KeyCode==Keys.Back){desktopBack=false;if(repeat.Source==HoldSource.Desktop)repeat.Stop();}
        base.OnKeyUp(e);
    }
    protected override void OnDeactivate(EventArgs e){
        desktopBack=false;if(repeat.Source==HoldSource.Desktop)repeat.Stop();
        base.OnDeactivate(e);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        if(systemInput!=null && e.KeyCode!=Keys.Escape){base.OnKeyDown(e);return;}
        if(e.KeyCode==Keys.Escape && (Submenu || firstCode!="")){BackAction();return;}
        if(DesktopInput && e.KeyCode==Keys.Back){
            if(!desktopBack){desktopBack=true;repeat.Start(HoldSource.Desktop,"删",Time);Command("删");}
            e.SuppressKeyPress=true;return;
        }
        if(e.KeyCode==Keys.Escape && activity!=""){StopFeatures();Tip("已取消");return;}
        if(DesktopInput && e.KeyCode==Keys.Escape)BackAction();
        base.OnKeyDown(e);
    }
    int VerifyMetrics(){
        testing=true;ShowInTaskbar=false;Opacity=0;Show();
        record.PerformClick();
        if(!Logging || !Surface.Recording || !record.Checked || monitor==null)throw new Exception("Logging start");
        var watch=Stopwatch.StartNew();
        while(watch.ElapsedMilliseconds<5400){
            held=watch.ElapsedMilliseconds>2450;
            if(held)repaint=true;
            Frame();Sample();Application.DoEvents();System.Threading.Thread.Sleep(15);
        }
        record.PerformClick();
        if(Logging || Surface.Recording || record.Checked || monitor!=null)throw new Exception("Logging stop");
        return 0;
    }
    void VerifyRegions(){
        long all=0,used=0;
        foreach(var surface in new[]{board,panel,wheel}){
            all+=surface.Image.Width*surface.Image.Height;
            used+=surface.Pixels.Width*surface.Pixels.Height;
        }
        Log("Idle board, panel and wheel pixels "+used+" of "+all);
        pageAt=-1;
        for(int k=0;k<LayoutIds.Length+2;k++){
            if(k<LayoutIds.Length)SetLayout(LayoutIds[k]);
            if(k>=LayoutIds.Length)Command(k==LayoutIds.Length?"英文":"数字");
            pageAt=-1;repaint=redraw=true;Render();
            foreach(var surface in new[]{board,panel,wheel}){
                var rect=surface.Region;
                surface.Place(new Vector3(.25f,.3f,-.6f),Vector3.Zero,.79f);
                var center=surface.RegionCenter(rect);
                var corner=center+(-surface.Right*rect.Width+surface.Up*rect.Height)*(.5f*surface.Width/surface.Canvas.Width);
                if(Vector2.Distance(surface.Pixel(corner),new Vector2(rect.X,rect.Y))>.001f)
                    throw new Exception("Canvas shifted "+surface.Name);
                if(surface.Pixels.Size!=surface.Image.Size || rect.Size!=surface.Canvas)
                    throw new Exception("Variable texture "+surface.Name);
            }
        }
        Command("中文");SetLayout(0);pageAt=-1;Render();
        board.Dirty=wheel.Dirty=panel.Dirty=false;
        StepWheel(1,0);Render();
        if(board.Dirty || panel.Dirty || !wheel.Dirty)throw new Exception("Wheel invalidation");
        wheel.Dirty=false;
        for(int i=0;i<1000;i++){StepWheel(1,(i%2)*.003f);Render();}
        if(board.Dirty || panel.Dirty || wheel.Dirty)throw new Exception("Wheel jitter");
        spiral.Reset();redraw=true;Render();
        Log("Five fixed canvases, hit alignment, isolated wheel and 1000 jitter samples passed");
    }
    int Verify(){
        testing=true;ShowInTaskbar=false;Opacity=0;Show();
        var watch=Stopwatch.StartNew();
        PrepareRuntime();
        PollEngine();Render();
        Log("OpenVR runtime found: "+Valve.VR.OpenVR.IsRuntimeInstalled());
        VerifyRegions();
        for(int i=0;i<LayoutIds.Length;i++){
            if(Array.IndexOf(labels,"a")<0)throw new Exception("Missing A");
            Next();Render();
        }
        foreach(string word in new[]{"chi","huo","guo"}){
            Vector2 p=default;
            for(int j=0;j<3 && slip.Preview!=word;j++){
                int k=-1;
                for(int i=0;i<labels.Length;i++){
                    if(labels[i]==null)continue;
                    string match=slip.Level(i)==2?labels[i]:slip.Preview+labels[i];
                    if(match==word){k=i;break;}
                    if(word.StartsWith(match))k=i;
                }
                if(k<0)throw new Exception("No key after "+slip.Preview);
                p=xy[k];Pointer(p,new Vector2(-1000),true);
            }
            if(slip.Preview!=word)throw new Exception("Stroke "+word+" returned "+slip.Preview);
            Pointer(p,new Vector2(-1000),false);
        }
        Change();
        while(waiting && watch.ElapsedMilliseconds<10000){System.Threading.Thread.Sleep(10);PollEngine();}
        if(doc.Text!="吃火锅")throw new Exception("Engine check failed");
        VerifyWheelTransition();
        VerifyDoubleAndWheel();
        Render();
        var eye=Vector3.Zero;board.Place(new Vector3(0,0,-.5f),eye,.79f);
        foreach(var pt in xy)if(Vector2.Distance(pt,board.Pixel(board.World(pt)))>.001f)throw new Exception("Tracking transform");
        Surface.Begin(0);
        foreach(var t in surfaces)t.Upload(true);
        Log("Startup, layouts, Rime, D3D11 textures and transforms passed "+watch.ElapsedMilliseconds+" ms");
        watch.Restart();
        for(int i=0;i<30;i++){PaintBoard();board.Upload(true);}
        Log("Mean full board paint + D3D11 update "+watch.Elapsed.TotalMilliseconds/30+" ms");
        VerifyVisuals();

        var previous=wheel.TextureId;
        for(int i=0;i<1800;i++){
            if(i%600==0)using(var probe=Process.GetCurrentProcess())
                Log("D3D test before update "+i+", private MiB "+probe.PrivateMemorySize64/1048576);
            spiral.Scroll(i%2==0?1:-1,Count);PaintWheel();wheel.Upload(true);
            if(previous==IntPtr.Zero || previous!=wheel.TextureId)throw new Exception("Texture recreated");
        }
        Log("1800 wheel repaints on one D3D11 texture passed (offline)");
        for(int i=0;i<8;i++)
            if(NeedsPrompt((i&1)!=0,(i&2)!=0,(i&4)!=0)!=(i==1))throw new Exception("Priority prompt");
        Log("All eight priority prompt cases passed");
        VerifyInputResume();VerifyDashboard();VerifyScan();
        var blocked=new System.Threading.Tasks.TaskCompletionSource<SteamInput>();
        connecting=blocked.Task;startedConnect=Time-7;status="连接中";
        Connect();
        if(connecting!=blocked.Task || status!="等待 SteamVR")throw new Exception("Pending connection");
        connecting=null;
        Log("Pending connection UI check passed (offline)");
        ClearTrace();pageAt=-1;Render();board.Dirty=panel.Dirty=wheel.Dirty=false;
        watch.Restart();
        for(int i=0;i<1000;i++){PollEngine();Render();}
        if(board.Dirty || panel.Dirty || wheel.Dirty)throw new Exception("Unexpected idle refresh");
        Log("1000 unchanged updates "+watch.Elapsed.TotalMilliseconds+" ms");
        using(var proc=Process.GetCurrentProcess()){
            foreach(ProcessModule m in proc.Modules)if(m.ModuleName.ToLowerInvariant().Contains("unity"))throw new Exception(m.ModuleName);
            Log("No Unity module. Private MiB "+proc.PrivateMemorySize64/1048576);
        }
        foreach(var process in Process.GetProcessesByName("VRCompose"))using(process){
            if(process.MainModule.FileName.StartsWith(Data,StringComparison.OrdinalIgnoreCase))
                Log("VRCompose private MiB "+process.PrivateMemorySize64/1048576);
        }
        VerifyResources();
        VerifyPendingInput();
        VerifyHoneycombContinuity();
        foreach(var t in surfaces)t.Disconnect();Surface.End();device=false;
        using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(0,0,Width,Height));SnapshotImage(image,"verify.png");}
        return 0;
    }
#if SPARROW_PREVIEW
    delegate bool WindowVisitor(IntPtr window,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit,IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,System.Text.StringBuilder text,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostThreadMessage(uint thread,uint message,IntPtr w,IntPtr l);
    static uint ReleaseThread(int pid){
        uint thread=0;
        var title=new System.Text.StringBuilder(128);
        EnumWindows((window,state)=>{
            uint id=GetWindowThreadProcessId(window,out uint owner);
            if(owner!=pid || GetWindowText(window,title,title.Capacity)==0)return true;
            if(!System.Text.RegularExpressions.Regex.IsMatch(title.ToString(),@"^雀语输入法 · SparrowChat \d+(\.\d+)+$"))return true;
            thread=id;
            return false;
        },IntPtr.Zero);
        return thread;
    }
    static bool ExitRelease(){
        // A normal WM_CLOSE only hides the desktop keyboard. WM_QUIT ends
        // RunTray's message loop and lets the existing using block dispose App.
        const uint WM_QUIT=0x0012;
        using(var self=Process.GetCurrentProcess()){
            var clock=Stopwatch.StartNew();
            do{
                if(!System.Threading.Mutex.TryOpenExisting(@"Local\VRPinyinLite",out var gate))return true;
                gate.Dispose();
                var peers=Process.GetProcessesByName("SparrowChat");
                try{
                    foreach(var peer in peers){
                        if(peer.Id==self.Id || peer.HasExited || peer.SessionId!=self.SessionId)continue;
                        uint thread=ReleaseThread(peer.Id);
                        if(thread==0 || peer.HasExited)continue;
                        if(!PostThreadMessage(thread,WM_QUIT,IntPtr.Zero,IntPtr.Zero))return peer.HasExited;
                        return peer.WaitForExit(5000);
                    }
                }finally{foreach(var peer in peers)peer.Dispose();}
                System.Threading.Thread.Sleep(80);
            }while(clock.ElapsedMilliseconds<2500);
            return false;
        }
    }
#endif
    [STAThread] static int Main(string[] args){
        try{
            // Set these before any System.Net initialization, including service point creation.
            AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions",false);
            AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto",false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            if(Array.IndexOf(args,"-vision-test")>=0)return CloudApi.Probe();
            if(Array.IndexOf(args,"-diagnose")>=0)return NetworkCheck.Run(false);
            if(Array.IndexOf(args,"-diagnose-public")>=0)return NetworkCheck.Run(true);
            if(Array.IndexOf(args,"-install")>=0 || Array.IndexOf(args,"-uninstall")>=0){
                if(Options.PreviewBuild)return 2;
                PrepareRuntime();return SteamInput.Install(Array.IndexOf(args,"-uninstall")>=0);
            }
            RestartGuard.Parse(args);
            bool verify=Array.Exists(args,a=>a.StartsWith("-verify"));
            Logging=verify && Array.IndexOf(args,"-show-result")<0;
            if(verify && Array.IndexOf(args,"-snapshots")>=0)
                snapshotDir=Directory.CreateDirectory(Path.Combine(Root,"TestResults","Images")).FullName;
            if(Array.IndexOf(args,"-verify-http")>=0)return VerifyHttp();
            using(var gate=new System.Threading.Mutex(true,verify?null:Options.SingleInstance,out bool owner))
            {
                if(!owner)return 0;
#if SPARROW_PREVIEW
                if(!verify){
                    bool ready;
                    try{ready=ExitRelease();}catch(Exception){ready=false;}
                    if(!ready){
                        MessageBox.Show("无法确认正式版已退出。请从托盘退出正式版后重新打开测试版。",Options.InstanceName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        return 1;
                    }
                }
#endif
                using(var app=new App()){
                    if(verify)app.sendState=_=>{};
                    if(Array.IndexOf(args,"-verify-recovery")>=0)return VerifyRecovery();
                    if(Array.IndexOf(args,"-verify-texture")>=0)return app.VerifyTexture();
                    if(Array.IndexOf(args,"-verify-restart")>=0)return app.VerifyRestart(args);
                    if(Array.IndexOf(args,"-verify-capture-retry")>=0)return VerifyCaptureRetry();
                    if(Array.IndexOf(args,"-verify-tray")>=0)return app.VerifyTray();
                    if(Array.IndexOf(args,"-verify-memory")>=0)return app.VerifyMemory();
                    if(Array.IndexOf(args,"-verify-radial")>=0)return app.VerifyRadial();
                    if(Array.IndexOf(args,"-verify-current-ime")>=0)return app.VerifyCurrentIme(Array.IndexOf(args,"-show-result")>=0);
                    if(verify)app.StartEngine(LightEngine);
                    if(Array.IndexOf(args,"-verify-engines")>=0)return app.VerifyEngines();
                    if(Array.IndexOf(args,"-verify-features")>=0)return app.VerifyFeatures();
                    if(Array.IndexOf(args,"-verify-metrics")>=0)return app.VerifyMetrics();
                    if(Array.IndexOf(args,"-verify")>=0)return app.Verify();
                    if(verify)return 2; // Never connect to SteamVR for unknown test modes.
                    try{app.RunTray();}
                    catch(Exception ex){
                        RecoveryLog.Write("unexpected exit type="+ex.GetType().Name+" hr=0x"+ex.HResult.ToString("X8"));
                        if(!RestartGuard.Pending)throw;
                    }finally{if(RecoveryLog.Active)RecoveryLog.Stop();}
                }
            }
            return RestartGuard.LaunchIfNeeded();
        }catch(Exception e){Log(e.ToString());return 1;}
    }
}
