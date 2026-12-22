using System;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Google Web Speech v2 as used by VRCT d3433d3 (asr.rs).
// SpeechRecognition generic testing key, see GoogleSpeech-LICENSE.txt.
public static partial class CloudApi {
    const string GenericSpeechKey="AIzaSyBOti4mM-6x9WDnZIjIeyEU21OpBXqWBgw";
    public sealed class GoogleLine { public GoogleResult[] result=null; }
    public sealed class GoogleResult { public GoogleAlternative[] alternative=null; }
    public sealed class GoogleAlternative { public string transcript=null; }
    internal static string ReadGoogle(string lines){
        var parser=new DataContractJsonSerializer(typeof(GoogleLine));
        var text=new StringBuilder();
        foreach(var line in lines.Split('\n')){
            if(string.IsNullOrWhiteSpace(line))continue;
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(line))){
                var items=((GoogleLine)parser.ReadObject(stream))?.result;
                if(items==null)throw new FeatureError("Google 语音响应格式错误");
                if(items.Length==0)continue;
                var choices=items[0]?.alternative;
                if(choices==null || choices.Length==0)continue;
                var s=choices[0]?.transcript;
                if(string.IsNullOrWhiteSpace(s))continue;
                if(text.Length>0)text.Append(' ');
                text.Append(s);
            }
        }
        return text.ToString();
    }
    static async Task<string> GoogleRecognize(string language,byte[] wav,CancellationToken token,HttpClient transport){
        token.ThrowIfCancellationRequested();
        var url="http://www.google.com/speech-api/v2/recognize?client=chromium&lang="+
            Uri.EscapeDataString(language??"zh-CN")+"&key="+GenericSpeechKey+"&pFilter=0";
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
        using(var req=new HttpRequestMessage(HttpMethod.Post,url)){
            timeout.CancelAfter(10000);
            req.Content=new ByteArrayContent(SpeechFlac(wav));
            req.Content.Headers.ContentType=System.Net.Http.Headers.MediaTypeHeaderValue.Parse("audio/x-flac; rate=16000");
            using(var reply=await (transport??WorkerHttp.Client).SendAsync(req,timeout.Token).ConfigureAwait(false)){
                if(!reply.IsSuccessStatusCode)throw new FeatureError("Google 语音 HTTP "+(int)reply.StatusCode+"，请检查网络或切换识别服务");
                return ReadGoogle(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
    }
    // Fixed 16 kHz / mono / 16-bit PCM from Microphone.Wave. Verbatim FLAC
    // subframes need no external codec. The last block may be shorter.
    internal static byte[] SpeechFlac(byte[] wav){
        int samples=(wav.Length-44)/2;
        if(samples<=0 || samples>4096*128 || wav.Length!=44+samples*2 ||
           BitConverter.ToInt32(wav,24)!=16000 || BitConverter.ToInt16(wav,22)!=1 ||
           BitConverter.ToInt16(wav,34)!=16)throw new FeatureError("录音格式或长度不支持");
        var bytes=new byte[42+samples*2+((samples+4095)/4096)*11];
        int pos=0;
        void Put(int x){bytes[pos++]=(byte)x;}
        void Word(int x){Put(x>>8);Put(x);}
        int Crc(int start,int top,int polynomial){
            int crc=0;
            for(int i=start;i<pos;i++){
                crc^=bytes[i]*(top>>7);
                for(int j=0;j<8;j++)crc=(crc<<1)^((crc&top)!=0?polynomial:0);
            }
            return crc;
        }
        Put('f');Put('L');Put('a');Put('C');Put(128);Put(0);Word(34);
        Word(4096);Word(4096);pos+=6;
        Put(0x03);Put(0xe8);Put(0x00);Put(0xf0);
        Word(samples>>16);Word(samples);pos+=16;
        for(int offset=0;offset<samples;offset+=4096){
            int count=Math.Min(4096,samples-offset),start=pos;
            Put(255);Put(248);Put(0x75);Put(8);Put(offset/4096);Word(count-1);
            Put(Crc(start,128,7));Put(2);
            for(int i=44+offset*2,end=i+count*2;i<end;i+=2){Put(wav[i+1]);Put(wav[i]);}
            Word(Crc(start,32768,0x8005));
        }
        return bytes;
    }
}
