using System;
using System.Drawing;
using System.Drawing.Imaging;

sealed partial class App {
    // Only one small snapshot per page change. The compositor animates the two
    // planes without redrawing or uploading the text on each animation frame.
    readonly Surface oldWheel=new Surface("WheelPrevious",520,520){Opacity=0};
    const float WheelDuration=.18f;
    float wheelStart=-1,wheelZoom=1,oldZoom=1;
    int wheelPage=-1;
    void FinishWheel(){
        wheelStart=-1;wheelZoom=oldZoom=1;
        oldWheel.Opacity=0;wheel.Opacity=1;
    }
    void UpdateWheel(){
        int page=choosingPhrases?3:Submenu?2:Basic?0:1;
        bool swap=wheelPage>=0 && (page!=wheelPage || page==1 && continuing);
        if(swap && (!wheel.GpuPlane || wheel.GpuReady) && !compact && (steam==null || steam.Visible)){
            // On fast consecutive choices keep whichever layer is more visible.
            if(wheelStart<0 || oldWheel.Opacity<=wheel.Opacity){
                oldWheel.SnapshotFrom(wheel);
            }
            wheelStart=Time;
        }
        if(!waiting)continuing=false;
        wheelPage=page;
        PaintWheel();Mirror(wheelRect);
    }
    void AnimateWheel(float now){
        if(wheelStart<0)return;
        if(WheelBlend(now,wheelStart,wheel,oldWheel,out wheelZoom,out oldZoom))wheelStart=-1;
        Mirror(wheelRect);
    }
    static bool WheelBlend(float now,float start,Surface current,Surface previous,out float zoom,out float priorZoom){
        float u=Math.Max(0,(now-start)/WheelDuration);
        if(u>=1){zoom=priorZoom=current.Opacity=1;previous.Opacity=0;return true;}
        else{
            float ease=1-(1-u)*(1-u)*(1-u);
            float blend=u*u*(3-2*u);
            zoom=.94f+.06f*ease;
            priorZoom=1-.045f*blend;
            current.Opacity=Math.Min(1,blend*1.6f);
            previous.Opacity=Math.Min(1,(1-blend)*1.25f);
        }
        return false;
    }
    void VerifyWheelTransition(){
        Render();FinishWheel();
        int first=-1;
        for(int i=0;i<Count;i++)if(doc.Labels[i]=="吃"){first=i;break;}
        if(first<0)throw new Exception("Missing first syllable");
        wheel.Dirty=panel.Dirty=false;
        Choose(first);Render();
        if(!waiting || wheelPage!=1 || wheel.Dirty || panel.Dirty)
            throw new Exception("Intermediate candidate page");
        var until=Time+5;
        while(waiting && Time<until){System.Threading.Thread.Sleep(10);PollEngine();}
        Render();
        if(waiting || wheelPage!=1 || wheelStart<0 || !oldWheel.Dirty || doc.Text!="吃火锅")
            throw new Exception("Suffix transition");
        float start=wheelStart;
        wheel.Dirty=oldWheel.Dirty=false;
        AnimateWheel(start+.09f);
        if(oldWheel.Opacity<=0 || wheel.Opacity<=0 || wheel.Dirty || oldWheel.Dirty)
            throw new Exception("Transition blending");
        AnimateWheel(start+.20f);
        if(wheel.Opacity!=1 || oldWheel.Opacity!=0 || wheelStart>=0)
            throw new Exception("Transition end");
        Log("Rime first syllable, no transient tool frame, wheel blend and settle passed");
    }
    void DrawWheels(bool visible,float fade){
        if(!visible)FinishWheel();
        oldWheel.Center=wheel.Center+wheel.Normal*.0005f;
        oldWheel.Right=wheel.Right;oldWheel.Up=wheel.Up;oldWheel.Normal=wheel.Normal;
        float width=.32f*(.88f+.12f*fade);
        oldWheel.Width=width*oldZoom;
        wheel.Width=width*wheelZoom;
        wheel.Draw(visible,fade);
        oldWheel.Draw(visible && wheelStart>=0,fade);
    }
    void DrawWheelPreview(Graphics g,Rectangle rect,Surface current,Surface previous,float zoomNow,float zoomBefore,float fade){
        if(current.Opacity==1 && previous.Opacity==0 && fade==1){g.DrawImage(current.Image,rect);return;}
        void Layer(Surface surface,float zoom){
            if(surface.Opacity<=0)return;
            int inset=(int)Math.Round(rect.Width*(1-zoom)*.5f);
            var area=Rectangle.Inflate(rect,-inset,-inset);
            using(var attr=new ImageAttributes()){
                attr.SetColorMatrix(new ColorMatrix{Matrix33=surface.Opacity*fade});
                g.DrawImage(surface.Image,area,0,0,surface.Image.Width,surface.Image.Height,GraphicsUnit.Pixel,attr);
            }
        }
        Layer(current,zoomNow);Layer(previous,zoomBefore);
    }
}
