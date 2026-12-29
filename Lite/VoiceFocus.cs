using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class App {
    // No privilege changes: security and desktop information are read-only.
    static class NativeVoiceFocus {
        [StructLayout(LayoutKind.Sequential)]
        struct LastInput { public uint size,tick; }
        [StructLayout(LayoutKind.Sequential)]
        struct Gui {
            public uint size,flags;
            public IntPtr active,focus,capture,menu,move,caret;
            public int left,top,right,bottom;
        }
        [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput value);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
        [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref Gui info);
        [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("user32.dll",ExactSpelling=true)]static extern bool GetUserObjectInformationW(IntPtr obj,int kind,out int result,uint size,out uint required);
        [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll")]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
        [DllImport("advapi32.dll")]static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr value,uint size,out uint needed);
        [DllImport("advapi32.dll")]static extern bool IsValidSid(IntPtr sid);
        [DllImport("advapi32.dll")]static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
        [DllImport("advapi32.dll")]static extern IntPtr GetSidSubAuthority(IntPtr sid,uint index);

        internal static ForegroundStamp Read(){
            IntPtr window=GetForegroundWindow();
            if(window==IntPtr.Zero || !IsWindowVisible(window))return default;
            uint thread=GetWindowThreadProcessId(window,out uint pid);
            var last=new LastInput{size=8};
            return new ForegroundStamp(window,pid,thread,GetLastInputInfo(ref last)?(uint?)last.tick:null);
        }
        static bool OnInputDesktop(uint thread){
            IntPtr desktop=GetThreadDesktop(thread);
            return desktop!=IntPtr.Zero && GetUserObjectInformationW(desktop,6,out int input,4,out _) && input!=0;
        }
        static int Integrity(IntPtr process){
            if(process==IntPtr.Zero || !OpenProcessToken(process,0x0008,out var token))return -1; // TOKEN_QUERY
            try{
                GetTokenInformation(token,25,IntPtr.Zero,0,out uint length); // TokenIntegrityLevel
                if(length<(uint)IntPtr.Size || length>256)return -1;
                var buffer=Marshal.AllocHGlobal((int)length);
                try{
                    if(!GetTokenInformation(token,25,buffer,length,out _))return -1;
                    IntPtr sid=Marshal.ReadIntPtr(buffer);
                    if(sid==IntPtr.Zero || !IsValidSid(sid))return -1;
                    int count=Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    return count<1?-1:Marshal.ReadInt32(GetSidSubAuthority(sid,(uint)(count-1)));
                }finally{Marshal.FreeHGlobal(buffer);}
            }finally{CloseHandle(token);}
        }
        static bool NoUserButtons(){
            // A held desktop key could turn the Alt pulse into a shortcut.
            for(int key=1;key<=254;key++){
                if(key>=0xC3 && key<=0xDA)continue; // gamepad actions are tracked by SteamInput
                if(GetAsyncKeyState(key)<0)return false;
            }
            return true;
        }
        internal static bool Safe(ForegroundStamp window){
            if(!NoUserButtons() || !OnInputDesktop(GetCurrentThreadId()) || !OnInputDesktop(window.Thread))return false;
            var state=new Gui{size=(uint)Marshal.SizeOf(typeof(Gui))};
            if(!GetGUIThreadInfo(window.Thread,ref state) || state.active!=window.Window || state.capture!=IntPtr.Zero ||
               (state.flags&0x1e)!=0)return false; // menu, popup, system menu or move/size
            int own=Integrity(GetCurrentProcess());
            if(own<0 || own>=0x3000)return false;
            IntPtr process=OpenProcess(0x1000,false,window.Pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if(process==IntPtr.Zero)return false;
            try{
                int target=Integrity(process);
                return target>=0 && target<=own && target<0x3000 && NoUserButtons();
            }finally{CloseHandle(process);}
        }
    }
    readonly struct ForegroundStamp {
        public readonly IntPtr Window;
        public readonly uint Pid,Thread;
        public readonly uint? LastInput;
        public ForegroundStamp(IntPtr window,uint pid,uint thread,uint? input){
            Window=window;Pid=pid;Thread=thread;LastInput=input;
        }
        public bool Valid=>Window!=IntPtr.Zero && Pid!=0 && Thread!=0 && LastInput.HasValue;
        public bool SameWindow(ForegroundStamp other)=>Window==other.Window && Pid==other.Pid && Thread==other.Thread;
        public bool Unchanged(ForegroundStamp other)=>Valid && other.Valid && SameWindow(other) && LastInput==other.LastInput;
    }
    struct VoiceAltFallback {
        const float Grace=.30f;
        float delay;
        static readonly int[] Tap={18,-18},Release={-18};
        ForegroundStamp initial;
        bool allowed;
        public bool Pending=>allowed;
        public void Begin(ForegroundStamp original,bool accepted){
            initial=original;allowed=original.Valid;delay=accepted?Grace:0;
        }
        public void End(){allowed=false;}
        public void Poll(float elapsed,IntPtr receiverWindow,Func<ForegroundStamp> current,
                         Func<ForegroundStamp,bool> safe,Func<int[],int> send,Action request){
            if(!allowed)return;
            var before=current();
            if(before.Window==receiverWindow || !initial.Unchanged(before)){End();return;}
            if(elapsed<delay || !safe(before))return; // Recheck held keys on the next frame.
            End(); // Consume the attempt even on denied or partial injection.
            if(!initial.Unchanged(current()))return;
            int sent=send(Tap);
            if(sent==1){send(Release);return;} // release only the Alt we just pressed
            if(sent==2 && initial.SameWindow(current()))request();
        }
    }
    VoiceAltFallback voiceAlt;
    static bool FieldHasFocus(Form window,TextBox field)=>
        window!=null && !window.IsDisposed && window.IsHandleCreated &&
        GetForegroundWindow()==window.Handle && field!=null && field.Focused;

    // Run on the owning STA. Neither the receiver nor the TSF edit changes HWND.
    static bool FinishFocus(Form window,TextBox field,ref VoiceAltFallback alt){
        if(GetForegroundWindow()!=window.Handle)return false;
        alt.End();
        if(!field.Focused)field.Focus();
        return FieldHasFocus(window,field);
    }
    static void RequestForeground(Form window,TextBox field,ForegroundStamp original,
                                  bool allowAlt,ref VoiceAltFallback alt){
        alt.End();
        if(FinishFocus(window,field,ref alt))return;
        if(GetForegroundWindow()!=original.Window || original.Window==window.Handle)return;
        bool accepted=SetForegroundWindow(window.Handle);
        if(!FinishFocus(window,field,ref alt) && allowAlt)alt.Begin(original,accepted);
        if(Options.PreviewBuild)Log("Focus "+window.GetType().Name+" accepted="+accepted+" focused="+FieldHasFocus(window,field));
    }
    bool LaunchHeld=>steam!=null && (steam.ToggleHeld || steam.VoiceHeld || Has(lastActions,PadMap.Voice));
    void PollReceiverFocus(ref VoiceAltFallback alt,float elapsed){
        if(testing || receiver==null || !receiver.IsHandleCreated || receiver.IsDisposed){alt.End();return;}
        if(FinishFocus(receiver,receiverField,ref alt) || !alt.Pending)return;
        alt.Poll(elapsed,receiver.Handle,NativeVoiceFocus.Read,
            stamp=>!LaunchHeld && NativeVoiceFocus.Safe(stamp),voiceDispatch,()=>{
                bool retry=SetForegroundWindow(receiver.Handle);
                if(Options.PreviewBuild)Log("Focus receiver Alt retry="+retry+" elapsedMs="+(int)(elapsed*1000));
            });
        FinishFocus(receiver,receiverField,ref alt);
    }
}
