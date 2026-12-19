using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class NetworkCheck {
    static readonly Uri Target=new Uri(Options.Zhipu+"/chat/completions");
    static readonly string Report=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"NetworkCheck.log");
    static readonly object Gate=new object();
    static void Write(string s){
        lock(Gate)File.AppendAllText(Report,DateTime.Now.ToString("s")+" "+s+Environment.NewLine,Encoding.UTF8);
    }
    public static string Chain(Exception e){
        var s=new StringBuilder();
        for(;e!=null;e=e.InnerException){
            s.Append(e.GetType().Name);
            if(e is ArgumentException && e.TargetSite!=null)s.Append("/"+e.TargetSite.Name);
            if(e is WebException w)s.Append("/"+w.Status);
            if(e is SocketException socket)s.Append("/"+socket.NativeErrorCode);
            else if(e is System.ComponentModel.Win32Exception win)s.Append("/"+win.NativeErrorCode.ToString("X8"));
            s.Append(" ");
        }
        return s.ToString().Trim();
    }
    public static void Trace(string stage,Exception e){
        if(!App.Logging)return;
        try{Write(stage+" "+Chain(e)+(e is FeatureError?" "+e.Message:""));}catch{}
    }
    static async Task<int> Probe(string name,bool tls12){
        var watch=Stopwatch.StartNew();
        var old=ServicePointManager.SecurityProtocol;
        try{
            if(tls12)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            using(var h=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
            using(var client=new HttpClient(h){Timeout=TimeSpan.FromSeconds(10)})
            using(var req=new HttpRequestMessage(HttpMethod.Post,Target)){
                req.Headers.ExpectContinue=false;
                h.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
                req.Headers.ConnectionClose=true;
                req.Content=new StringContent("{}",Encoding.UTF8,"application/json");
                using(var res=await client.SendAsync(req).ConfigureAwait(false)){
                    int status=(int)res.StatusCode;
                    var data=await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                    bool glm=status==401 && data.Contains("1001");
                    Write(name+" HTTP "+status+" glmChallenge="+glm+" ms="+watch.ElapsedMilliseconds);
                    return glm?1:2;
                }
            }
        }catch(Exception e){Trace(name,e);return 0;}
        finally{ServicePointManager.SecurityProtocol=old;}
    }
    static async Task<string> Check(bool saved){
        Write("Starting GLM check. Isolated="+(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEX_NETWORK_PROXY_ACTIVE"))));
        try{
            var proxy=WebRequest.DefaultWebProxy;
            Write("Windows proxy selected="+(proxy!=null && !proxy.IsBypassed(Target))+" HTTPS_PROXY present="+!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HTTPS_PROXY")));
        }catch(Exception e){Trace("WindowsProxy",e);}
        Write("v027 default="+ServicePointManager.SecurityProtocol);
        int b=await Probe("v027",false);
        int c=await Probe("TLS12",true);
        string result=b==1?"已收到智谱的鉴权响应，网络可达。":b==2?"已收到 HTTP 响应，需核对返回状态。":c==1?"仅 TLS 1.2 测试成功。":"系统连接测试未通过。";

        if(saved)try{
            var opt=Options.Load();
            if(opt.Endpoint(false)==Target && opt.Chat=="glm-4-flash" && !string.IsNullOrWhiteSpace(opt.Key)){
                opt.Target="zh-CN";
                using(var timeout=new CancellationTokenSource(20_000)){
                    string value=await CloudApi.Run(opt,"Hello",null,timeout.Token);
                    bool ok=!string.IsNullOrWhiteSpace(value);
                    Write("NativeTranslation nonempty="+ok);
                    result+=ok?"\n原生翻译已成功。":"\n原生翻译返回空内容。";
                }
            }else{Write("No saved official GLM Flash configuration");result+="\n未找到已保存的智谱 Flash 配置，已跳过翻译。";}
        }catch(Exception e){Trace("NativeTranslation",e);result+="\n原生翻译检查失败，请查看日志。";}
        Write("Finished");
        return result;
    }
    public static int Run(bool silent){
        App.Logging=true; // Standalone diagnostic, explicitly requested from the command line.
        if(silent){Check(false).GetAwaiter().GetResult();return 0;}
        using(var window=new Form{Text="SparrowChat · 网络诊断",StartPosition=FormStartPosition.CenterScreen,
            ClientSize=new System.Drawing.Size(518,210),MaximizeBox=false,MinimizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}){
            var label=new Label{Left=18,Top=22,Width=480,Height=130,Font=new System.Drawing.Font("Microsoft YaHei UI",10),
                Text="对比系统默认 TLS 和 TLS 1.2 的智谱连接。\n默认不带密钥，返回鉴权错误即表示服务可达。\n日志不记录密钥和译文。"};
            var consent=new CheckBox{Left=18,Top=165,Width=350,Text="用已保存的智谱 Flash 密钥翻译一次 Hello"};
            window.Controls.Add(consent);
            var close=new Button{Left=391,Top=161,Width=105,Height=32,Text="开始检查"};

            window.Controls.Add(label);window.Controls.Add(close);
            close.Click+=async(s,e)=>{
                if(close.Text=="关闭"){window.Close();return;}
                bool include=consent.Checked;consent.Enabled=close.Enabled=false;
                label.Text="正在检查，请保持现有网络设置。";
                try{
                    string result=await Task.Run(()=>Check(include));
                    if(!window.IsDisposed)label.Text=result+"\n检查完成，记录已保存到 NetworkCheck.log。";
                }catch{if(!window.IsDisposed)label.Text="无法完成检查，请确认目录可写。";}
                if(!window.IsDisposed){close.Enabled=true;close.Text="关闭";}
            };
            Application.Run(window);
        }
        return 0;
    }
}