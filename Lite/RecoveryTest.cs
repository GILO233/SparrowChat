using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Collections.Concurrent;
using Valve.VR;

static class RecoveryLog {
    static readonly ConcurrentQueue<string> queue=new ConcurrentQueue<string>();
    static AutoResetEvent signal;
    static Thread writer;
    static int queued;
    internal static volatile bool Active;
    static string directory;
    static volatile string operation;
    static long began;
    static long reported;
    internal static void Enter(string name){
        if(!Active)return;
        Interlocked.Exchange(ref began,System.Diagnostics.Stopwatch.GetTimestamp());
        operation=name;
    }
    internal static void Leave(){operation=null;}
    static void CheckStall(){
        var op=operation;
        long start=Interlocked.Read(ref began);
        if(op==null || start==reported)return;
        long elapsed=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000/System.Diagnostics.Stopwatch.Frequency;
        if(elapsed<500 || op!=operation || start!=Interlocked.Read(ref began))return;
        reported=start;
        Write("still waiting stage="+op+" mode="+Surface.Transport+" elapsedMs="+elapsed);
    }
    internal static void LaunchError(int hr){
        if(directory==null)return;
        try{File.AppendAllText(Path.Combine(directory,"Graphics.log"),DateTime.UtcNow.ToString("O")+" "+RestartGuard.Label+" launch failed hr=0x"+hr.ToString("X8")+Environment.NewLine);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static void Start(bool test=false){
        directory=test?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"RestartChecks"):
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SparrowChat","Diagnostics");
        if(writer!=null && writer.IsAlive)return;
        signal?.Dispose();operation=null;count=failed=0;peak=0;nextStats=0;
        signal=new AutoResetEvent(false);Active=true;
        writer=new Thread(WriteLoop){IsBackground=true};writer.Start();
        Write("startup 0.60.13 render=CPU submit=SetOverlayTexture pid="+System.Diagnostics.Process.GetCurrentProcess().Id);
    }
    internal static void Stop(){if(!Active)return;Write("shutdown restart="+RestartGuard.Pending);Active=false;signal.Set();writer.Join(2000);}
    static long nextStats;static int count,failed;static double peak;
    internal static void Upload(string layer,long start,long copied,long end,EVROverlayError error){
        double ms=1000.0/System.Diagnostics.Stopwatch.Frequency;
        count++;peak=Math.Max(peak,(end-start)*ms);
        if(error!=0)failed++;
        if(error!=0 || (end-start)*ms>30)
            Write("upload layer="+layer+" mode="+Surface.Transport+" copyMs="+((copied-start)*ms).ToString("F1")+" submitMs="+((end-copied)*ms).ToString("F1")+" result="+error);
        if(end>=nextStats){
            Write("summary mode="+Surface.Transport+" uploads="+count+" errors="+failed+" peakMs="+peak.ToString("F1"));
            count=failed=0;peak=0;nextStats=end+5*System.Diagnostics.Stopwatch.Frequency;
        }
    }
    internal static void Existing(string text){
        if(text.StartsWith("Dashboard icon ") || text.StartsWith("Engine failure ") || text.StartsWith("Current IME ") ||
           text.StartsWith("IME native selection=") || text.StartsWith("IME pages ") ||
           text.StartsWith("Toggle active=") || text.StartsWith("Keyboard ready") ||
           text.StartsWith("Input handoff:") || text=="OpenVR connected" ||
           text=="Connecting to SteamVR" || text=="SteamVR connection delayed; desktop remains available")Write(text);
    }
    internal static void Write(string text){
        if(!Active)return;
        if(Interlocked.Increment(ref queued)>512 && !(text.StartsWith("graphics failure") ||
           text.Contains("restart") || text.StartsWith("shutdown") || text.StartsWith("still waiting"))){
            Interlocked.Decrement(ref queued);return;
        }
        queue.Enqueue(DateTime.UtcNow.ToString("O")+" "+RestartGuard.Label+" t="+App.Time.ToString("F3")+" "+text);
        signal.Set();
    }
    static void WriteLoop(){
        try{
            var dir=directory;
            Directory.CreateDirectory(dir);
            var path=Path.Combine(dir,"Graphics.log");
            while(Active || !queue.IsEmpty){
                if(queue.IsEmpty)signal.WaitOne(250);CheckStall();
                if(queue.IsEmpty)continue;
                if(File.Exists(path) && new FileInfo(path).Length>=4*1024*1024){
                    if(File.Exists(path+".previous"))File.Replace(path,path+".previous",null);
                    else File.Move(path,path+".previous");
                }
                using(var file=File.AppendText(path)){
                    for(int i=0;i<128 && queue.TryDequeue(out var line);i++){
                        Interlocked.Decrement(ref queued);file.WriteLine(line);
                    }
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
struct RecoveryPlan {
    internal int Attempts;
    internal float Due;
    internal bool Active=>Attempts>0;
    internal bool Shared=>Attempts>=2;
    internal bool Restart=>Attempts>=3;
    internal static bool IsGraphics(Exception e)=>e is GraphicsFailure || IsLoss(e.HResult);
    bool confirmed;
    float confirmedAt;
    internal void Frame(float now){
        if(!confirmed){
            confirmed=true;confirmedAt=now;
            RecoveryLog.Write("first good frame mode="+Surface.Transport+" attempt="+Attempts);
        }
    }
    internal void Failed(float now){
        if(confirmed && now-confirmedAt>=60 && !Shared)Attempts=0;
        confirmed=false;
        Attempts=Math.Min(Attempts+1,7);
        Due=now+Math.Min(10f,.25f*(1<<(Attempts-1)));
    }
    internal static bool IsLoss(int hr)=>
        hr==unchecked((int)0x887A0005) || hr==unchecked((int)0x887A0007) ||
        hr==unchecked((int)0x887A0006) || hr==unchecked((int)0x8899000C);
}
sealed partial class App {
    RecoveryPlan recovery; bool cooldown;
    bool PrepareRecoveryDevice(){
        if(device)return true;
        if(cooldown || RestartGuard.Pending || Time<recovery.Due)return false;
        Surface.Shared=recovery.Shared;
        RecoveryLog.Write("begin adapter="+steam.Adapter+" mode="+Surface.Transport+" attempts="+recovery.Attempts);
        try{
            Surface.Begin(steam.Adapter);device=true;
            if(recovery.Active){
                RecoveryLog.Write("recovery GPU device recreated attempt="+recovery.Attempts);
            }
            repaint=redraw=true;return true;
        }catch(Exception e) when(recovery.Active || RecoveryPlan.IsGraphics(e)){
            RecoverGraphics(e);return false;
        }
    }
    void ResetRenderResources(){
        foreach(var t in surfaces){t.DropTextures();t.ResetTextureState();t.ReleaseBitmap();}
        if(dashSurface!=null){dashSurface.DropTextures();dashSurface.ResetTextureState();dashDirty=true;}
        DropNotice();
        if(scan?.detail==true){scan.page?.Dispose();scan.page=null;scan.dirty=true;}
        else if(scan?.frame!=null){CloseScan();Tip("图形设备已断开，请重新拍照");}
        else if(scan!=null){ReleaseMirror(scan);scan.captureAt=Time;}
        FinishWheel();ResetRadial();CancelLeft();wheelPage=-1;repaint=redraw=panelDirty=wheelDirty=true;
    }
    void RecoverGraphics(Exception e){
        recovery.Failed(Time);
        RecoveryLog.Write("graphics failure stage="+Surface.Stage+" mode="+Surface.Transport+" hr=0x"+e.HResult.ToString("X8")+" removed="+Surface.DeviceReason()+" attempt="+recovery.Attempts);
        RecoveryLog.Enter("release lost device");
        try{ResetRenderResources();}
        finally{Surface.AbandonDevice();device=false;RecoveryLog.Leave();}
        if(recovery.Restart){
            if(RestartGuard.Request()){
                if(testing)return;
                timer.Stop();
                BeginInvoke((Action)ExitApp);
                return;
            }
            RecoveryLog.Write("restart limit reached; releasing input and reconnecting in 30s");
            if(testing)return;
            cooldown=true;
            BeginInvoke((Action)(()=>{
                try{Disconnect();reconnectAt=Time+30;}finally{cooldown=false;}
            }));
            return;
        }
        Surface.Shared=recovery.Shared;
        RecoveryLog.Write("recovery transport="+Surface.Transport+" retryAt="+recovery.Due);
    }
    static int VerifyRecovery(){
        var r=new RecoveryPlan();
        if(!RecoveryPlan.IsLoss(unchecked((int)0x887A0005)) || RecoveryPlan.IsLoss(-1))return 3;
        r.Failed(10);if(r.Shared || r.Due!=10.25f)return 4;
        r.Failed(11);if(!r.Shared || r.Due!=11.5f)return 5;
        for(int i=0;i<20;i++)r.Failed(20);
        if(r.Due!=30 || r.Attempts!=7)return 6;
        try{
            Surface.Begin(0);
            if(Surface.DeviceReason()!="0x00000000")return 8;
            using(var app=new App()){app.doc.Literal("recovery");app.device=true;app.RecoverGraphics(new COMException("injected",unchecked((int)0x887A0005)));var plan=app.recovery;if(app.doc.Text!="recovery" || app.device || !plan.Active || Surface.Shared)return 10;} Surface.Begin(0);
            if(Surface.DeviceReason()!="0x00000000")return 9;
        }finally{Surface.End();}
        Log("Device recovery policy, D3D rebuild passed");
        return 0;
    }
}
sealed partial class Surface {
    internal static string DeviceReason(){
        if(!deviceAlive)return "unavailable";
        // Existing native crop/update returns GetDeviceRemovedReason; the optional export
        // provides an independent reading before device release.
        try{return "0x"+RecoveryDeviceReason().ToString("X8");}
        catch(EntryPointNotFoundException){return "unavailable";}
    }
    [DllImport("PinyinD3D")]static extern int RecoveryDeviceReason(); internal static void AbandonDevice(){RecoveryAbandonDevice();deviceAlive=false;} [DllImport("PinyinD3D")]static extern int RecoveryAbandonDevice();
}
