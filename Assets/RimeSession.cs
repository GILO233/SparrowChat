using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Globalization;
using System.Collections.Generic;

// One worker owns the pipe, including teardown and restart. No Unity API on this thread.
public sealed class RimeSession : IDisposable {
    readonly string folder,exe,arguments,handshake;
    readonly bool windows;
    readonly Thread worker;
    readonly object gate=new object();
    readonly Queue<string> notices=new Queue<string>();
    Process process;
    public volatile int WorkerId;
    public volatile bool MeasureQueries;
    string pending,context,contextAnswer;
    bool pendingPrefix;
    string[] answer;
    int revision;
    volatile bool stopping;
    public volatile bool Ready;
    public volatile string Error;
    public volatile bool Recovering;

    public RimeSession(string folder,bool windows=false,bool light=false,string modelDir=null){
        this.windows=windows;
        arguments=light?"--light":modelDir==null?"":"--model-dir \""+modelDir+"\"";
        handshake=windows?"ready windows":light?"ready light 1.18.0":"ready 1.18.0";
        this.folder=Path.GetFullPath(folder);
        exe=Path.Combine(this.folder,windows?"WindowsPinyin.exe":"VRCompose.exe");
        if(!File.Exists(exe)){Error=Path.GetFileName(exe)+" missing";return;}
        worker=new Thread(Run){IsBackground=true,Name=windows?"Windows Pinyin":"VR Pinyin Rime"};
        worker.Start();
    }
    void Notice(string message){
        lock(gate){
            if(notices.Count>=16)notices.Dequeue();
            notices.Enqueue(message);
        }
    }
    public string TakeNotice(){
        lock(gate)return notices.Count==0?null:notices.Dequeue();
    }
    public void Submit(string code,string prior=null,bool prefix=false){
        lock(gate){
            revision++;
            answer=null;
            pending=code;pendingPrefix=prefix;
            context=prior;
            contextAnswer=null;
            Monitor.Pulse(gate);
        }
    }
    public string[] Take()=>Take(out _);
    public string[] Take(out string contextual){
        lock(gate){
            contextual=contextAnswer;
            var result=answer;
            answer=null;
            return result;
        }
    }
    void StartEngine(){
        process=Process.Start(new ProcessStartInfo {
            FileName=exe,Arguments=arguments,WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardOutputEncoding=new UTF8Encoding(false)
        });
        WorkerId=process.Id;
        if(Read(8000)!=handshake)throw new InvalidDataException("startup handshake failed");
        Ready=true;
    }
    string Read(int timeout){
        var read=process.StandardOutput.ReadLineAsync();
        if(!read.Wait(timeout))throw new TimeoutException(timeout==8000?"startup timeout (8s)":"query timeout (2s)");
        if(read.Result==null)throw new EndOfStreamException("pipe closed");
        return read.Result;
    }
    void Run(){
        bool retry=false;
        string firstKey=null;
        string[] firstChoices=null;
        try{
            while(!stopping){
                try{
                    if(process==null)StartEngine();
                    int id;
                    string code,prior;bool prefix;
                    lock(gate){
                        if(!stopping && pending==null)Monitor.Wait(gate,500);
                        if(stopping)return;
                        code=pending;prefix=pendingPrefix;
                        prior=context;
                        id=revision;
                    }
                    if(process.HasExited)throw new EndOfStreamException("process exited");
                    if(code==null){
                        if(retry){retry=Recovering=false;Notice("restart succeeded; idle");}
                        continue;
                    }
                    int queries=0;
                    // A prefix can legitimately yield no words. Do not restart the worker.
                    string[] results=prefix ? Query(code) : Resolve(code,s=>{queries++;return Query(s);},
                        ()=>stopping || id!=Volatile.Read(ref revision));
                    if(results==null || id!=Volatile.Read(ref revision))continue;
                    if(windows && code.IndexOf('\'')>0){
                        var key=code.Substring(0,code.IndexOf('\''));
                        if(firstKey!=key){
                            firstChoices=Query(key);firstKey=key;
                        }
                        if(id!=Volatile.Read(ref revision) || stopping)continue;
                        var expanded=new List<string>(results);
                        expanded.AddRange(firstChoices);
                        results=expanded.ToArray();
                    }
                    string hint=null;
                    if(prior!=null && prior.Length<=512 && !retry)hint=Query(prior)[0];
                    lock(gate){
                        if(id!=revision)continue;
                        if(queries>1)Notice("segmented query succeeded; requests="+queries);
                        if(retry)Notice("recovery succeeded");
                        retry=Recovering=false;
                        answer=results;
                        contextAnswer=hint;
                        pending=null;
                        context=null;
                    }
                }catch(Exception e){
                    if(stopping)return;
                    string reason=(Ready?"query: ":"startup: ")+e.GetBaseException().Message;
                    if(process!=null && process.HasExited)reason+=" exit="+process.ExitCode;
                    Ready=false;
                    if(windows || retry){Error=(windows?"Windows: ":"retry failed: ")+reason;return;}
                    retry=Recovering=true;
                    Notice(reason+"; restarting and retrying latest request");
                    StopEngine();
                }
            }
        }catch(Exception e){if(!stopping)Error=e.Message;}
        finally{
            Ready=Recovering=false;
            try{StopEngine();}catch(Exception e){if(!stopping)Error="shutdown failed: "+e.Message;}
        }
    }
    // Keep all prefix choices. If the top 40 lack a full sentence, split at
    // syllable boundaries and merge the best complete result from each half.
    internal static string[] Resolve(string code,Func<string,string[]> query,Func<bool> cancelled){
        if(cancelled())return null;
        var words=code.Length<=512?query(code):Array.Empty<string>();
        if(cancelled())return null;
        int count=1;
        foreach(char c in code)if(c=='\'')count++;
        foreach(string w in words)
            if(!string.IsNullOrEmpty(w) && new StringInfo(w).LengthInTextElements==count)return words;
        if(count==1)throw new InvalidDataException("no single-syllable candidate");
        int split=-1;
        for(int i=0;i<count/2;i++)split=code.IndexOf('\'',split+1);
        var left=Resolve(code.Substring(0,split),query,cancelled);
        if(left==null)return null;
        var right=Resolve(code.Substring(split+1),query,cancelled);
        if(right==null)return null;
        var merged=new List<string>{Full(left,count/2)+Full(right,count-count/2)};
        foreach(string w in words)if(!string.IsNullOrEmpty(w))merged.Add(w);
        foreach(string w in left)if(!string.IsNullOrEmpty(w))merged.Add(w);
        return merged.ToArray();
    }
    static string Full(string[] words,int length){
        foreach(string w in words)
            if(!string.IsNullOrEmpty(w) && new StringInfo(w).LengthInTextElements==length)return w;
        throw new InvalidDataException("incomplete segment");
    }
    string[] Query(string code){
        long start=MeasureQueries?Stopwatch.GetTimestamp():0;
        try{
        byte[] bytes=Encoding.ASCII.GetBytes(code+"\n");
        var stream=process.StandardInput.BaseStream;
        stream.Write(bytes,0,bytes.Length);
        stream.Flush();
        return Read(2000).Split('\t');
        }finally{
            if(start!=0 && MeasureQueries)Notice((windows?"Windows":"Rime")+" query ms="+
                ((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency).ToString("F2",CultureInfo.InvariantCulture));
        }
    }
    void StopEngine(){
        var p=process;
        if(p==null)return;
        try{
            if(!p.HasExited){
                p.StandardInput.Close();
                if(!p.WaitForExit(250)){p.Kill();p.WaitForExit(500);}
            }
        }catch(InvalidOperationException){}
        finally{WorkerId=0;process=null;p.Dispose();}
    }
    public void Dispose(){
        lock(gate){
            if(stopping)return;
            stopping=true;
            Monitor.Pulse(gate);
        }
        if(worker==null || worker.Join(350))return;
        try{process?.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        worker.Join(500);
    }
}
