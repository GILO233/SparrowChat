using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Net.Http;
using System.IO;

sealed partial class App {
    [DllImport("PinyinD3D")]static extern int TestMirrorView(IntPtr image,out IntPtr view);
    void VerifyScanControls(){
        var saved=doc;bool pending=waiting;
        try{
            doc=new Composition();waiting=false;
            doc.Literal("保留草稿");
            choosingPhrases=true;
            if(!BackAction() || Submenu)throw new Exception("Back should dismiss submenu");
            var dismissed=photoNotice=new ScanSession{detail=true,source="source",translation="译文"};
            if(!BackAction() || photoNotice!=null || scan!=null || HasTranslation || dismissed.translation!="" || dismissed.source!="")
                throw new Exception("Cancel should clear the photo result");
            if(BackAction() || doc.Text!="保留草稿")throw new Exception("Back at home should allow closing");
            var pendingText=new TaskCompletionSource<string>();
            var jobCancel=new System.Threading.CancellationTokenSource();
            var token=jobCancel.Token;
            photoNotice=new ScanSession{detail=true,cancel=jobCancel,work=pendingText.Task};
            if(!BackAction() || !token.IsCancellationRequested)throw new Exception("Notice job still running");
            pendingText.SetResult("late result");
            if(photoNotice!=null || scan!=null)throw new Exception("Late result after dismissal");
            waiting=true;
            if(!BackAction())throw new Exception("Back while awaiting candidates");
        }finally{doc=saved;waiting=pending;CloseScan();blockButtons=false;}
        using(var surface=new Surface("NoticeCheck",458,215,2))
        using(var g=surface.Paint()){
            string fiveRows="一\n二\n三\n四\n五";
            if(new NoticePages(g,fiveRows).Count!=1)throw new Exception("Five lines should fit");
            string msg=fiveRows+"\n"+fiveRows+"\n末页";
            var pages=new NoticePages(g,msg);
            if(pages.Count!=3 || pages.Page(0)+pages.Page(1)+pages.Page(2)!=msg)
                throw new Exception("Lost text during paging");
            var zero=System.Numerics.Vector2.Zero;
            var up=System.Numerics.Vector2.UnitY;
            pages.Stick(zero,true,0);pages.NeedsPaint(0,true);
            pages.Stick(-up,false,.1f);pages.NeedsPaint(.2f,false);
            pages.Stick(-up,true,.3f);
            if(pages.Index!=0)throw new Exception("Radial leaked into paging");
            pages.Stick(zero,true,.4f);pages.Stick(-up,true,.5f);
            pages.Stick(-up,true,.98f);
            if(pages.Index!=1 || !pages.NeedsPaint(.6f,false))throw new Exception("Paging debounce");
            pages.Paint(g,.6f);pages.NeedsPaint(.7f,false);
            if(pages.NeedsPaint(.9f,false))throw new Exception("Idle page repainted");
            pages.Stick(-up,true,1.01f);pages.Stick(-up,true,1.6f);
            if(pages.Index!=2)throw new Exception("Last page");
            pages.Stick(zero,true,2);pages.Stick(up,true,2.1f);
            if(pages.Index!=1)throw new Exception("Previous page");
            string mixed=new string('汉',90)+new string('a',137)+"\r\nこんにちは🌏";
            var wrapped=new NoticePages(g,mixed);
            string joined="";
            for(int i=0;i<wrapped.Count;i++)joined+=wrapped.Page(i);
            if(wrapped.Count<2 || joined!=mixed)throw new Exception("Mixed page split");
            Log("Five lines, page boundaries, idle paint, radial priority and stick repeat passed");
        }
        using(var bitmap=new Bitmap(458,215))
        using(var g=Graphics.FromImage(bitmap)){
            PaintNotice(g,229,0,"一\n二\n三\n四\n五\n六",false);
            using(var five=new Bitmap(458,215))
            using(var fg=Graphics.FromImage(five)){
                PaintNotice(fg,229,0,"一\n二\n三\n四\n五",false);
                int bottom=0,other=0;
                for(int y=0;y<215;y++){
                    if(bitmap.GetPixel(229,y).A>0)bottom=y;
                    if(five.GetPixel(229,y).A>0)other=y;
                }
                if(bottom!=other || bottom<170 || bottom>=214)throw new Exception("Notice height "+bottom+" vs "+other);
            }
        }
        if(ShouldCloseDesktopSettings(true,true,true) || ShouldCloseDesktopSettings(false,true,false) ||
            !ShouldCloseDesktopSettings(false,true,true))throw new Exception("Desktop settings wake edge");
        using(var dialog=new System.Windows.Forms.Form{ShowInTaskbar=false,Opacity=0}){
            desktopSettings=dialog;
            dialog.Shown+=(sender,args)=>CloseDesktopSettingsOnWake(false,true);
            using(var timeout=new System.Windows.Forms.Timer{Interval=1500}){
                bool expired=false;
                timeout.Tick+=(sender,args)=>{expired=true;dialog.Close();};
                timeout.Start();
                try{dialog.ShowDialog();}finally{desktopSettings=null;}
                if(expired || settingsClosePending || settingsCloseQueued)
                    throw new Exception("Settings modal did not close on VR wake");
            }
        }
        using(var p=new Surface("TestScanControls",1440,1200)){
            var s=new ScanSession{page=p,translation="fixture",scrollMax=100};
            var zero=System.Numerics.Vector3.Zero;var step=System.Numerics.Vector3.UnitX;
            var forward=-System.Numerics.Vector3.UnitZ;
            p.Place(forward,zero,1.42f);
            var hit=p.Hit(zero,forward);
            var recordedCenter=p.Center;var recordedRight=p.Right;
            p.Dirty=false;
            if(MoveScanPage(s,true,true,true,hit,zero,zero,forward) ||
               MoveScanPage(s,true,false,true,hit,zero,zero,forward) ||
               !MoveScanPage(s,true,true,true,hit,zero,zero,forward) || p.Center!=recordedCenter)
                throw new Exception("OCR must arm on grip release without grab jump");
            var wristRay=System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(.4f,0,-1));
            if(!MoveScanPage(s,true,true,false,hit,zero,zero,wristRay) ||
               System.Numerics.Vector3.Distance(p.Center,wristRay)>.001f || p.Right!=recordedRight ||
               System.Numerics.Vector2.Distance(p.Hit(zero,wristRay),hit)>.01f || p.Dirty)
                throw new Exception("OCR follow wrist at identical hand position without texture repaints");
            if(!MoveScanPage(s,true,true,false,hit,step,step,wristRay) ||
               System.Numerics.Vector3.Distance(p.Center,step+wristRay)>.001f ||
               MoveScanPage(s,false,true,false,hit,zero,zero,forward) ||
               MoveScanPage(s,true,true,true,hit,zero,zero,forward))
                throw new Exception("OCR follows translation and rearms after tracking loss");
            p.Place(forward,zero,1.42f);
            var near=forward*.98f;
            hit=p.Hit(near,forward);
            MoveScanPage(s,true,false,true,hit,near,near,forward);
            if(!MoveScanPage(s,true,true,true,hit,near,near,forward) || s.rayGrab ||
               !MoveScanPage(s,true,true,false,hit,near+step,near+step,wristRay) ||
               System.Numerics.Vector3.Distance(p.Center,forward+step)>.001f)
                throw new Exception("OCR near-touch move uses physical hand");
            ScrollScanResult(s,0,0,1);ScrollScanResult(s,-1,0,1.04f);
            float afterLeft=s.scroll;
            ScrollScanResult(s,0,-1,1.08f);
            if(afterLeft<=0 || s.scroll<=afterLeft || s.scroll>=100)throw new Exception("OCR joystick parity");
            ScrollScanResult(s,-1,-1,1.13f);
            s.dirty=false;
            ScrollScanResult(s,0,-1,1.18f);
            if(s.scroll!=100 || s.dirty)throw new Exception("OCR scroll clamp and idle");
            s.lifetime.Dispose();
        }
        Log("Desktop settings wake edge, OCR grip and dual-stick scrolling passed (offline)");
    }
    void VerifyScan(){
        VerifyScanControls();
        if(MirrorReady(100,100,.5f) || MirrorReady(100,102,.3f) || MirrorReady(100,106,.02f) ||
           !MirrorReady(100,106,.15f) || !MirrorReady(uint.MaxValue,2,.2f) ||
           MirrorReady(null,null,.1f) || !MirrorReady(null,null,.26f))throw new Exception("Mirror warm-up");
        Log("Mirror warm-up, stalled frames and frame counter wrap passed");
        var tags=Task.Run(OcrLanguages).GetAwaiter().GetResult();
        Log("OCR languages: "+string.Join(",",tags));
        int en=Array.FindIndex(tags,x=>x.StartsWith("en-",StringComparison.OrdinalIgnoreCase));
        if(en<0){Log("English OCR fixture skipped: language unavailable");return;}
        var previous=options;string draft=doc.Text;
        options=new Options{Key="mock"};
        installedOcr=tags;scanLang=en;
        using(var http=new HttpClient(new MockApi()))
        using(var texture=new Surface("MockMirror",1280,960)){
            using(var g=texture.Paint())
            using(var font=new Font("Arial",62,FontStyle.Bold,GraphicsUnit.Pixel)){
                g.Clear(Color.FromArgb(20,37,60));
                g.DrawString("OUTSIDE",font,Brushes.Orange,170,130);
                g.DrawString("HELLO WORLD",font,Brushes.White,170,390);
            }
            texture.Upload(true);
            var pending=scan=new ScanSession{languages=Task.FromResult(tags)};
            var lifetime=pending.lifetime.Token;
            LeaveScanPage(pending);
            if(scan!=null || pending.languages!=null || !lifetime.IsCancellationRequested)
                throw new Exception("Exit before OCR ready");
            var early=scan=new ScanSession{page=new Surface("TestEarlyExit",1440,1200)};
            Marshal.ThrowExceptionForHR(TestMirrorView(texture.TextureId,out var earlyView));
            try{early.frame=new FrozenFrame(earlyView);}finally{Marshal.Release(earlyView);}
            early.picture=FitFrame(early.frame.Size);
            installedOcr=tags;PaintScan(early);
            var frozen=early.frame;var earlyPage=early.page;
            if(early.preview==null || !early.selection.IsEmpty)throw new Exception("Unselected preview missing");
            LeaveScanPage(early);CloseScan();
            if(scan!=null || early.preview!=null || early.page!=null || early.frame!=null ||
                earlyPage.BitmapBytes!=0 || earlyPage.TextureBytes!=0 || early.view!=IntPtr.Zero)
                throw new Exception("Unselected capture retained");
            try{using(var stale=frozen.Read(new Rectangle(0,0,1,1),new Size(1,1)))throw new Exception("Frozen frame alive");}
            catch(ObjectDisposedException){}
            Log("Exit before selection released OCR task, page, preview and frozen texture");
            installedOcr=tags;
            var s=scan=new ScanSession{page=new Surface("TestScan",1440,1200)};
            Marshal.ThrowExceptionForHR(TestMirrorView(texture.TextureId,out var view));
            try{s.frame=new FrozenFrame(view);}finally{Marshal.Release(view);}
            using(var changed=texture.Paint())changed.Clear(Color.Red);
            texture.Upload(true);
            using(var pixel=s.frame.Read(new Rectangle(0,0,1,1),new Size(1,1)))
            if(pixel.GetPixel(0,0).ToArgb()!=Color.FromArgb(20,37,60).ToArgb())throw new Exception("Mirror channel order");
            s.picture=FitFrame(s.frame.Size);
            if(OriginalPixels(s.picture,s.frame.Size,s.picture)!=new Rectangle(Point.Empty,s.frame.Size))
                throw new Exception("Mirror crop mapping");
            s.selection=new Rectangle(s.picture.X+120,s.picture.Y+380,780,154);
            PaintScan(s);SnapshotImage(s.page.Image,"scan-selection.png");
            ProcessSelection(s);
            MinimizeScan(s);
            if(scan!=null || photoNotice!=s || s.frame!=null || s.page!=null || s.preview!=null || s.work==null)
                throw new Exception("OCR must leave capture immediately");
            noticePanel=new Surface("TestNotice",458,215,2);
            using(var ng=noticePanel.Paint())ng.Clear(Color.Blue);
            var oldPanel=noticePanel;
            StopFeatures();
            if(noticePanel!=null || oldPanel.BitmapBytes!=0 || photoNotice!=s || s.work==null)
                throw new Exception("Park during recognition");
            for(int n=0;n<2;n++){
                ParkScan();
                if(s.work==null)throw new Exception("Missing OCR stage "+s.status);
                s.work.GetAwaiter().GetResult();
                PollScan(s,http);
            }
            ParkScan();
            if(photoNotice!=s || s.translation!="你好，世界！" || doc.Text!=draft)throw new Exception("OCR result");
            RestoreDetail();s.page=new Surface("TestScan",1440,1200);
            PaintScan(s);SnapshotImage(s.page.Image,"scan-result.png");
            var realClipboard=writeClipboard;
            string copied=null;
            writeClipboard=value=>copied=value;
            try{
                ScanPress(s,new Point(100,1140));
                if(copied!=s.source || string.IsNullOrEmpty(copied))throw new Exception("OCR copy original");
                ScanPress(s,new Point(1300,1140));
                if(copied!=s.translation || doc.Text!=draft)throw new Exception("OCR copy translation");
                var result=new ScanSession{vision=true,translation="你好，世界！\n<<<SOURCE>>>\nHELLO WORLD"};
                ReadVisionResult(result);
                ScanPress(result,new Point(100,1140));
                if(copied!="HELLO WORLD")throw new Exception("Vision copy original");
                ScanPress(result,new Point(1300,1140));
                if(copied!="你好，世界！")throw new Exception("Vision copy translation");
                Log("OCR and vision copy buttons passed");
            }finally{writeClipboard=realClipboard;}
            ScanPress(s,new Point(1020,40));
            if(s.detail || s.page!=null || s.translation!="" || !s.retake)throw new Exception("Fresh capture");
            using(var restored=texture.Paint()){
                restored.Clear(Color.Black);
                restored.DrawString("HELLO WORLD",Font,Brushes.White,170,390);
            }
            texture.Upload(true);
            Marshal.ThrowExceptionForHR(TestMirrorView(texture.TextureId,out view));
            try{s.frame=new FrozenFrame(view);}finally{Marshal.Release(view);}
            s.picture=FitFrame(s.frame.Size);
            s.selection=new Rectangle(s.picture.X+120,s.picture.Y+380,780,154);
            s.page=new Surface("TestScan",1440,1200);
            s.vision=true;options.VisionModel="vision-fixture";options.VisionKey="vision-key";options.VisionUrl="https://vision.example.org/v1";s.translation=s.source="";
            s.dirty=false;
            ProcessSelection(s,http);
            if(!s.dirty)throw new Exception("Missing visual translation progress");
            MinimizeScan(s);
            if(s.frame!=null || s.page!=null || s.work==null)throw new Exception("Vision retained frame");
            RestoreDetail();s.page=new Surface("TestScan",1440,1200);PaintScan(s);
            s.work.GetAwaiter().GetResult();PollScan(s,http);
            if(s.work!=null || s.translation!="视觉译文" || s.source!="")throw new Exception("Direct vision");
            PaintScan(s);Log("Vision cropped PNG and single request passed");
            s.vision=false;
            ScanPress(s,new Point(810,40));
            if(!HasTranslation || s.captureCenter.HasValue)throw new Exception("Hide must keep notice");
            if(scan!=null || photoNotice!=s || s.frame!=null || s.preview!=null || s.page!=null)throw new Exception("Retained capture");
            RestoreDetail();s.page=new Surface("TestScan",1440,1200);PaintScan(s);
            if(!s.detail || s.translation!="视觉译文")throw new Exception("Missing full result");
            s.page.Center=new System.Numerics.Vector3(2,3,4);
            ParkScan();
            if(!HasTranslation || s.translation!="视觉译文" || s.captureCenter.HasValue)throw new Exception("Parked result position");
            Log("Park OCR and translation without retaining the page position passed");
            RestoreDetail();ScanPress(s,new Point(1290,40));
            if(scan!=null || photoNotice!=null || doc.Text!=draft)throw new Exception("Close photoNotice");
            blockButtons=false;
        }
        options=previous;
        Log("D3D11 mirror fixture, selected area, Windows OCR, text-only translation mock and draft preservation passed");
    }
}
