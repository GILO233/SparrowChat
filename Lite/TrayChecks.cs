using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows.Forms;

sealed partial class App {
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool K32GetProcessMemoryInfo(IntPtr process,[System.Runtime.InteropServices.Out]ulong[] counters,int size);
    int VerifyMemory(){
        testing=true;options.ChineseEngine=LightEngine;
        void Measure(string state){
            using(var p=Process.GetCurrentProcess()){
                var counters=new ulong[12];
                bool ok=K32GetProcessMemoryInfo(p.Handle,counters,96);
                Log(state+" privateWS="+(ok?counters[10]/1048576:0)+" MiB private="+p.PrivateMemorySize64/1048576+" ws="+p.WorkingSet64/1048576+" managed="+GC.GetTotalMemory(false)/1048576);
            }
        }
        Measure("Baseline");
        Surface.Begin(0);Measure("Bare D3D");Surface.End();Measure("Bare end");
        EnsureKeyboard();PreparePointer();Render();Measure("Paint only");
        ReleaseKeyboard();SleepEngine();Measure("Paint end");
        Surface.Begin(0);device=true;
        for(int i=0;i<12;i++){
            scale=i%2==0?1f:2f;
            EnsureKeyboard();PreparePointer();
            Render();
            if(board.Pixels.Size!=new System.Drawing.Size(2080,1320) ||
               wheel.Pixels.Size!=new System.Drawing.Size(1040,1040) ||
               panel.Pixels.Size!=new System.Drawing.Size(2000,952))throw new Exception("Canvas dimensions");
            foreach(var t in surfaces)t.Upload(true);
            Measure("Opened");
            var engine=rime;var texture=wheel.TextureId;
            MemoryEvent("opened");
            VerifyScan();
            EnsureKeyboard();Render();
            if(!board.Allocated || !wheel.Allocated)throw new Exception("Scan return");
            foreach(var t in surfaces)t.Upload(true);
            Measure("After OCR");
            var timer=Stopwatch.StartNew();
            ParkKeyboard(100);
            if(!StayHidden(false,false,0,103))throw new Exception("No hidden fast path");
            Log("Release took "+timer.Elapsed.TotalMilliseconds+" ms");
            if(engine==null || rime!=null || !device || scan!=null || texture==IntPtr.Zero ||
               Array.Exists(surfaces,t=>t.HasTexture || t.Allocated))throw new Exception("Resources retained");
            Measure("Closed");
            if(i==11){System.Threading.Thread.Sleep(2000);Measure("After 2s");MemoryEvent("after-2s");}
        }
        if(!StayHidden(false,false,0,161) || !device || Array.Exists(surfaces,t=>t.HasTexture))
            throw new Exception("Long idle did not release textures");
        ReleaseKeyboard();SleepEngine();
        if(rime!=null || Array.Exists(surfaces,t=>t.Allocated))throw new Exception("Disconnect cleanup");
        Surface.End();device=false;
        Log("12 releases, OCR returns and retained device passed");
        Measure("Disconnected");
        return 0;
    }
    int VerifyTray(){
        testing=true;ShowInTaskbar=false;Opacity=0;
        options.ChineseEngine=LightEngine;
        string run=Path.Combine(Root,"Lite.log"),net=Path.Combine(Root,"NetworkCheck.log");
        long Size(string path)=>File.Exists(path)?new FileInfo(path).Length:-1;
        long a=Size(run),b=Size(net);
        Logging=false;
        var handle=Handle;
        long Private(){using(var p=Process.GetCurrentProcess())return p.PrivateMemorySize64/1048576;}
        long before=0,opened=0,closed=0;
        bool Released()=>!board.Allocated && !panel.Allocated && !wheel.Allocated && !trace.Allocated && !oldWheel.Allocated && !rightWheel.Allocated && !rightPrevious.Allocated;
        Exception failure=null;
        BeginInvoke((Action)(()=>{
            try{
                Frame();before=Private();
                if(Visible || !Released() || rime!=null || monitor!=null || record.Checked)throw new Exception("Startup not idle");
                Log("should not be written");NetworkCheck.Trace("disabled",new Exception());
                board.Center=Vector3.UnitY;scale=1.3f;doc.Literal("雀");
                for(int i=0;i<3;i++){
                    RestoreWindow();Frame();Update();
                    if(!Visible || !board.Allocated || board.Density!=2 || rime==null)throw new Exception("No preview");
                    opened=Private();
                    Close();Frame();
                    if(Visible || IsDisposed || rime!=null || !Released())throw new Exception("Preview did not release");
                    closed=Private();
                }
                EnsureKeyboard();PreparePointer();Render();
                if(!board.Allocated || rime==null)throw new Exception("Missing resources");
                ParkKeyboard(10);
                if(!StayHidden(false,false,0,17) || !Released() || rime!=null)
                    throw new Exception("Release on hide");
                EnsureKeyboard();
                if(rime==null)throw new Exception("No engine retry on reopen");
                rime.Dispose();rime=null;EnsureKeyboard();
                if(rime!=null)throw new Exception("Engine retry loop");
                ParkKeyboard(20);EnsureKeyboard();
                if(rime==null)throw new Exception("Failed engine persisted across hide");
                ReleaseKeyboard();SleepEngine();
                if(!Released() || rime!=null || board.Center!=Vector3.UnitY || scale!=1.3f || doc.Text!="雀")
                    throw new Exception("Deep idle state lost");
                if(Size(run)!=a || Size(net)!=b)throw new Exception("Log disabled");
            }catch(Exception error){failure=error;}
            finally{ExitApp();}
        }));
        RunTray();
        Logging=true;
        if(failure!=null)throw failure;
        Log("Tray startup/open/close private MiB "+before+"/"+opened+"/"+closed+"; log gate, pose and draft passed");
        return 0;
    }
}
