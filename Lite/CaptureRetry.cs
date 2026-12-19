using System;
using System.Runtime.InteropServices;

struct CaptureRetry {
    public bool Used;
    public float Due;
    public static bool Lost(int hr)=> hr==unchecked((int)0x887A0005) ||
        hr==unchecked((int)0x887A0006) || hr==unchecked((int)0x887A0007);
    public bool Schedule(int hr,int reason,float now){
        if(Used || !(Lost(hr)||Lost(reason)))return false;
        Used=true;Due=now+.25f;return true;
    }
}
sealed partial class App {
    static int VerifyCaptureRetry(){
        int removed=unchecked((int)0x887A0005),reset=unchecked((int)0x887A0007);
        var pending=new ScanSession();
        if(pending.captureRetry.Schedule(unchecked((int)0x80004005),0,1))return 3;
        if(!pending.captureRetry.Schedule(-1,removed,2) || pending.captureRetry.Due!=2.25f)return 4;
        ReleaseMirror(pending,true);
        if(pending.captureRetry.Schedule(reset,0,2.5f) || pending.view!=IntPtr.Zero)return 5;
        var retake=new ScanSession();
        if(!retake.captureRetry.Schedule(reset,0,3) || retake.captureRetry.Due!=3.25f)return 6;
        if(MirrorReady(100,1,.3f) || !MirrorReady(uint.MaxValue-1,2,.3f))return 7;
        try{Surface.Begin(0);rawMirrorDevice=true;ReleaseMirror(pending,true);if(Surface.DeviceReason()!="unavailable")return 8; Surface.Begin(0);if(Surface.DeviceReason()!="0x00000000")return 9;}finally{rawMirrorDevice=false;Surface.AbandonDevice();}
        Log("Capture retry classification, delay, release, once per photo and retake passed");
        return 0;
    }
}
