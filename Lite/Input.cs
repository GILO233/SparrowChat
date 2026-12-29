using System;
using System.IO;
using System.Numerics;
using VRPinyin.Kuaizi;

sealed partial class App {
    SteamInput steam;
    RimeSession rime;
    bool repaint=true,redraw=true,waiting,osc=true,held,placed;
    string tip="",engineLast="";
    float tipUntil,pageAt;
    double lastWheelTravel;
    bool wheelDirty,panelDirty,hoverDirty;
    int undecided=-2;
    float hoverAt;
    void Highlight(int i,bool trigger){
        if(i==hover){undecided=-2;return;}
        if(monitor!=null)pointing=true;
        // Debounce the idle highlight only. Trigger and glide use the current hit immediately.
        if(steam!=null && !trigger && !held && !drawing){
            if(undecided!=i){undecided=i;hoverAt=Time;return;}
            if(Time-hoverAt<.024f)return;
        }
        undecided=-2;hover=i;hoverDirty=true;
    }
    void StepWheel(float x,float y){
        int index=spiral.Index;
        if(Submenu && waitForCenter){
            float length=x*x+y*y;
            if(length<.09f){waitForCenter=false;return;}
            if(length<.30f || x*openingStick.X+y*openingStick.Y>.91f*(float)Math.Sqrt(length))return;
            waitForCenter=false;
        }
        spiral.Step(x,y,Count,Basic && Count<=8);
        wheelArrow.Observe(x,y);
        if(index!=spiral.Index){
            wheelDirty=true;
            if(!Basic || Submenu)panelDirty=true;
        }
        if(Count>8 && Math.Abs(lastWheelTravel-spiral.Travel)>.04)wheelDirty=true;
        if(monitor!=null && wheelDirty)pointing=true;
    }
    KeyRepeat repeat;

    void Tip(string t){tip=t;tipUntil=Time+2;panelDirty=true;}
    bool continuing;
    void Change(bool continuation=false){
        if(TranslatedRemainderOwner && !TranslatedRemainder)MarkRemainder(false);
        previewFirst=-1;
        if(quickInsertedText!=null && doc.Text!=quickInsertedText)quickInsertedText=null;
        CancelLeft();
        continuing=continuation;
        CancelWork();
        resetRows=true;
        var code=doc.RimeCode;
        if(code!=null && !HasEngine){StartEngine(LightEngine);return;}
        SubmitEngine(code);
        if(!waiting)spiral.Rebind(Basic,continuation);
        redraw=true;
    }
    void PollEngine(){
        if(HasEngine){
            string notice,context=null;
            while((notice=rime?.TakeNotice())!=null)Log("Engine "+notice);
            if(!waiting && panelIme!=null){
                panelIme.ReleaseIfInactive();
                if(!Basic && !drawing && !Sending && scan==null && KeyboardOpen)
                    panelIme.Browse(doc,spiral.Index);
            }
            var answer=panelIme!=null?(waiting?panelIme.Poll():null):rime.Take(out context);
            string error=panelIme?.Error??rime?.Error;
            bool missing=waiting && answer!=null && !doc.ApplyRime(answer,context,panelIme!=null);
            if(error==null && missing && RadialPrefix){
                // An IME may require more letters. Keep the active engine and right wheel.
                waiting=false;resetRows=redraw=true;spiral.Rebind(Basic,continuing);
            }else if(error!=null || missing){
                Log("Engine failure "+currentEngine+": "+(error??"incomplete candidate set"));
                if(currentEngine!=LightEngine){
                    string reason=panelIme==null?"":(error??"候选不完整")+"，";
                    StartEngine(LightEngine);
                    Tip(reason+"已切换到离线拼音（轻量版）");
                }else{
                    rime.Dispose();rime=null;
                    waiting=false;resetRows=true;redraw=true;spiral.Rebind(Basic,continuing);
                    Tip("离线拼音（轻量版）不可用，请在键盘设置中重试");
                }
            }else if(waiting && answer!=null){
                if(panelIme!=null){
                    Log("Current IME "+panelIme.Route+" "+panelIme.Operation+" candidates="+answer.Length+" partial="+panelIme.Partial);
                    if(panelIme.Partial)Tip("请选择前面的字词，再选择剩余拼音");
                }
                waiting=false;resetRows=true;spiral.Rebind(Basic,continuing);redraw=true;
            }
        }
        if(engineLast!=Engine){engineLast=Engine;repaint=true;EngineChanged?.Invoke();}
        if(tipUntil>0 && Time>=tipUntil){tipUntil=0;panelDirty=true;}
    }
    void ResetStroke(){
        if(drawing)panelIme?.CancelPreparation();
        drawing=false;heldKey=-1;slip.Reset();hover=-1;undecided=-2;
        Arrange();panelDirty=true;
    }
    void Next(){
        if(drawing || held || language!=0)return;
        SetLayout(LayoutIds[(LayoutIndex(layout)+1)%LayoutIds.Length]);
    }
    void SetLayout(int value){
        CancelLeft();
        ClearCode();ClearTrace();layout=LayoutIds[LayoutIndex(value)];slip.Hive=layout==0 || layout==4;pageAt=Time;ResetStroke();
    }
    Action<string> sendChat;
    void Command(string k){
        if(Sending)return;
        if(Submenu){CloseSubmenu();return;}
        if(RadialLayout && (k=="删" || k=="删字") && UndoRadial())return;
        if(firstCode!="" || radial!=null){
            bool eraseWord=radial!=null && radial.Complete;
            ClearCode();
            if((k=="删" || k=="删字") && !eraseWord)return;
        }
        switch(k){
            case "英文":case "数字":case "中文":
                ClearTrace();language=(language+1)%3;doc.Dismiss();pageAt=Time;ResetStroke();break;
            case "Caps":caps=!caps;Arrange();break;
            case "删":case "删字":doc.Delete();break;
            case "空格":ClearCode();doc.Literal(" ");break;
            case "回车":doc.Literal("\n");break;
            case "=":if(language==2)doc.EqualsKey();else doc.Literal("=");break;
            case "语音":case "结束":VoicePress(MouseVoice);return;
            case "翻译":Feature(true);return;
            case "常用语":OpenSubmenu(true,0);return;
            case "识屏翻译":StartScan();return;
            case "发送":
                CommitDictation();
                if(activity!=""){Tip("请先等待当前任务完成");return;}
                if(doc.Count==0){Tip("尚未输入");return;}
                if(waiting || doc.NeedsSelection){Tip("请先完成拼音选词");return;}
                if(!osc){Tip("本地预览 · 未发送");return;}
                if(options.AutoTranslate && !TranslatedRemainder){StartOutgoing();return;}
                if(!SendPart(doc,out string notice)){Tip(notice);return;}
                Tip(notice);
                if(TranslatedRemainderOwner)MarkRemainder();
                break;
            default:doc.Literal(k);break;
        }
        if(doc.Count==0)Sync(false);
        else if(k!="Caps" && k!="英文" && k!="数字" && k!="中文")typing.Edit(Time);
        Change();
    }
    void Choose(int index,int source=MouseVoice){
        if(Sending)return;
        if(waiting || drawing || index<0 || index>=Count)return;
        if(choosingPhrases){UsePhrase(index);return;}
        if(choosingLanguage){TranslateTo(index);return;}
        if(!Basic){CloseRadial(true);ClearCode();}
        if(Basic){
            if(index==VoiceSlot)CloseRadial();
            if(WheelPressPulse.Action(index)){wheelPress.Start(index,Time);wheelDirty=true;}
            if(index==VoiceSlot){VoicePress(source);return;}
            var k=tools[index];repeat.Start(HoldSource.Menu,k,Time);Command(k);
        }else{
            panelIme?.Select(doc.Labels[index]);
            doc.Choose(index);typing.Edit(Time);Change(true);
        }
    }
    void Pointer(Vector2 p,Vector2 panelPoint,bool down,bool forcePanel=false){
        if(Submenu){
            if(steam!=null){beam.Draw(false);dot.Draw(false);}
            held=down;return;
        }
        if(monitor!=null && down)busy=true;
        float x=(p.X-520)/Pitch,y=(330-p.Y)/Pitch;
        bool inside=p.X>=0 && p.X<1040 && p.Y>=0 && p.Y<660;

        int i=Hit(p);
        int previewTop=paintedPreviewTop;
        bool preview=!drawing && heldKey<0 && (forcePanel || i<0) && panelPoint.X>=PreviewLeft && panelPoint.X<=PreviewRight &&
            panelPoint.Y>=previewTop && panelPoint.Y<PreviewExtra+(Basic?154:350);
        if(preview)i=-1;
        Highlight(i,down);
        if(down && !held && !Sending){
            if(preview && !waiting){
                if(panelPoint.Y>=PreviewExtra+160)Choose(CandidateAt(panelPoint.Y-PreviewExtra));
                else{
                    ClearCode();
                    CommitDictation();
                    EditPreview(new Vector2(panelPoint.X,panelPoint.Y-PreviewExtra));
                    Change();
                }
            }else if(i>=0){
                if(ClickLayout || KeyRepeat.CanRepeat(labels[i])){
                    heldKey=i;
                    if(ClickLayout)StartBoardPress(i);
                    if(KeyRepeat.CanRepeat(labels[i])){repeat.Start(HoldSource.Board,labels[i],Time);Command(labels[i]);}
                    else if(RadialLayout)BeginRadial(i);
                    else if(DoubleLayout)DoubleClickKey(labels[i]);
                    else Command(labels[i]);
                }else if(slip.Move(i)){CancelWork();PrepareImeFocus();typing.Edit(Time);drawing=true;Arrange();panelDirty=true;}
            }
        }else if(drawing){
            if(slip.Move(i)){typing.Edit(Time);Arrange();panelDirty=true;}

        }
        if(!down && held){
            int releaseMode=DirectPressMode;
            bool direct=ClickLayout;
            if(drawing && inside && slip.Complete){doc.Type(slip.Release());typing.Edit(Time);Change();}
            ResetStroke();
            // A direct key leaves its hover intact on release, rather
            // than flashing off before the shared press pulse settles.
            if(direct && releaseMode==DirectPressMode)hover=i;
        }
        held=down;
        if(steam!=null && steam.Visible){
            if(monitor!=null){
                if((inside || preview) && (preview!=wasPanel || ((preview?panelPoint:p)-lastPoint).LengthSquared()>36)){
                    pointing=true;lastPoint=preview?panelPoint:p;wasPanel=preview;
                }
            }
            // The extra guide area is visual only. Keys and the real panel keep their hit bounds.
            bool guide=preview || !inside && !drawing && heldKey<0 &&
                panelPoint.X>=PreviewLeft && panelPoint.X<=PreviewRight &&
                panelPoint.Y>=previewTop-160 && panelPoint.Y<PreviewExtra+(Basic?154:350)+160;
            var t=guide?panel:board;
            if(guide || inside)dot.AlignCursor(t,guide?panelPoint:p);
            bool visible=steam.Right.Valid && (guide || inside);
            DrawPointer(t,visible);
        }
    }
    void DrawPointer(Surface t,bool visible){
        dot.Draw(visible);
        var from=steam.Right.Origin;
        Vector3 path=dot.Center-from;
        Vector3 up=Vector3.Cross(steam.Eye-from,path);
        bool guide=visible && t.Depth(from)>0 && path.Length()>.08f && up.LengthSquared()>1e-8f;
        if(guide){
            beam.Center=(from+dot.Center)*.5f;
            beam.Width=path.Length();beam.Right=Tracking.Unit(path);beam.Up=Tracking.Unit(up);
            beam.Normal=Vector3.Cross(beam.Right,beam.Up);
        }
        beam.Draw(guide);
    }
    void ClearInput(){
        CommitDictation();ClearCode();doc.Clear();Sync(false);Change();
    }
    void Repeat(bool del,bool ok){
        if(Sending){repeat.Stop();return;}
        bool keep=repeat.Source==HoldSource.Board?held && hover==heldKey:
            repeat.Source==HoldSource.Menu?ok && Basic && spiral.Index<tools.Length && tools[spiral.Index]==repeat.Key:
            repeat.Source==HoldSource.Desktop?DesktopInput && GetAsyncKeyState((int)System.Windows.Forms.Keys.Back)<0:
            repeat.Source==HoldSource.Delete && del;
        if(repeat.Due(keep,Time)){
            if(repeat.Key=="删" || repeat.Key=="删除"){repeat.Stop();ClearInput();}
            else Command(repeat.Key);
        }
    }
    Vector2 lastPoint;
    bool wasPanel;
    int grip;
    float scale=1,initialScale,span,lastTap=-10,gripAt;
    Vector3 origin,start,axis;
    Vector2 BoardPoint(Vector3 position,Vector3 origin,Vector3 direction,bool rayOnly){
        var tip=position-Vector3.UnitY*.025f;
        float depth=board.Depth(tip);
        if(!rayOnly && depth<=.02f){
            if(depth < -Surface.BehindLimit)return Surface.Miss;
            var pixel=board.Pixel(tip);
            if(pixel.X>=0 && pixel.X<board.Canvas.Width && pixel.Y>=0 && pixel.Y<board.Canvas.Height)return pixel;
        }
        return board.Hit(origin,direction);
    }
    // A quick right grip counts even while dragging. Two-hand scaling never arms a tap.
    static bool GripTap(int before,int after,float duration)=>before==1 && after==0 && duration>=0 && duration<.27f;
    static bool DoubleGrip(float gap)=>gap>=0 && gap<.22f;
    void Track(){
        var r=steam.Right;var l=steam.Left;var eye=steam.Eye;
        var forward=Tracking.Unit(new Vector3(steam.Forward.X,0,steam.Forward.Z));
        PlacePreview(eye+forward*.77f+Vector3.UnitY*.17f,eye);
        if(r.Valid && (radial!=null || radialVisible))rightWheel.Place(r.Origin,eye,.32f);
        wheel.Place(l.Position+Vector3.UnitY*.13f,eye,.32f);
        if(!placed){board.Place(eye+forward*.56f-Vector3.UnitY*.12f,eye,.79f);placed=true;}
        bool leftWasDown=leftTrigger;
        leftTrigger=l.Valid && l.Trigger>(leftTrigger?.35f:.65f);
        int keys=(r.Valid?((r.Primary?1:0)|(r.Secondary?2:0)|(r.Click?4:0)):0)|
            (l.Valid?((l.Primary?8:0)|(l.Secondary?16:0)|(l.Click?32:0)|(leftTrigger?64:0)):0);
        CheckVoiceRelease(keys);
        int mode=(r.Grip?1:0)+(l.Valid && l.Grip?2:0);
        var focus=mode==3?(r.Position+l.Position)*.5f:mode==2?l.Position:r.Position;
        var ray=mode==2?l.Direction:r.Direction;
        if(mode==0 && grip!=0 && r.Trigger>.35f)return;
        if(mode!=grip){
            if(GripTap(grip,mode,Time-gripAt))lastTap=Time;
            if(mode==1 && grip==0 && DoubleGrip(Time-lastTap)){
                scale=1;board.Place(r.Position-Vector3.UnitY*.025f,eye,.79f);
            }
            if(mode!=0)lastTap=-10;
            grip=mode;gripAt=Time;origin=focus;start=board.Center;axis=ray;
            initialScale=scale;span=Math.Max(.06f,Vector3.Distance(r.Position,l.Position));
            if(mode!=0){CancelLeft();CancelRight();ResetStroke();repeat.Stop();}
        }
        if(mode!=0){
            var at=start+focus-origin;
            if(mode==3)scale=Math.Max(.6f,Math.Min(2.4f,initialScale*Vector3.Distance(r.Position,l.Position)/span));
            else if(Vector3.Distance(start,origin)>.15f){
                float depth=Vector3.Distance(start,origin);
                at+=(ray-axis)*depth+ray*(1.5f*Vector3.Dot(focus-origin,axis));
            }
            board.Place(at,eye,.79f*scale);
            held=true;dot.Draw(false);beam.Draw(false);return;
        }
        bool trigger=r.Trigger>(held?.35f:.65f);
        if(blockButtons){
            CancelLeft();CancelRight();
            if(keys!=0 || trigger)return;
            lastActions=0;blockButtons=false;
        }
        int actions=PadMap.Actions(options.Buttons,keys);
        if(l.Valid && l.StickBound && !trigger && !held && (keys&63)==0){
            if(!waiting)LeftGesture(l.Stick,leftTrigger && !leftWasDown);
            else if(triggerSelection){
                // Candidate generation may span the stick's return to centre.
                if(l.Stick.LengthSquared()<.09f)triggerSelection=false;
            }else CancelLeft();
        }
        else CancelLeft();
        if(scan!=null)return;
        var p=r.Valid?BoardPoint(r.Position,r.Origin,r.Direction,DoubleLayout):Surface.Miss;
        var hit=r.Valid?panel.Hit(r.Origin,r.Direction):Surface.Miss;
        bool force=Has(actions,PadMap.Preview);
        bool overText=!Submenu && !drawing && heldKey<0 && InTextBox(hit) && (force || Hit(p)<0);
        bool stickFree=r.Valid && r.StickBound && !trigger && !held && (keys&63)==0;
        PreviewStick(r.Stick,overText && r.StickBound && !trigger && !held && (actions & ~(1<<PadMap.Preview))==0,Time);
        if(noticePages!=null && noticePages.Count>1)
            noticePages.Stick(r.Stick,!overText && radial==null && stickFree,Time);
        if(radial!=null){
            if(overText || !stickFree){
                CancelRight();
                if(stickFree && r.Stick.LengthSquared()<.09f)rightGesture=default;
            }
            else RightGesture(r.Stick);
        }
        DispatchPad(actions,trigger,keys);
        if(!steam.Visible)return;
        Pointer(p,hit,trigger,force);
        Repeat(Has(actions,repeat.Key=="空格"?PadMap.Space:PadMap.Delete),Has(actions,PadMap.Confirm));
    }
}
