using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

enum VoiceTrigger { Hold, Toggle, Automatic }

sealed class VoiceShortcut {
    public static readonly Keys[] MainKeys=BuildKeys();
    static Keys[] BuildKeys(){
        var keys=new List<Keys>();
        for(int i=0;i<24;i++)keys.Add(Keys.F1+i);
        for(int i=0;i<26;i++)keys.Add(Keys.A+i);
        for(int i=0;i<10;i++)keys.Add(Keys.D0+i);
        for(int i=0;i<10;i++)keys.Add(Keys.NumPad0+i);
        keys.AddRange(new[]{Keys.Space,Keys.Insert,Keys.Home,Keys.End,Keys.PageUp,Keys.PageDown,Keys.Oemtilde,Keys.OemMinus,Keys.Oemplus,Keys.Oemcomma,Keys.OemPeriod,Keys.OemQuestion});
        return keys.ToArray();
    }
    public static string Name(Keys key){
        if(key>=Keys.D0 && key<=Keys.D9)return ((int)key-(int)Keys.D0).ToString();
        switch(key){
            case Keys.Oemtilde:return "\x60";
            case Keys.OemMinus:return "-";
            case Keys.Oemplus:return "=";
            case Keys.Oemcomma:return ",";
            case Keys.OemPeriod:return ".";
            case Keys.OemQuestion:return "/";
            default:return key.ToString();
        }
    }
    public static bool Valid(Keys combo){
        var key=combo&Keys.KeyCode;
        return (combo & ~(Keys.Control|Keys.Shift|Keys.Alt|Keys.KeyCode))==0 &&
            Array.IndexOf(MainKeys,key)>=0 && !(key==Keys.F4 && (combo&Keys.Alt)!=0) &&
            !(key==Keys.Space && (combo&Keys.Alt)!=0);
    }
    static int[] Sequence(Keys combo){
        var keys=new List<int>();
        if((combo&Keys.Control)!=0)keys.Add((int)Keys.ControlKey);
        if((combo&Keys.Alt)!=0)keys.Add((int)Keys.Menu);
        if((combo&Keys.Shift)!=0)keys.Add((int)Keys.ShiftKey);
        keys.Add((int)(combo&Keys.KeyCode));
        return keys.ToArray();
    }
    readonly int[] down,up,tap;
    readonly VoiceTrigger mode;
    readonly Func<int[],int> send;
    bool active;
    public VoiceShortcut(Keys combo,VoiceTrigger trigger,Func<int[],int> dispatch){
        if(!Valid(combo) || !Enum.IsDefined(typeof(VoiceTrigger),trigger))throw new ArgumentException();
        mode=trigger;send=dispatch;down=Sequence(combo);
        up=new int[down.Length];tap=new int[down.Length*2];
        for(int i=0;i<down.Length;i++)up[i]=-down[down.Length-1-i];
        down.CopyTo(tap,0);up.CopyTo(tap,down.Length);
    }
    bool Press(int[] events){
        int n=send(events);
        if(n==events.Length)return true;
        // Only release the subset still down after a partial SendInput.
        int remaining=Math.Min(n,tap.Length-n);
        if(remaining>0){
            var release=new int[remaining];
            Array.Copy(up,up.Length-remaining,release,0,remaining);
            Release(release);
        }
        return false;
    }
    bool Release(int[] keys){
        int n=send(keys);
        if(n==keys.Length)return true;
        var retry=new int[keys.Length-n];Array.Copy(keys,n,retry,0,retry.Length);
        return send(retry)==retry.Length;
    }
    public bool Start(){
        if(active)return false;
        active=Press(mode==VoiceTrigger.Hold?down:tap);return active;
    }
    public bool Stop(bool focused){
        if(!active)return true;
        active=false;
        if(mode==VoiceTrigger.Hold)return Release(up);
        return mode==VoiceTrigger.Automatic || (focused && Press(tap));
    }
    public static bool AutoDone(VoiceTrigger mode,int timeout,float quiet)=>mode==VoiceTrigger.Automatic && quiet>=timeout;
    public static bool Settled(bool hasText,float elapsed,float quiet)=>elapsed>=4 || (hasText && elapsed>=1 && quiet>=.55f);
}

sealed class VoiceKeySender:IMessageFilter {
    // INPUT / KEYBDINPUT offsets for the x64 Lite build.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Input {
        [FieldOffset(0)]public uint type;
        [FieldOffset(8)]public ushort vk;
        [FieldOffset(10)]public ushort scan;
        [FieldOffset(12)]public uint flags;
        [FieldOffset(24)]public IntPtr extra;
    }
    const int Tag=0x56525059;
    [DllImport("user32.dll")]static extern uint SendInput(uint count,Input[] input,int size);
    [DllImport("user32.dll")]static extern uint MapVirtualKey(uint code,uint mode);
    [DllImport("user32.dll")]static extern IntPtr GetMessageExtraInfo();
    public bool PreFilterMessage(ref Message m){
        // Suppress only our own shortcut in this application's message queue.
        return m.Msg>=0x100 && m.Msg<=0x109 && GetMessageExtraInfo()==new IntPtr(Tag);
    }
    public static int Send(int[] keys)=>Dispatch(keys,Tag);
    // Panel shortcuts must also reach our own edit controls. Only voice triggers are filtered.
    public static int SendPanel(int[] keys)=>Dispatch(keys,0);
    static int Dispatch(int[] keys,int tag){
        var events=new Input[keys.Length];
        for(int i=0;i<events.Length;i++){
            int key=Math.Abs(keys[i]);
            bool extended=key==45 || key>=33 && key<=36;
            events[i]=new Input{type=1,vk=(ushort)key,scan=(ushort)MapVirtualKey((uint)key,0),
                flags=(keys[i]<0?2u:0u)|(extended?1u:0u),extra=new IntPtr(tag)};
        }
        return (int)SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(Input)));
    }
}