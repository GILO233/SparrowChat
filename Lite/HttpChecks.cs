using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

sealed partial class App {
    enum Work : byte { Translate, Speech, VisionBitmap, OcrTranslate }
    static async Task<string> LocalRequest(string response,int code,bool zip,Work kind=Work.Translate,bool cancel=false){
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using(var stop=new CancellationTokenSource(4000)){
            try{
                var o=new Options{Url="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/api/paas/v4/chat/completions",
                    Chat="glm-4-flash",Key="example.test",Target="zh-CN",Temperature=.3m};
                var accept=server.AcceptTcpClientAsync();
                o.VisionUrl=o.VoiceUrl=o.Url;o.VisionModel=o.Chat;o.VisionKey=o.VoiceKey=o.Key;
                using(var image=kind==Work.VisionBitmap?new System.Drawing.Bitmap(128,64):null){
                var call=kind==Work.VisionBitmap?CloudApi.Run(o,null,null,stop.Token,png:CloudApi.Picture(image)):
                    CloudApi.Run(o,"Hello",kind==Work.Speech?Encoding.ASCII.GetBytes("WAVE"):null,stop.Token,null,kind==Work.OcrTranslate);
                if(await Task.WhenAny(call,accept)==call)return await call;
                using(var peer=await accept)
                using(var stream=peer.GetStream()){
                    peer.ReceiveTimeout=3500;
                    var reader=new StreamReader(stream,Encoding.ASCII);
                    if(reader.ReadLine()!="POST /api/paas/v4/"+(kind==Work.Speech?"audio/transcriptions":"chat/completions")+" HTTP/1.1")throw new Exception("HTTP path");
                    int length=0;bool auth=false;
                    for(string line;(line=reader.ReadLine())!="";){
                        if(line==null)throw new IOException();
                        if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(line.Substring(15));
                        if(line=="Authorization: Bearer example.test")auth=true;
                    }
                    var chars=new char[length];
                    if(!auth || reader.ReadBlock(chars,0,length)!=length)throw new Exception("Headers");
                    string body=new string(chars);
                    foreach(var required in kind==Work.VisionBitmap?new[]{"glm-4-flash","zh-CN","image","base64"}:
                        kind==Work.Speech?new[]{"voice.wav","WAVE"}:new[]{"glm-4-flash","zh-CN","0.3","Hello"})
                        if(!body.Contains(required))throw new Exception("Body");
                    if(kind==Work.VisionBitmap){
                        // ReadBlock consumed Content-Length bytes. Parse the
                        // entire payload, verifying no backing-buffer tail.
                        if(body.Length==0 || body[body.Length-1]!='}' || body.IndexOf('\0')>=0)
                            throw new Exception("Vision payload length or trailing capacity");
                        using(var json=new MemoryStream(Encoding.ASCII.GetBytes(body)))
                            new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(CloudApi.ImageRequest)).ReadObject(json);
                    }
                    if(cancel){
                        stop.Cancel();
                        if(await Task.WhenAny(call,Task.Delay(2000))!=call)throw new Exception("Request cancellation timeout");
                        try{await call;}catch(OperationCanceledException){return "cancelled";}
                        throw new Exception("Expected cancellation");
                    }
                    byte[] bytes=Encoding.UTF8.GetBytes(response);
                    if(zip)using(var b=new MemoryStream()){
                        using(var gzip=new GZipStream(b,CompressionMode.Compress,true))gzip.Write(bytes,0,bytes.Length);
                        bytes=b.ToArray();
                    }
                    var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" Test\r\nContent-Type: application/json; charset=utf-8\r\n"+
                        (zip?"Content-Encoding: gzip\r\n":"")+"Content-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n");
                    stream.Write(header,0,header.Length);stream.Write(bytes,0,bytes.Length);
                }
                return await call;
                }
            }finally{server.Stop();}
        }
    }
    static int VerifyHttp(){
        if(!AppContext.TryGetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions",out var legacy) || legacy ||
           !AppContext.TryGetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto",out var weak) || weak ||
           ServicePointManager.SecurityProtocol!=SecurityProtocolType.SystemDefault)
            throw new Exception("Network initialization regressed to legacy framework defaults");
        Log("Modern .NET TLS switches and system protocol selection passed");
        const string response="{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"你好\"}}],\"created\":1777777777,\"model\":\"glm-4-flash\",\"usage\":{\"total_tokens\":30}}";
        foreach(bool gzip in new[]{false,true}){
            if(Task.Run(()=>LocalRequest(response,200,gzip)).GetAwaiter().GetResult()!="你好")throw new Exception("HTTP decoding");
            Log("Loopback GLM passed gzip="+gzip);
        }
        foreach(var mode in new[]{Work.Speech,Work.VisionBitmap,Work.OcrTranslate}){
            var result=Task.Run(()=>LocalRequest(mode==Work.Speech?"{\"text\":\"你好\"}":response,200,false,mode)).GetAwaiter().GetResult();
            if(result!="你好")throw new Exception("Request "+mode);
        }
        if(Task.Run(()=>LocalRequest(response,200,false,Work.Translate,true)).GetAwaiter().GetResult()!="cancelled")throw new Exception("Cancel");
        Log("Voice, vision, OCR translation requests and interrupted request passed");
        foreach(int status in new[]{200,401}){
            try{
                Task.Run(()=>LocalRequest(status==200?"<html>test</html>":"{\"error\":{\"code\":\"1001\"}}",status,false)).GetAwaiter().GetResult();
                throw new Exception("Expected HTTP failure");
            }catch(FeatureError err){
                if(!err.Message.Contains("HTTP "+status) || status==401 && !err.Message.Contains("1001"))throw;
            }
        }
        Log("HTTP status, GLM error and non-JSON response diagnostics passed");
        return 0;
    }
}