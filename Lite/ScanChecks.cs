using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Net.Http;
using System.IO;

sealed partial class App {
    [DllImport("PinyinD3D")]static extern int TestMirrorView(IntPtr image,out IntPtr view);
    void VerifyScanControls(){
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
            for(int n=0;n<2;n++){
                if(s.work==null)throw new Exception("Missing OCR stage "+s.status);
                s.work.GetAwaiter().GetResult();
                PollScan(s,http);
            }
            if(s.translation!="你好，世界！" || doc.Text!=draft)throw new Exception("OCR result");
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
            s.vision=true;options.VisionModel="vision-fixture";options.VisionKey="vision-key";options.VisionUrl="https://vision.example.org/v1";s.translation=s.source="";
            s.dirty=false;
            ProcessSelection(s,http);
            if(!s.dirty)throw new Exception("Missing visual translation progress");
            s.work.GetAwaiter().GetResult();PollScan(s,http);
            if(s.work!=null || s.translation!="视觉译文" || s.source!="")throw new Exception("Direct vision");
            PaintScan(s);Log("Vision cropped PNG and single request passed");
            s.vision=false;
            ScanPress(s,new Point(1020,40));
            if(s.source!="" || s.translation!="")throw new Exception("Reselect");
            CloseScan();blockButtons=false;
        }
        options=previous;
        Log("D3D11 mirror fixture, selected area, Windows OCR, text-only translation mock and draft preservation passed");
    }
}
