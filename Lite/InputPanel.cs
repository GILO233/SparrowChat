using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class App {
    const int MouseActivate=0x21,NoActivate=3,LeftDown=0x201,LeftUp=0x202,LeftDouble=0x203,MouseMoveMessage=0x200;
    static Point MousePoint(Message m)=>new Point(unchecked((short)m.LParam.ToInt64()),unchecked((short)(m.LParam.ToInt64()>>16)));
    // Both the top-level window and its keys must be passive. Explicit voice
    // and tray activation still use SetForegroundWindow on the same HWND.
    // Only the receiver uses native monitor pixels. Restore the caller's context
    // before any settings, tray or overlay windows are created.
    readonly struct PanelPixels:IDisposable {
        [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")]static extern int GetDpiForWindow(IntPtr window);
        readonly IntPtr previous;
        PanelPixels(IntPtr prior){previous=prior;}
        public static PanelPixels Enter(){
            try{return new PanelPixels(SetThreadDpiAwarenessContext(new IntPtr(-4)));} // per-monitor v2
            catch(EntryPointNotFoundException){return default;}
        }
        public int Dpi(IntPtr window)=>previous==IntPtr.Zero?96:Math.Max(96,GetDpiForWindow(window));
        public void Dispose(){if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);}
    }
    sealed class InputPanel:Form {
        internal int PanelDpi{get;private set;}=96;
        int Px(int logical)=>(logical*PanelDpi+48)/96;
        protected override void SetVisibleCore(bool value){
            using(PanelPixels.Enter())base.SetVisibleCore(value);
        }
        internal void LayoutPixels(int dpi,Point origin){
            PanelDpi=dpi;
            SuspendLayout();
            try{
                Bounds=new Rectangle(origin,new Size(Px(394),Px(104)));
                foreach(Control c in Controls){
                    if(c is PanelKey key){
                        int left=18+124*key.Index;
                        key.Bounds=Rectangle.FromLTRB(Px(left),Px(18),Px(left+110),Px(86));
                    }else if(c is TextBox)c.SetBounds(1,ClientSize.Height-2,1,1);
                }
                if(dragging)grab=PointToClient(Cursor.Position);
            }finally{ResumeLayout(false);}
            Invalidate(true);
        }
        Point grab;
        bool dragging;
        protected override bool ShowWithoutActivation=>true;
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000000;return p;} // WS_EX_NOACTIVATE
        }
        protected override void OnClientSizeChanged(EventArgs e){
            base.OnClientSizeChanged(e);
            int w=ClientSize.Width,h=ClientSize.Height;
            if(w<4 || h<4)return;
            using(var path=RoundRect(w*.5f,h*.5f,w,h,Px(22)))Region=new Region(path);
        }
        protected override void OnMouseCaptureChanged(EventArgs e){
            dragging=false;base.OnMouseCaptureChanged(e);
        }
        protected override void WndProc(ref Message m){
            switch(m.Msg){
                case 0x02E0: // WM_DPICHANGED, suggested screen origin
                    LayoutPixels((int)(m.WParam.ToInt64()&65535),
                        new Point(Marshal.ReadInt32(m.LParam),Marshal.ReadInt32(m.LParam,4)));
                    m.Result=IntPtr.Zero;return;
                case MouseActivate:m.Result=(IntPtr)NoActivate;return;
                case LeftDown:case LeftDouble:
                    grab=MousePoint(m);Capture=true;dragging=true;return;
                case MouseMoveMessage:
                    if(!dragging)break;
                    var mouse=PointToScreen(MousePoint(m));
                    var area=Screen.FromPoint(mouse).WorkingArea;
                    Location=new Point(Math.Max(area.Left,Math.Min(area.Right-Width,mouse.X-grab.X)),
                        Math.Max(area.Top,Math.Min(area.Bottom-Height,mouse.Y-grab.Y)));
                    return;
                case LeftUp:dragging=false;Capture=false;return;
            }
            base.WndProc(ref m);
        }
    }
    sealed class PanelKey:Control {
        public readonly int Index;
        bool hot,down;
        readonly Timer backspace;
        IntPtr pressWindow;
        long pressedAt;
        double nextRepeat,period;
        internal static double RepeatPeriod(int speed)=>1000.0/(2.5+27.5*speed/31.0);
        bool WithinRim(Point p){
            var bounds=ClientRectangle;
            int margin=(18*Width+55)/110;
            bounds.Inflate(margin,margin);
            return bounds.Contains(p);
        }
        void StopKey(){
            backspace?.Stop();down=false;
            if(Capture)Capture=false;
            Invalidate();
        }
        internal void RepeatBackspace(Point point,bool pressed,double elapsed){
            if(!down || !Capture || !pressed || !WithinRim(point) || GetForegroundWindow()!=pressWindow){
                StopKey();return;
            }
            if(elapsed<nextRepeat)return;
            // Use elapsed time rather than counting Windows timer ticks. Skip missed repeats.
            nextRepeat+=period;
            if(nextRepeat<=elapsed)nextRepeat=elapsed+period;
            OnClick(EventArgs.Empty);
        }
        protected override void Dispose(bool disposing){
            if(disposing)backspace?.Dispose();
            base.Dispose(disposing);
        }
        public PanelKey(int index){
            Index=index;TabStop=false;Cursor=Cursors.Hand;
            if(index==2){
                backspace=new Timer{Interval=10};
                backspace.Tick+=(s,e)=>{
                    using(PanelPixels.Enter())
                        RepeatBackspace(PointToClient(Cursor.Position),(MouseButtons&MouseButtons.Left)!=0,
                            (System.Diagnostics.Stopwatch.GetTimestamp()-pressedAt)*1000.0/System.Diagnostics.Stopwatch.Frequency);
                };
            }
            Text=new[]{"复制","粘贴","退格"}[index];
            AccessibleRole=AccessibleRole.PushButton;AccessibleName=Text;
            SetStyle(ControlStyles.Selectable,false);
            DoubleBuffered=true;
        }
        protected override void WndProc(ref Message m){
            switch(m.Msg){
                case MouseActivate:m.Result=(IntPtr)NoActivate;return;
                case LeftDown:case LeftDouble:
                    Capture=true;down=true;
                    if(backspace!=null){
                        pressWindow=GetForegroundWindow();
                        nextRepeat=250*(1+SystemInformation.KeyboardDelay);
                        period=RepeatPeriod(SystemInformation.KeyboardSpeed);
                        pressedAt=System.Diagnostics.Stopwatch.GetTimestamp();
                        backspace.Start();
                        OnClick(EventArgs.Empty);
                    }
                    Invalidate();return;
                case MouseMoveMessage:
                    if(backspace!=null && down && !WithinRim(MousePoint(m))){StopKey();return;}
                    break;
                case LeftUp:
                    bool invoke=down && backspace==null && ClientRectangle.Contains(MousePoint(m));
                    StopKey();
                    if(invoke)OnClick(EventArgs.Empty);
                    return;
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;Invalidate();}
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);backspace?.Stop();down=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=Height/68f;
            var original=g.Save();
            g.ScaleTransform(Width/110f,scale);
            bool lit=hot || down;
            var fg=lit?Ink:Index==2?Color.FromArgb(255,195,167):Teal;
            using(var path=new GraphicsPath())
            using(var fill=new SolidBrush(down?Color.White:hot?Teal:Slate))
            using(var pen=new Pen(fg,2){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}){
                path.AddArc(0,0,24,24,180,90);path.AddArc(85,0,24,24,270,90);
                path.AddArc(85,43,24,24,0,90);path.AddArc(0,43,24,24,90,90);
                path.CloseFigure();g.FillPath(fill,path);
                g.TranslateTransform(55,21);
                if(Index==0){
                    g.DrawRectangle(pen,-5,-6,14,17);
                    g.DrawLines(pen,new[]{new Point(-10,5),new Point(-10,-11),new Point(4,-11)});
                }else if(Index==1){
                    g.DrawLines(pen,new[]{new Point(-6,-8),new Point(-9,-8),new Point(-9,11),new Point(9,11),new Point(9,-8),new Point(6,-8)});
                    g.DrawRectangle(pen,-5,-11,10,5);g.DrawLine(pen,-4,0,4,0);g.DrawLine(pen,-4,5,2,5);
                }else{
                    g.DrawPolygon(pen,new[]{new Point(-15,0),new Point(-7,-10),new Point(12,-10),new Point(12,10),new Point(-7,10)});
                    g.DrawLine(pen,-2,-4,6,4);g.DrawLine(pen,-2,4,6,-4);
                }
                g.Restore(original);
                using(var label=new Font(Font.FontFamily,Font.SizeInPoints*96f/72*scale,Font.Style,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,Text,label,new Rectangle(0,Height/2,Width,(int)(29*scale)),lit?Ink:Color.White,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
        }
    }
    Func<int[],int> panelDispatch=VoiceKeySender.SendPanel;
    void PressPanelKey(int index){
        if(!testing && (!FreeModifiers() || GetForegroundWindow()==IntPtr.Zero))return;
        int key=(int)(index==0?Keys.C:index==1?Keys.V:Keys.Back);
        if(!testing && GetAsyncKeyState(key)<0)return;
        // Send one batch, without a focus switch or any reference to the VR draft.
        var keys=index==2?new[]{key,-key}:new[]{17,key,-key,-17};
        int sent=panelDispatch(keys);
        if(sent>0 && sent<keys.Length){
            int pending=Math.Min(sent,keys.Length-sent);
            panelDispatch(pending==2?new[]{-key,-17}:new[]{keys[keys.Length-1]});
        }
    }
}
