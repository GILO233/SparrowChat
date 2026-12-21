using System;
using System.Globalization;
using System.Runtime.InteropServices;

sealed partial class App {
    [DllImport("PinyinD3D")]static extern int ProcessVideoMemory(out ulong local,out ulong remote);
    readonly ulong[] memoryCounters=new ulong[12];
    float nextMemory;
    string lastMemoryState;
    static string MiB(ulong bytes)=>(bytes/1048576.0).ToString("F1",CultureInfo.InvariantCulture);
    void MemoryTick(){
        if(!RecoveryLog.Active)return;
        string state=scan!=null?"ocr":dictating?"voice":job!=null?"service":dashVisible?"dashboard":
            steam?.Visible==true?"keyboard":Visible?"desktop":"hidden";
        if(state!=lastMemoryState || Time>=nextMemory){
            lastMemoryState=state;MemoryEvent(state);
        }
    }
    void MemoryEvent(string state){
        if(!RecoveryLog.Active && !testing)return;
        nextMemory=Time+5;
        var c=memoryCounters;
        bool ok=K32GetProcessMemoryInfo(new IntPtr(-1),c,c.Length*8);
        string gpu="gpu=inactive";
        if(device){
            int hr=ProcessVideoMemory(out var local,out var remote);
            gpu=hr==0?"gpuLocal="+MiB(local)+" gpuNonLocal="+MiB(remote):"gpuUnavailable=0x"+hr.ToString("X8");
        }
        long images=0,textures=0;
        void Add(Surface t){if(t!=null){images+=t.BitmapBytes;textures+=t.TextureBytes;}}
        foreach(var t in surfaces)Add(t);
        Add(dashSurface);Add(scan?.page);Add(noticePanel);
        string frozen=scan?.frame==null?"":" frozen="+scan.frame.Size.Width+"x"+scan.frame.Size.Height;
        if(scan?.preview!=null)images+=(long)scan.preview.Width*scan.preview.Height*4;
        string line="memoryMiB state="+state+(ok?" privateWS="+MiB(c[10])+" ws="+MiB(c[2])+
            " peakWS="+MiB(c[1])+" privateCommit="+MiB(c[9]):" ram=unavailable")+
            " managed="+MiB((ulong)GC.GetTotalMemory(false))+" bitmaps="+MiB((ulong)images)+
            " texturePayload="+MiB((ulong)textures)+frozen+" "+gpu+" engine="+currentEngine;
        if(testing)Log(line);else RecoveryLog.Write(line);
    }
}
