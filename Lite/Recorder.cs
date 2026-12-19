using System;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Valve.VR;

sealed partial class App {
    readonly ToolStripMenuItem record=new ToolStripMenuItem("记录日志");
    Process monitor;
    float started,nextSample,nextTiming;
    int firstMode,frameSamples;
    uint lastIndex;
    bool busy,pointing,transition,timingFailed;
    double gpuTotal,cpuTotal;
    long paintTicks,desktopTicks;
    double clientInterval;
    int clientSamples,updates;
    float peakGap,previousSample;
    void ResetCosts(){
        paintTicks=desktopTicks=Surface.UploadTicks=Surface.CopyTicks=Surface.SteamTicks=Surface.PeakTicks=0;
        Surface.UploadCount=updates=clientSamples=0;
        peakGap=0;previousSample=Time;clientInterval=0;
    }
    int Mode=>DesktopInput?0:steam==null?2:!steam.Requested?2:awake?3:5;
    int EnginePid=>rime?.WorkerId??0;
    void StartRecording(){
        try{
            using(var self=Process.GetCurrentProcess()){
                monitor=Process.Start(new ProcessStartInfo{
                    FileName=Path.Combine(Root,"PinyinMetrics.exe"),Arguments=self.Id+" "+EnginePid,
                    UseShellExecute=false,RedirectStandardInput=true,CreateNoWindow=true
                });
            }
            RecoveryLog.Start(testing);record.Checked=true;Logging=true;Log("Recording started, version="+FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileVersion+", render=classic, engine="+Engine);
            Surface.Recording=true;if(rime!=null)rime.MeasureQueries=true;ResetCosts();
            started=Time;nextTiming=Time;nextSample=Time+1;firstMode=Mode;
            busy=pointing=transition=timingFailed=false;
            foreach(var t in surfaces)t.Submissions=0;lastIndex=0;paintTicks=0;gpuTotal=cpuTotal=0;frameSamples=0;
        }catch(Exception e){Log(e.Message);tray.ShowBalloonTip(3000,"雀语输入法","无法启动记录，请检查程序目录。",ToolTipIcon.Warning);}
    }
    void StopRecording(bool show){
        if(monitor==null)return;
        Surface.Recording=false;if(rime!=null)rime.MeasureQueries=false;
        var p=monitor;monitor=null;
        record.Checked=false;record.Text="记录日志";Log("Recording stopped");Logging=false;RecoveryLog.Stop();
        try{
            if(!p.HasExited)p.StandardInput.Close();
            if(!p.WaitForExit(3000)){
                if(!p.HasExited)p.Kill();
                throw new TimeoutException("Metrics shutdown");
            }
            if(p.ExitCode!=0)throw new Exception("Metrics unavailable");
            if(show && !testing)Process.Start(new ProcessStartInfo(Path.Combine(Root,"Performance")){UseShellExecute=true});
        }catch(Exception e){Log(e.Message);if(show)tray.ShowBalloonTip(3000,"雀语输入法","请检查 Performance 目录及 Lite.log。",ToolTipIcon.Warning);}
        finally{p.Dispose();}
    }
    void ToggleRecording(){if(monitor==null)StartRecording();else StopRecording(true);}
    static readonly uint TimingSize=(uint)Marshal.SizeOf(typeof(Compositor_FrameTiming));
    void Sample(){
        if(monitor==null)return;
        float now=Time;
        peakGap=Math.Max(peakGap,now-previousSample);previousSample=now;updates++;
        transition|=firstMode!=Mode;
        busy|=drawing || held || lastActions!=0 || grip!=0 || waiting;
        if(steam!=null && !timingFailed && now>=nextTiming){
            nextTiming=now+.1f;
            try{
                var t=new Compositor_FrameTiming{m_nSize=TimingSize};
                var compositor=OpenVR.Compositor;
                if(compositor!=null && compositor.GetFrameTiming(ref t,0) && t.m_nFrameIndex!=lastIndex){
                    lastIndex=t.m_nFrameIndex;
                    if(t.m_flClientFrameIntervalMs>0){clientSamples++;clientInterval+=t.m_flClientFrameIntervalMs;}
                    gpuTotal+=t.m_flCompositorRenderGpuMs;cpuTotal+=t.m_flCompositorRenderCpuMs;frameSamples++;
                }
            }catch{timingFailed=true;}
        }
        if(now<nextSample)return;
        int phase=transition?6:busy && (firstMode==0 || firstMode==3)?firstMode+1:pointing && firstMode==3?7:firstMode;
        double ms=1000.0/Stopwatch.Frequency;
        try{
            monitor.StandardInput.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17},{18},{19},{20},{21},{22},{23}",
                phase,EnginePid,gpuTotal,cpuTotal,frameSamples,paintTicks*ms,Surface.UploadTicks*ms,Surface.UploadCount,board.Submissions,panel.Submissions,wheel.Submissions+oldWheel.Submissions+rightWheel.Submissions+rightPrevious.Submissions,
                desktopTicks*ms,Surface.CopyTicks*ms,Surface.SteamTicks*ms,Surface.PeakTicks*ms,0,
                Visible?1:0,osc?1:0,updates,peakGap*1000,0,steam!=null && steam.Capturing?1:0,
                clientSamples>0?clientInterval/clientSamples:double.NaN,board.Density));
            monitor.StandardInput.Flush();
        }catch{StopRecording(false);Tip("记录日志中断");return;}
        record.Text="记录日志  "+(int)(now-started)+" 秒";
        firstMode=Mode;busy=pointing=transition=false;
        foreach(var t in surfaces)t.Submissions=0;gpuTotal=cpuTotal=0;frameSamples=0;
        ResetCosts();nextSample=now+1;
    }
}
