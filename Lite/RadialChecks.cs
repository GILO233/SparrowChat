using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using VRPinyin.Kuaizi;

sealed partial class App {
    int VerifyRadial(){
        testing=true;
        SetLayout(4);
        if(new Options{Layout=4}.Upgrade().Layout!=4)throw new Exception("Layout lost");
        var words=new HashSet<string>();
        int pages=0;
        void Inspect(RadialPage page){
            if(page.Complete)words.Add(page.Prefix);
            pages++;
            if(page.Count<1 || page.Count>8)throw new Exception(page.Prefix);
            for(int i=0;i<page.Count;i++){
                double a=page.Angle(i);
                if(page.Sector(new Vector2((float)Math.Sin(a),(float)Math.Cos(a)))!=i)throw new Exception("Angle "+page.Prefix);
                var point=RightLabel(page,i,out float width);
                if(width<38 || page.Sector(new Vector2(point.X-260,260-point.Y))!=i)throw new Exception("Label "+page.Prefix);
                for(int j=0;j<i;j++)
                    if(Math.Abs(Math.IEEERemainder(a-page.Angle(j),2*Math.PI))<Math.PI/4-1e-6)throw new Exception("Spacing "+page.Prefix);
                if(page.Half(i,-1)+page.Half(i,1)<Math.PI/4-1e-6)throw new Exception("Width "+page.Prefix);
                foreach(double edge in new[]{a-Math.PI/8+.0001,a+Math.PI/8-.0001})
                    if(page.Sector(new Vector2((float)Math.Sin(edge),(float)Math.Cos(edge)))!=i)throw new Exception("Hit width "+page.Prefix);
                if(page.Prefix=="x" && !(point.X>260 && point.Y<260))throw new Exception("X direction");
                if(page.Next[i]!=null && page.Next[i].Parent!=page)throw new Exception("Parent");
                if(page.Next[i]!=null)Inspect(page.Next[i]);
                else words.Add(page.Words[i]);
            }
        }
        foreach(var s in labels)if(s!=null && s!="空格")Inspect(RadialPage.For(s));
        var expected=Slip.Syllables.Split(' ');
        if(!words.SetEquals(expected))throw new Exception("Coverage "+string.Join(",",expected.Except(words))+" extra "+string.Join(",",words.Except(expected)));
        Log("Radial "+words.Count+" checked pages="+pages);
        void Tap(string label){
            int i=Array.IndexOf(labels,label);
            var p=xy[i];
            Pointer(p,Surface.Miss,true);
            if(radial==null || radial.Prefix!=label || drawing || BoardPressAt(i)<=0)throw new Exception("Unexpected glide");
            Pointer(p,Surface.Miss,false);
            if(labels[i]!=label || radial.Prefix!=label)throw new Exception("Moved "+label);
        }
        void Select(string key){
            int n=Array.IndexOf(radial.Labels,key);
            if(n<0)throw new Exception("No "+key);
            double a=radial.Angle(n);
            RightGesture(new Vector2((float)Math.Sin(a),(float)Math.Cos(a)));
            if(rightIndex!=n)throw new Exception("Bad index "+key);
            PaintRadial();SnapshotImage(rightWheel.Image,"stick-"+radial.Prefix+"-"+key+".png");
            RightGesture(Vector2.Zero);
        }
        StartEngine(CurrentEngine);
        Tap("h");
        if(!waiting || doc.RimeCode!="h" || panelIme==null)throw new Exception("Missing first-letter IME request");
        var focusDeadline=Time+3;
        while(panelIme.Error==null && Time<focusDeadline)System.Threading.Thread.Sleep(10);
        // The offline TSF host is deliberately hidden. Reaching its focus guard
        // proves the initial alone starts activation without sending desktop keys.
        if(panelIme.Error!="输入面板未获焦点")throw new Exception("First-letter focus guard");
        Log("Radial initial reached TSF focus guard");
        Command("删");
        StartEngine(LightEngine);
        Tap("x");
        var first=radial;
        RightGesture(-Vector2.UnitX);RightGesture(Vector2.Zero);
        if(first!=radial || doc.Count!=1 || doc.RimeCode!="x" || !waiting)throw new Exception("Empty sector");
        void Candidates(string code){
            if(doc.RimeCode!=code || !waiting)throw new Exception("Missing radial request "+code);
            var deadline=Time+5;
            while(waiting && Time<deadline){System.Threading.Thread.Sleep(10);PollEngine();}
            if(waiting || Basic || currentEngine!=LightEngine || doc.Count!=1)throw new Exception("No live candidates "+code);
        }
        Candidates("x");
        Tap("h");Candidates("h");
        Select("a");Candidates("ha");
        Select("hao");Candidates("hao");
        Command("删");Candidates("ha");
        Command("删");Candidates("h");
        if(!BackAction() || doc.Count!=0 || waiting)throw new Exception("Cancel initial");
        Tap("n");Candidates("n");
        Choose(0);
        if(radial!=null || doc.Count!=1 || doc.RimeCode!=null || doc.Text=="…")throw new Exception("Commit initial");
        doc.Clear();Change();
        Log("Radial prefix candidates, replacement, backspace, cancel and selection passed");
        Tap("sh");RenderRadial();
        Select("u");RenderRadial();
        if(radialStart<0 || !rightPrevious.Allocated)throw new Exception("Missing transition");
        if(radial.Count!=7 || radial.Labels.Contains("shu") || doc.RimeCode!="shu")throw new Exception("shu");
        Tap("b");Tap("sh");Select("u");Select("shui");
        if(radial!=null || doc.RimeCode!="shu'shui")throw new Exception("replace "+doc.RimeCode);
        Tap("h");Select("a");Select("hao");
        Command("删");
        if(radial?.Prefix!="ha" || doc.RimeCode!="shu'shui'ha")throw new Exception("Undo hao "+doc.RimeCode);
        Command("删");
        if(radial?.Prefix!="h" || doc.RimeCode!="shu'shui'h")throw new Exception("Undo ha");
        Command("删");
        if(radial!=null || doc.RimeCode!="shu'shui")throw new Exception("Undo h");
        foreach(string root in new[]{"j","q","x"}){
            Tap(root);Select("i");Select(root+"ia");
            if(doc.RimeCode!="shu'shui'"+root+"ia" || radial.Count!=3)throw new Exception("Group "+root);
            Select(root+"iang");
            if(doc.RimeCode!="shu'shui'"+root+"iang" || radial!=null)throw new Exception("Extension");
            foreach(string prefix in new[]{root+"ia",root+"i",root,""}){
                Command("删");
                if((radial?.Prefix??"")!=prefix)throw new Exception("Undo "+prefix);
            }
            if(doc.RimeCode!="shu'shui")throw new Exception("Undo changed previous syllable");
        }
        Tap("l");Select("i");
        if(radial.Count!=8)throw new Exception("Unexpected grouping");
        Select("liang");
        Tap("t");RightGesture(Vector2.UnitX);CancelRight();RightGesture(Vector2.Zero);
        if(radial.Prefix!="t")throw new Exception("Tracking loss");
        CloseRadial();doc.Clear();Change();
        Tap("sh");Select("u");
        var until=Time+5;
        while(waiting && Time<until){System.Threading.Thread.Sleep(10);PollEngine();}
        if(waiting || Basic)throw new Exception("No provisional candidates");
        LeftGesture(Vector2.Zero);
        LeftGesture(Vector2.UnitY);
        if(radial==null || doc.RimeCode!="shu")throw new Exception("Committed before neutral");
        LeftGesture(Vector2.Zero);
        if(radial!=null || doc.Count!=1 || doc.RimeCode!=null)throw new Exception("Candidate release");
        Log("Standalone shu confirmed with left stick and live light engine");
        doc.Clear();Change();Tap("h");Select("a");Select("hao");
        until=Time+5;
        while(waiting && Time<until){System.Threading.Thread.Sleep(10);PollEngine();}
        if(waiting || Basic)throw new Exception("Missing hao candidates");
        LeftGesture(Vector2.Zero);LeftGesture(Vector2.UnitY,true);LeftGesture(Vector2.Zero);
        if(doc.Count!=1 || doc.RimeCode!=null)throw new Exception("Trigger candidate");
        Command("删");
        if(doc.Count!=0 || radial!=null)throw new Exception("Confirmed delete");
        doc.Clear();Change();LeftGesture(Vector2.Zero);
        LeftGesture(-Vector2.UnitX);LeftGesture(new Vector2(.1f,.35f));
        if(doc.Count!=0)throw new Exception("Early left commit");
        PaintWheel();SnapshotImage(wheel.Image,"stick-left.png");
        LeftGesture(Vector2.Zero);LeftGesture(Vector2.Zero);
        if(doc.Text!="，")throw new Exception("Left release "+doc.Text);
        LeftGesture(-Vector2.UnitX);CancelLeft();LeftGesture(Vector2.Zero);
        if(doc.Count!=1)throw new Exception("Stale release");
        LeftGesture(-Vector2.UnitX);LeftGesture(-Vector2.UnitX,true);
        if(doc.Text!="，，")throw new Exception("Trigger press");
        var question=Vector2.Normalize(new Vector2(-1,1));
        LeftGesture(question);
        if(spiral.Index!=7 || doc.Text!="，，")throw new Exception("Trigger navigation");
        LeftGesture(question,true);
        if(doc.Text!="，，？")throw new Exception("Second trigger");
        LeftGesture(-Vector2.UnitX);LeftGesture(Vector2.Zero);
        if(doc.Text!="，，？")throw new Exception("Trigger duplicate");
        LeftGesture(-Vector2.UnitX);LeftGesture(Vector2.Zero);
        if(doc.Text!="，，？，")throw new Exception("Release not restored");
        LeftGesture(Vector2.Normalize(new Vector2(1,-1)),true);
        if(!choosingPhrases)throw new Exception("Trigger submenu");
        LeftGesture(-Vector2.UnitX);
        if(spiral.Index!=6)throw new Exception("Submenu navigation");
        LeftGesture(Vector2.Zero);
        if(!choosingPhrases)throw new Exception("Unwanted submenu release");
        CloseSubmenu();
        using(var demo=new LayoutDemo{Width=566,Height=204,TestTime=3.7f})
        using(var bmp=new System.Drawing.Bitmap(566,204)){
            demo.SelectLayout(4);demo.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,566,204));
            SnapshotImage(bmp,"demo-radial.png");
        }
        ResetDash();using(var bmp=PaintDash())SnapshotImage(bmp,"stick-settings.png");
        Log("Radial click, restart, replace, release, grouping and tracking passed");
        return 0;
    }
}
