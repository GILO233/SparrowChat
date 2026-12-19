using System;
using System.Drawing;
using System.Drawing.Imaging;

sealed partial class App {
    readonly Surface trace=new Surface("Glide",1040,660){Opacity=0};
    const float HoldTime=.78f,FadeTime=.62f,Lifetime=HoldTime+FadeTime;
    struct GlidePoint {
        public float X,Y,Time;
        public bool Start;
        public GlidePoint(float x,float y,float t,bool start=false){X=x;Y=y;Time=t;Start=start;}
        public static GlidePoint Mix(GlidePoint a,GlidePoint b,float u)=>new GlidePoint(
            a.X+(b.X-a.X)*u,a.Y+(b.Y-a.Y)*u,a.Time+(b.Time-a.Time)*u);
    }
    readonly GlidePoint[] samples=new GlidePoint[384];
    int pointCount;
    bool traceDirty,newStroke=true;
    float paintedAt;
    void ClearTrace(){pointCount=0;newStroke=traceDirty=true;}
    void BeginTrace(){newStroke=true;}
    void AddTrace(float x,float y,float now,bool final){
        if(!newStroke && pointCount>0){
            var last=samples[pointCount-1];
            float dx=x-last.X,dy=y-last.Y;
            if(dx*dx+dy*dy<6 || (!final && now-last.Time<.014f))return;
            if(now-last.Time>Lifetime)newStroke=true;
        }
        if(pointCount==samples.Length){
            Array.Copy(samples,1,samples,0,--pointCount);
            samples[0].Start=true;
        }
        samples[pointCount]=new GlidePoint(x,y,now,newStroke || pointCount==0);
        pointCount++;
        newStroke=false;traceDirty=true;
    }
    void RenderTrace(float now){
        // Keep one expired neighbour for interpolation at the fading tail.
        int first=0;
        while(first<pointCount && now-samples[first].Time>=Lifetime)first++;
        if(first>0 && first<pointCount && !samples[first].Start)first--;
        if(first>0){
            pointCount-=first;
            Array.Copy(samples,first,samples,0,pointCount);
            if(pointCount>0)samples[0].Start=true;
            traceDirty=true;
        }
        if(!traceDirty && (pointCount==0 || now-samples[0].Time<HoldTime || now-paintedAt<.021f))return;
        traceDirty=false;paintedAt=now;
        bool any=false;
        for(int i=1;i<pointCount;i++)if(!samples[i].Start){any=true;break;}
        if(any || trace.Opacity>0)Mirror(boardRect);
        trace.Opacity=any?1:0;
        if(!any)return;
        using(var g=trace.Paint()){}
        var image=trace.Image;
        var bits=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadWrite,image.PixelFormat);
        try{
            for(int start=0;start<pointCount;){
                int end=start+1;
                while(end<pointCount && !samples[end].Start)end++;
                if(end-start>=2)PaintStroke(bits,start,end-1,now);
                start=end;
            }
        }finally{image.UnlockBits(bits);}
    }
    void DrawDesktopTrace(Graphics g){
        if(trace.Opacity>0)g.DrawImage(trace.Image,boardRect);
    }
    // Interpolate time along the same quadratic curves as position.
    void PaintStroke(BitmapData bits,int first,int last,float now){
        var a=samples[first];
        for(int i=first+1;i<=last;i++){
            var b=samples[i];
            var c=i==last?b:GlidePoint.Mix(b,samples[i+1],.5f);
            int steps=(int)Math.Ceiling(Math.Abs(b.X-a.X)+Math.Abs(b.Y-a.Y)+Math.Abs(c.X-b.X)+Math.Abs(c.Y-b.Y));
            for(int j=0;j<steps;j++){
                float u=j/(float)steps;
                var p=GlidePoint.Mix(GlidePoint.Mix(a,b,u),GlidePoint.Mix(b,c,u),u);
                Stamp(bits,p,now,samples[last].Time-p.Time,false);
            }
            a=c;
        }
        Stamp(bits,a,now,0,true);
    }
    // Max coverage avoids opaque beads where translucent samples overlap.
    static unsafe void Stamp(BitmapData bits,GlidePoint p,float now,float behind,bool tip){
        float age=now-p.Time;
        if(age>=Lifetime)return;
        float t=Math.Max(0,(age-HoldTime)/FadeTime);
        float alpha=1-t*t*(3-2*t);
        float hue=Math.Min(1,Math.Max(0,behind*4));
        int rgb=((int)(76*hue)<<16)|((int)(209-111*hue)<<8)|(int)(189+54*hue);
        int x0=Math.Max(0,(int)p.X-8),x1=Math.Min(bits.Width-1,(int)p.X+8);
        int y0=Math.Max(0,(int)p.Y-8),y1=Math.Min(bits.Height-1,(int)p.Y+8);
        for(int y=y0;y<=y1;y++){
            int* row=(int*)((byte*)bits.Scan0+y*bits.Stride);
            float dy=y-p.Y;
            for(int x=x0;x<=x1;x++){
                float dx=x-p.X,d=dx*dx+dy*dy;
                if(d>=64)continue;
                int color=rgb;
                float coverage;
                if(tip){
                    if(d>49)continue;
                    color=d<19?0xf4ffff:0x009ca5;
                    coverage=Math.Min(255,(49-d)*22);
                }else if(d<6){
                    color=d<1?0x9deaf4:rgb;
                    coverage=235;
                }else if(d<12)coverage=235-(d-6)*26;
                else{color=0x045b99;coverage=79*(64-d)/52;}
                int opacity=(int)(alpha*coverage);
                if(opacity>=(int)((uint)row[x]>>24))row[x]=(opacity<<24)|color;
            }
        }
    }
}
