using System;
using System.Diagnostics;
using System.Threading;

sealed partial class App {
    void TestPanelIme(System.Windows.Forms.Form owner){
        using(var window=new System.Windows.Forms.Form{Text="雀语 · 当前输入法测试",Font=owner.Font,
            StartPosition=System.Windows.Forms.FormStartPosition.CenterParent,ClientSize=new System.Drawing.Size(490,178),
            MaximizeBox=false,MinimizeBox=false,FormBorderStyle=System.Windows.Forms.FormBorderStyle.FixedDialog})
        using(var timer=new System.Windows.Forms.Timer{Interval=15})
        using(var probe=new PanelIme(this,window)){
            var label=new System.Windows.Forms.Label{Text="将自动模拟拼音按键，请保持此窗口在前台。"};
            label.SetBounds(12,10,466,60);
            var button=new System.Windows.Forms.Button{Text="重新测试"};
            button.SetBounds(12,120,466,42);
            window.Controls.AddRange(new System.Windows.Forms.Control[]{label,button});
            var samples=new[]{"ni","ni'hao","ni'hao'ma","ni'hao","ni","shi","ni'hao","chi'huo'guo","jin'tian'tian'qi","wo'xiang'chi'huo'guo","ni'shi'zen'me'shui'de'zhao'jiao'de"};
            int i=0,full=0,partial=0,deltas=0;
            void Begin(){
                i=full=partial=deltas=0;
                button.Enabled=false;probe.Submit(samples[0]);timer.Start();
            }
            timer.Tick+=(s,e)=>{
                label.Text="正在模拟输入  "+samples[i]+"    "+(i+1)+" / "+samples.Length;
                var words=probe.Poll();
                if(words==null && probe.Error==null)return;
                Log("IME test "+samples[i]+" "+probe.Route+" "+probe.Operation+" count="+(words?.Length??0)+" partial="+probe.Partial+" error="+probe.Error);
                if(words!=null){
                    if(probe.Partial)partial++;else full++;
                    if(probe.Operation=="append" || probe.Operation=="delete")deltas++;
                    if(++i<samples.Length){probe.Submit(samples[i]);return;}
                }
                timer.Stop();button.Enabled=true;
                label.Text=probe.Name+"\n"+(probe.Error!=null?samples[i]+" · "+probe.Error:
                    "完整候选 "+full+" 组，分段 "+partial+" 组，增减量 "+deltas+" 组");
                probe.Pause();
            };
            button.Click+=(s,e)=>Begin();
            window.Shown+=(s,e)=>Begin();
            window.ShowDialog(owner);
        }
    }
    // Explicit opt-in probe. Only exercise our own focused receiver and a fixed sample.
    int VerifyCurrentIme(bool show){
        testing=true;
        EnsureReceiver();
        try{
            receiver.Show();
            SetForegroundWindow(receiver.Handle);receiverField.Focus();
            var watch=Stopwatch.StartNew();
            while(!ReceiverHasFocus() && watch.ElapsedMilliseconds<600){
                System.Windows.Forms.Application.DoEvents();Thread.Sleep(10);
            }
            var profile=PanelIme.Describe();
            Log("IME probe: "+profile+" focus="+ReceiverHasFocus());
            using(var probe=new PanelIme(this,receiver)){
                probe.Submit("ni'hao");
                string[] words=null;
                watch.Restart();
                while(probe.Error==null && words==null && watch.ElapsedMilliseconds<3500){
                    System.Windows.Forms.Application.DoEvents();words=probe.Poll();Thread.Sleep(10);
                }
                Log("IME probe: "+probe.Name+" route="+probe.Route+" "+probe.Operation+" count="+(words?.Length??0)+
                    " expected="+(words!=null && Array.IndexOf(words,"你好")>=0)+" error="+probe.Error);
                if(show){
                    receiver.Hide();
                    var text=words==null?(probe.Error??"未取得候选")+"。\n实际输入时将改用离线拼音（轻量版）。":
                        "通过 "+probe.Route+" 取得候选。\nnihao → "+string.Join("、",words,0,Math.Min(5,words.Length));
                    System.Windows.Forms.MessageBox.Show((probe.Name=="当前输入法"?profile:probe.Name)+"\n"+text,
                        "雀语输入法 · 当前输入法测试");
                }
                return words==null?2:0;
            }
        }finally{DisposeReceiver();}
    }
    int VerifyEngines(){
        testing=true;
        void Check(int expected){
            var watch=Stopwatch.StartNew();
            do{
                Thread.Sleep(10);
                PollEngine();
            }while(rime!=null && (!rime.Ready || waiting) && watch.ElapsedMilliseconds<12000);
            if(rime==null || !rime.Ready || waiting || currentEngine!=expected || (expected==WindowsEngine?doc.Text.Length!=3 || doc.Text.Contains("…"):doc.Text!="吃火锅"))
                throw new Exception("Engine "+expected+" check failed: "+Engine+" "+doc.Text);
            Log("Engine check passed "+Engine);
        }
        void Switch(int next){
            using(var previous=Process.GetProcessById(rime.WorkerId)){
                StartEngine(next);
                if(!previous.HasExited)throw new Exception("Previous engine still running");
            }
        }
        doc.Clear();
        foreach(var key in new[]{"CHI","HUO","GUO"})doc.Type(key);
        Change();
        Check(LightEngine);
        Switch(FullEngine);
        Check(ModelStore.Location()==null?LightEngine:FullEngine);
        Switch(WindowsEngine);
        var timer=Stopwatch.StartNew();
        while(currentEngine==WindowsEngine && !rime.Ready && timer.ElapsedMilliseconds<9500){
            Thread.Sleep(10);PollEngine();
        }
        if(currentEngine!=LightEngine && currentEngine!=WindowsEngine)throw new Exception("Unexpected fallback");
        Check(currentEngine);
        Switch(LightEngine);
        Check(LightEngine);
        if(PanelIme.Spelling("ni'hao")!="nihao" || PanelIme.Spelling("xi'an")!="xi'an" ||
           PanelIme.Parse("nihao\t你\t好",2)?.Length!=2 || PanelIme.Parse("nihao\t123",2)!=null || PanelIme.Parse("你好\tni\t你\t你好",2)?.Length!=2 ||
           new Options{ChineseEngine=CurrentEngine}.Upgrade().ChineseEngine!=CurrentEngine)
            throw new Exception("Current IME validation");
        if(PanelIme.Common("nihao","nihaoma")!=5 || PanelIme.Common("nihaoma","nihao")!=5 ||
           PanelIme.Common("nihao","nihen")!=3 || PanelIme.Common("xi'an","xian")!=2 ||
           PanelIme.Canonical("NÜ’Er")!="nver")throw new Exception("Incremental IME edit plan");
        var pages=new Composition();
        pages.Type("NI");pages.Type("HAO");
        if(!pages.ApplyRime(new[]{"你好","你号","拟好","泥嚎","你哈"},null,true) ||
           pages.Labels.Count!=6 || pages.Labels[4]!="你哈" ||
           pages.AppendImePage(new[]{"你","妳","妮","呢","尼"})!=4 ||
           pages.AppendImePage(new[]{"妳","妮"})!=0 || pages.Text!="你好" || pages.Labels[6]!="妳")
            throw new Exception("IME page append, ordering or deduplication");
        pages.Choose(6);
        if(pages.RimeCode!="hao" || !pages.ApplyRime(new[]{"好"}) || pages.Text!="妳好")
            throw new Exception("IME page selection continuation");
        var sample=new Composition();
        sample.Type("CHI");sample.Type("HUO");sample.Type("GUO");
        var prefixes=new[]{"迟","吃"};
        if(sample.ApplyRime(prefixes) || !sample.ApplyRime(prefixes,null,true) || !sample.NeedsSelection)
            throw new Exception("IME prefix validation");
        sample.Choose(1);
        if(sample.RimeCode!="huo'guo" || !sample.ApplyRime(new[]{"火锅"}) || sample.Text!="吃火锅" || sample.NeedsSelection)
            throw new Exception("IME continuation");
        autoReception=true;
        Switch(CurrentEngine);
        if(autoReception || doc.RimeCode!="chi'huo'guo")throw new Exception("Automatic voice to pending IME");
        autoReception=true;
        SubmitEngine(null);
        if(!autoReception)throw new Exception("Transcript update must keep automatic voice");
        SubmitEngine(doc.RimeCode);
        if(autoReception || !waiting || panelIme.Error!=null)throw new Exception("Automatic voice handoff");
        if(rime!=null || panelIme==null || !waiting)throw new Exception("Current engine isolation");
        timer.Restart();
        while(panelIme!=null && timer.ElapsedMilliseconds<3000){PollEngine();Thread.Sleep(10);}
        if(currentEngine!=LightEngine || !tip.Contains("焦点"))throw new Exception("Missing focus fallback");
        Check(LightEngine);
        StartEngine(CurrentEngine);
        if(panelIme==null || rime!=null)throw new Exception("IME retry");
        SleepEngine();
        if(HasEngine || waiting)throw new Exception("IME shutdown");
        doc.Clear();
        foreach(int mode in new[]{2,0,3}){
            SetLayout(mode);StartEngine(CurrentEngine);
            int n=Array.IndexOf(labels,"n");
            if(n<0)throw new Exception("Missing initial "+mode);
            var point=xy[n];
            Pointer(point,Surface.Miss,true);
            timer.Restart();
            while(!panelIme.PreparationStarted && timer.ElapsedMilliseconds<2000)Thread.Sleep(5);
            if(!panelIme.PreparationStarted || waiting || doc.Count!=0 || doc.RimeCode!=null || panelIme.Error!=null)
                throw new Exception("First press focus without composing "+mode);
            Pointer(Surface.Miss,Surface.Miss,false);
            ClearCode();
            if(panelIme.PreparationStarted || waiting)throw new Exception("Cancelled early focus "+mode);
            if(mode==3){
                DoubleClickKey("n");DoubleClickKey("i");
                timer.Restart();
                while(panelIme.Error==null && timer.ElapsedMilliseconds<2000)Thread.Sleep(5);
                if(!waiting || doc.RimeCode!="ni" || panelIme.Error!="输入面板未获焦点")
                    throw new Exception("Fast double pinyin handoff");
                doc.Clear();Change();
            }
            SleepEngine();
        }
        Log("Early focus without composing: Kuaizi, hive slide and double pinyin passed");
        Log("Current IME validation, isolation, focus failure, replay and retry passed");
        return 0;
    }
}
