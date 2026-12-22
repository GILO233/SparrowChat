using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Valve.VR;

sealed partial class App {
    [DllImport("PinyinD3D")]static extern int MirrorDevice(out IntPtr device);
    [DllImport("PinyinD3D")]static extern int FreezeMirror(IntPtr view,out int w,out int h,out IntPtr snapshot);
    [DllImport("PinyinD3D")]static extern int ReadFrozen(IntPtr snapshot,int left,int top,int width,int height,
        int outW,int outH,IntPtr pixels,int stride);
    [DllImport("SparrowOcr",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int Recognize(string lang,IntPtr pixels,int width,int height,StringBuilder text,int capacity);
    static IntPtr AcquireMirror(){
        Marshal.ThrowExceptionForHR(MirrorDevice(out var device));
        IntPtr view=IntPtr.Zero;
        var error=OpenVR.Compositor.GetMirrorTextureD3D11(EVREye.Eye_Right,device,ref view);
        if(error!=0 || view==IntPtr.Zero){
            RecoveryLog.Write("OCR mirror compositor result="+error);
            throw new InvalidOperationException();
        }
        return view;
    }
    static bool rawMirrorDevice;
    static void ReleaseMirror(ScanSession s,bool lost=false){
        var view=s.view;s.view=IntPtr.Zero;
        try{if(view!=IntPtr.Zero)OpenVR.Compositor.ReleaseMirrorTextureD3D11(view);}
        catch(Exception e){RecoveryLog.Write("OCR release hr=0x"+e.HResult.ToString("X8"));}
        finally{if(rawMirrorDevice){rawMirrorDevice=false;Surface.AbandonDevice();RecoveryLog.Write("OCR mirror released without flush lost="+lost);}}
    }
    static uint? CompositorFrame(){
        var info=new Compositor_FrameTiming{m_nSize=(uint)Marshal.SizeOf(typeof(Compositor_FrameTiming))};
        return OpenVR.Compositor.GetFrameTiming(ref info,0)?info.m_nFrameIndex:(uint?)null;
    }
    static bool MirrorReady(uint? first,uint? current,float elapsed){
        if(!first.HasValue || !current.HasValue)return elapsed>=.25f;
        return elapsed>=.10f && unchecked((int)(current.Value-first.Value))>=3;
    }
    sealed class FrozenFrame:IDisposable {
        IntPtr handle;
        public readonly Size Size;
        public FrozenFrame(IntPtr view){
            Marshal.ThrowExceptionForHR(FreezeMirror(view,out int w,out int h,out handle));
            Size=new Size(w,h);
        }
        public void Dispose(){
            if(handle!=IntPtr.Zero){Marshal.Release(handle);handle=IntPtr.Zero;}
        }
        public Bitmap Read(Rectangle r,Size size){
            if(handle==IntPtr.Zero)throw new ObjectDisposedException("FrozenFrame");
            var image=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
            try{
                var bits=image.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.WriteOnly,image.PixelFormat);
                try{Marshal.ThrowExceptionForHR(ReadFrozen(handle,r.X,r.Y,r.Width,r.Height,size.Width,size.Height,bits.Scan0,bits.Stride));}
                finally{image.UnlockBits(bits);}
                return image;
            }catch{image.Dispose();throw;}
        }
    }
    static string[] OcrLanguages(){
        var list=new StringBuilder(4096);
        Marshal.ThrowExceptionForHR(Recognize("",IntPtr.Zero,0,0,list,list.Capacity));
        return list.ToString().Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries);
    }
    static string ReadText(Bitmap selection,string tag){
        float factor=Math.Min(2,4000f/Math.Max(selection.Width,selection.Height));
        using(var scaled=new Bitmap((int)(selection.Width*factor),(int)(selection.Height*factor))){
            using(var g=Graphics.FromImage(scaled)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(selection,new Rectangle(Point.Empty,scaled.Size));
            }
            var text=new StringBuilder(32768);
            var data=scaled.LockBits(new Rectangle(Point.Empty,scaled.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{Marshal.ThrowExceptionForHR(Recognize(tag,data.Scan0,scaled.Width,scaled.Height,text,text.Capacity));}
            finally{scaled.UnlockBits(data);}
            return text.ToString().Trim();
        }
    }

    sealed class ScanSession {
        public Surface page;
        public FrozenFrame frame;
        public Bitmap preview;
        public Rectangle picture,selection;
        public Point anchor;
        public bool detail,vision,dragging,retake,down=true,dirty=true;
        public bool gripReady,moving;
        public Vector3 grabOffset;
        public float grabDepth;
        public bool rayGrab;
        public Vector3? savedCenter;
        public float scrollMax,scrollAt;
        public float captureAt,nextPaint,scroll;
        public CaptureRetry captureRetry;
        public IntPtr view;
        public uint? firstFrame;
        public string status="",source="",translation="";
        public CancellationTokenSource cancel;
        public Task<string> work;
        public Task<string[]> languages;
        public readonly CancellationTokenSource lifetime=new CancellationTokenSource();
    }
    ScanSession scan;
    string[] installedOcr;
    int scanLang,scanTarget=Array.IndexOf(StandardTargets,"简体中文");
    static readonly Rectangle languageButton=new Rectangle(24,14,320,64),
        targetButton=new Rectangle(361,14,320,64),retakeButton=new Rectangle(963,14,218,64),
        hideButton=new Rectangle(728,14,218,64),closeButton=new Rectangle(1198,14,218,64);
    static readonly Rectangle copyOriginal=new Rectangle(24,1110,219,70),copyTranslated=new Rectangle(1197,1110,219,70);
    static void ReadVisionResult(ScanSession s){
        const string marker="<<<SOURCE>>>";
        int at=s.translation.IndexOf(marker,StringComparison.Ordinal);
        if(at<0)return;
        s.source=s.translation.Substring(at+marker.Length).Trim();
        s.translation=s.translation.Substring(0,at).Trim();
    }
    static Rectangle FitFrame(Size image){
        float scale=Math.Min(1392f/image.Width,1010f/image.Height);
        int w=(int)(image.Width*scale),h=(int)(image.Height*scale);
        return new Rectangle(720-w/2,605-h/2,w,h);
    }
    static Rectangle OriginalPixels(Rectangle picture,Size frame,Rectangle region){
        var r=Rectangle.Intersect(picture,region);
        if(r.Width<=0 || r.Height<=0)return Rectangle.Empty;
        return Rectangle.FromLTRB((r.Left-picture.Left)*frame.Width/picture.Width,
            (r.Top-picture.Top)*frame.Height/picture.Height,
            ((r.Right-picture.Left)*frame.Width+picture.Width-1)/picture.Width,
            ((r.Bottom-picture.Top)*frame.Height+picture.Height-1)/picture.Height);
    }
    static int DefaultSource(string[] list,string preferred){
        int i=Array.FindIndex(list,t=>string.Equals(t,preferred,StringComparison.OrdinalIgnoreCase));
        if(i<0)i=Array.FindIndex(list,t=>t.StartsWith("en-",StringComparison.OrdinalIgnoreCase));
        return Math.Max(0,i);
    }
    static int DefaultTarget(string preferred)=>Array.IndexOf(StandardTargets,preferred)>=0?
        Array.IndexOf(StandardTargets,preferred):Array.IndexOf(StandardTargets,"简体中文");
    void StartScan(){
        if(steam==null){Tip("请在 SteamVR 中使用识屏翻译");return;}
        if(scan!=null || activity!=""){Tip("请先结束当前任务");return;}
        if(photoNotice!=null){
            repeat.Stop();ResetStroke();CancelLeft();
            RestoreDetail();
            return;
        }
        var cfg=options.Vision?options.ForVision():options;
        if(string.IsNullOrWhiteSpace(cfg.Key) || string.IsNullOrWhiteSpace(cfg.Chat)){Tip(options.Vision?"请先设置拍照翻译 API 和模型":"请先设置翻译 API 和模型");return;}
        try{cfg.Endpoint(false);}catch{Tip("请检查翻译 API 地址");return;}
        repeat.Stop();ClearCode();ResetStroke();Sync(false);
        scan=new ScanSession{vision=options.Vision};
        var ct=scan.lifetime.Token;
        scan.languages=options.Vision?Task.FromResult(new string[0]):installedOcr==null?Task.Run(OcrLanguages,ct):Task.FromResult(installedOcr);
    }
    static void CancelScanTask(ScanSession s){
        if(s.work==null)return;
        var c=s.cancel;c.Cancel();
        s.work.ContinueWith(t=>{var ignored=t.Exception;c.Dispose();},TaskScheduler.Default);
        s.work=null;s.cancel=null;
    }
    void CloseScan(){
        var s=scan??photoNotice;if(s==null)return;
        DropNotice();photoNotice=null;
        scan=null;s.lifetime.Cancel();s.lifetime.Dispose();CancelScanTask(s);ReleaseMirror(s);
        if(s.languages!=null)s.languages.ContinueWith(t=>{var ignored=t.Exception;},TaskScheduler.Default);
        s.preview?.Dispose();s.frame?.Dispose();s.page?.Dispose();
        s.preview=null;s.frame=null;s.page=null;s.languages=null;
        s.source=s.translation="";installedOcr=null;MemoryEvent("ocr-closed");
        blockButtons=true;held=leftTrigger=false;lastActions=0;grip=0;lastTap=-10;
        redraw=repaint=true;
    }
    void ProcessSelection(ScanSession s,System.Net.Http.HttpClient transport=null){
        var rect=OriginalPixels(s.picture,s.frame.Size,s.selection);
        if(rect.Width<12 || rect.Height<8){s.status="选区太小，请重新框选";s.dirty=true;return;}
        var region=s.frame.Read(rect,rect.Size);
        if(s.vision){
            s.status="正在识别并翻译选区…";s.dirty=true;s.cancel=new CancellationTokenSource();
            var ct=s.cancel.Token;var o=options.ForTarget(StandardTargets[scanTarget]);
            s.work=Task.Run(async ()=>{
                byte[] png;
                using(region){ct.ThrowIfCancellationRequested();png=CloudApi.Picture(region);}
                ct.ThrowIfCancellationRequested();
                return await CloudApi.Run(o,null,null,ct,transport,png:png);
            });
            return;
        }
        var tag=installedOcr[scanLang];
        s.status="Windows 正在识别文字…";s.dirty=true;
        s.cancel=new CancellationTokenSource();var token=s.cancel.Token;
        s.work=Task.Run(()=>{
            string text;
            using(region){token.ThrowIfCancellationRequested();text=ReadText(region,tag);}
            token.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(text))throw new FeatureError("未识别到文字，请检查原文语言或重新截屏");
            if(text.Length>5000)throw new FeatureError("文字过多，请缩小选区");
            return text;
        });
    }
    void PollScan(ScanSession s,System.Net.Http.HttpClient transport=null){
        if(s.work==null || !s.work.IsCompleted)return;
        var finished=s.work;s.work=null;s.cancel.Dispose();s.cancel=null;s.dirty=true;
        try{
            string text=finished.GetAwaiter().GetResult();
            if(!s.vision && s.source==""){
                s.source=text;s.status="正在翻译…";
                var o=options.ForTarget(StandardTargets[scanTarget]);
                s.cancel=new CancellationTokenSource();var token=s.cancel.Token;
                s.work=Task.Run(()=>CloudApi.Run(o,text,null,token,transport,ocr:true),token);
            }else{
                s.translation=(text??"").Trim();
                s.preview?.Dispose();s.preview=null;
                if(s.vision)ReadVisionResult(s);
                if(s.vision && s.translation=="[NO_TEXT]"){s.translation="";throw new FeatureError("未识别到文字，请重新截屏");}
                if(s.translation=="")throw new FeatureError("翻译服务未返回译文");
                wheelDirty=true;s.status="任一摇杆滚动  ·  右握柄移动  ·  返回键退出";
            }
        }catch(Exception ex){
            bool api=s.vision || s.source!="";s.source="";
            s.status=ex is FeatureError?ex.Message:api?CloudApi.Describe(ex):"Windows OCR 识别失败，请检查语言包";
            Log("OCR "+(api?"translation":"recognition")+" error "+ex.GetType().Name+" "+ex.HResult);
        }
    }
    static string LocalName(string tag){
        if(tag.StartsWith("zh-Hans",StringComparison.OrdinalIgnoreCase))return "简体中文";
        if(tag.StartsWith("zh-Hant",StringComparison.OrdinalIgnoreCase))return "繁體中文";
        try{return System.Globalization.CultureInfo.GetCultureInfo(tag).NativeName.Split('(','（')[0].Trim();}
        catch{return tag;}
    }
    void ScanPress(ScanSession s,Point p){
        if(s.detail && hideButton.Contains(p)){MinimizeScan(s);return;}
        if(closeButton.Contains(p)){LeaveScanPage(s);return;}
        if(retakeButton.Contains(p)){
            CancelScanTask(s);s.detail=false;
            s.preview?.Dispose();s.frame?.Dispose();s.preview=null;s.frame=null;
            s.savedCenter=s.page.Center;s.moving=s.gripReady=false;
            s.page.Dispose();s.page=null;
            s.languages=Task.FromResult(s.vision?new string[0]:installedOcr);s.retake=true;
            s.captureRetry=default;
            s.selection=Rectangle.Empty;s.status=s.source=s.translation="";s.scroll=0;
            s.dirty=true;s.down=true;return;
        }
        if(s.translation!="" && (copyTranslated.Contains(p) || s.source!="" && copyOriginal.Contains(p))){
            s.status=copyTranslated.Contains(p)?CopyText(s.translation,"译文"):CopyText(s.source,"原文");
            s.dirty=true;return;
        }
        if(s.detail || s.work!=null || s.vision && languageButton.Contains(p))return;
        if(s.translation!=""){
            if(!languageButton.Contains(p) && !targetButton.Contains(p))return;
            s.source=s.translation="";s.selection=Rectangle.Empty;s.scroll=0;
        }
        if(languageButton.Contains(p))scanLang=(scanLang+1)%installedOcr.Length;
        else if(targetButton.Contains(p))scanTarget=(scanTarget+1)%StandardTargets.Length;
        else if(s.picture.Contains(p)){s.anchor=p;s.dragging=true;s.selection=Rectangle.Empty;}
        s.status="";s.dirty=true;
    }
    void PaintScan(ScanSession s){
        using(var g=s.page.Paint()){
            g.Clear(s.detail?Color.Transparent:Ink);
            if(s.detail){
                Pill(g,720,600,1440,1200,42,Ink);
                Pill(g,720,598,1392,996,28,Color.FromArgb(23,40,61));
            }
            void Button(Rectangle r,string label){
                bool accent=s.detail && r==hideButton;
                Pill(g,r.X+r.Width/2,r.Y+r.Height/2,r.Width,r.Height,18,accent?Teal:Slate);
                TextAt(g,label,r.X+r.Width/2,r.Y+r.Height/2,r.Width-16,28,accent?Ink:Ice);
            }
            if(s.detail){
                TextAt(g,"拍照翻译",129,46,190,35,Ice);
                TextAt(g,StandardTargets[scanTarget],345,46,220,27,Teal);
                Button(hideButton,"隐藏");
            }
            else{
                Button(languageButton,s.vision?"AI 自动识别":"原文  "+LocalName(installedOcr[scanLang]));
                Button(targetButton,"译文  "+StandardTargets[scanTarget]);
            }
            Button(retakeButton,"重新截屏");Button(closeButton,"退出");
            if(s.detail && s.translation==""){
                TextAt(g,s.work==null?"翻译未完成":"正在处理选区",720,585,1240,38,Ice);
            }else if(s.translation==""){
                if(s.preview==null){
                    s.preview=s.frame.Read(new Rectangle(Point.Empty,s.frame.Size),s.picture.Size);
                    MemoryEvent("ocr-preview");
                }
                g.DrawImageUnscaled(s.preview,s.picture.Location);
                if(s.selection.Width>0 && s.selection.Height>0){
                    var state=g.Save();g.ExcludeClip(s.selection);
                    using(var tint=new SolidBrush(Color.FromArgb(130,5,14,28)))g.FillRectangle(tint,s.picture);
                    g.Restore(state);
                    using(var outline=new Pen(Mint,4))g.DrawRectangle(outline,s.selection);
                }
            }else{
                using(var font=new Font("Microsoft YaHei UI",36,GraphicsUnit.Pixel))
                using(var small=new Font("Microsoft YaHei UI",28,GraphicsUnit.Pixel))
                using(var main=new SolidBrush(Ice))using(var sub=new SolidBrush(Muted)){
                    float h=g.MeasureString(s.translation,font,1280).Height;
                    float sh=g.MeasureString(s.source,small,1280).Height;
                    s.scrollMax=Math.Max(0,h+sh+(s.source==""?135:245)-990);
                    s.scroll=Math.Min(Math.Max(0,s.scroll),s.scrollMax);
                    g.SetClip(new Rectangle(40,106,1360,1000));
                    float y=141-s.scroll;
                    TextAt(g,"译文",120,y+20,100,27,Mint);
                    g.DrawString(s.translation,font,main,new RectangleF(80,y+56,1280,h+15));
                    y+=h+110;
                    if(s.source!=""){
                        Pill(g,720,y-21,1280,2,1,Slate);
                        TextAt(g,"原文",120,y+20,100,27,Muted);
                    }
                    g.DrawString(s.source,small,sub,new RectangleF(80,y+56,1280,sh+15));
                    g.ResetClip();
                    if(s.scrollMax>0){
                        float thumb=Math.Max(56,925*990/(990+s.scrollMax));
                        Pill(g,1388,135+thumb/2+(925-thumb)*s.scroll/s.scrollMax,7,thumb,3,Teal);
                    }
                }
            }
            if(s.translation!=""){
                if(s.source!="")Button(copyOriginal,"复制原文");
                Button(copyTranslated,"复制译文");
            }
            TextAt(g,s.status==""?"右扳机框选  ·  右握柄移动面板":s.status,720,1153,s.translation!=""?920:1380,29,Mint);
        }
        s.dirty=false;s.nextPaint=Time+.033f;
    }
    static bool MoveScanPage(ScanSession s,bool valid,bool grip,bool inside,Vector2 pixel,Vector3 position,Vector3 origin,Vector3 direction){
        float len=direction.LengthSquared();
        if(!valid || !(len>.0001f && len<4)){s.moving=s.gripReady=false;return false;}
        var ray=direction/(float)Math.Sqrt(len);
        if(!grip){s.moving=false;s.gripReady=true;return false;}
        if(!s.moving){
            bool start=s.gripReady && inside && !s.dragging;
            s.gripReady=false;
            if(!start)return false;
            s.moving=true;
            // Keeping a physical hand-to-center offset alone ignored wrist
            // rotation, though the targeting ray noticeably moved.
            s.rayGrab=s.page.Depth(origin)>.08f;
            s.grabDepth=s.rayGrab?Math.Max(0,Vector3.Dot(s.page.World(pixel)-origin,ray)):0;
            s.grabOffset=s.page.Center-(s.rayGrab?origin+ray*s.grabDepth:position);
        }
        // Translation only: preserve the panel's orientation/width while
        // keeping the captured point under the right controller's aim.
        s.page.Center=(s.rayGrab?origin+ray*s.grabDepth:position)+s.grabOffset;
        return true;
    }
    static void ScrollScanResult(ScanSession s,float left,float right,float now){
        float dt=s.scrollAt<=0?0:Math.Max(0,Math.Min(.05f,now-s.scrollAt));
        s.scrollAt=now;
        float axis=Math.Abs(right)>Math.Abs(left)?right:left;
        if(s.translation=="" || Math.Abs(axis)<=.25f)return;
        float next=Math.Max(0,Math.Min(s.scrollMax,s.scroll-axis*1050*dt));
        if(next!=s.scroll){s.scroll=next;s.dirty=true;}
    }
    void ScanFrame(){
        var s=scan;var r=steam.Right;var l=steam.Left;
        // Exit even before the mirror advances or the language query completes.
        int keys=(r.Primary?1:0)|(r.Secondary?2:0)|(r.Click?4:0)|
            (l.Valid?((l.Primary?8:0)|(l.Secondary?16:0)|(l.Click?32:0)):0);
        if(Has(PadMap.Actions(options.Buttons,keys),PadMap.Back)){LeaveScanPage(s);return;}
        if(s.detail && s.page==null){
            foreach(var surface in surfaces)surface.Draw(false);
            s.page=new Surface("Scan",1440,1200);s.page.Connect(2);
            s.page.Place(s.savedCenter??(steam.Eye+steam.Forward*.96f),steam.Eye,1.12f);
        }
        if(!s.detail && s.frame==null){
            if(s.view==IntPtr.Zero){
                foreach(var surface in surfaces)surface.Draw(false);
                // Subscribe before waiting: the first texture may still hold the previous session.
                try{s.view=AcquireMirror();s.firstFrame=CompositorFrame();s.captureAt=Time;}
                catch{ReleaseMirror(s);throw;}
                return;
            }
            float elapsed=Time-s.captureAt;
            var current=CompositorFrame();
            if(!MirrorReady(s.firstFrame,current,elapsed)){
                if(elapsed>1.5f){Log("OCR mirror frame did not advance");CloseScan();Tip("SteamVR 画面未更新，请重试");}
                return;
            }
            try{s.frame=new FrozenFrame(s.view);}
            finally{ReleaseMirror(s);}
            Log("OCR mirror frames "+s.firstFrame+" -> "+current+" waitMs="+(int)(elapsed*1000));
            s.picture=FitFrame(s.frame.Size);
        }
        if(s.page==null){
            if(!s.languages.IsCompleted){
                if(Time-s.captureAt>5){CloseScan();Tip("Windows OCR 启动超时");}
                return;
            }
            if(s.languages.IsFaulted || !s.vision && s.languages.Result.Length==0){
                var ignored=s.languages.Exception;CloseScan();Tip("请安装 Windows OCR 语言包");return;
            }
            if(!s.retake){
                scanLang=DefaultSource(s.languages.Result,options.ScanLanguage);
                scanTarget=DefaultTarget(options.ScanTarget);
            }
            if(!s.vision)installedOcr=s.languages.Result;
            s.languages=null;
            s.page=new Surface("Scan",1440,1200);s.page.Connect(2);
            s.page.Place(s.savedCenter??(steam.Eye+steam.Forward*.96f),steam.Eye,1.42f);
        }
        if(steam.Refreshing){s.gripReady=s.moving=false;s.scrollAt=0;s.down=true;return;}
        leftTrigger=l.Valid && l.Trigger>(leftTrigger?.35f:.65f);
        var hit=s.page.Hit(r.Origin,r.Direction);
        var p=new Point((int)hit.X,(int)hit.Y);
        bool inside=r.Valid && new Rectangle(Point.Empty,s.page.Canvas).Contains(p);
        bool down=r.Trigger>(s.down?.35f:.65f);
        if(MoveScanPage(s,r.Valid,r.Grip,inside,hit,r.Position,r.Origin,r.Direction)){
            // A clean page needs only a compositor transform. Submit that
            // before optional OCR/scroll repaint can block on GPU work.
            s.page.MoveSubmittedOverlay();
            hit=s.page.Hit(r.Origin,r.Direction);
            p=new Point((int)hit.X,(int)hit.Y);
            inside=hit!=Surface.Miss && new Rectangle(Point.Empty,s.page.Canvas).Contains(p);
            s.down=true; // Require a released trigger before accepting another press.
        }
        if(!r.Valid || !r.Bound || hit==Surface.Miss){
            if(s.dragging){s.selection=Rectangle.Empty;s.dirty=true;}
            s.dragging=false;down=true;
        }
        if(down && !s.down && !s.moving && inside)ScanPress(s,p);
        if(scan!=s || s.page==null)return;
        if(s.dragging){
            var a=s.anchor;
            var box=Rectangle.Intersect(s.picture,Rectangle.FromLTRB(Math.Min(a.X,p.X),Math.Min(a.Y,p.Y),Math.Max(a.X,p.X),Math.Max(a.Y,p.Y)));
            if(box!=s.selection){s.selection=box;s.dirty=true;}
            if(!down){
                s.dragging=false;ProcessSelection(s);
                if(s.work!=null){MinimizeScan(s);return;}
            }
        }
        s.down=down || s.moving;
        PollScan(s);
        ScrollScanResult(s,!s.moving && l.Valid?l.Stick.Y:0,!s.moving && r.Valid?r.Stick.Y:0,Time);
        if(s.dirty && Time>=s.nextPaint)PaintScan(s);
        s.page.Draw(true);
        if(inside)dot.AlignCursor(s.page,hit);
        DrawPointer(s.page,inside);
    }
}

