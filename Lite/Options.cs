using System;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.Serialization.Json;

public sealed class Options {
    public string Url="https://api.openai.com/v1",Key="",Chat="gpt-4.1-mini",Speech="gpt-4o-mini-transcribe",Target="英语";
    public int OscPort=Chatbox.DefaultPort;
    public bool Cloud,Typing=true,ShareInput,MuteChatSound;
    public string VoiceUrl="https://api.openai.com/v1",VoiceKey="";
    public decimal Temperature=0.3m;
    internal const int HoneycombLayout=0,RadialLayoutId=4;
    public int Layout=RadialLayoutId,Version=4,ChineseEngine;
    public bool Vision,CopyPhrase,AppendTranslation,AutoTranslate,GoogleSpeech;
    public const string DefaultChatStyle="结合 VRChat 的游戏语境理解词义，例如模型指 Avatar，房间指 Instance，全身追踪指 FBT，社交平台 BOOTH 和 Discord 等专有名称保持原样。";
    public const string DefaultPhotoStyle="根据图片内容和使用场景选择合适的表达方式。聊天内容自然口语化，游戏规则及操作说明清晰准确，剧情对白和文学内容保留原有风格。准确传达原文含义，保留必要的专有名词、数字、符号和段落结构。";
    public string ChatStyle=DefaultChatStyle,PhotoStyle=DefaultPhotoStyle;
    public bool DisableChatHistory;
    [System.Runtime.Serialization.IgnoreDataMember] internal string[] ChatContext;
    public string GoogleLanguage="zh-CN";
    public string[] Phrases=new string[8];
    public string VisionModel="",VisionUrl="https://api.openai.com/v1",VisionKey="";
    public Options ForVision(){
        var copy=(Options)MemberwiseClone();
        copy.Url=VisionUrl;copy.Key=VisionKey;copy.Chat=VisionModel;
        return copy;
    }
    public string ScanLanguage="en-US",ScanTarget="简体中文";
    public int[] Buttons=PadMap.Default();
    internal const string IndexUrl="https://index-translate.bilibili.com/v1";
    internal const string IndexChat="Index-Nailong-9B",IndexVision="Index-Translate-35B-A3B";
    internal static bool PublicIndex(string url){
        var address=url?.Trim().TrimEnd('/');
        return address==IndexUrl || address==IndexUrl+"/chat/completions";
    }
    internal static Options FirstRun()=>new Options{Url=IndexUrl,Chat=IndexChat,Vision=true,
        VisionUrl=IndexUrl,VisionModel=IndexVision};
    public bool TranslationReady()=>PublicIndex(Url) || !string.IsNullOrWhiteSpace(Key);
    public Options ForTarget(string language){
        var copy=(Options)MemberwiseClone();copy.Target=language;return copy;
    }
    public bool ThirdParty;
    public int VoiceKeyCode,VoiceTriggerMode=(int)VoiceTrigger.Toggle,VoiceIdleSeconds=10;
    internal static VoiceTrigger VoiceMode(bool third,int raw)=>raw==(int)VoiceTrigger.Hold?VoiceTrigger.Hold:
        third && raw==(int)VoiceTrigger.Automatic?VoiceTrigger.Automatic:VoiceTrigger.Toggle;
    public const int MaxVoiceIdle=300;
    public const decimal DefaultVoiceEndWait=1.5m,MinVoiceEndWait=.5m;
    public decimal VoiceEndWaitSeconds=DefaultVoiceEndWait;
    internal float VoiceWait=>(float)(VoiceEndWaitSeconds>=MinVoiceEndWait && VoiceEndWaitSeconds<=MaxVoiceIdle?
        VoiceEndWaitSeconds:DefaultVoiceEndWait);
    public const string Zhipu="https://open.bigmodel.cn/api/paas/v4";
    public Uri Endpoint(bool voice){
        string raw=(voice?VoiceUrl:Url).Trim().TrimEnd('/');
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var u) || u.Scheme!="https" && !(u.Scheme=="http" && u.IsLoopback)
            || u.UserInfo!="" || u.Query!="" || u.Fragment!="")throw new ArgumentException();
        string path=u.AbsolutePath.TrimEnd('/');
        if(path=="" && u.Host=="open.bigmodel.cn")path="/api/paas/v4";
        if(path=="" && u.Host=="api.openai.com")path="/v1";
        foreach(string suffix in new[]{"/chat/completions","/audio/transcriptions"})
            if(path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))path=path.Substring(0,path.Length-suffix.Length);
        return new Uri(u.GetLeftPart(UriPartial.Authority)+path+(voice?"/audio/transcriptions":"/chat/completions"));
    }
    public Options Upgrade(){
        ChatStyle=ChatStyle??DefaultChatStyle;
        PhotoStyle=PhotoStyle??DefaultPhotoStyle;
        if(VisionUrl==null && VisionKey==null && Vision){
            VisionUrl=Url;VisionKey=Key;
            if(string.IsNullOrWhiteSpace(VisionModel))VisionModel=Chat;
        }
        VisionUrl=VisionUrl??"https://api.openai.com/v1";VisionKey=VisionKey??"";VisionModel=VisionModel??"";
        if(Phrases==null || Phrases.Length!=8)Array.Resize(ref Phrases,8);
        if(OscPort<1 || OscPort>65535)OscPort=Chatbox.DefaultPort;
        if(ChineseEngine<0 || ChineseEngine>3)ChineseEngine=0;
        if(Layout!=2 && Layout!=3 && Layout!=4)Layout=HoneycombLayout;
        if(string.IsNullOrWhiteSpace(ScanLanguage))ScanLanguage="en-US";
        if(string.IsNullOrWhiteSpace(ScanTarget))ScanTarget="简体中文";
        if(!TranslationReady())AutoTranslate=false;
        if(Version<2){
            VoiceUrl=Url;VoiceKey=Cloud?Key:"";Temperature=.3m;Version=2;
        }
        if(Version<3 && !ThirdParty)VoiceTriggerMode=(int)VoiceTrigger.Toggle;
        VoiceTriggerMode=(int)VoiceMode(ThirdParty,VoiceTriggerMode);
        if(VoiceIdleSeconds<1 || VoiceIdleSeconds>MaxVoiceIdle)VoiceIdleSeconds=10;
        if(VoiceEndWaitSeconds<MinVoiceEndWait || VoiceEndWaitSeconds>MaxVoiceIdle)VoiceEndWaitSeconds=DefaultVoiceEndWait;
        Version=Math.Max(Version,4);
        Buttons=PadMap.Upgrade(Buttons);
        if(ThirdParty)Cloud=false;
        return this;
    }
#if SPARROW_PREVIEW
    internal static readonly bool PreviewBuild=true;
#else
    internal static readonly bool PreviewBuild=false;
#endif
    internal static string InstanceName=>PreviewBuild?"雀语输入法 · 测试版":"雀语输入法 · SparrowChat";
    internal static string SingleInstance=>PreviewBuild?@"Local\SparrowChatPreview":@"Local\VRPinyinLite";
    static string FileName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VRPinyinLite",PreviewBuild?"options-radial.json":"options.json");
    public static byte[] Encode(Options o){
        using(var b=new MemoryStream()){
            new DataContractJsonSerializer(typeof(Options)).WriteObject(b,o);
            return b.ToArray();
        }
    }
    public static Options Decode(byte[] data){
        using(var b=new MemoryStream(data))
            return (Options)new DataContractJsonSerializer(typeof(Options)).ReadObject(b);
    }
    public static Options Load()=>Load(FileName,out _);
    public static Options Startup(out string warning){
        if(!PreviewBuild)return Load(FileName,out warning);
        warning=null;
        Options copy;
        if(File.Exists(FileName))copy=Load(FileName,out warning);
        else{
            try{copy=ReadProfile(Path.Combine(Path.GetDirectoryName(FileName),"options.json"));}
            catch(Exception){copy=new Options();warning="测试版已使用默认设置，正式版配置未修改。";}
            copy.Layout=RadialLayoutId;
        }
        copy.Buttons[5]=PadMap.None;
        if(Array.IndexOf(copy.Buttons,PadMap.Back)<0)copy.Buttons[3]=PadMap.Back;
        return copy;
    }
    internal static Options Load(string path,out string warning){
        warning=null;
        try{return ReadProfile(path);}
        catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException ||
            ex is System.Security.SecurityException || ex is CryptographicException){
            warning="设置无法读取，已临时使用默认值，原文件未改动。";
        }catch(Exception ex) when(ex is System.Runtime.Serialization.SerializationException ||
            ex is System.Xml.XmlException || ex is InvalidDataException || ex is ArgumentException ||
            ex is FormatException || ex is OverflowException){
            warning="配置损坏，已使用默认设置。";
            if(File.Exists(path)){
                try{
                    var temp=path+".reset-"+Guid.NewGuid().ToString("N");
                    try{
                        File.WriteAllBytes(temp,Encode(new Options()));
                        File.Replace(temp,path,path+".invalid-"+Guid.NewGuid().ToString("N"));
                    }finally{if(File.Exists(temp))File.Delete(temp);}
                    warning="配置损坏，已备份原文件并恢复默认设置。";
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        return new Options();
    }
    static Options ReadProfile(string path){
        if(File.Exists(path)){
            var value=Decode(File.ReadAllBytes(path));
            if(value==null || value.Version<1 && value.Url==null && value.Buttons==null)throw new InvalidDataException();
            return value.Upgrade();
        }
        string legacy=Path.ChangeExtension(path,"bin");
        if(!File.Exists(legacy))return FirstRun();
        var o=Decode(ProtectedData.Unprotect(File.ReadAllBytes(legacy),null,DataProtectionScope.CurrentUser)).Upgrade();
        if(path==FileName)try{o.Save();}catch(IOException){}catch(UnauthorizedAccessException){}
        return o;
    }
    public void Save(){
        var data=Encode(this);
        Directory.CreateDirectory(Path.GetDirectoryName(FileName));
        var t=FileName+".tmp";
        File.WriteAllBytes(t,data);
        if(File.Exists(FileName))File.Replace(t,FileName,null);else File.Move(t,FileName);
    }
}
