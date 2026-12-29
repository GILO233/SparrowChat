using System;
using System.IO;
using System.Numerics;
using System.Drawing;
using System.Diagnostics;

sealed partial class App {
    void VerifyPointerAndRows(){
        board.Place(new Vector3(.31f,-.17f,-.45f),Vector3.Zero,.79f);
        var pixel=new Vector2(760,210);
        var target=board.World(pixel);
        var direction=Vector3.Normalize(board.Right*2-board.Normal);
        if(Vector2.Distance(pixel,board.Hit(target-direction*.4f,direction))>.01f)
            throw new Exception("Oblique ray");
        dot.AlignCursor(board,pixel);
        foreach(float x in new[]{0f,40f})foreach(float y in new[]{0f,40f})
            if(Math.Abs(board.Depth(dot.World(new Vector2(x,y)))-.002f)>.00001f)
                throw new Exception("Cursor plane");
        foreach(float depth in new[]{.01f,0f,-.01f,-.06f,-.11f,-.14f}){
            var tip=target+board.Normal*depth;
            var touch=BoardPoint(tip+Vector3.UnitY*.025f,tip,direction,false);
            var ray=BoardPoint(tip,tip,direction,true);
            if(depth<-.12f){
                if(touch!=Surface.Miss || ray!=Surface.Miss)throw new Exception("Back limit");
            }else if(Vector2.Distance(pixel,touch)>.01f || depth<=0 && Vector2.Distance(pixel,ray)>.01f)
                throw new Exception("Through-plane tracking "+depth);
        }
        if(Count<5)throw new Exception("Need scrolling candidates");
        resetRows=true;UpdateRows(1);
        spiral.Scroll(3,Count);UpdateRows(1);UpdateRows(1.04f);PaintPanel();
        if(shownRow<=0 || shownRow>=2 || !sliding)throw new Exception("Candidate motion");
        for(int i=2;i<=3;i++)
            if(CandidateAt(RowTop+(i-shownRow+.5f)*RowHeight)!=i)throw new Exception("Moving hit target");
        spiral.Scroll(-1,Count);UpdateRows(1.05f);UpdateRows(1.2f);
        if(shownRow!=1 || sliding || CandidateAt(192)!=1 || CandidateAt(314)!=3)
            throw new Exception("Candidate reversal");
        spiral.Scroll(-Count,Count);resetRows=true;UpdateRows(1.3f);PaintPanel();
        Log("Oblique cursor, front/back projection, scrolling hit targets and reversal passed");
    }
    static void VerifyInputResume(){
        if(!GripTap(1,0,.2f) || GripTap(1,0,.27f) || GripTap(1,3,.1f) || GripTap(3,0,.1f) || GripTap(2,0,.1f))
            throw new Exception("Right grip tap or scaling");
        if(!DoubleGrip(.21f) || DoubleGrip(.22f) || DoubleGrip(.31f))throw new Exception("Double grip timing");
        var effect=new Reveal();
        float initial=effect.Step(true,false,1);
        float middle=effect.Step(true,false,1.09f);
        if(initial!=0 || Math.Abs(middle-.5f)>.001f || effect.Step(true,false,1.19f)!=1 ||
            effect.Step(false,false,2)!=1 || Math.Abs(effect.Step(false,false,2.07f)-.5f)>.001f ||
            effect.Step(false,false,2.15f)!=0)throw new Exception("Keyboard fade timing");
        effect.Step(true,false,3);
        float partial=effect.Step(true,false,3.08f);
        if(effect.Step(false,false,3.08f)!=partial || effect.Step(false,true,3.09f)!=0 ||
            effect.Step(true,false,5)!=0)throw new Exception("Keyboard fade interrupt");
        Log("Grip cutoff and keyboard fade, reversal and suspend passed");
        var close=new CloseHandoff();
        close.Begin(0,8);
        if(close.Buttons!=8 || close.Observe(.06f,true) || close.Observe(.139f,true) ||
           !close.Observe(.141f,true) || close.Pending || close.TimedOut)
            throw new Exception("Quick back must cover the fade");
        close.Begin(1,0);
        if(close.Buttons!=0 || close.Observe(1.2f,false) || close.Observe(1.30f,true) ||
           close.Observe(1.34f,false) || close.Observe(1.4f,true) || close.Observe(1.449f,true) ||
           !close.Observe(1.451f,true) || close.TimedOut)
            throw new Exception("Toggle release must be stable");
        close.Begin(2,2);
        if(close.Observe(3.999f,false) || !close.Observe(4,false) || !close.TimedOut || close.Pending)
            throw new Exception("Missing release timeout");
        close.Begin(5,32);close.Clear();
        if(close.Pending || close.Observe(8,true))throw new Exception("Reopened keyboard released input");
        Log("Close handoff: fade, long hold, bounce, lost release and reopen passed");
        var gate=new NeutralHandoff();
        gate.Begin(0);
        if(gate.Observe(.05f,false) || gate.Observe(.10f,true) || gate.Observe(.15f,false) ||
           gate.Observe(.2f,true) || gate.Observe(.25f,true) || gate.Observe(.35f,true) ||
           gate.Observe(.41f,true) || !gate.Observe(.47f,true) || gate.Pending || gate.TimedOut)
            throw new Exception("Early or missed input handoff");
        gate.Begin(1);
        if(gate.Observe(1.499f,false) || !gate.Observe(1.5f,false) || gate.Pending || !gate.TimedOut)
            throw new Exception("Stuck stick must time out at 500 ms");
        gate.Clear();
        if(gate.Started || gate.Pending)throw new Exception("Handoff reset");
        Log("Input handoff: deflection, release, bounce and slow polling passed");
        var replay=new ActionEdge();
        foreach(var row in new[]{new[]{408.893f,411.877f,.087f},new[]{414.471f,416.487f,.119f},new[]{418.987f,421.502f,.101f}}){
            if(!replay.Step(true,true,row[0]) || replay.Step(false,false,row[0]+.015f) ||
                !replay.Step(true,true,row[1],true,-row[2]) || replay.Step(true,false,row[1]+.016f))
                throw new Exception("Lost short press after closing");
        }
        if(!replay.Step(true,true,430) || replay.Step(false,false,430.02f) || replay.Step(true,true,432,true,-2))
            throw new Exception("Stale down replay");
        Log("Shared short/long stick log replay passed");
        var edge=new ActionEdge();
        // Replay the 12:42 session. Reported ages were 1007 and 1009 ms.
        if(edge.Step(false,false,0) || !edge.Step(true,true,2) ||
            edge.Step(true,true,2.1f) || edge.Step(true,false,2.2f) ||
            !edge.Step(true,true,4))throw new Exception("First press or repeat");
        if(edge.Step(false,false,4.02f) || edge.Step(true,true,4.04f) ||
            edge.Step(true,false,4.1f) || edge.Step(true,true,4.15f))
            throw new Exception("Action set bounce");
        edge.Step(true,false,4.2f);
        if(edge.Step(false,false,5) || !edge.Step(true,true,6) ||
            edge.Step(false,false,7) || edge.Step(true,true,8) ||
            edge.Step(true,false,9) || !edge.Step(true,true,10))
            throw new Exception("Resume, held through pause or release");
        var refresh=new ClaimRefresh();
        refresh.Schedule(1);refresh.Schedule(1.1f);
        if(refresh.Take(1.11f,true,true) || refresh.Take(1.2f,true,false) ||
           !refresh.Take(1.3f,true,true) || refresh.Take(1.31f,true,true))
            throw new Exception("Reclaim at neutral");
        refresh.Schedule(1.4f);
        if(refresh.Take(2,true,true))throw new Exception("Recursive rebind");
        refresh.Schedule(3);
        if(refresh.Take(3.2f,false,true) || refresh.Take(3.3f,true,true))throw new Exception("Reclaim after close");
        var motion=new MotionResume();
        bool Move(float now,float x,bool valid=true)=>motion.Step(now,valid,new Vector3(x,0,0),Vector3.One);
        if(Move(0,0) || Move(.1f,.001f) || Move(.7f,.001f) || !Move(.8f,.002f) ||
           Move(.9f,.003f) || Move(1,0,false) || Move(2,0))throw new Exception("Pose resume");
        Log("First toggle, held through pause, resume, binding bounce and neutral reclaim passed");
    }
    void VerifyResources(){
        if(SteamInput.Priority(false,true)!=101 || SteamInput.Priority(true,false)<Valve.VR.OpenVR.k_nActionSetOverlayGlobalPriorityMin ||
           SteamInput.Priority(true,true)>Valve.VR.OpenVR.k_nActionSetOverlayGlobalPriorityMax)
            throw new Exception("Input priority");
        foreach(var t in new[]{wheel,panel,board}){
            t.Upload(true);
            var id=t.TextureId;t.Upload(true);
            if(id==IntPtr.Zero || t.TextureId!=id)throw new Exception("DirectX texture reuse "+t.Name);
        }
        device=true;
        var worker=rime;var texture=wheel.TextureId;
        if(worker==null || texture==IntPtr.Zero)throw new Exception("Missing warm state");
        if(Array.IndexOf(surfaces,trace)>=0 || trace.HasTexture || trace.Allocated)
            throw new Exception("Visual glide layer must not exist in the formal overlay list");
        ParkKeyboard(100);
        if(StayHidden(true,false,0,102) ||
           StayHidden(false,true,0,102) || StayHidden(false,false,.1f,102))
            throw new Exception("Visibility / fade gate");
        for(int i=0;i<420;i++){
            if(!StayHidden(false,false,0,100+i/60f))throw new Exception("Hidden frame rendered");
        }
        if(!compact || rime!=null || !device || Array.Exists(surfaces,t=>t.Allocated || t.HasTexture))
            throw new Exception("Idle resources retained");
        if(!StayHidden(false,false,0,169) || !device)throw new Exception("Idle device lost");
        EnsureKeyboard();PreparePointer();Render();
        if(board.Density!=2 || panel.Density!=2 || wheel.Density!=2)throw new Exception("Restore density");
        foreach(var t in surfaces)t.Upload(true);
        Log("Priority, DirectX reuse, 420 parked frames, immediate release, retained device and restore passed");
    }
    void VerifyVisuals(){
        using(var sample=new Bitmap(64,64))
        using(var g=Graphics.FromImage(sample)){
            TextAt(g,"好",32,32,60,22,Teal);
            var cached=pixelFonts[22];
            TextAt(g,"你",32,32,60,22.25f,Teal);
            TextAt(g,"你",32,32,60,22,Teal);
            if(cached==null || cached!=pixelFonts[22] || cached.Size!=22)throw new Exception("Font cache");
        }
        VerifyPointerAndRows();
        pageAt=-1;scale=2;Render();
        if(board.Density!=2)throw new Exception("Zoom density");
        board.Upload(true);
        var zoomId=board.TextureId;
        scale=1;Render();board.Upload(true);
        if(board.TextureId!=zoomId || board.Density!=2)throw new Exception("Normal density");
        var timer=Stopwatch.StartNew();
        for(int j=0;j<60;j++){
            Highlight(Array.IndexOf(labels,j%2==0?"a":"e"),false);
            Render();board.Upload(true);
        }
        Log("Mean hover + D3D11 update "+timer.Elapsed.TotalMilliseconds/60+" ms");
        Highlight(-1,false);Render();board.Upload(true);
        for(int j=0;j<Count*2;j++){
            spiral.Scroll(.5,Count);PaintWheel();
            if(j==13 || j==14 || j==15 || j==31)SnapshotImage(wheel.Image,"candidate-spiral-"+j+".png");
            int end=wheel.Image.Width-1;
            for(int k=0;k<=end;k++){
                if(wheel.Image.GetPixel(0,k).A+wheel.Image.GetPixel(end,k).A+
                    wheel.Image.GetPixel(k,0).A+wheel.Image.GetPixel(k,end).A!=0)
                    throw new Exception("Wheel clips at "+spiral.Travel);
            }
        }
        spiral.Scroll(-Count,Count);PaintWheel();
        for(int count=9;count<=160;count++){
            for(int i=0;i<count;i++){
                var range=CandidateRange(i,count);
                if(i-range.start!=Math.Min(i,1) || range.end-i-1!=Math.Min(8,count-i-1) ||
                   range.end-range.start>10)
                    throw new Exception("Candidate range");
                if(i>0){
                    var previous=CandidateRange(i-1,count);
                    if(range.start-previous.start>1 || range.end-previous.end>1)
                        throw new Exception("Spiral page jump");
                }
            }
        }
        for(int step=-600;step<=900;step++){
            double d=step/100.0;
            float r=CandidateRadius(d),delta=CandidateRadius(d+.01)-r;
            if(r<96 || r>226 || delta<=0 || delta>.126f ||
               Math.Abs(CandidateRadius(d+8)-r-62)>.001)
                throw new Exception("Discontinuous candidate spiral");
        }
        if(CandidateRadius(.5)-CandidateRadius(-.5)>3.2)
            throw new Exception("Selected candidate moving too fast");
        Log("Continuous spiral: 9-160 candidates, one previous, current and up to eight ahead passed");
        Log("Spiral edge clearance passed for "+Count+" candidates");
        Log("Fixed texture zoom and visible keyboard checks passed");
    }
}
