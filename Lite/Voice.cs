using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;


interface IVoiceCapture:IDisposable {
    void Read(Queue<byte[]> queue,bool finish);
    bool SilentFor(float seconds);
}

sealed class Microphone:IVoiceCapture {
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format { public ushort type,channels;public uint rate,bytes;public ushort align,bits,extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr data;public uint size,count;public IntPtr user;public uint flags,loops;public IntPtr next,reserved; }
    [DllImport("winmm.dll")]static extern uint waveInOpen(out IntPtr h,uint device,ref Format fmt,IntPtr callback,IntPtr user,uint flags);
    [DllImport("winmm.dll")]static extern uint waveInPrepareHeader(IntPtr h,IntPtr p,int size);
    [DllImport("winmm.dll")]static extern uint waveInAddBuffer(IntPtr h,IntPtr p,int size);
    [DllImport("winmm.dll")]static extern uint waveInStart(IntPtr h);
    [DllImport("winmm.dll")]static extern uint waveInReset(IntPtr h);
    [DllImport("winmm.dll")]static extern uint waveInUnprepareHeader(IntPtr h,IntPtr p,int size);
    [DllImport("winmm.dll")]static extern uint waveInClose(IntPtr h);
    const int block=3200,slots=20;
    readonly int size=Marshal.SizeOf(typeof(Header));
    IntPtr h,headers,data;
    int prepared,index;
    readonly SpeechChunks chunks=new SpeechChunks();
    public bool SilentFor(float seconds)=>chunks.SilentFor(seconds);
    IntPtr Slot(int i)=>IntPtr.Add(headers,i*size);
    static void Check(uint code){if(code!=0)throw new IOException();}
    public Microphone(){
        var fmt=new Format{type=1,channels=1,rate=16000,bytes=32000,align=2,bits=16};
        try{
            Check(waveInOpen(out h,uint.MaxValue,ref fmt,IntPtr.Zero,IntPtr.Zero,0));
            data=Marshal.AllocHGlobal(block*slots);headers=Marshal.AllocHGlobal(size*slots);
            for(int i=0;i<slots;i++){
                Marshal.StructureToPtr(new Header{data=IntPtr.Add(data,i*block),size=block},Slot(i),false);
                Check(waveInPrepareHeader(h,Slot(i),size));prepared++;
                Check(waveInAddBuffer(h,Slot(i),size));
            }
            Check(waveInStart(h));
        }catch{Dispose();throw;}
    }
    public void Read(Queue<byte[]> queue,bool finish){
        if(finish)Check(waveInReset(h));
        for(int i=0;i<slots;i++){
            var ptr=Slot(index);
            if((Marshal.ReadInt32(ptr,IntPtr.Size*2+8)&1)==0)break;
            var header=(Header)Marshal.PtrToStructure(ptr,typeof(Header));
            if(header.count>block)throw new IOException();
            if(header.count>0){
                var bytes=new byte[header.count];Marshal.Copy(header.data,bytes,0,bytes.Length);
                chunks.Add(bytes,queue);
            }
            if(!finish)Check(waveInAddBuffer(h,ptr,size));
            index=(index+1)%slots;
        }
        if(finish)chunks.Flush(queue);
    }
    public static byte[] Wave(byte[] bytes){
        using(var b=new MemoryStream())using(var w=new BinaryWriter(b)){
            w.Write(0x46464952);w.Write(bytes.Length+36);w.Write(0x45564157);w.Write(0x20746d66);
            w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(16000);w.Write(32000);
            w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(bytes.Length);w.Write(bytes);
            return b.ToArray();
        }
    }
    int disposing;
    public void Dispose(){
        if(System.Threading.Interlocked.Exchange(ref disposing,1)!=0)return;
        if(!TryRelease())_=RetryRelease();
    }
    internal static uint ReleaseStep(ref int remaining,Func<uint> reset,Func<int,uint> unprepare,Func<uint> close){
        uint result=reset();
        if(result!=0)return result;
        while(remaining>0){
            result=unprepare(remaining-1);
            if(result!=0)return result;
            remaining--;
        }
        return close();
    }
    bool TryRelease(){
        if(h!=IntPtr.Zero){
            uint result=ReleaseStep(ref prepared,()=>waveInReset(h),
                i=>waveInUnprepareHeader(h,Slot(i),size),()=>waveInClose(h));
            // MMSYSERR_INVALHANDLE means there is no active device handle left.
            if(result!=0 && result!=5){
                RecoveryLog.Write("Microphone release pending code="+result+" buffers="+prepared);
                return false;
            }
            h=IntPtr.Zero;
        }
        Marshal.FreeHGlobal(headers);Marshal.FreeHGlobal(data);headers=data=IntPtr.Zero;
        return true;
    }
    async System.Threading.Tasks.Task RetryRelease(){
        // Keep the buffers alive until WinMM gives them back, even after the UI has moved on.
        int delay=25;
        do{
            await System.Threading.Tasks.Task.Delay(delay).ConfigureAwait(false);
            delay=Math.Min(delay*2,30000);
        }while(!TryRelease());
        RecoveryLog.Write("Microphone release completed");
    }
}

// Keep a short lead-in. Flush on a pause, or periodically during continuous speech.
sealed class SpeechChunks {
    readonly MemoryStream buffer=new MemoryStream();
    int quiet,voiced;
    bool heard;
    long quietSamples;
    public bool SilentFor(float seconds)=>heard && quietSamples>=seconds*16000;
    public void Add(byte[] block,Queue<byte[]> queue){
        double energy=0;
        for(int i=0;i+1<block.Length;i+=2){
            double n=BitConverter.ToInt16(block,i);energy+=n*n;
        }
        if(energy>160*160*(block.Length/2)){
            heard=true;quietSamples=0;voiced++;quiet=0;
        }else{quietSamples+=block.Length/2;quiet++;}
        if(voiced==0 && buffer.Length>=6400)buffer.SetLength(0);
        buffer.Write(block,0,block.Length);
        if(voiced>0 && (quiet>=5 || buffer.Length>=128000))Flush(queue);
    }
    public void Flush(Queue<byte[]> queue){
        if(voiced>0){
            if(buffer.Length<16000)buffer.SetLength(16000);
            queue.Enqueue(Microphone.Wave(buffer.ToArray()));
        }
        buffer.SetLength(0);quiet=voiced=0;
    }
}
