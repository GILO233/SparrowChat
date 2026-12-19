using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Valve.VR;

sealed partial class App {
    const int DW=1200,DH=740;
    ulong dash,thumb;
    Surface dashSurface;
    bool dashVisible,dashDirty,exitFromDash;
    static string TabIcon=>System.IO.Path.Combine(Data,"SteamVR","TabIcon.png");
    string notice="";
    int dashLayout;
    int[] dashMap;
    readonly List<Tuple<Rectangle,Action>> dashButtons=new List<Tuple<Rectangle,Action>>();
    static void DashCheck(EVROverlayError e){if(e!=0)throw new Exception("Dashboard "+e);}
    // GDI stores BGRA, SetOverlayRaw accepts packed RGBA.
    static unsafe void PushDashboard(ulong handle,Bitmap bitmap){
        var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
        try{
            for(int y=0;y<data.Height;y++){
                byte* row=(byte*)data.Scan0+y*data.Stride;
                for(int x=0;x<data.Width;x++,row+=4){byte b=row[0];row[0]=row[2];row[2]=b;}
            }
            DashCheck(OpenVR.Overlay.SetOverlayRaw(handle,data.Scan0,(uint)data.Width,(uint)data.Height,4));
        }finally{bitmap.UnlockBits(data);}
    }
    void VerifyDashboard(){
        ResetDash();
        using(var icon=new Bitmap(TabIcon)){
            if(icon.Width!=256 || icon.Height!=256 || icon.GetPixel(128,128).A<128)
                throw new Exception("Invalid SteamVR icon");
        }
        int before=layout;
        using(var b=PaintDash()){
            SnapshotImage(b,"dashboard.png");
            if(DashHit(920,DH-1-64)!=0 || dashButtons.Count!=12)throw new Exception("VR binding controls");
            var desired=(LayoutIndex(before)+1)%3;
            dashButtons[1+desired].Item2();
            dashButtons[4].Item2();
            if(dashLayout!=LayoutIds[desired] || layout!=before || dashMap[0]==options.Buttons[0])
                throw new Exception("VR draft isolation");
        }
        ResetDash();
        if(dashLayout!=layout || dashMap[0]!=options.Buttons[0])throw new Exception("VR draft reset");
        using(var surface=new Surface("DashboardCheck",DW,DH)){
            IntPtr first=IntPtr.Zero;
            for(int n=0;n<25;n++){
                dashLayout=LayoutIds[n%3];
                PaintDash(surface.Image);
                surface.Upload(true);
                if(n==0)first=surface.TextureId;
                if(first==IntPtr.Zero || first!=surface.TextureId)throw new Exception("Dashboard texture recreated");
            }
        }
        ResetDash();
        Log("25 dashboard repaints on one D3D11 texture passed (offline)");
        Log("Static dashboard, binding entry, layout, controller map and reset passed");
    }
    void StartDashboard(){
        try{
            var api=OpenVR.Overlay;
            DashCheck(api.CreateDashboardOverlay(SteamInput.Key+".settings","雀语输入法 · SparrowChat",ref dash,ref thumb));
            DashCheck(api.SetOverlayWidthInMeters(dash,1.95f));
            var closeFlag=api.SetOverlayFlag(dash,VROverlayFlags.EnableControlBarClose,true);
            Log("Dashboard close flag: "+closeFlag);
            DashCheck(api.SetOverlayInputMethod(dash,VROverlayInputMethod.Mouse));
            var scale=new HmdVector2_t{v0=DW,v1=DH};
            DashCheck(api.SetOverlayMouseScale(dash,ref scale));
            var iconResult=api.SetOverlayFromFile(thumb,TabIcon);
            Log("Dashboard PNG: "+iconResult);
            if(iconResult!=0){
                using(var fallback=new Bitmap(256,256)){
                    using(var g=Graphics.FromImage(fallback))
                    using(var icon=BrandIcon(64))g.DrawIcon(icon,new Rectangle(0,0,256,256));
                    PushDashboard(thumb,fallback);
                }
            }
            ResetDash();
            using(var initial=PaintDash())PushDashboard(dash,initial);
            Log("SteamVR settings tab registered");
        }catch(Exception ex){if(RecoveryPlan.IsGraphics(ex))throw;Log("Settings tab: "+ex.Message);StopDashboard();}
    }
    void StopDashboard(){
        try{
            if(dash!=0)OpenVR.Overlay.DestroyOverlay(dash);
            if(thumb!=0)OpenVR.Overlay.DestroyOverlay(thumb);
        }catch(Exception ex){Log("Dashboard cleanup "+ex.Message);}
        dashSurface?.DetachDashboard();dashSurface=null;
        dash=thumb=0;dashVisible=false;dashMap=null;dashButtons.Clear();
    }
    void ResetDash(){
        dashLayout=layout;dashMap=(int[])options.Buttons.Clone();
        notice="";dashDirty=true;
    }
    int DashHit(float x,float y)=>dashButtons.FindIndex(b=>b.Item1.Contains((int)x,DH-1-(int)y));
    void DashboardFrame(){
        if(dash==0)return;
        try{
            var api=OpenVR.Overlay;
            bool shown=api.IsDashboardVisible() && api.IsActiveDashboardOverlay(dash);
            if(shown!=dashVisible){
                dashVisible=shown;
                if(shown)ResetDash();
                else if(dashSurface!=null){
                    dashSurface.DropTextures();dashSurface.DetachDashboard();dashSurface=null;
                    MemoryEvent("dashboard-closed");
                }

            }
            // SteamVR can close a tab that is not currently selected.
            var ev=new VREvent_t();
            for(int i=0;i<64 && api.PollNextOverlayEvent(dash,ref ev,DashEventSize);i++){
                var kind=(EVREventType)ev.eventType;
                if(kind==EVREventType.VREvent_OverlayClosed){exitFromDash=true;return;}
                if(!shown)continue;
                if(kind!=EVREventType.VREvent_MouseButtonDown)continue;
                var m=ev.data.mouse;
                int hit=DashHit(m.x,m.y);
                if(hit>=0 && m.button==1){
                    notice="";dashButtons[hit].Item2();dashDirty=true;break;
                }
            }
            if(shown && dashDirty && !exitFromDash)UploadDash();
        }catch(Exception ex){if(RecoveryPlan.IsGraphics(ex))throw;Log("Settings tab: "+ex.Message);StopDashboard();}
    }
    static readonly uint DashEventSize=(uint)Marshal.SizeOf(typeof(VREvent_t));
    void UploadDash(){
        if(!device && !PrepareRecoveryDevice())return;
        if(dashSurface==null)dashSurface=new Surface("Settings",DW,DH);
        PaintDash(dashSurface.Image);
        dashDirty=!dashSurface.SubmitDashboard(dash);
    }
    void OpenBindings(){
        if(steam==null)return;
        try{
            var error=steam.OpenBindings();
            Log("OpenBindingUI: "+error);
            if(error!=0)notice="SteamVR 未打开绑定界面，请检查手柄连接";
        }catch(Exception ex){Log("OpenBindingUI: "+ex.GetType().Name);notice="无法打开 SteamVR 绑定界面";}
    }
    void SaveDash(){
        if(configuring){notice="请先关闭电脑上的设置窗口";return;}
        if(!PadMap.Valid(dashMap)){notice="请保留返回按键";return;}
        var next=options.ForTarget(options.Target);
        next.Buttons=(int[])dashMap.Clone();next.Layout=dashLayout;
        try{next.Save();}catch{notice="无法保存，请检查电脑端";return;}
        options=next;SetLayout(next.Layout);ResetDash();notice="已保存";
    }
    Bitmap PaintDash(Bitmap target=null){
        var bmp=target??new Bitmap(DW,DH);
        dashButtons.Clear();
        using(var g=Graphics.FromImage(bmp)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Ink);
            void Button(int x,int y,int w,int h,string text,Action run,bool on=false){
                dashButtons.Add(Tuple.Create(new Rectangle(x,y,w,h),run));
                Pill(g,x+w/2,y+h/2,w,h,14,on?Mint:Slate);
                TextAt(g,text,x+w/2,y+h/2,w-20,26,on?Deep:Ice);
            }
            TextAt(g,"雀语输入法",152,61,250,37,Ice);
            TextAt(g,"SparrowChat",381,63,208,25,Muted);
            Button(719,25,432,74,"打开 SteamVR 按键绑定",OpenBindings,true);
            Pill(g,600,118,1100,2,1,Slate);
            TextAt(g,"键盘布局",132,182,172,29,Ice);
            for(int i=0;i<LayoutIds.Length;i++){
                int id=LayoutIds[i];
                Button(245+i*308,147,290,70,LayoutNames[i],()=>dashLayout=id,dashLayout==id);
            }
            Pill(g,600,247,1100,2,1,Slate);
            TextAt(g,"手柄按键",132,291,172,29,Ice);
            for(int i=0;i<dashMap.Length;i++){
                int n=i,x=44+i%2*564,y=330+i/2*72;
                TextAt(g,PadMap.Buttons[i],x+96,y+30,192,24,Muted);
                Button(x+201,y,337,60,PadMap.Names[PadMap.Index(dashMap[i])],()=>dashMap[n]=PadMap.Id((PadMap.Index(dashMap[n])+1)%PadMap.Names.Length));
            }
            TextAt(g,notice,345,673,600,24,Mint);
            Button(710,637,206,70,"撤销修改",ResetDash);
            Button(937,637,211,70,"保存",SaveDash,true);
        }
        return bmp;
    }
}
