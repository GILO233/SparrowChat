using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;

sealed partial class App {
    NoticePages noticePages;
    sealed class NoticePages {
        readonly List<string> pages=new List<string>();
        public int Count=>pages.Count;
        public int Index{get;private set;}
        public string Page(int n)=>pages[n];
        int previous,direction;
        float repeatAt,start=-1;
        bool armed,blocked;
        const float Duration=.15f;
        const int Width=350;
        public NoticePages(Graphics g,string text){
            using(var f=FontForPage())
            using(var fmt=Format()){
                float height=Height(g,f);
                // Use the same layout and DPI for measurement and drawing.
                int Fit(string s,int w){
                    g.MeasureString(s,f,new SizeF(w,height),fmt,out int chars,out int lines);
                    return chars;
                }
                if(Fit(text,368)>=text.Length){pages.Add(text);return;}
                while(text.Length>0){
                    int n=Fit(text,Width);
                    if(n<=0)n=System.Globalization.StringInfo.GetNextTextElement(text).Length;
                    if(n<text.Length && char.IsHighSurrogate(text[n-1]) && char.IsLowSurrogate(text[n]))n=n==1?2:n-1;
                    pages.Add(text.Substring(0,n));
                    text=text.Substring(n);
                }
            }
        }
        static Font FontForPage()=>new Font("Microsoft YaHei UI",23,FontStyle.Regular,GraphicsUnit.Pixel);
        static StringFormat Format()=>new StringFormat(StringFormat.GenericTypographic){FormatFlags=StringFormat.GenericTypographic.FormatFlags|StringFormatFlags.LineLimit};
        static int Height(Graphics g,Font f)=>(int)Math.Ceiling(f.GetHeight(g)*5)+2;
        public bool NeedsPaint(float now,bool selecting){
            bool changed=blocked!=selecting;
            blocked=selecting;
            if(blocked){armed=false;direction=0;}
            if(start<0)return changed;
            if(now-start>=Duration)start=-1;
            return true;
        }
        public void Stick(Vector2 v,bool enabled,float now){
            if(!enabled){armed=false;direction=0;return;}
            if(v.LengthSquared()<.09f){armed=true;direction=0;return;}
            if(!armed)return;
            int d=Math.Abs(v.Y)>=.62f && Math.Abs(v.Y)>Math.Abs(v.X)?(v.Y<0?1:-1):0;
            if(d==0){if(direction!=0){armed=false;direction=0;}return;}
            if(direction!=0 && direction!=d){armed=false;direction=0;return;}
            if(direction!=0 && now<repeatAt)return;
            repeatAt=now+(direction==0?.5f:.32f);direction=d;
            int next=Index+d;
            if(next<0 || next>=Count)return;
            previous=Index;Index=next;start=now;
        }
        public void Paint(Graphics g,float now){
            using(var f=FontForPage())
            using(var fmt=Format())
            using(var ink=new SolidBrush(Deep))
            using(var fill=new SolidBrush(Color.FromArgb(239,245,251,255)))
            using(var path=RoundRect(229,94,446,186,21)){
                g.FillPath(fill,path);
                int height=Height(g,f);
                var state=g.Save();
                g.SetClip(new Rectangle(23,15,Width+4,height));
                void Text(int i,float y)=>g.DrawString(pages[i],f,ink,new RectangleF(24,15+y,Width,height),fmt);
                if(start<0)Text(Index,0);
                else{
                    float t=Math.Max(0,Math.Min(1,(now-start)/Duration));
                    t=t*t*(3-2*t);
                    float distance=(Index-previous)*(height+5);
                    Text(previous,-distance*t);Text(Index,distance*(1-t));
                }
                g.Restore(state);
                if(blocked)return;
                const int x=415;
                using(var track=new SolidBrush(Color.FromArgb(219,236,240)))
                using(var pill=RoundRect(x,94,55,158,22))
                using(var line=new Pen(Ocean,4){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                    g.FillPath(track,pill);
                    void Arrow(int cy,int d)=>g.DrawLines(line,new[]{new Point(x-10,cy-5*d),new Point(x,cy+5*d),new Point(x+10,cy-5*d)});
                    if(Index>0)Arrow(38,-1);
                    if(Index+1<Count)Arrow(150,1);
                    g.DrawEllipse(line,x-15,57,30,30);
                    using(var label=new Font(f.FontFamily,19,FontStyle.Bold,GraphicsUnit.Pixel))
                    using(var accent=new SolidBrush(Ocean))g.DrawString("R",label,accent,new PointF(x,72),Centered);
                    string page=(Index+1)+"/"+Count;
                    using(var number=new Font(f.FontFamily,Math.Min(21,82f/page.Length),FontStyle.Bold,GraphicsUnit.Pixel))
                        g.DrawString(page,number,ink,new PointF(x,113),Centered);
                }
            }
        }
    }
}
