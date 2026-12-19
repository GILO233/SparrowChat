using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using VRPinyin.Kuaizi;

sealed partial class App {
    // Only the desktop dialog owns this timer. The VR keyboard and dashboard never tick it.
    sealed class LayoutDemo:Control {
        readonly Timer timer=new Timer{Interval=50};
        readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
        readonly Slip model=new Slip();
        int id;
        public float? TestTime;
        public LayoutDemo(){
            DoubleBuffered=true;TabStop=false;BackColor=Ink;
            timer.Tick+=(s,e)=>Invalidate();
            VisibleChanged+=(s,e)=>UpdatePlayback();
            HandleCreated+=(s,e)=>UpdatePlayback();
        }
        void UpdatePlayback(){
            timer.Enabled=IsHandleCreated && Visible && !TestTime.HasValue;
        }
        public void SelectLayout(int value){
            id=value;elapsed.Restart();Invalidate();
        }
        protected override void Dispose(bool disposing){
            if(disposing)timer.Dispose();
            base.Dispose(disposing);
        }
        static int Find(Slip model,string key){
            for(int i=0;i<Slip.Count;i++)if(model.Label(i)==key)return i;
            return -1;
        }
        void DrawStickDemo(Graphics g){
            float t=TestTime??(float)(elapsed.Elapsed.TotalSeconds%6);
            model.Reset();model.Hive=true;
            for(int i=0;i<Slip.Count;i++){
                var text=i==28?" ":model.Label(i);
                if(text==null)continue;
                model.Position(i,true,false,out float x,out float y);
                if(i==28){x=3.5f;y=-.75f*.8660254f;}
                x=177+x*31;y=82-y*31;
                bool tap=text=="h" && t<1.3f;
                using(var path=Honey(x,y,16.8f))
                using(var fill=new SolidBrush(tap && t>.75f?Mint:Ice))g.FillPath(fill,path);
                TextAt(g,text,x,y,30,14,Deep);
                if(tap){
                    float r=27-11*Math.Min(1,t/.75f);
                    using(var pen=new Pen(Teal,2))g.DrawEllipse(pen,x-r,y-r,2*r,2*r);
                }
            }
            TextAt(g,t<1.3f?"点击 h":t<3.1f?"右摇杆选 a，松开":t<5?"右摇杆选 hao，松开":"完成 hao",177,163,338,19,Mint);
            if(t<1.3f || t>=5){TextAt(g,t<1.3f?"蜂窝 · 摇杆":"好",455,100,180,24,Ice);return;}
            var page=RadialPage.For("h");
            if(t>=3.1f)page=page.Next[Array.IndexOf(page.Labels,"a")];
            int active=Array.IndexOf(page.Labels,t<3.1f?"a":"hao");
            float phase=t<3.1f?(t-1.3f)/1.8f:(t-3.1f)/1.9f;
            float reach=Math.Min(1,Math.Min(phase*3,(1-phase)*5));
            bool pointing=reach>.55f;
            var state=g.Save();g.TranslateTransform(455,100);g.ScaleTransform(.48f,.48f);g.TranslateTransform(-260,-260);
            for(int i=0;i<page.Count;i++){
                using(var path=RightSlice(page,i))
                using(var b=new SolidBrush(pointing && i==active?Mint:Ice))g.FillPath(b,path);
                var p=RightLabel(page,i,out float width);
                // Match the live wheel's ink bounds without ellipsis trimming.
                using(var shape=new System.Drawing.Drawing2D.GraphicsPath())
                using(var family=new FontFamily("Microsoft YaHei UI"))
                using(var ink=new SolidBrush(Deep)){
                    shape.AddString(page.Labels[i],family,(int)FontStyle.Regular,64,PointF.Empty,StringFormat.GenericTypographic);
                    var box=shape.GetBounds();
                    float scale=Math.Min(39f/64,width/Math.Max(1,box.Width));
                    var saved=g.Save();
                    g.TranslateTransform(p.X,p.Y);
                    g.ScaleTransform(scale,scale);
                    g.TranslateTransform(-box.Left-box.Width*.5f,-box.Top-box.Height*.5f);
                    g.FillPath(ink,shape);
                    g.Restore(saved);
                }
            }
            TextAt(g,pointing?(page.Next[active]?.Prefix??page.Words[active]):page.Prefix,260,260,180,38,Mint);
            DirectionArc(g,page.Angle(active),38+(RightInner-38)*reach);
            g.Restore(state);
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(Width/566f,Height/204f);
            Pill(g,283,102,566,204,16,Deep);
            if(id==4){DrawStickDemo(g);return;}
            bool two=id==3,hive=id==0;
            const float press=1.1f,reachA=3.1f,reachHao=5.2f,release=6.1f;
            float t=TestTime??(float)(elapsed.Elapsed.TotalSeconds%(two?5.6:7.3));
            float Ease(float start,float end){
                float u=Math.Max(0,Math.Min(1,(t-start)/(end-start)));
                return u*u*(3-2*u);
            }
            int stage=two?(t<1.25f?0:t<2.65f?1:t<4.15f?2:3):
                t<press?0:t<reachA?1:t<reachHao?2:t<release?3:4;
            bool down=!two && stage>=1 && stage<=3;
            string step=two?new[]{"点击 H","点击 C（ao）","两次点击","好"}[stage]:
                stage==0?"瞄准 h":stage==1?(t<2?"按下右扳机":"滑向 a"):
                stage==2?(t<4?"选中 a":"滑向 hao"):stage==3?"选中 hao":"松开得到 hao";
            TextAt(g,two?"双拼 · 点按":hive?"蜂窝 · 滑动":"筷字 · 滑行",462,38,190,16,Mint);
            TextAt(g,step,462,82,193,22,Ice);
            if(two){
                TextAt(g,new[]{"先点声母","再点韵母","两键组成 hao","从候选中选字"}[stage],462,124,195,16,Muted);
            }else{
                Pill(g,462,125,150,32,15,down?Mint:Slate);
                TextAt(g,!down?(stage==0?"右扳机未按下":"右扳机已松开"):t<1.8f?"右扳机已按下":"保持按住",462,125,144,16,down?Deep:Ice);
            }
            int steps=two?4:5;
            for(int k=0;k<steps;k++)Pill(g,462+(k-(steps-1)*.5f)*32,166,25,4,2,k<=stage?Mint:Slate);
            float pitch=two?34:hive?34:32;
            PointF Pos(int i,bool home){
                float x,y;
                if(two){x=i<10?i-4.5f:i<19?i-14.25f:i-22.75f;y=i<10?1:i<19?0:-1;}
                else{
                    model.Position(i,hive,!home,out x,out y);
                    if(home && i==28 && hive){x=3.5f;y=-.75f*.8660254f;}
                }
                return new PointF((hive?181:two?183:210)+pitch*x,(hive?109:102)-pitch*y);
            }
            model.Reset();model.Hive=hive;
            int first=two?DoublePinyin.Keys.IndexOf('h'):Find(model,"h");
            PointF a=Pos(first,true),b=a,c=a;
            int target=first;
            if(stage>=1){
                if(two)target=DoublePinyin.Keys.IndexOf('c');
                else{model.Move(first);target=Find(model,"a");}
                b=Pos(target,false);c=b;
            }
            if(stage>=2 && !two){
                model.Move(target);target=Find(model,"hao");c=Pos(target,false);
            }
            // Advance the displayed keys only after the pointer has reached the next key.
            PointF cursor=stage==0?a:stage==1?b:c;
            if(!two){
                cursor=stage==0?a:stage==1?Along(a,b,Ease(2,reachA)):Along(b,c,Ease(4,reachHao));
                if(stage>0){
                    using(var pen=new Pen(Color.FromArgb((int)(210*(1-Ease(release,release+.5f))),Mint),4){
                        StartCap=LineCap.Round,EndCap=LineCap.Round}){
                        g.DrawLine(pen,a,stage==1?cursor:b);
                        if(stage>=2)g.DrawLine(pen,b,cursor);
                    }
                }
            }
            void Key(PointF pos,string text,Color face,float size){
                if(size<.04f)return;
                using(var path=Honey(pos.X,pos.Y,pitch*.55f*size))
                using(var brush=new SolidBrush(face))g.FillPath(brush,path);
                if(size>.65f && text!=" ")TextAt(g,text,pos.X,pos.Y,32,(text.Length>=4?10:text.Length==3?13:15)*size,Deep);
            }
            int count=two?27:Slip.Count;
            for(int i=0;i<count;i++){
                bool space=two?i==26:stage==0 && i==28;
                string key=space?" ":two?DoublePinyin.Keys[i].ToString().ToUpperInvariant():model.Label(i);
                if(string.IsNullOrEmpty(key))continue;
                var pos=Pos(i,stage==0);
                bool on=two && (i==target || stage>=1 && i==first);
                var color=on?Mint:space?Color.FromArgb(217,232,246):stage>0 && !two?Ice:Color.FromArgb(183,205,224);
                if(!two){
                    if(stage>0 && (pos==a || stage>=2 && pos==b || stage>=3 && pos==c))continue;
                    float scale=stage==1?Ease(press+.06f,press+.35f):
                        stage==2 && key!="u" && key!="o" && key!="e"?Ease(reachA,reachA+.28f):1;
                    Key(pos,key,color,scale);
                    if(!space)continue;
                }
                if(two)Pill(g,pos.X,pos.Y,31,31,6,color);

                if(space){
                    using(var pen=new Pen(Deep,1.7f))g.DrawLines(pen,new[]{new PointF(pos.X-7,pos.Y-2),new PointF(pos.X-7,pos.Y+2),new PointF(pos.X+7,pos.Y+2),new PointF(pos.X+7,pos.Y-2)});
                }else if(two && i==DoublePinyin.Keys.IndexOf('c')){
                    TextAt(g,"C",pos.X,pos.Y-6,28,13,Deep);TextAt(g,"ao",pos.X,pos.Y+7,28,11,Ocean);
                }else TextAt(g,key,pos.X,pos.Y,32,key.Length>=4?10:key.Length==3?13:15,Deep);
            }
            if(two && stage==3)return;
            if(!two){
                if(stage>=1)Key(a,"h",Mint,1);
                if(stage>=2)Key(b,"a",Mint,1);
                if(stage>=3)Key(c,"hao",Mint,1);
            }
            float radius=two?17+3*(float)Math.Sin(t*6):
                stage==0?32-15*Ease(.35f,press):17+13*Ease(release,release+.4f);
            float opacity=two?1:1-Ease(release,release+.4f);
            if(opacity<=0)return;
            using(var ring=new Pen(Color.FromArgb((int)(255*opacity),Gold),2.6f))g.DrawEllipse(ring,cursor.X-radius,cursor.Y-radius,2*radius,2*radius);
        }
    }
}
