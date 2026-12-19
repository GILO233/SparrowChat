using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Valve.VR;

static class Tracking {
    public static Vector3 Point(this HmdMatrix34_t m)=>new Vector3(m.m3,m.m7,m.m11);
    public static Vector3 Forward(this HmdMatrix34_t m)=>new Vector3(-m.m2,-m.m6,-m.m10);
    public static Vector3 Unit(Vector3 v)=>v.LengthSquared()<.000001f?Vector3.UnitZ:Vector3.Normalize(v);
}
sealed partial class Surface : IDisposable {
    Bitmap bitmap;
    IntPtr gpuCanvas,gpuPainter;
    static bool deviceAlive;
    internal static bool Shared;
    internal bool SharedHandlePresent=>handles.TryGetValue(image,out var h) && h!=IntPtr.Zero;
    internal static string Transport=>Shared?"DXGISharedHandle":"DirectX";
    internal bool Submitted=>shown && !Dirty && submittedImage!=IntPtr.Zero;
    readonly System.Collections.Generic.Dictionary<IntPtr,IntPtr> handles=new System.Collections.Generic.Dictionary<IntPtr,IntPtr>();
    [DllImport("PinyinD3D")]static extern int CreateSharedImage(int w,int h,out IntPtr image,out IntPtr handle);
    internal static string Stage;
    internal static void CheckGraphics(int hr){
        if(hr<0)throw new GraphicsFailure(hr);
    }
    bool GpuEligible=>handle!=0 && flightLayer!=GpuLayer.Settings && flightLayer!=GpuLayer.None;
    // CPU painting and the OpenVR transport are independent choices.
    internal static readonly bool CpuPaint=true;
    internal bool GpuPlane=>!CpuPaint && deviceAlive && GpuEligible;
    internal bool GpuReady=>gpuCanvas!=IntPtr.Zero;
    internal PlanePaint VisualPaint(bool clear=true){
        if(!GpuPlane)return new PlanePaint(Paint(clear),true);
        if(gpuCanvas==IntPtr.Zero){
            PlanePaint.Check(CreateImage(Canvas.Width*Density,Canvas.Height*Density,out gpuCanvas));
            try{PlanePaint.Check(PlanePaint.GpuOpen(gpuCanvas,out gpuPainter));}
            catch{ReleaseGpu();throw;}
        }
        Dirty=true;
        return new PlanePaint(gpuPainter,Density,clear,flightLayer);
    }
    internal void SnapshotFrom(Surface source){
        if(GpuPlane && source.gpuCanvas!=IntPtr.Zero){
            using(var g=VisualPaint())g.Snapshot(source.gpuCanvas,Canvas.Width,Canvas.Height);
        }else if(!GpuPlane){
            using(var g=Paint())g.DrawImage(source.Image,new Rectangle(Point.Empty,Canvas));
        }
    }
    void ReleaseGpu(){
        if(gpuPainter!=IntPtr.Zero){PlanePaint.GpuClose(gpuPainter);gpuPainter=IntPtr.Zero;}
        if(gpuCanvas!=IntPtr.Zero){ReleaseImage(gpuCanvas);gpuCanvas=IntPtr.Zero;}
    }
    [DllImport("PinyinD3D")]static extern int GpuRead(IntPtr src,IntPtr dst,int stride);
    public Bitmap Image {
        get {
            if(bitmap==null)bitmap=new Bitmap(Canvas.Width*Density,Canvas.Height*Density,PixelFormat.Format32bppArgb);
            // Readback is only for the optional desktop mirror, never for VR submission.
            if(gpuCanvas!=IntPtr.Zero){
                var b=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                try{PlanePaint.Check(GpuRead(gpuCanvas,b.Scan0,b.Stride));}
                finally{bitmap.UnlockBits(b);}
            }
            return bitmap;
        }
    }
    internal bool Allocated=>GpuPlane?gpuCanvas!=IntPtr.Zero:bitmap!=null;
    internal void ReleaseBitmap(){ReleaseGpu();bitmap?.Dispose();bitmap=null;Dirty=true;}
    public readonly Size Canvas;
    public readonly int Density;
    public Rectangle Pixels=>new Rectangle(0,0,Canvas.Width*Density,Canvas.Height*Density);
    internal long BitmapBytes=>bitmap==null?0:(long)bitmap.Width*bitmap.Height*4;
    internal long TextureBytes=>image==IntPtr.Zero?0:(long)Pixels.Width*Pixels.Height*4;
    public float Opacity=1;
    float lastOpacity=-1;
    public readonly string Name;
    readonly GpuLayer flightLayer;
    public static bool Recording;
    public static long UploadTicks,CopyTicks,SteamTicks,PeakTicks;
    public static int UploadCount;
    public int Submissions;
    public Rectangle Region=>new Rectangle(Point.Empty,Canvas);
    Rectangle submitted;
    public Vector3 RegionCenter(Rectangle rect)=>World(new Vector2(rect.X+rect.Width*.5f,rect.Y+rect.Height*.5f));
    public bool Dirty=true;
    public Vector3 Center,Right,Up,Normal;
    public float Width;
    ulong handle;
    bool shown;
    public Surface(string name,int w,int h,int density=1){
        Name=name;flightLayer=GpuLayerMap.Of(name);Canvas=new Size(w,h);Density=density;
    }
    public Graphics Paint(bool clear=true){
        var g=Graphics.FromImage(Image);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        if(clear)g.Clear(Color.Transparent);
        g.ScaleTransform(Density,Density);
        Dirty=true;
        return g;
    }
    public void Place(Vector3 pos,Vector3 eye,float w){
        Center=pos;Width=w;
        Normal=Tracking.Unit(eye-pos);
        Right=Tracking.Unit(Vector3.Cross(Vector3.UnitY,Normal));
        Up=Vector3.Cross(Normal,Right);
    }
    public Vector2 Pixel(Vector3 point){
        var v=(point-Center)*(Canvas.Width/Width);
        return new Vector2(Canvas.Width/2+Vector3.Dot(v,Right),Canvas.Height/2-Vector3.Dot(v,Up));
    }
    public Vector3 World(Vector2 pixel)=>Center+(Right*(pixel.X-Canvas.Width/2)-Up*(pixel.Y-Canvas.Height/2))*(Width/Canvas.Width);
    public static readonly Vector2 Miss=new Vector2(-10000);
    public const float BehindLimit=.12f;
    public float Depth(Vector3 point)=>Vector3.Dot(point-Center,Normal);
    public Vector2 Hit(Vector3 origin,Vector3 direction){
        float d=Depth(origin);
        if(d < -BehindLimit)return Miss;
        // Project directly after crossing the plane. Never cast a backwards ray.
        if(d<=0)return Pixel(origin);
        float cos=Vector3.Dot(direction,Normal);
        if(cos>-.01f)return Miss;
        return Pixel(origin-direction*(d/cos));
    }
    public void AlignCursor(Surface target,Vector2 pixel){
        Right=target.Right;Up=target.Up;Normal=target.Normal;
        Center=target.World(pixel)+Normal*.002f;Width=.012f;
    }
    static void Check(EVROverlayError e){if(e!=0)throw new Exception("Overlay "+e);}
    // The dashboard owns its transform and overlay lifetime.
    public bool SubmitDashboard(ulong target){
        handle=target;
        return Upload();
    }
    public void DetachDashboard(){handle=0;Dispose();}
    public void Connect(uint order){
        Check(OpenVR.Overlay.CreateOverlay("local.vrpinyin.lite."+Name,Name,ref handle));
        Check(OpenVR.Overlay.SetOverlaySortOrder(handle,order));
        if(GpuEligible)Check(OpenVR.Overlay.SetOverlayFlag(handle,VROverlayFlags.IsPremultiplied,!CpuPaint));
        Dirty=true;
    }
    [DllImport("PinyinD3D")]static extern int BeginDevice(int adapter);
    [DllImport("PinyinD3D")]static extern int CreateImage(int w,int h,out IntPtr image);
    [DllImport("PinyinD3D")]static extern int UpdateImage(IntPtr image,IntPtr pixels,int stride);
    [DllImport("PinyinD3D")]static extern int ReleaseImage(IntPtr image);
    [DllImport("PinyinD3D")]static extern int EndDevice();
    internal static void Timing(string name,long started){
        if(!Recording || started==0)return;
        App.Log(name+" ms="+((Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency).ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
    }
    public static void Begin(int adapter){
        long start=Recording?Stopwatch.GetTimestamp():0;
        Stage="BeginDevice";RecoveryLog.Enter(Stage);
        try{CheckGraphics(BeginDevice(adapter));}finally{RecoveryLog.Leave();}
        deviceAlive=true;Timing("D3D create",start);
    }
    public static void End(){
        long start=Recording?Stopwatch.GetTimestamp():0;
        EndDevice();
        deviceAlive=false;Timing("D3D destroy",start);
    }
    internal bool HasTexture=>gpuCanvas!=IntPtr.Zero || image!=IntPtr.Zero || submittedImage!=IntPtr.Zero;
    IntPtr image,submittedImage;
    internal IntPtr TextureId=>image;
    int retries;
    float retryAt;
    internal bool Upload(bool test=false){
        if(test || !RecoveryLog.Active)return UploadCore(test);
        try{return UploadCore(false);}finally{RecoveryLog.Leave();}
    }
    bool UploadCore(bool test){
        Stage=Name+"/prepare";
        if(!test && App.Time<retryAt){return false;}
        long started=Stopwatch.GetTimestamp();
        var area=Pixels;
        long ready=0,locked=0;
        {
        if(image==IntPtr.Zero){
                Stage=Name+"/create";RecoveryLog.Enter(Stage);
                if(Shared){
                    CheckGraphics(CreateSharedImage(area.Width,area.Height,out image,out var dxgi));
                    handles[image]=dxgi;
                }else CheckGraphics(CreateImage(area.Width,area.Height,out image));
        }
        if(GpuPlane && !test){
            if(gpuCanvas==IntPtr.Zero)throw new InvalidOperationException("GPU plane has no drawing");

                PlanePaint.Check(PlanePaint.GpuCrop(gpuCanvas,image,area.X,area.Y,area.Width,area.Height));
        }else{
        ready=Recording?Stopwatch.GetTimestamp():0;
        var bits=Image.LockBits(new Rectangle(Point.Empty,Image.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            var pixels=IntPtr.Add(bits.Scan0,area.Y*bits.Stride+area.X*4);
            if(Recording)locked=Stopwatch.GetTimestamp();
            Stage=Name+"/update";RecoveryLog.Enter(Stage);CheckGraphics(UpdateImage(image,pixels,bits.Stride));
        }
        finally{Image.UnlockBits(bits);}
        }
        }
        if(!test){
            long copied=Stopwatch.GetTimestamp();
            var texture=new Texture_t{handle=Shared?handles[image]:image,eType=Shared?ETextureType.DXGISharedHandle:ETextureType.DirectX,eColorSpace=EColorSpace.Gamma};
            EVROverlayError error;
            Stage=Name+"/submit";RecoveryLog.Enter(Stage);
            error=OpenVR.Overlay.SetOverlayTexture(handle,ref texture);

            long done=Stopwatch.GetTimestamp();
            if(Recording){
                CopyTicks+=copied-started;SteamTicks+=done-copied;PeakTicks=Math.Max(PeakTicks,done-started);
                if(done-started>Stopwatch.Frequency/50)
                    App.Log("Slow texture "+Name+" copyMs="+(copied-started)*1000/Stopwatch.Frequency+" submitMs="+(done-copied)*1000/Stopwatch.Frequency+
                        " prepareMs="+(ready-started)*1000/Stopwatch.Frequency+" lockMs="+(locked-ready)*1000/Stopwatch.Frequency+
                        " updateMs="+(copied-locked)*1000/Stopwatch.Frequency);
            }
            if(RecoveryLog.Active){
                RecoveryLog.Upload(Name,started,copied,done,error);
            }
            if(error==EVROverlayError.RequestFailed && retries<4){
                if(retries++==0){App.Log("Retrying texture "+Name);RecoveryLog.Write("texture "+Transport+" "+Name+" "+error);}
                retryAt=App.Time+Math.Min(1f,.05f*retries);
                return false;
            }
            if(error!=0)throw new GraphicsFailure(unchecked((int)0x80004005));
            if(retries>0)RecoveryLog.Write("submit recovered layer="+Name+" retries="+retries);
            if(submitted.IsEmpty)RecoveryLog.Write("texture "+Transport+" "+Name+" "+area.Width+"x"+area.Height+" OK");
        }
        submittedImage=image;submitted=Region;retries=0;retryAt=0;Dirty=false;return true;
    }
    Vector3 lastCenter,lastRight,lastUp;
    float lastWidth;
    internal void MoveSubmittedOverlay(){
        if(handle!=0 && shown && !submitted.IsEmpty)SubmitOverlayPose(RegionCenter(submitted));
    }
    void SubmitOverlayPose(Vector3 center){
        if(!shown || center!=lastCenter || Right!=lastRight || Up!=lastUp){
            var pose=new HmdMatrix34_t{
                m0=Right.X,m1=Up.X,m2=Normal.X,m3=center.X,
                m4=Right.Y,m5=Up.Y,m6=Normal.Y,m7=center.Y,
                m8=Right.Z,m9=Up.Z,m10=Normal.Z,m11=center.Z};
            Check(OpenVR.Overlay.SetOverlayTransformAbsolute(handle,ETrackingUniverseOrigin.TrackingUniverseStanding,ref pose));
            lastCenter=center;lastRight=Right;lastUp=Up;
        }
    }
    public void Draw(bool show,float fade=1){
        if(handle==0)return;
        var api=OpenVR.Overlay;
        float alpha=Opacity*fade;
        if(!show || alpha<=0 || (!deviceAlive)){if(shown)api.HideOverlay(handle);shown=false;return;}
        if(Dirty){

            long before=Recording?Stopwatch.GetTimestamp():0;
            if(Upload() && Recording){UploadTicks+=Stopwatch.GetTimestamp()-before;UploadCount++;Submissions++;}
        }
        if(submitted.IsEmpty)return;

        if(alpha!=lastOpacity){Check(api.SetOverlayAlpha(handle,alpha));lastOpacity=alpha;}
        SubmitOverlayPose(Center);
        float width=Width;
        if(!shown || width!=lastWidth){Check(api.SetOverlayWidthInMeters(handle,width));lastWidth=width;}
        if(!shown && !Dirty){Check(api.ShowOverlay(handle));shown=true;RecoveryLog.Write("overlay shown "+Name+" "+Transport);}
    }
    void Free(IntPtr ptr){handles.Remove(ptr);ReleaseImage(ptr);}
    internal void DropTextures(){
        if(handle!=0 && (submittedImage!=IntPtr.Zero)){
            long started=Recording?Stopwatch.GetTimestamp():0;
            EVROverlayError error;
            error=OpenVR.Overlay.ClearOverlayTexture(handle);
            if(Recording)Timing("ClearOverlayTexture "+Name+" "+error,started);
            if(error!=0)return;
        }
        ResetTextureState();
    }
    internal void ResetTextureState(){
        if(handle!=0 && shown)OpenVR.Overlay.HideOverlay(handle); shown=false;
        if(image!=IntPtr.Zero)Free(image);
        ReleaseGpu();image=submittedImage=IntPtr.Zero;submitted=Rectangle.Empty;
        Dirty=true;retryAt=0;retries=0;lastOpacity=-1;
    }
    public void Disconnect(){
        if(handle!=0){OpenVR.Overlay.HideOverlay(handle);OpenVR.Overlay.ClearOverlayTexture(handle);OpenVR.Overlay.DestroyOverlay(handle);}
        handle=0;DropTextures();
        shown=false;handle=0;retryAt=0;retries=0;
    }
    public void Dispose(){Disconnect();ReleaseBitmap();}
}
