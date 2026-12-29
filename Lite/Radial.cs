using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using VRPinyin.Kuaizi;

// A separate hive walks the same branches as sliding, without moving the keys.
sealed class RadialPage {
    internal readonly string Prefix;
    internal readonly bool Complete;
    internal readonly string[] Words;
    internal readonly string[] Labels;
    internal readonly RadialPage[] Next;
    internal readonly int Count;
    internal readonly string Anchor;
    internal RadialPage Parent{get;private set;}
    readonly double[] angles;
    const double Turn=2*Math.PI;
    internal double Angle(int n)=>angles[n];
    // Share boundaries halfway between neighbours, leaving genuinely empty
    // directions free so the user can still cancel by releasing there.
    double Gap(int i,int delta){
        if(Count==1)return Turn;
        return (delta*(angles[(i+Count+delta)%Count]-angles[i])+Turn)%Turn;
    }
    internal double Half(int i,int side)=>Math.Min(Math.PI/4,Math.Min(Gap(i,side)/2,Gap(i,-side)/2+Math.PI/18));
    internal int Sector(Vector2 stick){
        double direction=Math.Atan2(stick.X,stick.Y);
        for(int i=0;i<Count;i++){
            double d=Math.IEEERemainder(direction-angles[i],Turn);
            if(d>=-Half(i,-1) && d<Half(i,1))return i;
        }
        return -1;
    }
    sealed class Choice {
        internal string text,word;
        internal RadialPage next;
        internal double angle;
    }
    static Vector2 Key(string key){
        char c=key=="sh"?'i':key=="zh"?'u':key=="ch" || key=="ü"?'v':key[0];
        int x="qwertyuiop".IndexOf(c);
        if(x>=0)return new Vector2(x,0);
        x="asdfghjkl".IndexOf(c);
        if(x>=0)return new Vector2(x+.5f,-.8660254f);
        return new Vector2("zxcvbnm".IndexOf(c)+1,-1.7320508f);
    }
    double Bearing(string word){
        var origin=Key(Anchor);
        var sum=Vector2.Zero;
        for(int j=Prefix.Length;j<word.Length;j++){
            var target=Key(word[j].ToString());
            var d=target-origin;
            // The physical SH key occupies I. Use U -> I for shui.
            if(d==Vector2.Zero)d=target-Key(Prefix[Prefix.Length-1].ToString());
            if(d!=Vector2.Zero)sum+=Vector2.Normalize(d)*(j==Prefix.Length?7:j==Prefix.Length+1?2:1);
        }
        return Math.Atan2(sum.X,sum.Y);
    }
    // Only split overflowing pages. Keep the shortest valid syllable as
    // the provisional word, then offer its extensions in one more gesture.
    static void Group(List<Choice> items,string anchor){
        while(items.Count>8){
            Choice best=null;
            int size=0;
            foreach(var c in items){
                if(c.word==null || c.next!=null)continue;
                int n=0;
                foreach(var other in items)
                    if(other!=c && other.word!=null && other.word.StartsWith(c.word,StringComparison.Ordinal))n++;
                if(n>size){best=c;size=n;}
            }
            if(best==null)throw new InvalidOperationException("No shared syllable prefix");
            var children=items.FindAll(c=>c!=best && c.word!=null && c.word.StartsWith(best.word,StringComparison.Ordinal));
            foreach(var c in children)items.Remove(c);
            best.next=new RadialPage(best.word,children,true,anchor);
        }
    }
    RadialPage(string prefix,List<Choice> items,bool complete,string anchor){
        Group(items,anchor);
        Anchor=anchor;Complete=complete;
        Prefix=prefix;Count=items.Count;
        Labels=new string[Count];Words=new string[Count];Next=new RadialPage[Count];
        foreach(var item in items){
            item.angle=Bearing(item.next?.Prefix??item.word);
            if(item.next!=null)item.next.Parent=this;
        }
        items.Sort((a,b)=>a.angle!=b.angle?a.angle.CompareTo(b.angle):string.CompareOrdinal(a.text,b.text));
        angles=Arrange(items);
        for(int i=0;i<Count;i++){
            Labels[i]=items[i].text;Words[i]=items[i].word;Next[i]=items[i].next;
        }
    }
    // Fit ordered directions on a 5-degree grid with at least 45 degrees
    // between centres. Penalize crossing either keyboard axis. Computed once per page.
    static double[] Arrange(List<Choice> items){
        const int steps=72;
        const double unit=Turn/steps;
        int n=items.Count;
        const int gap=steps/8; // 45 degrees even on a full page.
        var cost=new double[n,steps];
        for(int i=0;i<n;i++){
            double target=items[i].angle/unit;
            double lo=Math.Floor(target/18)*18,hi=lo+18;
            for(int j=0;j<steps;j++){
                double d=Math.IEEERemainder(j-target,steps);
                double pos=target+d;
                double cross=Math.Max(0,Math.Max(lo-pos,pos-hi));
                if(Math.Abs(target-lo)<.001 || Math.Abs(target-hi)<.001)cross=0;
                double edge=Math.Min(2,Math.Min(target-lo,hi-target));
                double margin=Math.Max(0,Math.Max(lo+edge-pos,pos-hi+edge));
                // Prefer familiar cardinal and diagonal directions for near ties.
                double compass=Math.IEEERemainder(j,gap);
                cost[i,j]=d*d+8*cross*cross+5*margin*margin+.35*compass*compass;
            }
        }
        var result=new double[n];
        var prev=new double[steps];var curr=new double[steps];
        var back=new int[n,steps];
        double best=double.PositiveInfinity;
        // Try each starting direction. A running minimum over eligible
        // predecessors keeps each pass linear in the number of grid points.
        for(int start=0;start<steps;start++){
            if(cost[0,start]>=best)continue;
            for(int j=0;j<steps;j++)prev[j]=j==0?cost[0,start]:double.PositiveInfinity;
            for(int i=1;i<n;i++){
                int min=(i-1)*gap;
                for(int j=i*gap;j<=steps-(n-i)*gap;j++){
                    if(prev[j-gap]<prev[min])min=j-gap;
                    back[i,j]=min;
                    curr[j]=prev[min]+cost[i,(start+j)%steps];
                }
                var temp=prev;prev=curr;curr=temp;
            }
            for(int last=(n-1)*gap;last<=steps-gap;last++){
                if(prev[last]>=best)continue;
                best=prev[last];
                int k=last;
                for(int i=n-1;i>=0;i--){
                    result[i]=((start+k)%steps)*unit;
                    k=back[i,k];
                }
            }
        }
        return result;
    }
    internal RadialPage Before(string word){
        if(word==Prefix)return Parent;
        for(int i=0;i<Labels.Length;i++){
            if(Words[i]==word)return this;
            if(Next[i]!=null && word.StartsWith(Next[i].Prefix,StringComparison.Ordinal))return Next[i].Before(word);
        }
        return null;
    }
    static readonly Dictionary<string,RadialPage> pages=new Dictionary<string,RadialPage>();
    internal static RadialPage For(string root){
        if(pages.TryGetValue(root,out var cached))return cached;
        return pages[root]=Build(root,root);
    }
    static RadialPage Build(string root,string anchor){
        var model=new Slip{Hive=true};
        int start=0;
        while(start<Slip.Count && model.Label(start)!=root)start++;
        if(start==Slip.Count)throw new ArgumentException(root);
        model.Move(start);
        var items=new List<Choice>();
        bool complete=model.Complete;
        for(int i=0;i<Slip.Count;i++){
            string text=model.Label(i);
            if(text==null || model.Level(i)==3)continue;
            var item=new Choice{text=text};
            if(model.Level(i)==4)item.next=Build(text,anchor);
            else{
                model.Move(i);
                var ends=new List<Choice>();
                item.word=model.Preview;
                for(int j=0;j<Slip.Count;j++){
                    if(model.Label(j)==null || model.Level(j)!=2)continue;
                    ends.Add(new Choice{text=model.Label(j),word=model.Label(j)});
                }
                if(ends.Count>0)item.next=new RadialPage(model.Preview,ends,model.Complete,anchor);
                model.Reset();model.Move(start);
            }
            items.Add(item);
        }
        return new RadialPage(root,items,complete,anchor);
    }
}

sealed partial class App {
    bool RadialLayout=>layout==4 && language==0;
    bool ClickLayout=>!HexLayout || RadialLayout;
    readonly Surface rightWheel=new Surface("RightWheel",520,520,2),rightPrevious=new Surface("RightPrevious",520,520);
    WheelDirectionMark rightArrow;
    RadialPage radial;
    int rightIndex=-1;
    bool radialDirty,radialVisible,swapRight;
    float radialStart=-1,rightZoom=1,previousZoom=1;
    Reveal rightReveal;
    float rightFade;
    // Ignore the return path and require neutral after tracking loss or a page change.
    struct StickGesture {
        bool blocked,armed;
        internal void Cancel(){blocked=true;armed=false;}
        internal bool Step(Vector2 v,out bool release){
            release=false;
            if(v.LengthSquared()<.09f){
                release=armed;blocked=armed=false;
            }else if(!blocked && v.LengthSquared()>=.30f){armed=true;return true;}
            return false;
        }
    }
    StickGesture leftGesture,rightGesture;
    // Trigger confirmation lasts for this deflection only. Do not arm
    // release-to-select or hover-to-talk again until the stick is neutral.
    bool triggerSelection;
    const int StickVoice=-2;
    float micSince=-1;
    void CancelLeft(){
        triggerSelection=false;leftGesture.Cancel();wheelArrow.Observe(0,0);micSince=-1;
        if(spiral!=null)spiral.Step(0,0,Count,Basic);
        if(voiceSource==StickVoice)ReleaseVoice();
    }
    void LeftGesture(Vector2 v,bool confirm=false){
        if(voiceSource==StickVoice){
            if(v.LengthSquared()<.09f){CancelLeft();leftGesture=default;}
            return;
        }
        bool neutral=v.LengthSquared()<.09f;
        if(Submenu && neutral)waitForCenter=false;
        if(confirm || triggerSelection){
            if(v.LengthSquared()>=.30f)StepWheel(v.X,v.Y);
            int pick=spiral.Pointing?spiral.Index:-1;
            micSince=-1;
            if(confirm)Choose(pick,64);
            // Choose can change the page and cancel the previous gesture.
            leftGesture=default;
            triggerSelection=!neutral;
            if(neutral)StepWheel(0,0);
            return;
        }
        if(leftGesture.Step(v,out bool release)){
            StepWheel(v.X,v.Y);
            if(PushToTalk && Basic && !Submenu && spiral.Index==VoiceSlot){
                if(micSince<0)micSince=Time;
                if(Time-micSince>=.25f){micSince=float.PositiveInfinity;Choose(VoiceSlot,StickVoice);}
            }else micSince=-1;
        }else if(release){
            int index=spiral.Pointing?spiral.Index:-1;
            bool voice=micSince>=0;
            micSince=-1;
            StepWheel(0,0);
            if(!voice)Choose(index);
            else Tip("推向话筒并保持，松开结束");
        }
    }
    void CancelRight(){
        rightGesture.Cancel();rightArrow.Observe(0,0);
        if(rightIndex>=0){rightIndex=-1;radialDirty=true;}
    }
    bool RadialPrefix=>radial!=null && !radial.Complete;
    void BeginRadial(int i){
        bool replace=RadialPrefix;
        CloseRadial(true);CancelWork();tipUntil=0;
        ShowRadial(RadialPage.For(labels[i]),replace);
    }
    void ShowRadial(RadialPage page,bool replace=false){
        // Every confirmed step owns one provisional cell, including a bare initial.
        replace|=radial!=null;
        swapRight=radialVisible && rightWheel.Allocated;
        radial=page;rightArrow=default;rightIndex=-1;
        rightGesture=default;
        if(steam!=null && (!steam.Right.Valid || steam.Right.Stick.LengthSquared()>=.09f))rightGesture.Cancel();
        radialDirty=panelDirty=true;
        EnterRadial(page.Prefix,page.Anchor,replace);
    }
    bool UndoRadial(){
        RadialPage parent;
        if(radial!=null)parent=radial.Parent;
        else{
            if(doc.RadialAnchor==null)return false;
            parent=RadialPage.For(doc.RadialAnchor).Before(doc.Spelling.Substring(doc.Spelling.LastIndexOf(' ')+1));
        }
        CloseRadial(true);
        doc.Delete();
        if(parent!=null)ShowRadial(parent);
        else{
            if(doc.Count==0)Sync(false);else typing.Edit(Time);
            Change();
        }
        return true;
    }
    void EnterRadial(string word,string anchor,bool replace){
        if(replace && doc.RadialAnchor!=null)doc.Delete();
        doc.Type(word.Replace('ü','v').ToUpperInvariant(),anchor);typing.Edit(Time);Change();
    }
    void CloseRadial(bool keepPrefix=false){
        if(radial==null)return;
        bool discard=!keepPrefix && RadialPrefix && doc.RadialAnchor!=null;
        radial=null;rightIndex=-1;rightGesture=default;rightArrow=default;
        radialDirty=swapRight=false;panelDirty=true;
        if(discard){
            doc.Delete();
            if(doc.Count==0)Sync(false);
            Change();
        }
    }
    void ResetRadial(){
        CloseRadial();rightReveal=default;radialVisible=false;rightFade=0;
        radialStart=-1;rightZoom=previousZoom=1;rightWheel.Opacity=1;rightPrevious.Opacity=0;
    }
    void RightGesture(Vector2 v){
        if(rightGesture.Step(v,out bool release)){
            int n=radial.Sector(v);
            rightArrow.Observe(v.X,v.Y);
            if(n!=rightIndex){rightIndex=n;radialDirty=true;}
        }else if(release){
            rightArrow.Observe(0,0);
            radialDirty=true;
            if(rightIndex<0)return;
            var next=radial.Next[rightIndex];
            if(next!=null){ShowRadial(next);return;}
            var word=radial.Words[rightIndex];
            var anchor=radial.Anchor;
            CloseRadial(true);
            EnterRadial(word,anchor,true);
        }
    }
    static void DirectionArc(PlanePaint g,double angle,float inner){
        // The original Unity indicator used a tapered arc spanning ±0.58 radians.
        var points=new PointF[50];
        for(int j=0;j<=24;j++){
            float u=(j-12)/12f;
            points[j]=Polar(angle+u*.58,inner-7);
            points[49-j]=Polar(angle+u*.58,inner-6+6*(1-u*u));
        }
        using(var ink=new SolidBrush(Ocean)){
            g.FillPolygon(ink,points);
            double half=12/inner;
            g.FillPolygon(ink,new[]{Polar(angle-half,inner-3),Polar(angle,inner+11),Polar(angle+half,inner-3)});
        }
    }
    const float RightInner=68,RightOuter=199;
    static System.Drawing.Drawing2D.GraphicsPath RightSlice(RadialPage page,int i){
        const int steps=20;
        double left=page.Angle(i)-page.Half(i,-1),right=page.Angle(i)+page.Half(i,1);
        var points=new PointF[2*(steps+1)];
        for(int side=0;side<2;side++){
            float radius=side==0?RightOuter:RightInner+12;
            double trim=Math.Asin(SectorGap*.5/radius);
            for(int j=0;j<=steps;j++)
                points[side==0?j:points.Length-1-j]=Polar(left+trim+(right-left-2*trim)*j/steps,radius);
        }
        var path=new System.Drawing.Drawing2D.GraphicsPath();
        path.AddPolygon(points);return path;
    }
    static PointF RightLabel(RadialPage page,int i,out float width){
        double left=page.Half(i,-1),right=page.Half(i,1);
        double offset=page.Labels[i].Length<=2?0:(right-left)*.5;
        double angle=page.Angle(i)+offset;
        const float radius=144;
        // Fit horizontal text inside both radial edges and the outer circle.
        width=104;
        foreach(double edge in new[]{page.Angle(i)-left,page.Angle(i)+right}){
            double room=radius*Math.Abs(Math.Sin(angle-edge))-16*Math.Abs(Math.Sin(edge))-3;
            width=Math.Min(width,(float)(2*room/Math.Max(.01,Math.Abs(Math.Cos(edge)))));
        }
        return Polar(angle,radius);
    }
    void PaintRadial(){
        using(var g=rightWheel.VisualPaint())
        using(var bg=new SolidBrush(Color.FromArgb(212,142,171,192)))
        using(var center=new SolidBrush(Color.FromArgb(224,240,249)))
        using(var selected=new SolidBrush(Mint)){
            g.FillEllipse(bg,60,60,400,400);
            for(int i=0;i<radial.Count;i++){
                using(var path=RightSlice(radial,i))
                    g.FillPath(i==rightIndex?selected:Brushes.WhiteSmoke,path);
                var p=RightLabel(radial,i,out float width);
                Legend(g,radial.Labels[i],p.X,p.Y,width,39,Deep);
            }
            g.FillEllipse(center,260-RightInner,260-RightInner,2*RightInner,2*RightInner);
            var text=rightIndex<0?radial.Prefix:radial.Next[rightIndex]?.Prefix??radial.Words[rightIndex];
            Legend(g,text,260,260,106,34,Deep);
            if(rightArrow.Paint(Time,out double angle))DirectionArc(g,angle,RightInner);
        }
    }
    void RenderRadial(){
        if(radial==null && !radialVisible)return;
        float now=Time;
        if(radial!=null && (radialDirty || !rightWheel.Allocated || rightArrow.NeedsPaint(now))){
            if(swapRight){
                if(radialStart<0 || rightPrevious.Opacity<=rightWheel.Opacity)rightPrevious.SnapshotFrom(rightWheel);
                radialStart=now;swapRight=false;
            }
            PaintRadial();radialDirty=false;
            Mirror(rightRect);
        }
        float last=rightFade;
        rightFade=rightReveal.Step(radial!=null,false,now);
        radialVisible=radial!=null || rightFade>0;
        if(radialStart>=0){
            if(WheelBlend(now,radialStart,rightWheel,rightPrevious,out rightZoom,out previousZoom))radialStart=-1;
            Mirror(rightRect);
        }
        if(last!=rightFade)Mirror(rightRect);
    }
    void DrawRadial(bool visible,float fade){
        bool show=visible && radialVisible && rightWheel.Width>0;
        float width=.32f*(.88f+.12f*rightFade);
        rightPrevious.Center=rightWheel.Center+rightWheel.Normal*.0005f;
        rightPrevious.Right=rightWheel.Right;rightPrevious.Up=rightWheel.Up;rightPrevious.Normal=rightWheel.Normal;
        rightPrevious.Width=width*previousZoom;
        if(rightWheel.Width>0)rightWheel.Width=width*rightZoom;
        rightWheel.Draw(show,fade*rightFade);
        rightPrevious.Draw(show && radialStart>=0,fade*rightFade);
    }
    readonly Rectangle rightRect=new Rectangle(5,20,222,222);
}
