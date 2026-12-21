using System;
using System.Drawing;
using System.Drawing.Drawing2D;

sealed partial class App {
    ScanSession photoNotice;
    bool noticeHidden;
    float nextDot;
    int dots;
    bool HasTranslation=>photoNotice!=null && photoNotice.translation!="";
    void HideNotice(){noticeHidden=true;DropNotice();}
    Surface noticePanel;
    void DropNotice(){
        noticePanel?.Dispose();noticePanel=null;noticePages=null;
    }
    // Closing the keyboard is not a dismissal. Keep only the in-flight job,
    // result and text pagination. A selection without a crop cannot resume.
    void ParkScan(){
        if(scan!=null){
            if(!scan.detail){CloseScan();return;}
            bool hidden=noticeHidden;
            MinimizeScan(scan);noticeHidden=hidden;
        }
        noticePanel?.Dispose();noticePanel=null;
        if(photoNotice!=null){
            photoNotice.dirty=true;
            noticePages?.Stick(System.Numerics.Vector2.Zero,false,Time);
        }
    }
    void MinimizeScan(ScanSession s){
        // The worker owns an independent crop. Never hold the mirror or the
        // full-size preview while waiting for a remote response.
        if(s.page!=null)s.savedCenter=s.page.Center;
        ReleaseMirror(s);
        s.preview?.Dispose();s.preview=null;
        s.frame?.Dispose();s.frame=null;
        s.page?.Dispose();s.page=null;
        noticeHidden=false;dots=0;nextDot=0;s.detail=true;s.dragging=s.moving=s.gripReady=false;
        s.selection=s.picture=Rectangle.Empty;
        s.dirty=true;photoNotice=s;scan=null;
        CancelLeft();CancelRight();blockButtons=true;held=leftTrigger=false;
        grip=lastActions=0;lastTap=-10;redraw=repaint=true;
        MemoryEvent("ocr-notice");
    }
    void RestoreDetail(){
        DropNotice();
        scan=photoNotice;photoNotice=null;
        scan.down=scan.dirty=true;scan.nextPaint=scan.scrollAt=0;
    }
    void LeaveScanPage(ScanSession s){
        CloseScan();
    }
    void DrawNotice(bool visible,float fade){
        if(photoNotice==null || noticeHidden)return;
        if(!visible){noticePanel?.Draw(false);return;}
        if(noticePanel==null){
            noticePanel=new Surface("PhotoNotice",458,215,2);
            noticePanel.Connect(2);photoNotice.dirty=true;
        }
        if(photoNotice.work!=null && Time>=nextDot){
            dots=dots%3+1;nextDot=Time+.5f;photoNotice.dirty=true;
        }
        if(noticePages!=null && noticePages.Count>1 && noticePages.NeedsPaint(Time,radial!=null))
            photoNotice.dirty=true;
        if(photoNotice.dirty){
            var busy=photoNotice.work!=null;
            string msg=busy?(!photoNotice.vision && photoNotice.source==""?"正在识别":"正在翻译")+new string('.',dots):
                photoNotice.translation!=""?photoNotice.translation:photoNotice.status;
            using(var g=noticePanel.Paint()){
                if(HasTranslation && noticePages==null){
                    noticePages=new NoticePages(g,msg);
                    noticePages.NeedsPaint(Time,radial!=null);
                }
                if(noticePages!=null && noticePages.Count>1)noticePages.Paint(g,Time);
                else PaintNotice(g,229,0,msg,busy);
            }
            photoNotice.dirty=false;
        }
        var panel=noticePanel;
        float unit=wheel.Width/520f;
        panel.Right=wheel.Right;panel.Up=wheel.Up;panel.Normal=wheel.Normal;
        panel.Width=panel.Canvas.Width*unit;
        panel.Center=wheel.Center-wheel.Up*(((Count>8?270:224)+panel.Canvas.Height/2)*unit);
        panel.Draw(true,fade);
    }
    static void PaintNotice(Graphics g,float x,float y,string msg,bool busy){
        using(var f=new Font("Microsoft YaHei UI",23,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var fmt=new StringFormat(StringFormat.GenericTypographic)){
            fmt.Trimming=StringTrimming.EllipsisCharacter;fmt.FormatFlags|=StringFormatFlags.LineLimit;
            string measure=busy?msg.TrimEnd('.')+"...":msg;
            float w=Math.Max(40,Math.Min(368,(float)Math.Ceiling(g.MeasureString(measure,f,10000,fmt).Width)+2));
            float h=(float)Math.Ceiling(g.MeasureString(measure,f,(int)w,fmt).Height);
            h=Math.Min(h,(float)Math.Ceiling(f.GetHeight(g)*5));
            float width=w+48,height=h+32;
            using(var path=RoundRect(x,y+height/2,width,height,21))
            using(var fill=new SolidBrush(Color.FromArgb(239,245,251,255)))
            using(var ink=new SolidBrush(Deep))
            using(var pen=new Pen(Color.FromArgb(200,255,255,255),1.4f)){
                g.FillPath(fill,path);g.DrawPath(pen,path);
                g.DrawString(msg,f,ink,new RectangleF(x-width/2+24,y+16,w,h+2),fmt);
            }
        }
    }
}
