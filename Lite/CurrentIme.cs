using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

sealed partial class App {
    // A dedicated STA owns the TSF context, independent of the voice receiver.
    sealed class PanelIme : IDisposable {
        const string Dll="SparrowIme.dll";
        [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int ImeProfile(StringBuilder name,int cap);
        [DllImport(Dll)]static extern IntPtr ImeBegin(IntPtr editBox);
        [DllImport(Dll)]static extern void ImeEnd(IntPtr session);
        [DllImport(Dll)]static extern int ImeSend(IntPtr session,int key);
        [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int ImeCandidates(IntPtr session,StringBuilder buffer,int cap);
        [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int ImePreedit(IntPtr session,StringBuilder text,int cap);
        [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int ImeChoose(IntPtr session,string word);
        [DllImport(Dll)]static extern int ImeTerminate(IntPtr session);
        internal static string Canonical(string value)=>value.ToLowerInvariant().Replace(" ","").Replace("'","").Replace("’","").Replace('ü','v');
        internal static int Common(string oldCode,string newCode){
            int n=0;
            while(n<oldCode.Length && n<newCode.Length && oldCode[n]==newCode[n])n++;
            return n;
        }
        static bool BridgeError(Exception e)=>e is DllNotFoundException || e is EntryPointNotFoundException ||
            e is BadImageFormatException || e is ExternalException || e is InvalidOperationException;
        static bool Profile(out string name){
            var label=new StringBuilder(256);
            int status=ImeProfile(label,label.Capacity);
            name=label.ToString().Trim();
            if(name.Length==0)name=status==1?"当前中文输入法":"非中文输入法";
            return status==1;
        }
        internal static string Describe(){
            try{Profile(out var name);return name=="当前中文输入法"?"名称未知":name;}
            catch(Exception e) when(BridgeError(e)){return "暂时无法读取名称";}
        }
        internal static string Spelling(string code){
            var b=new StringBuilder();
            for(int i=0;i<code.Length;i++){
                char c=code[i];
                if(c=='\'' && i>0 && i+1<code.Length){
                    if("aeo".IndexOf(code[i+1])>=0)b.Append(c);
                }else if(c>='a' && c<='z')b.Append(c);
                else return null;
            }
            return b.ToString();
        }
        internal static string[] Parse(string raw,int length){
            var result=new List<string>();
            foreach(var s in raw.Split('\t')){
                if(s.Length==0 || s.Length>length*2)continue;
                int n=0;
                for(int i=0;i<s.Length;i++){
                    int ch=s[i];
                    if(char.IsSurrogatePair(s,i)){ch=char.ConvertToUtf32(s,i);i++;}
                    if(!(ch==0x3007 || ch>=0x3400 && ch<=0x9fff || ch>=0xf900 && ch<=0xfaff ||
                        ch>=0x20000 && ch<=0x323af)){n=0;break;}
                    n++;
                }
                if(n==0 || n>length || result.Contains(s))continue;
                result.Add(s);
            }
            return result.Count>0?result.ToArray():null;
        }
        sealed class ImeWindow:Form {
            public ImeWindow(){
                ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;
                StartPosition=FormStartPosition.Manual;
                Bounds=new System.Drawing.Rectangle(0,0,8,8);
                Opacity=0;Text="SparrowChat TSF";
            }
            protected override bool ShowWithoutActivation=>true;
        }

        // The UI publishes the newest spelling and cursor only. All COM pointers,
        // native callbacks and the unchanging edit HWND belong to one other STA.
        readonly object gate=new object();
        readonly SemaphoreSlim wake=new SemaphoreSlim(0,1);
        readonly App app;
        readonly bool probe;
        bool started,hasRequest,pendingPrefix;
        volatile bool closed;
        volatile int version;
        string code,selected,pendingChoice;
        volatile string cursor;
        volatile int ahead;
        string[] answer;
        readonly List<string> extra=new List<string>();
        public volatile string Name="当前输入法",Error;
        public string Route=>"TSF";
        public string Operation{get;private set;}
        public bool Partial{get;private set;}
        public PanelIme(App owner,Form test=null){app=owner;probe=test!=null;}
        void Signal(){
            if(wake.CurrentCount==0)wake.Release();
        }
        sealed class FocusPlan {
            internal readonly ForegroundStamp Original;
            internal volatile bool Cancelled,Started;
            internal FocusPlan(ForegroundStamp original){Original=original;}
        }
        FocusPlan preparing,submitted;
        void StartWorker(){
            if(started)return;
            started=true;
            var thread=new Thread(Run){IsBackground=true,Name="SparrowChat TSF"};
            thread.SetApartmentState(ApartmentState.STA);thread.Start();
        }
        // Focus only. Keep the current composition, results and waiting state intact.
        public void PrepareFocus(){
            lock(gate){
                if(closed || preparing!=null)return;
                preparing=new FocusPlan(app.testing?default:NativeVoiceFocus.Read());
                StartWorker();Signal();
            }
        }
        public void CancelPreparation(){
            lock(gate){
                if(preparing!=null)preparing.Cancelled=true;
                preparing=null;
            }
        }
        internal bool PreparationStarted {get{lock(gate)return preparing?.Started==true;}}
        public void Submit(string text,bool incomplete=false){
            lock(gate){
                if(closed)return;
                version++;answer=null;extra.Clear();Error=null;Partial=false;
                cursor=null;ahead=int.MaxValue;code=text;pendingPrefix=incomplete;selected=pendingChoice;pendingChoice=null;
                if(submitted!=null)submitted.Cancelled=true;
                if(text==null && preparing!=null)preparing.Cancelled=true;
                submitted=text==null?null:preparing;
                preparing=null;
                if(!started && text==null)return;
                StartWorker();
                hasRequest=true;Signal();
            }
        }
        public string[] Poll(){
            lock(gate){var a=answer;answer=null;return a;}
        }
        public void Select(string word){pendingChoice=word;}
        public void Browse(Composition doc,int at){
            if(at<0 || at>=doc.Labels.Count || code==null || doc.RimeCode!=code)return;
            lock(gate){
                if(extra.Count!=0){
                    if(doc.AppendImePage(extra.ToArray())>0)app.redraw=app.panelDirty=app.wheelDirty=true;
                    extra.Clear();
                }
                var word=doc.Labels[at];
                int remaining=doc.Labels.Count-at;
                if(cursor==word && ahead==remaining)return;
                cursor=word;ahead=remaining;Signal();
            }
        }
        public void ReleaseIfInactive(){
            if(code!=null && (app.configuring || app.dictating || app.systemInput!=null || app.autoReception))Pause();
        }
        public void Pause(){pendingChoice=null;Submit(null);}
        public void Dispose(){
            lock(gate){if(closed)return;closed=true;version++;if(started)Signal();}
        }

        ImeWindow host;
        TextBox edit;
        float serviceReadyAt;
        IntPtr session;
        readonly StringBuilder buffer=new StringBuilder(12288);
        string previous,prefix="";
        int syllables;
        bool Focused=>FieldHasFocus(host,edit);
        void Run(){
            try{
                using(host=new ImeWindow()){
                    edit=new TextBox{Multiline=true,Dock=DockStyle.Fill};
                    // The edit can have keyboard focus before TSF has switched documents.
                    // Keep this deadline across superseding spellings on the same STA.
                    edit.GotFocus+=(s,e)=>serviceReadyAt=Time+.100f;
                    host.Controls.Add(edit);host.ActiveControl=edit;
                    if(!app.testing || probe)host.Show();
                    else _=host.Handle; // Offline checks must never activate or inject into the desktop.
                    host.BeginInvoke(new Action(Pump));
                    Application.Run();
                }
            }catch(Exception e){Log("Current IME host "+e.GetType().Name);Error="TSF 窗口不可用";}
        }
        async void Pump(){
            try{
                while(!closed){
                    await wake.WaitAsync();
                    if(closed)break;
                    string text,choice;bool change,incomplete;int id;FocusPlan plan;
                    lock(gate){
                        id=version;change=hasRequest;hasRequest=false;
                        text=code;incomplete=pendingPrefix;choice=selected;selected=null;
                        plan=change?submitted:preparing;
                        if(change && preparing!=null)Signal();
                    }
                    try{
                        if(plan!=null && !plan.Started && !plan.Cancelled){
                            int next=change?id:id+1;
                            // Cancelled strokes need not advance version. A new press gets its own attempt.
                            altAttempt=-1;
                            plan.Started=true;
                            await AcquireFocus(next,plan);
                        }
                        if(change && id==version)await ProcessCode(id,text,choice,incomplete);
                        else if(!change && plan==null && previous!=null && Focused)await Track(id);
                    }catch(Exception e){
                        Log("Current IME request "+e.GetType().Name);
                        try{await CloseComposition();}catch{Drop();}
                        lock(gate)if(id==version)Error=e is ImeFailure?e.Message:"TSF 接口不可用";
                    }
                }
            }catch(Exception e){Log("Current IME loop "+e.GetType().Name);Error="TSF 会话异常";}
            finally{
                try{await CloseComposition();}catch{Drop();}
                host.Close();Application.ExitThread();
            }
        }
        sealed class ImeFailure:Exception{internal ImeFailure(string message):base(message){}}
        string Preedit(){
            if(session==IntPtr.Zero || !Focused)return "";
            buffer.Clear();
            return ImePreedit(session,buffer,buffer.Capacity)>0?buffer.ToString():"";
        }
        bool Matches(string target)=>session!=IntPtr.Zero && Focused &&
            Canonical(Preedit())==Canonical(prefix+target);
        bool Ready()=>Focused && FreeModifiers() && Profile(out var name) && name==Name;
        void Drop(){
            var h=session;session=IntPtr.Zero;previous=null;prefix="";
            ResetPages();
            if(h!=IntPtr.Zero)ImeEnd(h);
            if(!edit.IsDisposed)edit.Clear();
        }
        async Task<bool> Clean(){
            if(!Focused || Preedit().Length==0)return true;
            int hr=ImeTerminate(session);
            Log("Current IME terminate hr="+hr.ToString("X8"));
            await Task.Delay(15);
            if(Preedit().Length==0)return true;
            if(closed || !Ready() || ImeSend(session,27)!=1)return false;
            Log("Current IME residual Esc");
            await Task.Delay(40);
            return Preedit().Length==0;
        }
        async Task CloseComposition(){
            if(session==IntPtr.Zero)return;
            try{if(!await Clean())Log("Current IME residual after cancellation");}
            finally{Drop();}
        }
        int altAttempt=-1;
        async Task AcquireFocus(int id,FocusPlan plan){
            bool Live()=>!closed && (plan!=null ? !plan.Cancelled : id==version);
            if(!host.Visible || !Live())return;
            if(!Focused){
                var original=plan!=null?plan.Original:NativeVoiceFocus.Read();
                if(!Live())return;
                var alt=new VoiceAltFallback();
                var start=Time;
                RequestForeground(host,edit,original,!app.testing && altAttempt!=id,ref alt);
                while(Live() && Time-start<.625f && !FinishFocus(host,edit,ref alt)){
                    if(alt.Pending){
                        alt.Poll(Time-start,host.Handle,NativeVoiceFocus.Read,
                            stamp=>!app.LaunchHeld && NativeVoiceFocus.Safe(stamp),
                            keys=>{
                                // Always allow the release after a partially delivered Alt.
                                if(keys.Length==2){
                                    if(!Live())return 0;
                                    altAttempt=id;
                                }
                                return VoiceKeySender.Send(keys);
                            },()=>{
                                if(Live()){
                                    bool retry=SetForegroundWindow(host.Handle);
                                    Log("Current IME Alt retry="+retry+" elapsedMs="+(int)((Time-start)*1000));
                                }
                            });
                    }
                    if(Live() && !FinishFocus(host,edit,ref alt))await Task.Delay(15);
                }
                // WinForms can report local focus before foreground activation finishes.
                if(Focused)serviceReadyAt=Time+.100f;
                if(Live())Log("Current IME early="+(plan!=null)+" focused="+Focused+" alt="+(altAttempt==id)+" elapsedMs="+(int)((Time-start)*1000));
            }
        }
        async Task Begin(int id){
            // A completed gesture inherits its first press, including the one Alt budget.
            if(submitted==null)await AcquireFocus(id,null);
            while(!closed && id==version && Focused && Time<serviceReadyAt){
                await Task.Delay(Math.Max(1,(int)Math.Ceiling((serviceReadyAt-Time)*1000)));
            }
            if(closed || id!=version)return;
            if(!Focused)throw new ImeFailure("输入面板未获焦点");
            if(!Profile(out var name))throw new ImeFailure("当前不是中文 TSF 输入法");
            Name=name;
            session=ImeBegin(edit.Handle);
            if(session==IntPtr.Zero)throw new ImeFailure("当前输入法不支持 TSF");
            if(!await Clean())throw new ImeFailure("无法结束上次拼音");
            edit.Clear();
            await Task.Delay(25);
        }
        async Task ProcessCode(int id,string text,string choice,bool incomplete){
            string target=text==null?null:Spelling(text);
            bool continued=false;
            if(choice!=null && previous!=null && Ready() && Matches(previous)){
                await Align(id,choice);
                if(id!=version)return;
                var current=Words();
                int method=id==version && current!=null && Array.IndexOf(current,choice)>=0 && Ready() &&
                    Matches(previous) ? ImeChoose(session,choice):0;
                if(method!=0){
                    for(int i=0;i<8;i++){
                        await Task.Delay(12);
                        if(!Matches(previous))break;
                    }
                    if(target!=null && target.Length!=0){
                        string pre=Canonical(Preedit());
                        if(pre==Canonical(prefix+choice+target)){prefix+=choice;continued=true;}
                        else if(pre==Canonical(target)){prefix="";continued=true;}
                    }
                }
                Log("IME native selection="+method+" page="+page+" continued="+continued+" committed="+(edit.TextLength>0)+" exact="+(edit.Text==prefix+choice));
            }
            if(id!=version)return;
            if(text==null){await CloseComposition();return;}
            if(string.IsNullOrEmpty(target) || target.Length>128)throw new ImeFailure("拼音超出兼容范围");
            int keep=0;
            if(!continued && choice==null && previous!=null && prefix=="" && previous!=target &&
               Ready() && Matches(previous))keep=Common(previous,target);
            if(keep>0 && page>0){
                await Align(id,all[0]);
                if(page!=0)keep=0;
            }
            syllables=text.Split('\'').Length;
            for(int attempt=0;attempt<2 && id==version;attempt++){
                int pos=0;
                if(attempt==0 && continued){pos=target.Length;Operation="continue";}
                else if(attempt==0 && keep>0){
                    Operation=keep==previous.Length?"append":keep==target.Length?"delete":"replace";
                    int n=previous.Length;
                    for(;n>keep && id==version;n--){
                        if(!Ready() || ImeSend(session,8)!=1)break;
                        await Task.Delay(32);
                        if(!Matches(previous.Substring(0,n-1)))break;
                    }
                    if(n!=keep)continue;
                    pos=keep;
                }else{
                    Operation=attempt==0?"full":"replay";
                    await CloseComposition();
                    if(id!=version)return;
                    await Begin(id);
                }
                ResetPages();previous=null;
                for(;pos<target.Length && id==version;pos++){
                    if(!Ready())throw new ImeFailure("输入面板失去焦点或输入法已切换");
                    int key=target[pos]=='\''?0xDE:char.ToUpperInvariant(target[pos]);
                    if(ImeSend(session,key)!=1)throw new ImeFailure("系统未接受模拟按键");
                    await Task.Delay(pos+1<target.Length?12:40);
                }
                if(id!=version)return;
                string[] first=null;
                // A cold TSF service can publish the first composition late.
                // Replaying too early appends the same spelling a second time.
                int polls=attempt==0 && altAttempt==id ? 45 : 23;
                for(int n=0;n<polls && id==version;n++){
                    if(!Focused)throw new ImeFailure("输入面板失去焦点");
                    first=Matches(target)?Words():null;
                    if(first!=null)break;
                    if(n==polls-1 && Logging)Log("Current IME query attempt="+attempt+" poll="+n+" pre="+Preedit().Length+" target="+target.Length+" match="+Matches(target)+" field="+edit.TextLength+" count="+(Words()?.Length??0));
                    await Task.Delay(16);
                }
                if(id!=version)return;
                if(first==null && incomplete){
                    // No matching candidates for a bare initial is not a TSF failure.
                    if(Matches(target))previous=target;
                    lock(gate)if(id==version)answer=Array.Empty<string>();
                    return;
                }
                if(first==null)continue;
                previous=target;
                AddPage(first);
                float until=Time+.15f;
                while(id==version && all.Count<15 && Time<until && !end){
                    if(!await Move(id,1,true))break;
                }
                if(id!=version)return;
                var result=all.ToArray();
                lock(gate){
                    if(id!=version)return;
                    Partial=!Array.Exists(result,w=>new System.Globalization.StringInfo(w).LengthInTextElements==syllables);
                    answer=result;
                }
                await Align(id,null);
                return;
            }
            if(id==version)throw new ImeFailure("TSF 未返回匹配当前拼音的候选");
        }

        readonly List<string[]> pages=new List<string[]>();
        readonly List<string> all=new List<string>();
        int page;
        bool end;
        void ResetPages(){pages.Clear();all.Clear();page=-1;end=false;}
        string[] Words(){
            buffer.Clear();
            return session!=IntPtr.Zero && Focused && ImeCandidates(session,buffer,buffer.Capacity)>0
                ?Parse(buffer.ToString(),syllables):null;
        }
        int Find(string word)=>pages.FindIndex(p=>Array.IndexOf(p,word)>=0);
        void AddPage(string[] words){
            page=pages.Count;pages.Add(words);
            foreach(var w in words)if(all.Count<160 && !all.Contains(w))all.Add(w);
            if(pages.Count>=40 || all.Count>=160)end=true;
        }
        async Task<bool> Move(int id,int direction,bool extend){
            if(id!=version || !Ready() || !Matches(previous) || page<0)return false;
            int dest=page+direction;
            if(dest<0 || (dest>=pages.Count && !extend))return false;
            var old=string.Join("\t",pages[page]);
            if(ImeSend(session,direction>0?34:33)!=1){end=true;return false;}
            for(int i=0;i<9;i++){
                await Task.Delay(14);
                // Finish observing a key already in flight before handling the latest request.
                if(!Matches(previous))break;
                var w=Words();if(w==null)continue;
                var key=string.Join("\t",w);
                if(key==old)continue;
                int actual=pages.FindIndex(p=>string.Join("\t",p)==key);
                if(actual>=0){
                    page=actual;
                    if(actual!=dest)end=true;
                    return actual==dest;
                }
                if(extend && dest==pages.Count){AddPage(w);return true;}
                // Cloud reordering: never assume that a slot still has the same word.
                if(dest<pages.Count){pages[dest]=w;page=dest;return true;}
                break;
            }
            end=true;return false;
        }
        async Task Align(int id,string fixedChoice){
            for(int n=0;n<42 && id==version && page>=0;n++){
                var target=fixedChoice??cursor??all[0];
                int wanted=Find(target);
                if(wanted<0 || wanted==page)return;
                if(!await Move(id,Math.Sign(wanted-page),false))return;
            }
        }
        async Task Track(int id){
            if(cursor==null || page<0)return;
            await Align(id,null);
            if(id==version && !end && ahead<=11){
                int before=all.Count;
                var start=cursor;
                while(id==version && cursor==start && !end && all.Count-before<10){
                    if(!await Move(id,1,page==pages.Count-1))break;
                }
                lock(gate)if(id==version && all.Count>before)
                    extra.AddRange(all.GetRange(before,all.Count-before));
            }
            await Align(id,null);
        }
    }

    PanelIme panelIme;
    void PrepareImeFocus(){
        if(panelIme==null)return;
        CancelVrFocusAttempt();
        if(autoReception || oneShotPending)ResetAutoVoice();
        panelIme.PrepareFocus();
    }
    bool HasEngine=>rime!=null || panelIme!=null;
    void ReleaseEngine(){
        panelIme?.Dispose();panelIme=null;
        rime?.Dispose();rime=null;
    }
    void SubmitEngine(string code){
        if(panelIme!=null){
            // The TSF host now owns the request. Do not retry the voice panel behind it.
            if(code!=null)CancelVrFocusAttempt();
            // Automatic dictation has no completion event. A real spelling takes
            // ownership; a transcript-only Change() with null code must keep listening.
            if(code!=null && (autoReception || oneShotPending)){
                ResetAutoVoice();
                ClearVoiceFeedback();
            }
            panelIme.Submit(code,RadialPrefix);
        }
        else rime?.Submit(code,code==null?null:doc.RimeContext,RadialPrefix);
        waiting=HasEngine && code!=null;
    }
}
