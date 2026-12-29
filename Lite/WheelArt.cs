using System;
using System.Drawing;
using System.Drawing.Drawing2D;

struct WheelPressPulse {
    int sector;
    float since;
    bool active;
    internal static bool Action(int index)=>index==0 || index==1 || index==5 || index==6 || index==7;
    internal void Start(int index,float now){sector=index;since=now;active=true;}
    internal bool Poll(float now){
        if(!active)return false;
        if(now-since>=.14f)active=false;
        return true; // repaint once after expiry to clear the visual
    }
    internal float At(int index,float now)=>active && sector==index?Math.Max(0,1-(now-since)/.14f):0;
    internal void Clear(){active=false;}
    internal static Color PressColor(float press)=>Color.FromArgb(255,95+(int)(30*(1-press)),
        169+(int)(41*(1-press)),169+(int)(37*(1-press)));
}
// Quantize only the indicator. Spiral selection and rotation are unmodified.
struct WheelDirectionMark {
    const int Sectors=48;
    int observed,painted; // zero = no direction, 1..Sectors = angle
    float lastPaint;
    internal void Observe(float x,float y){
        if(x*x+y*y<(observed==0?.30f:.09f)){observed=0;return;}
        double turns=Math.Atan2(x,y)/(2*Math.PI);
        int n=(int)Math.Round(turns*Sectors);
        observed=1+(n+Sectors)%Sectors;
    }
    internal bool NeedsPaint(float now)=>observed!=painted &&
        (observed==0 || painted==0 || now-lastPaint>=.033f);
    internal bool Paint(float now,out double angle){
        painted=observed;lastPaint=now;
        angle=(painted-1)*2*Math.PI/Sectors;
        return painted!=0;
    }
}
sealed partial class App {
    WheelPressPulse wheelPress,boardPress;
    WheelDirectionMark wheelArrow;
    int boardPressMode;
    float boardPulseNext;
    int DirectPressMode=>language==0?layout:10+language;
    void StartBoardPress(int slot){
        boardPressMode=DirectPressMode;boardPress.Start(slot,Time);
        boardPulseNext=Time+.033f;repaint=true;
    }
    void FramePressFeedback(){
        float now=Time;
        if(wheelPress.Poll(now) || wheelArrow.NeedsPaint(now))wheelDirty=true;
        if(now>=boardPulseNext && boardPress.Poll(now)){
            boardPulseNext=now+.033f;
            if(ClickLayout && boardPressMode==DirectPressMode)repaint=true;
        }
    }
    float BoardPressAt(int slot)=>ClickLayout && boardPressMode==DirectPressMode?boardPress.At(slot,Time):0;
    const float SectorGap=4.5f,TurnPitch=62;
    static PointF Polar(double angle,float r)=>new PointF(260+r*(float)Math.Sin(angle),260-r*(float)Math.Cos(angle));
    // Use a single spiral for both edges of adjacent turns. Offset the radial cuts in
    // pixels, not degrees, so their inner and outer ends have the same separation.
    static PointF Edge(double angle,float r,float t){
        double trim=Math.Asin(SectorGap*.5/r);
        return Polar(angle+t*(Math.PI/4-trim*2),r);
    }
    static GraphicsPath Slice(double angle,float radius,bool spiral,double? candidateOffset){
        const int steps=14;
        float pitch=spiral?TurnPitch/8:0;
        float half=spiral?(TurnPitch-SectorGap)*.5f:39;
        var points=new PointF[(steps+1)*2];
        for(int i=0;i<=steps;i++){
            float t=i/(float)steps-.5f;
            // Sample both edges on the same curve so neighbouring turns stay parallel.
            float center=candidateOffset.HasValue?CandidateRadius(candidateOffset.Value+t):radius+pitch*t;
            points[i]=Edge(angle,center+half,t);
            points[points.Length-1-i]=Edge(angle,center-half,t);
        }
        var shape=new GraphicsPath();shape.AddPolygon(points);return shape;
    }
    static void ToolIcon(PlanePaint g,int index,float x,float y,Color color){
        var state=g.Save();g.TranslateTransform(x,y);float scale=index==VoiceSlot?1.78f:1.65f;g.ScaleTransform(scale,scale);
        using(var p=new Pen(color,2.05f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
            switch(index){
                case 0:
                    g.DrawPolygon(p,new[]{new PointF(-12,-3),new PointF(12,-11),new PointF(5,12),new PointF(-1,3)});
                    g.DrawLine(p,-1,3,11,-10);break;
                case KeyboardSlot:
                    using(var rect=RoundRect(0,0,27,18,4))g.DrawPath(p,rect);
                    for(int i=-8;i<=8;i+=4)g.DrawLine(p,i,-4,i,-3);
                    g.DrawLine(p,-7,3,7,3);break;
                case 2:
                    foreach(int a in new[]{-1,1})foreach(int b in new[]{-1,1})
                        g.DrawLines(p,new[]{new Point(a*6,b*11),new Point(a*12,b*11),new Point(a*12,b*5)});
                    g.DrawLine(p,-5,-5,5,-5);g.DrawLine(p,0,-5,0,6);break;
                case 3:
                    g.DrawPolygon(p,new[]{new Point(-12,-10),new Point(12,-10),new Point(12,6),new Point(-2,6),new Point(-8,12),new Point(-8,6),new Point(-12,6)});
                    for(int i=-6;i<=6;i+=6)g.DrawEllipse(p,i-1,-3,2,2);break;
                case 4:
                    g.DrawEllipse(p,-11,-11,22,22);g.DrawEllipse(p,-5,-11,10,22);g.DrawLine(p,-11,0,11,0);break;
                case VoiceSlot:
                    using(var rect=RoundRect(0,-4,9,16,4.5f))g.DrawPath(p,rect);
                    g.DrawArc(p,-9,-9,18,17,0,180);g.DrawLine(p,0,8,0,12);g.DrawLine(p,-4,12,4,12);break;
            }
        }
        g.Restore(state);
    }
    // A periodic correction preserves R(d+8)-R(d)=62 without resetting at a turn.
    // Near the pointer the slope is 3 px/sector, easing to 12.5 opposite it.
    static float CandidateRadius(double d){
        const double radians=Math.PI/4;
        return (float)(151+TurnPitch*d/8-(TurnPitch/8-3)*Math.Sin(d*radians)/radians);
    }
    // Keep one step for backtracking and a full turn ahead. Don't refill from
    // the already traversed side as the end of the list approaches.
    static (int start,int end) CandidateRange(int index,int count)=>
        (Math.Max(0,index-1),Math.Min(count,index+9));
    void PaintWheel(){
        bool multi=Count>8;
        bool candidates=multi && !Basic;
        var range=CandidateRange(spiral.Index,Count);
        float Radius(int n)=>!multi?160:candidates?CandidateRadius(n-spiral.Travel):151+(float)(n-spiral.Travel)*TurnPitch/8;
        bool ActiveTool(int index)=>Basic && !Submenu && (index==VoiceSlot && Listening || index==2 && HasTranslation);
        lastWheelTravel=spiral.Travel;
        using(var g=wheel.VisualPaint()){
            tools[KeyboardSlot]=language==0?"英文":language==1?"数字":"中文";
            int start=candidates?range.start:multi?spiral.Offset:0;
            int end=candidates?range.end:multi?Math.Min(Count,(int)Math.Floor(spiral.Travel+9.5)+1):Count;
            using(var baseFill=new SolidBrush(Color.FromArgb(212,142,171,192)))
            using(var activeMic=new SolidBrush(Color.FromArgb(255,199,190)))
            using(var highlight=new SolidBrush(Mint)){
                if(!multi)g.FillEllipse(baseFill,60,60,400,400);
                for(int n=start;n<end;n++){
                    var angle=(spiral.Origin+n)*Math.PI/4;
                    float r=Radius(n);
                    bool selected=n==spiral.Index;
                    using(var path=Slice(angle,r,multi,candidates?n-spiral.Travel:(double?)null)){
                        float press=Basic && !Submenu?wheelPress.At(n,Time):0;
                        if(press>0){
                            using(var pressed=new SolidBrush(WheelPressPulse.PressColor(press)))
                                g.FillPath(pressed,path);
                        }else g.FillPath(ActiveTool(n)?activeMic:selected?highlight:Brushes.WhiteSmoke,path);
                    }
                }
            }
            for(int n=start;n<end;n++){
                var angle=(spiral.Origin+n)*Math.PI/4;
                float radius=Radius(n);
                var pos=Polar(angle,radius);
                bool selected=n==spiral.Index;
                var text=WheelText(n);
                var color=Deep;
                if(Basic && !Submenu && n<6){
                    ToolIcon(g,n,pos.X,pos.Y,ActiveTool(n)?Color.FromArgb(151,33,52):selected?Deep:Ocean);
                }else if(Basic && !Submenu){
                    Legend(g,n==6?",":"?",pos.X,pos.Y,60,51,color);
                }else{
                    float width=multi?Math.Min(98,radius*.61f):98;
                    double side=Math.Abs(Math.Sin(angle));
                    if(side>.9)width=multi?54:74;
                    else if(side>.3)width=Math.Min(width,multi?56:80);
                    int limit=multi?6:8;
                    if(!choosingPhrases && text.Length>limit)text=text.Substring(0,limit-1)+"…";
                    int lineSize=Math.Max(2,(int)(width/17));
                    if(choosingPhrases && text.Length>3){
                        int[] starts=System.Globalization.StringInfo.ParseCombiningCharacters(text);
                        int split=starts[starts.Length/2];
                        TextAt(g,text.Substring(0,split),pos.X,pos.Y-13,width,21,color);
                        TextAt(g,text.Substring(split),pos.X,pos.Y+13,width,21,color);
                    }else if(!choosingPhrases && text.Length>lineSize){
                        int half=(text.Length+1)/2;
                        float fs=Math.Max(13,Math.Min(20,width/(half+.35f)));
                        TextAt(g,text.Substring(0,half),pos.X,pos.Y-fs*.58f,width+6,fs,color);
                        TextAt(g,text.Substring(half),pos.X,pos.Y+fs*.58f,width+6,fs,color);
                    }else TextAt(g,text,pos.X,pos.Y,width+6,Math.Min(25,width/(text.Length+.3f)),color);
                }
            }
            float inner=multi?62:108;
            using(var fill=new SolidBrush(Color.FromArgb(224,240,249)))g.FillEllipse(fill,260-inner,260-inner,inner*2,inner*2);
            if(spiral.Index>=0 && spiral.Index<Count){
                string label=WheelText(spiral.Index);
                if(!multi)Legend(g,choosingPhrases?"常用语":Submenu?(options.AutoTranslate?"发送语言":"翻译"):Basic?"工具":"候选",260,237,160,19,Ocean);
                float width=inner*1.80f;
                if(!choosingPhrases && label.Length>8)label=label.Substring(0,7)+"…";
                if(Basic && !Submenu){
                    Legend(g,label,260,276,width,spiral.Index>=6?48:33,Deep);
                }else if(label.Length>4 && multi){
                    int split=(label.Length+1)/2;
                    TextAt(g,label.Substring(0,split),260,246,width,22,Deep);
                    TextAt(g,label.Substring(split),260,274,width,22,Deep);
                }else TextAt(g,label,260,multi?260:276,width,Math.Min(multi?26:33,width/(label.Length+.25f)),Deep);
            }
            if(wheelArrow.Paint(Time,out double theta))DirectionArc(g,theta,inner);
        }
    }
}
