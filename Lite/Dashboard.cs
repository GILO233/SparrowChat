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
    bool dashboardOpen,dashVisible,dashDirty,exitFromDash;
    static string TabIcon=>System.IO.Path.Combine(Data,"SteamVR","TabIcon.png");
    string notice="";
    int dashLayout,dashEngine;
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
            using(var pixels=TabPixels()){
                if(pixels.PixelFormat!=PixelFormat.Format32bppArgb)throw new Exception("Tab pixel format");
                for(int y=0;y<256;y++)for(int x=0;x<256;x++){
                    var c=icon.GetPixel(x,y);
                    var copy=pixels.GetPixel(x,y);
                    if(c.A!=copy.A || (c.A==255 && c.ToArgb()!=copy.ToArgb()))throw new Exception("Tab pixels");
                }
            }
            if(icon.Width!=256 || icon.Height!=256 || icon.GetPixel(128,128).A<128)
                throw new Exception("Invalid SteamVR icon");
        }
        int before=layout;
        using(var b=PaintDash()){
            SnapshotImage(b,"dashboard.png");
            int first=Options.PreviewBuild?0:1;
            if(DashHit(920,DH-1-64)!=first-1 || dashButtons.Count!=16+2*first)throw new Exception("VR binding controls");
            int toggle=DashHit(370,DH-1-600);
            var saved=options;
            try{
                options=new Options{Key="   "};dashAutomatic=false;
                dashButtons[toggle].Item2();
                if(dashAutomatic || !notice.Contains("API Key"))throw new Exception("Empty translation key");
                options.Key="mock";
                dashButtons[toggle].Item2();
                if(!dashAutomatic || options.AutoTranslate)throw new Exception("Translation toggle draft");
                dashButtons[toggle].Item2();
                if(dashAutomatic)throw new Exception("Translation off");
            }finally{options=saved;}
            var desired=(LayoutIndex(before)+1)%LayoutIds.Length;
            dashButtons[first+desired].Item2();
            dashButtons[first+LayoutIds.Length+EngineNames.Length].Item2();
            if(dashLayout!=LayoutIds[desired] || layout!=before || dashMap[0]==options.Buttons[0])
                throw new Exception("VR draft isolation");
        }
        ResetDash();
        if(dashLayout!=layout || dashMap[0]!=options.Buttons[0])throw new Exception("VR draft reset");
        using(var surface=new Surface("DashboardCheck",DW,DH)){
            IntPtr first=IntPtr.Zero;
            for(int n=0;n<25;n++){
                dashLayout=LayoutIds[n%LayoutIds.Length];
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
    // PushDashboard swaps channels in place. Always give it a fresh ARGB copy.
    static Bitmap TabPixels(){
        var pixels=new Bitmap(256,256,PixelFormat.Format32bppArgb);
        try{
            using(var source=new Bitmap(TabIcon))
            using(var g=Graphics.FromImage(pixels)){
                g.CompositingMode=CompositingMode.SourceCopy;
                g.DrawImageUnscaled(source,0,0);
            }
            return pixels;
        }catch{pixels.Dispose();throw;}
    }
    void RefreshTabIcon(){
        try{
            using(var pixels=TabPixels())PushDashboard(thumb,pixels);
            Log("Dashboard icon RGBA 256x256 submitted");
        }catch(Exception ex){
            Log("Dashboard icon RGBA failed "+ex.GetType().Name+" "+ex.Message);
            try{Log("Dashboard icon file fallback "+OpenVR.Overlay.SetOverlayFromFile(thumb,TabIcon));}
            catch(Exception fallback){Log("Dashboard icon file failed "+fallback.GetType().Name);}
        }
    }
    void StartDashboard(){
        try{
            var api=OpenVR.Overlay;
            DashCheck(api.CreateDashboardOverlay(SteamInput.Key+".settings",Options.InstanceName,ref dash,ref thumb));
            DashCheck(api.SetOverlayWidthInMeters(dash,1.95f));
            var closeFlag=api.SetOverlayFlag(dash,VROverlayFlags.EnableControlBarClose,true);
            Log("Dashboard close flag: "+closeFlag);
            DashCheck(api.SetOverlayInputMethod(dash,VROverlayInputMethod.Mouse));
            var scale=new HmdVector2_t{v0=DW,v1=DH};
            DashCheck(api.SetOverlayMouseScale(dash,ref scale));
            dashboardOpen=api.IsDashboardVisible();
            RefreshTabIcon();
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
        dash=thumb=0;dashboardOpen=dashVisible=false;dashMap=null;dashButtons.Clear();
    }
    bool dashAutomatic;
    void ToggleDashTranslation(){
        if(configuring){notice="请先关闭电脑上的设置窗口";return;}
        if(!dashAutomatic && !options.TranslationReady()){
            notice="请先在电脑端的翻译设置中填写 API Key";return;
        }
        dashAutomatic=!dashAutomatic;
        notice="保存后生效";
    }
    void ResetDash(){
        dashAutomatic=options.AutoTranslate;
        dashLayout=layout;dashEngine=options.ChineseEngine;dashMap=(int[])options.Buttons.Clone();
        notice="";dashDirty=true;
    }
    int DashHit(float x,float y)=>dashButtons.FindIndex(b=>b.Item1.Contains((int)x,DH-1-(int)y));
    void DashboardFrame(){
        if(dash==0)return;
        try{
            var api=OpenVR.Overlay;
            bool open=api.IsDashboardVisible();
            if(open && !dashboardOpen)RefreshTabIcon();
            dashboardOpen=open;
            bool shown=open && api.IsActiveDashboardOverlay(dash);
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
        if(dashAutomatic && !options.TranslationReady()){notice="请先在电脑端的翻译设置中填写 API Key";return;}
        if(!PadMap.Valid(dashMap)){notice="请保留返回按键";return;}
        var next=options.ForTarget(options.Target);
        next.Buttons=(int[])dashMap.Clone();next.Layout=dashLayout;
        if(dashEngine!=options.ChineseEngine && dashEngine==FullEngine && ModelStore.Location()==null){
            notice="请先在电脑端键盘设置中下载完整语言模型";return;
        }
        next.ChineseEngine=dashEngine;next.AutoTranslate=dashAutomatic;
        try{next.Save();}catch{notice="无法保存，请检查电脑端";return;}
        if(next.ChineseEngine!=options.ChineseEngine || next.ChineseEngine==CurrentEngine && currentEngine==LightEngine)SelectEngine(next.ChineseEngine);
        options=next;SetLayout(next.Layout);ResetDash();notice="已保存";
    }
    Bitmap PaintDash(Bitmap target=null){
        var bmp=target??new Bitmap(DW,DH);
        dashButtons.Clear();
        using(var g=Graphics.FromImage(bmp)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Ink);
            void Button(int x,int y,int w,int h,string text,Action run,bool on=false,int size=26){
                dashButtons.Add(Tuple.Create(new Rectangle(x,y,w,h),run));
                Pill(g,x+w/2,y+h/2,w,h,14,on?Mint:Slate);
                TextAt(g,text,x+w/2,y+h/2,w-20,size,on?Deep:Ice);
            }
            TextAt(g,"雀语输入法",152,61,250,37,Ice);
            TextAt(g,Options.PreviewBuild?"测试版":"SparrowChat",381,63,208,25,Muted);
            if(Options.PreviewBuild)TextAt(g,"按下左摇杆显示或收起键盘",935,62,432,26,Mint);
            else Button(719,25,432,74,"打开 SteamVR 按键绑定",OpenBindings,true);
            Pill(g,600,118,1100,2,1,Slate);
            TextAt(g,"键盘布局",132,163,172,29,Ice);
            for(int i=0;i<LayoutIds.Length;i++){
                int id=LayoutIds[i];
                Button(224+i*234,134,224,59,LayoutNames[i],()=>dashLayout=id,dashLayout==id);
            }
            TextAt(g,"输入引擎",132,239,172,29,Ice);
            for(int i=0;i<EngineNames.Length;i++){
                int engine=i;
                Button(224+i*234,209,224,59,EngineNames[i],()=>dashEngine=engine,dashEngine==engine,20);
            }
            TextAt(g,dashEngine==CurrentEngine?"使用桌面输入面板，未获焦点或不兼容时自动切换到离线拼音（轻量版）":dashEngine==FullEngine?"增强整句联想，语言模型可在电脑端下载":dashEngine==LightEngine?"内置基础词库，无需下载":"使用 Windows 微软拼音，不可用时自动切换到离线拼音（轻量版）",685,294,922,21,Muted);
            Pill(g,600,321,1100,2,1,Slate);
            TextAt(g,"手柄按键",132,351,172,29,Ice);
            for(int i=0;i<dashMap.Length;i++){
                int n=i,x=44+i%2*564,y=372+i/2*67;
                TextAt(g,PadMap.Buttons[i],x+96,y+30,192,24,Muted);
                if(Options.PreviewBuild && i==5){
                    TextAt(g,"显示 / 收起测试键盘",x+369,y+30,337,24,Mint);
                    continue;
                }
                Button(x+201,y,337,60,PadMap.Names[PadMap.Index(dashMap[i])],()=>{
                    dashMap[n]=PadMap.Id((PadMap.Index(dashMap[n])+1)%PadMap.Names.Length);
                });
            }
            TextAt(g,"自动翻译",132,606,172,29,Ice);
            Button(224,578,314,56,dashAutomatic?"发送时自动翻译 · 开":"发送时自动翻译 · 关",ToggleDashTranslation,dashAutomatic);
            TextAt(g,"目标语言 · "+SessionTarget(options)+"（可在轮盘更改）",843,606,585,21,Muted);
            TextAt(g,notice,364,683,635,23,Mint);
            Button(710,649,206,70,"撤销修改",ResetDash);
            Button(937,649,211,70,"保存",SaveDash,true);
        }
        return bmp;
    }
}
