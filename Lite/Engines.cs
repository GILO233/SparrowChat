using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

sealed partial class App {
    const int WindowsEngine=0,LightEngine=1,FullEngine=2;
    static readonly string[] EngineNames={"微软拼音（推荐）","离线拼音（轻量版）","离线拼音（完整版）"};
    static readonly string[] EngineLabels={"微软拼音","离线拼音（轻量版）","离线拼音（完整版）"};
    int currentEngine=-1;
    event Action EngineChanged;
    string Engine=>rime==null?(currentEngine<0?"待机":"不可用"):rime.Ready?EngineLabels[currentEngine]:"启动中";
    static string RimeData=>Path.Combine(Data,"VRRime");
    void StartEngine(int selection){
        // The helper owns all native engine resources. Do not launch the next
        // helper until the previous pipe, process and worker have been closed.
        rime?.Dispose();rime=null;sleeping=false;
        var models=selection==FullEngine?ModelStore.Location():null;
        if(selection==FullEngine && models==null){
            selection=LightEngine;
            Tip("未安装完整模型，已切换到离线拼音（轻量版）");
        }
        currentEngine=selection;
        rime=new RimeSession(RimeData,selection==WindowsEngine,selection==LightEngine,models){MeasureQueries=Surface.Recording};
        Log("Chinese engine starting "+selection);
        var code=doc.RimeCode;
        waiting=code!=null;
        if(waiting)rime.Submit(code,doc.RimeContext);
        else spiral.Rebind(Basic,continuing);
        repaint=redraw=resetRows=true;
    }
}

static class ModelStore {
    internal const string Name="wanxiang-lts-zh-hans.gram";
    internal const long Length=383928364;
    const long AlternateLength=383924268;
    const string AlternateSha="8faf066988a00fdd31e0d80f231e0b8db8ea78f3412b3214c700fd3ebb53af0e";
    static bool KnownSize(long size)=>size==Length || size==AlternateLength;
    const string Sha="9dee9f9135e46dd953cfd4d233d566d839f2447738503d6047211b2313ef8bf6";
    internal const string Mirror="https://cnb.cool/amzxyz/rime-wanxiang/-/releases/download/model/"+Name;
    internal const string Address="https://github.com/amzxyz/rime-wanxiang-data/releases/download/LTS/"+Name;
    internal static string Folder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VRPinyinLite","Models");
    static bool Present(string directory){
        try{
            var info=new FileInfo(Path.Combine(directory,Name));
            return info.Exists && KnownSize(info.Length);
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    internal static string Location(){
        if(Present(Folder))return Folder;
        var bundled=Path.Combine(App.Data,"VRRime");
        return Present(bundled)?bundled:null;
    }
    internal static async Task Fetch(string local,IProgress<int> progress,CancellationToken ct){
        if(local!=null){
            using(var file=File.OpenRead(local))
                await Install(file,Folder,progress,ct).ConfigureAwait(false);
            return;
        }
        await WithFallback(Download,progress,ct).ConfigureAwait(false);
    }
    internal static async Task WithFallback(Func<string,IProgress<int>,CancellationToken,Task> download,IProgress<int> progress,CancellationToken ct){
        try{
            using(var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                attempt.CancelAfter(TimeSpan.FromMinutes(15));
                await download(Mirror,progress,attempt.Token).ConfigureAwait(false);
            }
            return;
        }catch(Exception ex) when(!ct.IsCancellationRequested && (ex is HttpRequestException ||
            ex is InvalidDataException || ex is OperationCanceledException || ex is IOException ||
            ex is System.Net.WebException || ex is ObjectDisposedException)){
            RecoveryLog.Write("Model mirror failed "+ex.GetType().Name);
        }
        ct.ThrowIfCancellationRequested();
        progress?.Report(-1);
        await download(Address,progress,ct).ConfigureAwait(false);
    }
    static async Task Download(string url,IProgress<int> progress,CancellationToken ct){
        using(var client=new HttpClient(new HttpClientHandler{UseCookies=false}){Timeout=TimeSpan.FromSeconds(30)})
        using(var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false)){
            response.EnsureSuccessStatusCode();
            var size=response.Content.Headers.ContentLength;
            if(size.HasValue && !KnownSize(size.Value))throw new InvalidDataException();
            using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using(ct.Register(()=>stream.Dispose()))
                await Install(stream,Folder,progress,ct).ConfigureAwait(false);
        }
    }
    internal static async Task Install(Stream input,string folder,IProgress<int> progress,CancellationToken ct){
        Directory.CreateDirectory(folder);
        string final=Path.Combine(folder,Name);
        string temp=final+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            var bytes=new byte[131072];
            long total=0;
            int last=-1;
            using(var sha=SHA256.Create())
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,bytes.Length,true)){
                for(;;){
                    ct.ThrowIfCancellationRequested();
                    int read=await input.ReadAsync(bytes,0,bytes.Length,ct).ConfigureAwait(false);
                    if(read==0)break;
                    total+=read;
                    if(total>Length)throw new InvalidDataException();
                    sha.TransformBlock(bytes,0,read,null,0);
                    await output.WriteAsync(bytes,0,read,ct).ConfigureAwait(false);
                    int percent=(int)(100*total/Length);
                    if(percent!=last){last=percent;progress?.Report(last);}
                }
                sha.TransformFinalBlock(bytes,0,0);
                if(!KnownSize(total) || !string.Equals(BitConverter.ToString(sha.Hash).Replace("-",""),total==Length?Sha:AlternateSha,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            }
            ct.ThrowIfCancellationRequested();
            if(File.Exists(final))File.Replace(temp,final,null);else File.Move(temp,final);
            if(last!=100)progress?.Report(100);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}