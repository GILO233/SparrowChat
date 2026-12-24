using System;
using VRPinyin.Kuaizi;

static class PadMap {
    public const int None=0,Confirm=1,Back=2,Layout=3,Delete=4,Preview=5,Translate=6,Voice=7,Space=8,Send=9,Mode=10,Comma=11,Question=12,Copy=13,Paste=14;
    public static readonly string[] Names={"不绑定","返回 / 取消","切换布局","删除","按住优先指向预览","翻译","语音 / 结束","空格","发送","中英数字切换","，","？","复制文本框","粘贴到文本框"};
    public static readonly string[] Buttons={"右手 A","右手 B","右摇杆按下","左手 X","左手 Y","左摇杆按下"};
    public static int[] Default()=>new[]{Delete,Paste,Layout,Back,Copy,None};
    // Keep saved action IDs stable. Retire the old trigger-confirm action.
    public static int Index(int id)=>id==None?0:id-1;
    public static int Id(int index)=>index==0?None:index+1;
    public static int[] Upgrade(int[] map){
        if(map==null || map.Length<6 || map.Length>7)return Default();
        if(map.Length==7 && System.Linq.Enumerable.SequenceEqual(map,new[]{Delete,Preview,Layout,Confirm,Back,Confirm,Confirm}))return Default();
        Array.Resize(ref map,Buttons.Length);
        for(int i=0;i<map.Length;i++)if(map[i]==Confirm)map[i]=None;
        if(Array.IndexOf(map,Back)<0)map[3]=Back;
        return Valid(map)?map:Default();
    }
    public static bool Valid(int[] map){
        if(map==null || map.Length!=Buttons.Length || Array.IndexOf(map,Confirm)>=0 || Array.IndexOf(map,Back)<0)return false;
        foreach(int id in map)if(id<0 || id>Names.Length)return false;
        return true;
    }
    public static int Actions(int[] map,int keys){
        int result=0;
        for(int i=0;i<Buttons.Length;i++)if((keys & (1<<i))!=0 && map[i]!=None && map[i]!=Confirm)result|=1<<map[i];
        return result;
    }
}

sealed partial class App {
    // Keep stored IDs stable for existing profiles, including ids 2 and 3.
    static readonly int[] LayoutIds={2,0,3,4};
    static readonly string[] LayoutNames={"筷字","蜂窝 · 滑动","双拼 · 小鹤","蜂窝 · 摇杆"};
    static int LayoutIndex(int id)=>id==2?0:id==3?2:id==4?3:1;
    static readonly string[] StandardTargets={"英语","日语","韩语","简体中文","繁体中文","法语","德语","西班牙语"};
    // Photo translation retains its own eight standard targets.
    static readonly string[] WheelLanguages={"英语","日语","韩语","简体中文","繁体中文","法语","西班牙语"};
    static readonly string[] CustomLanguages={"德语","意大利语","葡萄牙语","俄语","泰语","越南语","印尼语","马来语","阿拉伯语","荷兰语","波兰语","土耳其语","印地语"};
    string[] targets=Array.Empty<string>();
    bool choosingLanguage,choosingPhrases,waitForCenter;
    bool Submenu=>choosingLanguage || choosingPhrases;
    System.Numerics.Vector2 openingStick;
    string WheelText(int index)=>choosingPhrases?PhrasePreview(index):choosingLanguage?targets[index]:Basic && index==4 && options.AutoTranslate?"选择语言":Basic?tools[index]:doc.Labels[index];
    static string TargetName(string target){
        switch(target.Trim().ToLowerInvariant()){
            case "zh":case "zh-cn":case "zh-hans":return "简体中文";
            case "zh-tw":case "zh-hant":return "繁体中文";
            case "en":case "en-us":return "英语";
            case "ja":case "ja-jp":return "日语";
            case "ko":case "ko-kr":return "韩语";
            case "fr":case "fr-fr":return "法语";
            case "es":case "es-es":return "西班牙语";
            case "de":case "de-de":return "德语";
            default:return target.Trim();
        }
    }
    void OpenLanguages(){
        targets=LanguageChoices(options);
        OpenSubmenu(false,Array.IndexOf(targets,SessionTarget(options)));
    }
    string sessionLanguage=StandardTargets[0];
    static string CustomLanguage(string value){
        string custom=TargetName(value??"");
        return custom=="" || Array.IndexOf(WheelLanguages,custom)>=0?CustomLanguages[0]:custom;
    }
    static string[] LanguageChoices(Options o){
        var choices=new string[WheelLanguages.Length+1];
        WheelLanguages.CopyTo(choices,0);
        choices[WheelLanguages.Length]=CustomLanguage(o.Target);
        return choices;
    }
    string SessionTarget(Options o){
        return Array.IndexOf(LanguageChoices(o),sessionLanguage)>=0?sessionLanguage:StandardTargets[0];
    }
    void OpenSubmenu(bool phrases,int index){
        CancelLeft();CloseRadial();
        choosingPhrases=phrases;
        languageWheel.Reset();languageWheel.SelectTool(index);
        choosingLanguage=!phrases;waitForCenter=steam!=null && steam.Left.Stick.LengthSquared()>.09f;
        if(waitForCenter)openingStick=System.Numerics.Vector2.Normalize(steam.Left.Stick);
        tipUntil=0;repeat.Stop();redraw=true;
    }
    void CloseSubmenu(){
        if(!Submenu)return;
        CancelLeft();choosingLanguage=choosingPhrases=waitForCenter=false;redraw=true;
    }
    void TranslateTo(int index){
        string target=sessionLanguage=targets[index];
        CloseSubmenu();
        if(options.AutoTranslate){Tip("自动翻译为"+target);return;}
        if(!KeyboardOpen || job!=null || mic!=null || systemInput!=null || string.IsNullOrWhiteSpace(doc.Text))return;
        RunJob(null,target);
    }
    // False means the keyboard home page has nothing left to dismiss.
    bool BackAction(){
        if(Sending)return false;
        if(!Submenu && radial==null && activity=="" && !drawing && firstCode=="" && UndoQuickInsert())return true;
        if(photoNotice!=null && !noticeHidden){HideNotice();return true;}
        if(Submenu){CloseSubmenu();return true;}
        if(radial!=null){CloseRadial();return true;}
        if(activity!=""){StopFeatures();Tip("已取消");return true;}
        if(firstCode!=""){ClearCode();return true;}
        if(drawing){ResetStroke();return true;}
        if(waiting)return true;
        if(doc.Start<0 && doc.Labels.Count==0)return false;
        doc.Dismiss();Change();return true;
    }
    int lastActions;
    bool leftTrigger,blockButtons;
    static bool Has(int mask,int action)=>(mask&(1<<action))!=0;
    int VoiceButtonMask(int keys,int action){
        for(int i=0;i<options.Buttons.Length;i++)
            if((keys&(1<<i))!=0 && options.Buttons[i]==action)return 1<<i;
        return 0;
    }
    void DispatchPad(int actions,bool trigger,int keys=0){
        int pressed=actions&~lastActions;lastActions=actions;
        if(Has(pressed,PadMap.Back)){
            if(!BackAction() && steam?.Ready==true && !Quick){
                int buttons=0;
                for(int i=0;i<options.Buttons.Length;i++)
                    if(options.Buttons[i]==PadMap.Back)buttons|=keys&(1<<i);
                steam.HideKeyboard(buttons);
                reveal.Step(false,false,Time);
            }
            return;
        }
        if(Sending)return;
        if(waiting && !(RadialLayout && Has(pressed,PadMap.Delete)))return;
        if(Submenu){
            if(Has(pressed,PadMap.Translate))CloseSubmenu();
            return;
        }
        if(Has(pressed,PadMap.Copy)){Tip(doc.Count==0?"文本框为空":CopyText(doc.Text,"文本框内容"));return;}
        if(Has(pressed,PadMap.Paste) && !held && !drawing && !trigger){PasteText();return;}
        if(Has(pressed,PadMap.Delete)){
            if(drawing)ResetStroke();
            else{repeat.Start(HoldSource.Delete,"删",Time);Command("删");}
            return;
        }
        if(trigger || held || drawing)return;
        if(Has(pressed,PadMap.Layout))Next();
        else if(Has(pressed,PadMap.Translate))Feature(true);
        else if(Has(pressed,PadMap.Voice))VoicePress(VoiceButtonMask(keys,PadMap.Voice));
        else if(Has(pressed,PadMap.Space)){repeat.Start(HoldSource.Delete,"空格",Time);Command("空格");}
        else if(Has(pressed,PadMap.Send))Command("发送");
        else if(Has(pressed,PadMap.Mode))Command("英文");
        else if(Has(pressed,PadMap.Comma))Command("，");
        else if(Has(pressed,PadMap.Question))Command("？");
    }
}