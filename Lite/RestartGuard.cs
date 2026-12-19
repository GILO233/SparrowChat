using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class GraphicsFailure:COMException {
    public GraphicsFailure(int hr):base("Overlay graphics operation failed",hr){}
}

// Only diagnostic identifiers and two timestamps cross a process boundary.
// No text, key material, UI state or poses are serialized.
static class RestartGuard {
    const long Window=TimeSpan.TicksPerMinute*5;
    static long older,newer;
    static string chain=Guid.NewGuid().ToString("N");
    static readonly int pid=Process.GetCurrentProcess().Id;
    internal static string Label{get;private set;}
    internal static bool Pending{get;private set;}
    internal static int Hop{get;private set;}
    internal static void Parse(string[] args){
        int n=Array.IndexOf(args,"-graphics-restart");
        if(n>=0 && n+4<args.Length && Guid.TryParseExact(args[n+1],"N",out var id) &&
           long.TryParse(args[n+2],out var a) && long.TryParse(args[n+3],out var b) &&
           int.TryParse(args[n+4],out var hop) && a>=0 && a<=b && b>0 && hop>0){
            chain=id.ToString("N");older=a;newer=b;Hop=hop;
        }
        Label="chain="+chain+" pid="+pid+" hop="+Hop;
    }
    internal static bool Allowed(long oldest,long now)=>oldest==0 || now-oldest>=Window;
    internal static bool Request(){
        if(Pending)return false;
        long now=DateTime.UtcNow.Ticks;
        if(!Allowed(older,now))return false;
        older=newer;newer=now;Pending=true;
        RecoveryLog.Write("clean restart scheduled nextHop="+(Hop+1));
        return true;
    }
    internal static int LaunchIfNeeded(bool verify=false){
        if(!Pending)return 0;
        string args="-graphics-restart "+chain+" "+older+" "+newer+" "+(Hop+1);
        if(verify)args+=" -verify-restart";
        try{
            using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){
                UseShellExecute=false,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
            })){
                if(child==null)throw new InvalidOperationException();
                if(verify)return child.WaitForExit(30000)?child.ExitCode:75;
            }
            return 0;
        }catch(Exception e){
            RecoveryLog.LaunchError(e.HResult);
            return 76;
        }
    }
}
sealed partial class App {
    int VerifyRestart(string[] args){
        if(doc.Text!="" || placed || scale!=1 || RestartGuard.Hop>2)return 70;
        if(RestartGuard.Allowed(1,TimeSpan.TicksPerMinute*5) ||
            !RestartGuard.Allowed(1,TimeSpan.TicksPerMinute*5+1))return 71;
        RecoveryLog.Start(true);
        try{
            if(RestartGuard.Hop==0){
                RecoveryLog.Enter("injected delay");
                System.Threading.Thread.Sleep(900);
                RecoveryLog.Leave();
            }
            doc.Literal("volatile draft");placed=true;scale=1.6f;
            testing=true;
            for(int i=0;i<3;i++){
                Surface.Begin(0);device=true;
                using(var t=new Surface("Keyboard",256,128)){
                    using(var g=t.VisualPaint()){}
                    if(!t.Upload(true) || t.SharedHandlePresent!=(i==2))return 72;
                }
                RecoverGraphics(new GraphicsFailure(unchecked((int)0x887A0005)));
                if(i<2 && (RestartGuard.Pending || device || Surface.Shared!=(i==1)))return 73;
            }
            if(RestartGuard.Pending!=(RestartGuard.Hop<2))return 74;
        }finally{RecoveryLog.Stop();}
        return RestartGuard.LaunchIfNeeded(true);
    }
}
