using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using VRPinyin.Kuaizi;

sealed partial class App {
    readonly Surface board=new Surface("Keyboard",1040,660,2),panel=new Surface("Preview",1000,360+PreviewExtra,2),
        wheel=new Surface("Wheel",520,520,2),dot=new Surface("Pointer",40,40),beam=new Surface("Guide",512,4);
    Surface[] surfaces;
    readonly Slip slip=new Slip{Hive=true};
    readonly Spiral mainWheel=new Spiral(),languageWheel=new Spiral();
    Spiral spiral=>Submenu?languageWheel:mainWheel;
    Composition doc=new Composition();
    const int VoiceSlot=1,KeyboardSlot=5;
    readonly string[] tools={"发送","语音","识屏翻译","常用语","翻译","英文","，","？"};
    readonly Vector2[] xy=new Vector2[51],size=new Vector2[51];
    readonly string[] labels=new string[51];
    static readonly Color Teal=Color.FromArgb(91,240,215),Ink=Color.FromArgb(12,23,40),Gold=Color.FromArgb(255,196,111),
        Muted=Color.FromArgb(171,198,221),Slate=Color.FromArgb(36,58,83);
    static readonly StringFormat Centered=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
        FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
    int layout=Options.HoneycombLayout,language,hover=-1,heldKey=-1;
    bool drawing,caps;
    bool Basic=>Submenu || doc.Labels.Count==0;
    int Count=>choosingPhrases?options.Phrases.Length:choosingLanguage?targets.Length:Basic?tools.Length:doc.Labels.Count;
    int Row=>Math.Max(0,Math.Min(spiral.Index-1,Count-3));
    const float PreviewCenter=500,PreviewPitch=52,PreviewLeft=16,PreviewRight=984;
    const int PreviewVisible=16;
    const int PreviewStep=58,PreviewExtra=2*PreviewStep;
    // All hit testing and painting share the same displayed row and document offsets.
    struct PreviewLine {
        public int From,Length;
        public PreviewLine(int from,int length){From=from;Length=length;}
    }
    System.Collections.Generic.List<PreviewLine> PreviewLines(out int caret,out int first){
        var rows=new System.Collections.Generic.List<PreviewLine>();
        int start=0;
        for(int i=0;i<doc.Count;i++){
            if(doc.At(i)=="\n" || doc.At(i)=="\r\n"){rows.Add(new PreviewLine(start,i-start));start=i+1;}
            else if(i-start==PreviewVisible){rows.Add(new PreviewLine(start,i-start));start=i;}
        }
        rows.Add(new PreviewLine(start,doc.Count-start));
        caret=rows.Count-1;
        while(caret>0 && rows[caret].From>doc.Cursor)caret--;
        first=Math.Max(0,Math.Min(previewFirst<0?caret-1:previewFirst,rows.Count-3));
        return rows;
    }
    int previewFirst=-1,previewDirection;
    float previewRepeat;
    bool InTextBox(Vector2 hit){
        float top=paintedPreviewTop+2,bottom=PreviewExtra+152;
        float x=Math.Max(0,Math.Abs(hit.X-PreviewCenter)-458);
        float y=Math.Max(0,Math.Max(top+26-hit.Y,hit.Y-bottom+26));
        return x*x+y*y<=26*26;
    }
    void PreviewStick(Vector2 v,bool enabled,float now){
        if(v.LengthSquared()<.09f){previewDirection=0;return;}
        if(!enabled || previewDirection==2){previewDirection=2;return;}
        if(Math.Abs(v.Y)<.62f || Math.Abs(v.Y)<=Math.Abs(v.X))return;
        int direction=v.Y>0?-1:1;
        if(previewDirection!=0 && now<previewRepeat)return;
        previewRepeat=now+(previewDirection==0?.5f:.32f);
        previewDirection=direction;
        var rows=PreviewLines(out _,out int first);
        int next=Math.Max(0,Math.Min(first+3*direction,rows.Count-3));
        if(first!=next){previewFirst=next;panelDirty=true;}
    }
    int paintedPreviewTop=PreviewExtra+62;
    static int PreviewCount(int rows)=>Math.Min(3,rows);
    static int PreviewTop(int rows)=>64-(PreviewCount(rows)-1)*PreviewStep;
    static float PreviewY(int row,int count)=>108-(count-1-row)*PreviewStep;
    void PlacePreview(Vector3 position,Vector3 eye){
        panel.Place(position,eye,.64f);
        panel.Center+=panel.Up*(PreviewExtra*.5f*.64f/panel.Canvas.Width);
    }
    void EditPreview(Vector2 p){
        var rows=PreviewLines(out _,out int first);
        int count=PreviewCount(rows.Count);
        int i=Math.Max(0,Math.Min(count-1,(int)Math.Floor((p.Y-PreviewY(0,count)+PreviewStep*.5f)/PreviewStep)));
        var line=rows[first+i];
        float u=(p.X-PreviewCenter)/PreviewPitch+line.Length*.5f;
        int at=(int)Math.Floor(u);
        if(at>=0 && at<line.Length && Math.Abs(u-at-.5)<.34)doc.Edit(line.From+at);
        else doc.Position(line.From+Math.Max(0,Math.Min(line.Length,(int)Math.Round(u))));
    }

    const float Pitch=68;
    // UI thread only. Animation uses fractional sizes, which must not grow the cache.
    static readonly Font[] pixelFonts=new Font[49];
    static void ClearPixelFonts(){
        for(int i=0;i<pixelFonts.Length;i++){
            pixelFonts[i]?.Dispose();
            pixelFonts[i]=null;
        }
    }
    static void TextAt(PlanePaint g,string text,float x,float y,float width,float fs,Color color){
        if(string.IsNullOrEmpty(text))return;
        int slot=(int)fs;
        bool reuse=slot>0 && slot<pixelFonts.Length && fs==slot;
        var f=reuse?pixelFonts[slot]:null;
        if(f==null){
            f=new Font("Microsoft YaHei UI",fs,FontStyle.Regular,GraphicsUnit.Pixel);
            if(reuse)pixelFonts[slot]=f;
        }
        try{
            using(var b=new SolidBrush(color))
                g.DrawString(text,f,b,new RectangleF(x-width/2,y-fs,width,fs*2),Centered);
        }finally{if(!reuse)f.Dispose();}
    }
    static void Pill(PlanePaint g,float x,float y,float w,float h,float r,Color c){
        using(var p=new GraphicsPath())
        using(var b=new SolidBrush(c)){
            float l=x-w/2,t=y-h/2,d=r*2;
            p.AddArc(l,t,d,d,180,90);p.AddArc(l+w-d,t,d,d,270,90);
            p.AddArc(l+w-d,t+h-d,d,d,0,90);p.AddArc(l,t+h-d,d,d,90,90);
            p.CloseFigure();g.FillPath(b,p);
        }
    }
    void Rect(int i,float x,float y,float w=1,float h=1){
        float d=DoubleLayout?94:language==1?54:78;
        xy[i]=new Vector2(520+x*d,330-y*d);size[i]=new Vector2(w*d-4,h*d-4);
    }
    void Arrange(){
        Array.Clear(labels,0,labels.Length);
        if(DoubleLayout){
            for(int i=0;i<26;i++){
                labels[i]=DoublePinyin.Keys[i].ToString();
                Rect(i,i<10?i-4.5f:i<19?i-14.25f:i-22.75f,i<10?1:i<19?0:-1);
            }
            labels[26]="空格";Rect(26,3.25f,-1);
        }else if(HexLayout){
            for(int i=0;i<Slip.Count;i++){
                labels[i]=!drawing && i==28?"空格":slip.Label(i);
                slip.Position(i,slip.Hive,drawing,out float x,out float y);
                if(slip.Hive && !drawing && i==28){x=3.5f;y=-.75f*.8660254f;}
                xy[i]=new Vector2(520+x*Pitch,330-y*Pitch);
            }
        }else if(language==1){
            for(int i=0;i<51;i++)labels[i]=Latin.Key(i,caps);
            for(int i=0;i<14;i++)Rect(i,i-6.5f,2);
            for(int i=0;i<13;i++)Rect(14+i,i-6,1);
            Rect(27,-6.25f,0,1.5f);
            for(int i=0;i<11;i++)Rect(28+i,i-5,0);
            Rect(39,6.25f,0,1.5f);
            for(int i=0;i<10;i++)Rect(40+i,i-4.5f,-1);
            Rect(50,0,-2,6);
        }else{
            Latin.Pad.CopyTo(labels,0);
            for(int i=0;i<7;i++)Rect(i,i%4-1.5f,2-i/4);
            Rect(7,1.5f,.5f,1,2);
            for(int i=0;i<6;i++)Rect(8+i,i%3-1.5f,-(i/3));
            Rect(14,1.5f,-1.5f,1,2);Rect(15,-1,-2,2);Rect(16,.5f,-2);
        }
        repaint=true;
    }
    int Hit(Vector2 pixel){
        float best=.334f;int result=-1;
        for(int i=0;i<labels.Length;i++){
            if(labels[i]==null)continue;
            var d=pixel-xy[i];
            if(!HexLayout){
                if(Math.Abs(d.X)<size[i].X/2 && Math.Abs(d.Y)<size[i].Y/2)return i;
            }else{
                float dist=d.LengthSquared()/(Pitch*Pitch);
                if(dist<best && (!slip.Hive || slip.AcceptHit(i,dist))){result=i;best=dist;}
            }
        }
        return result;
    }
    void PaintBoard(){
        if(!drawing || deck.IsEmpty)DeckBounds();
        float zoom=drawing?1:1-.12f*(float)Math.Pow(Math.Max(0,1-(Time-pageAt)*6),3);
        underHover=Rectangle.Empty;
        if(board.GpuPlane){PaintBoardGpuHover(zoom);return;}
        using(var g=board.VisualPaint()){
            Deck(g);
            for(int i=0;i<labels.Length;i++)PaintKey(g,i,drawing && i==slip.Selected,zoom);
        }
        PaintHover(zoom);
    }
    // Store only the pixels underneath one highlighted key. Keep the deck and the
    // other key faces intact when the pointer moves without changing layout.
    Rectangle underHover;
    byte[] tile=Array.Empty<byte>();
    void PaintBoardGpuHover(float zoom){
        using(var g=board.VisualPaint()){
            Deck(g);
            for(int i=0;i<labels.Length;i++)PaintKey(g,i,i==hover || drawing && i==slip.Selected,zoom);
        }
    }
    void TransferTile(bool restore){
        var region=underHover;
        int length=region.Width*region.Height*4;
        if(tile.Length<length)tile=new byte[length];
        var bitmap=board.Image;
        var data=bitmap.LockBits(region,restore?System.Drawing.Imaging.ImageLockMode.WriteOnly:
            System.Drawing.Imaging.ImageLockMode.ReadOnly,bitmap.PixelFormat);
        try{
            int stride=region.Width*4;
            for(int y=0;y<region.Height;y++){
                var row=IntPtr.Add(data.Scan0,y*data.Stride);
                if(restore)System.Runtime.InteropServices.Marshal.Copy(tile,y*stride,row,stride);
                else System.Runtime.InteropServices.Marshal.Copy(row,tile,y*stride,stride);
            }
        }finally{bitmap.UnlockBits(data);}
    }
    void PaintHover(float zoom){
        if(board.GpuPlane){PaintBoardGpuHover(zoom);return;}
        if(!underHover.IsEmpty){
            TransferTile(true);underHover=Rectangle.Empty;board.Dirty=true;
        }
        if(hover<0 || string.IsNullOrEmpty(labels[hover]) || drawing && hover==slip.Selected)return;
        var center=xy[hover];
        int d=board.Density;
        int w=HexLayout?42:(int)size[hover].X/2+6,h=HexLayout?42:(int)size[hover].Y/2+6;
        underHover=Rectangle.Intersect(board.Pixels,new Rectangle(((int)center.X-w)*d,((int)center.Y-h)*d,2*w*d,2*h*d));
        if(underHover.IsEmpty)return;
        TransferTile(false);
        using(var g=board.VisualPaint(false))PaintKey(g,hover,true,zoom);
    }
    void PaintKey(PlanePaint g,int i,bool selected,float scale){
        string label=labels[i];if(string.IsNullOrEmpty(label))return;
        var a=xy[i];
        KeyFace(g,i,label,selected,scale,out var fg);
        float width=HexLayout?56:size[i].X-5;
        if(DoubleLayout && label!="空格"){
            var initial=DoublePinyin.Initial(label);
            var hint=DoublePinyin.Hint(i);
            bool stacked=hint.Length>6;
            float yKey=a.Y-(stacked?21:hint==""?0:14)*scale;
            bool special=initial!=label;
            Legend(g,label.ToUpperInvariant(),a.X-(special?15:0)*scale,yKey,special?40:width,30*scale,fg);
            if(special)Legend(g,initial,a.X+17*scale,yKey,40,19*scale,selected?Ink:Iris);
            var accent=selected?Ink:Ocean;
            if(stacked){
                int split=hint.IndexOf('/');
                Legend(g,hint.Substring(0,split),a.X,a.Y+7*scale,width,18*scale,accent);
                Legend(g,hint.Substring(split+1),a.X,a.Y+27*scale,width,18*scale,accent);
            }else Legend(g,hint,a.X,a.Y+18*scale,width,19*scale,accent);
        }else if(label=="空格" || label=="回车" || label=="删" || label=="删字" || label=="Caps"){
            float unit=language==0?1.13f:Math.Min(1.4f,size[i].Y/50);
            var state=g.Save();
            g.TranslateTransform(a.X,a.Y);g.ScaleTransform(unit*scale,unit*scale);
            using(var pen=new Pen(fg,2.45f)){
                pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                if(label=="空格"){
                    float w=language==0?14:25;
                    g.DrawLines(pen,new[]{new PointF(-w,-5),new PointF(-w,5),new PointF(w,5),new PointF(w,-5)});
                }else if(label=="回车"){
                    g.DrawLines(pen,new[]{new Point(12,-9),new Point(12,3),new Point(-12,3)});
                    g.DrawLines(pen,new[]{new Point(-5,-4),new Point(-12,3),new Point(-5,10)});
                }else if(label=="Caps"){
                    var arrow=new[]{new Point(0,-12),new Point(11,-1),new Point(5,-1),new Point(5,5),
                        new Point(-5,5),new Point(-5,-1),new Point(-11,-1)};
                    if(caps)using(var fill=new SolidBrush(fg))g.FillPolygon(fill,arrow);
                    g.DrawPolygon(pen,arrow);g.DrawLine(pen,-6,11,6,11);
                }else{
                    g.DrawPolygon(pen,new[]{new Point(-14,0),new Point(-6,-10),new Point(13,-10),
                        new Point(13,10),new Point(-6,10)});
                    g.DrawLine(pen,-1,-4,7,4);g.DrawLine(pen,-1,4,7,-4);
                }
            }
            g.Restore(state);
        }else Legend(g,label,a.X,a.Y,width,Math.Min(language==1?26:label.Length>2?25:32,2*width/label.Length)*scale,fg);
    }
    void PaintPanel(){
        var rows=PreviewLines(out int caret,out int first);
        int count=PreviewCount(rows.Count);
        int extra=(count-1)*PreviewStep;
        paintedPreviewTop=PreviewTop(rows.Count)+PreviewExtra-2;
        using(var g=panel.VisualPaint()){
            g.TranslateTransform(0,PreviewExtra);
            string prompt=choosingPhrases?"常用语  ·  "+PhrasePreview(spiral.Index,24):Submenu?(options.AutoTranslate?"发送语言  ·  ":"翻译  ·  ")+targets[spiral.Index]:doc.Spelling+(radial!=null && !radial.Complete?"  "+radial.Prefix+" _":drawing?"  "+slip.Preview:firstCode!=""?"  "+DoublePinyin.Initial(firstCode)+" _":"");
            string statusText=Sending?outgoingPrompt:Quick?QuickPrompt:releaseHint?"请松开按键并让摇杆回中":voiceFeedback!=""?voiceFeedback:activity!=""?activity:Time<tipUntil?tip:prompt;
            if(!string.IsNullOrEmpty(statusText)){
                using(var family=new FontFamily("Microsoft YaHei UI"))
                using(var path=new GraphicsPath())
                using(var outline=new Pen(Ink,4){LineJoin=LineJoin.Round})
                using(var fill=new SolidBrush(Teal)){
                    path.AddString(statusText,family,(int)FontStyle.Regular,27,new RectangleF(25,2-extra,950,54),Centered);
                    g.DrawPath(outline,path);
                    g.FillPath(fill,path);
                }
            }
            Pill(g,PreviewCenter,108-extra*.5f,968,88+extra,26,Color.FromArgb(181,137,173,206));
            Pill(g,PreviewCenter,108-extra*.5f,965,85+extra,25,Deep);
            if(rows.Count>3){
                if(first>0)TextAt(g,"▲",952,PreviewY(0,count),44,23,Teal);
                if(first+count<rows.Count)TextAt(g,"▼",952,PreviewY(count-1,count),44,23,Teal);
            }
            for(int row=0;row<count;row++){
                var line=rows[first+row];
                float y=PreviewY(row,count);
                for(int i=0;i<line.Length;i++)
                    TextAt(g,doc.At(line.From+i),PreviewCenter+(i+.5f-line.Length*.5f)*PreviewPitch,y,PreviewPitch,43,doc.Pending(line.From+i)?Teal:Color.White);
                if(first+row==caret)using(var pen=new Pen(Mint,3){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                    float x=PreviewCenter+(doc.Cursor-line.From-line.Length*.5f)*PreviewPitch;
                    g.DrawLine(pen,x,y-25,x,y+25);
                }
            }
            if(!Basic)PaintCandidates(g);
        }
    }
    const float RowHeight=61,RowTop=161.5f;
    float shownRow,slideStart,slideAt;
    int targetRow;
    bool sliding,resetRows=true;
    void UpdateRows(float now){
        int next=Basic?0:Row;
        if(resetRows || Basic){
            shownRow=targetRow=next;sliding=resetRows=false;
            return;
        }
        if(next!=targetRow){
            targetRow=next;slideAt=now;
            slideStart=targetRow+Math.Max(-3,Math.Min(3,shownRow-targetRow));
            sliding=true;
        }
        if(!sliding)return;
        float u=Math.Max(0,Math.Min(1,(now-slideAt)/.135f));
        shownRow=targetRow+(slideStart-targetRow)*(1-u)*(1-u)*(1-u);
        if(u>=1){sliding=false;shownRow=targetRow;}
        panelDirty=true;
    }
    int CandidateAt(float y){
        if(Basic || y<RowTop || y>=RowTop+3*RowHeight)return -1;
        int index=(int)Math.Floor(shownRow+(y-RowTop)/RowHeight);
        return index<Count?index:-1;
    }
    void PaintCandidates(PlanePaint g){
        var state=g.Save();
        g.SetClip(new RectangleF(30,RowTop,940,3*RowHeight));
        using(var family=new FontFamily("Microsoft YaHei UI"))
        using(var outline=new Pen(Color.FromArgb(238,12,27,47),4.4f){LineJoin=LineJoin.Round})
        using(var selected=new SolidBrush(Mint)){
            for(int i=(int)shownRow;i<Count && i<shownRow+3;i++){
                var label=doc.Labels[i];
                if(string.IsNullOrEmpty(label))continue;
                float y=RowTop+(i-shownRow+.5f)*RowHeight;
                float em=Math.Min(38,920f/label.Length);
                using(var path=new GraphicsPath()){
                    path.AddString(label,family,(int)FontStyle.Regular,em,new PointF(500,y),Centered);
                    g.DrawPath(outline,path);
                    g.FillPath(i==spiral.Index?selected:Brushes.White,path);
                }
            }
        }
        g.Restore(state);
    }
}
