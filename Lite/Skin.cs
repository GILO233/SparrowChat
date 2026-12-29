using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;

sealed partial class App {
    static readonly Color Deep=Color.FromArgb(25,43,66),Ocean=Color.FromArgb(0,98,113),
        Iris=Color.FromArgb(84,67,151),Ice=Color.FromArgb(245,249,254),Mint=Color.FromArgb(108,244,214);
    Rectangle deck;
    static GraphicsPath RoundRect(float x,float y,float w,float h,float radius){
        var path=new GraphicsPath();
        float l=x-w*.5f,t=y-h*.5f,d=Math.Min(radius*2,Math.Min(w,h));
        path.AddArc(l,t,d,d,180,90);path.AddArc(l+w-d,t,d,d,270,90);
        path.AddArc(l+w-d,t+h-d,d,d,0,90);path.AddArc(l,t+h-d,d,d,90,90);
        path.CloseFigure();return path;
    }
    static PointF Along(PointF a,PointF b,float f)=>new PointF(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f);
    static GraphicsPath Honey(float x,float y,float radius){
        var pts=new PointF[6];var path=new GraphicsPath();
        for(int i=0;i<6;i++){
            double a=Math.PI*i/3;
            pts[i]=new PointF(x+radius*(float)Math.Sin(a),y+radius*(float)Math.Cos(a));
        }
        for(int i=0;i<6;i++){
            PointF a=pts[i],prev=pts[(i+5)%6],next=pts[(i+1)%6];
            path.AddBezier(Along(a,prev,.19f),Along(a,prev,.05f),Along(a,next,.05f),Along(a,next,.19f));
        }
        path.CloseFigure();return path;
    }
    void DeckBounds(){
        float left=520,right=520,top=330,bottom=330;
        for(int i=0;i<labels.Length;i++)if(labels[i]!=null){
            float w=HexLayout?32:size[i].X/2,h=HexLayout?36:size[i].Y/2;
            left=Math.Min(left,xy[i].X-w);right=Math.Max(right,xy[i].X+w);
            top=Math.Min(top,xy[i].Y-h);bottom=Math.Max(bottom,xy[i].Y+h);
        }
        deck=Rectangle.FromLTRB(Math.Max(3,(int)left-17),Math.Max(3,(int)top-16),
            Math.Min(1037,(int)Math.Ceiling(right)+17),Math.Min(654,(int)Math.Ceiling(bottom)+54));
    }
    void Deck(PlanePaint g){
        if(drawing)return;
        float x=(deck.Left+deck.Right)*.5f,baseline=deck.Bottom-25;
        Pill(g,x,baseline,400,34,17,Color.FromArgb(212,Deep));
        string name=language==0?LayoutNames[LayoutIndex(layout)]:language==1?"英文":"数字";
        TextAt(g,name,x-141,baseline,116,18,Ice);
        Pill(g,x-78,baseline,1.3f,16,.6f,Color.FromArgb(95,Ice));
        var engine=Engine;
        int separator=engine.IndexOf(" - ",StringComparison.Ordinal);
        if(separator>=0)engine=engine.Substring(separator+3);
        TextAt(g,engine,x+14,baseline,178,17,Ice);
        Pill(g,x+107,baseline,1.3f,16,.6f,Color.FromArgb(95,Ice));
        using(var bulb=new SolidBrush(osc?Mint:Muted))g.FillEllipse(bulb,x+129,baseline-4,8,8);
        TextAt(g,osc?"OSC":"本地",x+167,baseline,55,17,Ice);
    }
    // Only retain outlines for the finite set of keyboard labels, never composed text.
    readonly Dictionary<string,GraphicsPath> glyphs=new Dictionary<string,GraphicsPath>();
    void Legend(PlanePaint g,string label,float x,float y,float width,float em,Color color){
        if(string.IsNullOrEmpty(label))return;
        if(!glyphs.TryGetValue(label,out var shape)){
            shape=new GraphicsPath();
            using(var family=new FontFamily("Microsoft YaHei UI"))
                shape.AddString(label,family,(int)FontStyle.Regular,64,new PointF(0,0),StringFormat.GenericTypographic);
            glyphs.Add(label,shape);
        }
        if(shape.PointCount==0)return;
        var box=shape.GetBounds();
        float factor=Math.Min(em/64,width/Math.Max(1,box.Width));
        var state=g.Save();
        try{
            g.TranslateTransform(x,y);
            g.ScaleTransform(factor,factor);
            g.TranslateTransform(-box.Left-box.Width*.5f,-box.Top-box.Height*.5f);
            using(var b=new SolidBrush(color))g.FillPath(b,shape);
        }finally{g.Restore(state);}
    }
    void KeyFace(PlanePaint g,int i,string label,bool active,float zoom,out Color fg){
        float x=xy[i].X,y=xy[i].Y;
        bool extended=HexLayout && (x<deck.Left+26 || x>deck.Right-26 || y<deck.Top+28 || y>deck.Bottom-27);
        bool vowel=HexLayout && ("aeiouü".Contains(label) || slip.Level(i)==1);
        bool ending=HexLayout && slip.Level(i)==2;
        bool special=HexLayout && label.Length>1;
        Color face=Ice;fg=Deep;
        if(label=="删" || label=="删字"){face=Color.FromArgb(255,229,229);fg=Color.FromArgb(140,48,67);}
        else if(label=="空格" || label=="Caps" || label=="回车"){face=Color.FromArgb(217,232,246);fg=Deep;}
        else if(ending){face=Color.FromArgb(211,232,255);fg=Color.FromArgb(29,70,148);}
        else if(vowel){face=Color.FromArgb(206,250,241);fg=Ocean;}
        else if(special){face=Color.FromArgb(232,227,255);fg=Iris;}
        if(label=="Caps" && caps){face=Ocean;fg=Color.White;}
        if(active){face=Mint;fg=Color.FromArgb(7,52,63);}
        float press=BoardPressAt(i);
        if(press>0){face=WheelPressPulse.PressColor(press);fg=Color.FromArgb(7,52,63);}
        float w=(size[i].X-1)*zoom,h=(size[i].Y-2)*zoom;
        using(var path=HexLayout?Honey(x,y,36.7f*zoom):RoundRect(x,y,w,h,DoubleLayout?15:10))
        using(var shadow=new Pen(Color.FromArgb(extended?190:74,33,62,90),extended?5:2.5f))
        using(var border=new Pen(active?Ocean:Color.FromArgb(241,255,255,255),active?2.4f:1.25f))
        using(var fill=new SolidBrush(face)){
            g.DrawPath(shadow,path);g.FillPath(fill,path);g.DrawPath(border,path);
        }
    }
}