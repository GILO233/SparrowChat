using System;
using System.Linq;
using System.IO;
using System.Threading;
using VRPinyin.Kuaizi;

class RimeTests {
    static void Require(bool ok,string label){if(!ok)throw new Exception(label);}
    static string[] Wait(RimeSession engine)=>Wait(engine,out _);
    static string[] Wait(RimeSession engine,out string hint){
        for(int i=0;i<5000;i++){
            Require(engine.Error==null,engine.Error);
            var words=engine.Take(out hint);
            if(words!=null)return words;
            Thread.Sleep(1);
        }
        throw new TimeoutException("Rime");
    }
    static int Main(){
        try {
            if(Path.GetFileName(typeof(RimeTests).Assembly.Location)=="VRCompose.exe")return Simulate();
            Run();
            RecoveryChecks();
            return 0;
        }
        catch(Exception ex){ Console.Error.WriteLine(ex.Message); return 1; }
    }
    // Run a private copy of this test executable as a controlled pipe peer.
    static int Simulate(){
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        string mode=File.ReadAllText("mode");
        bool first=!File.Exists("started");
        File.AppendAllText("started","1");
        Console.WriteLine("ready 1.18.0");
        if(mode=="idle" && first)return 7;
        string query;
        while((query=Console.ReadLine())!=null){
            if(mode=="idle" && File.ReadAllText("started").Length==2)return 7;
            if(mode=="persistent" || (first && mode=="exit"))return 7;
            if(first && mode=="timeout"){File.WriteAllText("blocked","1");Thread.Sleep(8000);}
            Console.WriteLine(query=="ni"?"你":query=="hao"?"好":"你");
        }
        return 0;
    }
    static void RecoveryChecks(){
        foreach(string mode in new[]{"segment","exit","timeout","persistent","idle"}){
            string folder=Path.Combine(Path.GetTempPath(),"vrime-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try{
                File.Copy(typeof(RimeTests).Assembly.Location,Path.Combine(folder,"VRCompose.exe"));
                File.WriteAllText(Path.Combine(folder,"mode"),mode);
                using(var engine=new RimeSession(folder)){
                    if(mode=="idle"){
                        Require(SpinWait.SpinUntil(()=>engine.TakeNotice()?.Contains("restart succeeded; idle")==true,5000),"idle restart");
                        engine.Submit("ni");
                        Require(Wait(engine)[0]=="你" && File.ReadAllText(Path.Combine(folder,"started")).Length==3,"fresh retry after idle");
                        Console.WriteLine("idle recovery followed by a separate crash passed");
                        continue;
                    }
                    engine.Submit(mode=="segment"?"ni'hao":"ni");
                    if(mode=="timeout"){
                        Require(SpinWait.SpinUntil(()=>File.Exists(Path.Combine(folder,"blocked")),3000),"timeout fixture");
                        engine.Submit("hao");
                    }
                    if(mode=="persistent"){
                        Require(SpinWait.SpinUntil(()=>engine.Error!=null,5000),"bounded restart");
                        Require(engine.Error.Contains("retry failed"),"missing failure reason");
                    }else{
                        var result=Wait(engine);
                        Require(result[0]==(mode=="segment"?"你好":mode=="timeout"?"好":"你"),mode);
                        if(mode=="segment")Require(result.Contains("你"),"retain prefix");
                        Require(engine.Ready && !engine.Recovering,"ready after "+mode);
                    }
                    string notice=engine.TakeNotice();
                    Require(notice!=null && notice.Contains(mode=="segment"?"segmented":mode=="timeout"?"timeout":"restarting"),"log "+mode);
                    Require(File.ReadAllText(Path.Combine(folder,"started")).Length==(mode=="segment"?1:2),"launch count "+mode);
                    Console.WriteLine(mode+" passed: "+notice);
                }
            }finally{
                // Windows can briefly retain the executable mapping after exit.
                foreach(string f in new[]{"mode","started","blocked","VRCompose.exe"}){
                    for(int i=0;;i++){
                        try{File.Delete(Path.Combine(folder,f));break;}
                        catch(UnauthorizedAccessException) when(i<40){Thread.Sleep(50);}
                        catch(IOException) when(i<40){Thread.Sleep(50);}
                    }
                }
                Directory.Delete(folder);
            }
        }
    }
    static void Run(){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var doc=new Composition();
        using(var engine=new RimeSession("Assets/StreamingAssets/VRRime")){
            foreach(var syllable in Slip.Syllables.Split(' ')){
                doc.Clear();
                doc.Type(syllable.Replace('ü','v').ToUpperInvariant());
                engine.Submit(doc.RimeCode);
                Require(doc.ApplyRime(Wait(engine)) && doc.Count==1,syllable);
                if(syllable=="en")Require(doc.Labels[0]=="恩" && doc.Labels[1]=="嗯","en");
                if(syllable=="heng")Require(doc.Labels.Contains("哼"),"heng");
            }
            Console.WriteLine(Slip.Syllables.Split(' ').Length+" single syllables via Rime");
            foreach(string pair in new[]{
                "NI SHI ZEN ME SHUI DE ZHAO JIAO DE|你是怎么睡得着觉的",
                "NI HAO A XIAO PENG YOU MEN NI SHI ZEN ME SHUI DE ZHAO JIAO DE|你好啊小朋友们你是怎么睡得着觉的",
                "WO HAI XIANG ZAI SHUI YI HUI ER|我还想再睡一会儿",
                "WO YAO QU CHONG QING WAN|我要去重庆玩",
                "SHUI DE ZHAO JIAO|睡得着觉",
                "CHI HUO GUO|吃火锅",
                "NI HAO SHI JIE|你好世界",
                "WO MEN YI QI QU CHI HUO GUO|我们一起去吃火锅"
            }){
                doc.Clear();
                var parts=pair.Split('|');
                foreach(var key in parts[0].Split(' ')){
                    doc.Type(key);
                    engine.Submit(doc.RimeCode);
                }
                Require(doc.Labels.Count==0,"no speculative candidates");
                var ranked=Wait(engine);
                Require(ranked[0]==parts[1],"raw engine "+pair+" got "+ranked[0]);
                Require(doc.ApplyRime(ranked) && doc.Text==parts[1] && doc.Labels[0]==doc.Text,pair);
                Console.WriteLine(parts[0]+" -> "+doc.Text);
                Require(doc.Labels.Distinct().Count()==doc.Labels.Count,"duplicates");
            }
            doc.Choose(doc.Labels.ToList().IndexOf("我们一起"));
            Require(doc.Start==4 && doc.RimeCode=="qu'chi'huo'guo","partial");
            engine.Submit(doc.RimeCode);
            Require(doc.ApplyRime(Wait(engine)) && doc.Text=="我们一起去吃火锅","suffix");
            doc.Choose(0);
            Require(doc.Start<0 && doc.Text=="我们一起去吃火锅","commit");
            doc.Clear();
            foreach(string key in "NI SHI ZEN ME SHUI DE ZHAO JIAO DE".Split(' ')){
                doc.Type(key);
                if(doc.RimeCode==null)continue;
                engine.Submit(doc.RimeCode);
                doc.ApplyRime(Wait(engine));
            }
            Require(doc.Text=="你是怎么睡得着觉的","incremental");
            doc.Delete();
            engine.Submit(doc.RimeCode);
            Require(doc.ApplyRime(Wait(engine)) && doc.Text=="你是怎么睡得着觉","delete");
            doc.Clear();
            foreach(var key in "SHUI DE ZHAO".Split(' '))doc.Type(key);
            engine.Submit(doc.RimeCode);
            Require(doc.ApplyRime(Wait(engine)),"prefix query");
            doc.Choose(doc.Labels.ToList().IndexOf("睡得着"));
            foreach(var key in new[]{"JIAO","DE"}){
                doc.Type(key);
                engine.Submit(doc.RimeCode,doc.RimeContext);
                var result=Wait(engine,out var hint);
                Require(doc.ApplyRime(result,hint) && doc.At(3)=="觉","confirmed continuation "+key);
            }
            Require(doc.Text=="睡得着觉的" && doc.Labels[0]=="觉的","context suffix only");
            doc.Choose(0);
            doc.Literal("。");
            doc.Type("JIAO");doc.Type("DE");
            Require(doc.RimeContext==null,"stop at punctuation");
            doc.Clear();
            doc.Type("NI");doc.Type("HAO");
            engine.Submit(doc.RimeCode);
            Require(doc.ApplyRime(Wait(engine)) && doc.Text=="你好","before edit");
            doc.Edit(1);
            engine.Submit(doc.RimeCode);
            Require(doc.ApplyRime(Wait(engine)) && doc.Text=="你好","edit");
            doc.Choose(doc.Labels.ToList().IndexOf("号"));
            Require(doc.Text=="你号","edit via Rime");
            // Exceeds the bridge's 512-byte request limit. Each half is valid.
            string longCode=string.Join("'",Enumerable.Repeat("ni'hao",80));
            engine.Submit(longCode);
            var longAnswer=Wait(engine);
            Require(longAnswer[0].Length==160 && engine.Ready,"long split");
            Require(engine.TakeNotice()?.Contains("segmented")==true,"split diagnostic");
            engine.Submit("ni'hao");
            engine.Submit(null);
            Thread.Sleep(30);
            Require(engine.Take()==null,"stale response");
        }
        using(var missing=new RimeSession("missing")){
            Require(!missing.Ready && missing.Error!=null,"fallback");
        }
        doc.Clear();
        doc.Type("CHI");doc.Type("HUO");doc.Type("GUO");
        Require(doc.RimeCode=="chi\x27huo\x27guo","preserve pending input");
        Console.WriteLine("Rime integration checks passed");
    }
}
