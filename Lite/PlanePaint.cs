using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Linq;
internal enum GpuLayer { None, Keyboard, Preview, Wheel, WheelPrevious, Guide, Pointer, Glide, Settings }
internal static class GpuLayerMap {
    internal static GpuLayer Of(string n)=>Enum.TryParse<GpuLayer>(n,out var v)?v:GpuLayer.None;
}
internal sealed class PlanePaint:IDisposable{
 readonly Graphics cpu;readonly bool owns;
 readonly IntPtr gpu;
 readonly GpuLayer layer;
 Matrix matrix=new Matrix();
 int clips;
 internal static void Check(int hr)=>Marshal.ThrowExceptionForHR(hr);
 [DllImport("PinyinD3D")]internal static extern int GpuOpen(IntPtr image,out IntPtr p);
 [DllImport("PinyinD3D")]internal static extern int GpuClose(IntPtr p);
 [DllImport("PinyinD3D")]internal static extern int GpuCrop(IntPtr src,IntPtr dst,int x,int y,int w,int h);
 [DllImport("PinyinD3D")]static extern int GpuBegin(IntPtr p,int clear);
 [DllImport("PinyinD3D")]static extern int GpuEnd(IntPtr p);
 [DllImport("PinyinD3D")]static extern int GpuTransform(IntPtr p,[In] float[] m);
 [DllImport("PinyinD3D")]static extern int GpuClip(IntPtr p,float x,float y,float r,float b,int push);
 [DllImport("PinyinD3D")]static extern int GpuPrimitive(IntPtr p,int kind,float x,float y,float w,float h,uint color,float width);
 [DllImport("PinyinD3D")]static extern int GpuPath(IntPtr p,[In] PointF[] points,[In] byte[] types,int n,int wind,uint color,float width,int round);
 [DllImport("PinyinD3D",CharSet=CharSet.Unicode)]static extern int GpuText(IntPtr p,string text,int len,string family,float size,float x,float y,float w,float h,uint color);
 [DllImport("PinyinD3D")]static extern int GpuSnapshot(IntPtr p,IntPtr source,float w,float h);
 internal PlanePaint(Graphics g,bool owns){cpu=g;this.owns=owns;matrix.Dispose();matrix=null;}
 internal PlanePaint(IntPtr p,int density,bool clear,GpuLayer kind){gpu=p;layer=kind;Check(GpuBegin(p,clear?1:0));ScaleTransform(density,density);}
 public static implicit operator PlanePaint(Graphics g)=>new PlanePaint(g,false);
 internal void Snapshot(IntPtr src,float w,float h)=>Check(GpuSnapshot(gpu,src,w,h));
 public void Dispose(){
  if(cpu!=null){if(owns)cpu.Dispose();return;}
  try{while(clips>0){Check(GpuClip(gpu,0,0,0,0,0));clips--;}Check(GpuEnd(gpu));}
  finally{matrix.Dispose();}
 }
 internal sealed class State{internal Matrix Matrix;internal GraphicsState Cpu;internal int Clips;}
 internal State Save()=>cpu!=null?new State{Cpu=cpu.Save()}:new State{Matrix=matrix.Clone(),Clips=clips};
 internal void Restore(State s){
  if(cpu!=null){cpu.Restore(s.Cpu);return;}
  while(clips>s.Clips){Check(GpuClip(gpu,0,0,0,0,0));clips--;}
  matrix.Dispose();matrix=s.Matrix;Check(GpuTransform(gpu,matrix.Elements));
 }
 internal void ScaleTransform(float x,float y){if(cpu!=null)cpu.ScaleTransform(x,y);else{matrix.Scale(x,y);Check(GpuTransform(gpu,matrix.Elements));}}
 internal void TranslateTransform(float x,float y){if(cpu!=null)cpu.TranslateTransform(x,y);else{matrix.Translate(x,y);Check(GpuTransform(gpu,matrix.Elements));}}
 internal void SetClip(RectangleF r){if(cpu!=null)cpu.SetClip(r);else{Check(GpuClip(gpu,r.X,r.Y,r.Right,r.Bottom,1));clips++;}}
 static uint U(Color c)=>unchecked((uint)c.ToArgb());
 static uint U(Brush b)=>U(((SolidBrush)b).Color);
 internal void FillEllipse(Brush b,float x,float y,float w,float h){if(cpu!=null)cpu.FillEllipse(b,x,y,w,h);else Check(GpuPrimitive(gpu,0,x,y,w,h,U(b),0));}
 internal void DrawEllipse(Pen p,float x,float y,float w,float h){if(cpu!=null)cpu.DrawEllipse(p,x,y,w,h);else Check(GpuPrimitive(gpu,1,x,y,w,h,U(p.Color),p.Width));}
 internal void FillRectangle(Brush b,float x,float y,float w,float h){if(cpu!=null)cpu.FillRectangle(b,x,y,w,h);else Check(GpuPrimitive(gpu,2,x,y,w,h,U(b),0));}
 internal void DrawLine(Pen p,float x,float y,float w,float h){if(cpu!=null)cpu.DrawLine(p,x,y,w,h);else Check(GpuPrimitive(gpu,3,x,y,w,h,U(p.Color),p.Width));}
 internal void FillPath(Brush b,GraphicsPath p){if(cpu!=null)cpu.FillPath(b,p);else Path(p,U(b),0,false);}
 internal void DrawPath(Pen b,GraphicsPath p){if(cpu!=null)cpu.DrawPath(b,p);else Path(p,U(b.Color),b.Width,b.LineJoin==LineJoin.Round);}
 void Path(GraphicsPath p,uint c,float w,bool round){if(p.PointCount>0)Check(GpuPath(gpu,p.PathPoints,p.PathTypes,p.PointCount,p.FillMode==FillMode.Winding?1:0,c,w,round?1:0));}
 internal void DrawPolygon(Pen p,PointF[] xy){using(var q=new GraphicsPath()){q.AddPolygon(xy);DrawPath(p,q);}}
 internal void DrawPolygon(Pen p,Point[] xy)=>DrawPolygon(p,xy.Select(x=>(PointF)x).ToArray());
 internal void FillPolygon(Brush b,PointF[] xy){using(var q=new GraphicsPath()){q.AddPolygon(xy);FillPath(b,q);}}
 internal void FillPolygon(Brush b,Point[] xy)=>FillPolygon(b,xy.Select(x=>(PointF)x).ToArray());
 internal void DrawLines(Pen p,PointF[] xy){using(var q=new GraphicsPath()){q.AddLines(xy);DrawPath(p,q);}}
 internal void DrawLines(Pen p,Point[] xy)=>DrawLines(p,xy.Select(x=>(PointF)x).ToArray());
 internal void DrawArc(Pen p,float x,float y,float w,float h,float start,float sweep){using(var q=new GraphicsPath()){q.AddArc(x,y,w,h,start,sweep);DrawPath(p,q);}}
 internal void DrawString(string text,Font f,Brush b,RectangleF r,StringFormat style){
  if(cpu!=null)cpu.DrawString(text,f,b,r,style);
  else Check(GpuText(gpu,text,text.Length,f.FontFamily.Name,f.Size,r.X,r.Y,r.Width,r.Height,U(b)));
 }
}
