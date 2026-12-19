using System;
using System.Drawing;
sealed partial class App {
    int VerifyTexture(){
        Surface.Begin(0);
        try{
            using(var plane=new Surface("Keyboard",1040,660)){
                IntPtr[] ids=new IntPtr[2];
                for(int n=0;n<220;n++){
                    int index=n%2;
                    plane.Width=index==0?.45f:1.6f;
                    using(var g=plane.VisualPaint()){}
                    var expected=Color.FromArgb(255,n,33,177);
                    plane.Image.SetPixel(plane.Region.X,plane.Region.Y,expected);
                    if(!Surface.CpuPaint || plane.GpuPlane || !plane.Upload(true))return 11;
                    var id=plane.TextureId;
                    if(id==IntPtr.Zero || (ids[index]!=IntPtr.Zero && id!=ids[index]))return 12;
                    ids[index]=id;
                    if(n%31==0 || n==219){
                        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(TestMirrorView(id,out var view));
                        try{using(var snap=new FrozenFrame(view))using(var b=snap.Read(new Rectangle(0,0,1,1),new Size(1,1)))if(b.GetPixel(0,0).ToArgb()!=expected.ToArgb())return 13;}
                        finally{System.Runtime.InteropServices.Marshal.Release(view);}
                    }
                }
                if(ids[0]!=ids[1])return 14;
            }
            return 0;
        }finally{Surface.End();}
    }
}
