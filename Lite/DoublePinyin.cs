using System;
using System.Collections.Generic;
using VRPinyin.Kuaizi;

// Xiaohe Shuangpin. Derive the accepted pairs from the same syllables as the glide layouts.
static class DoublePinyin {
    public const string Keys="qwertyuiopasdfghjklzxcvbnm";
    static readonly string[] finals={"iu","ei","e","uan","ue/üe","un","u","i","o/uo","ie",
        "a","ong/iong","ai","en","eng","ang","an","ing/uai","iang/uang","ou","ia/ua","ao","ü/ui","in","iao","ian"};
    static readonly Dictionary<string,string> pairs=new Dictionary<string,string>();
    static DoublePinyin(){
        var suffix=new Dictionary<string,char>();
        for(int i=0;i<Keys.Length;i++)foreach(var f in finals[i].Split('/'))suffix.Add(f,Keys[i]);
        foreach(string syllable in Slip.Syllables.Split(' ')){
            string value=syllable.Replace('ü','v').ToUpperInvariant();
            bool zero="aeo".IndexOf(syllable[0])>=0;
            string first=syllable.Substring(0,1);
            if(syllable.StartsWith("zh"))first="v";
            if(syllable.StartsWith("sh"))first="u";
            if(syllable.StartsWith("ch"))first="i";
            var tail=zero?syllable:syllable.Substring(syllable.Length>1 && syllable[1]=='h'?2:1);
            if(zero && syllable.Length==2)pairs[syllable]=value;
            // LO is shared. The full-pinyin backend takes one reading per pair.
            if(syllable=="lo")continue;
            if(suffix.TryGetValue(tail,out char end))pairs.Add(first+end,value);
            if(tail=="u" && "jqxy".Contains(first))pairs[first+"v"]=value;
        }
    }
    public static string Hint(int index){
        switch(Keys[index]){
            case 'a':case 'e':return "";
            case 'o':return "uo";
            case 't':return "üe";
            case 'v':return "ui / ü";
            default:return finals[index];
        }
    }
    public static string Initial(string key)=>key=="v"?"zh":key=="i"?"ch":key=="u"?"sh":key;
    public static string Decode(string first,string second)=>pairs.TryGetValue(first+second,out string word)?word:null;
    public static int Covered=>new HashSet<string>(pairs.Values).Count;
}

sealed partial class App {
    bool DoubleLayout=>language==0 && layout==3;
    bool HexLayout=>language==0 && layout!=3;
    string firstCode="";
    void DoubleClickKey(string key){
        CancelWork();typing.Edit(Time);tipUntil=0;
        if(firstCode==""){firstCode=key;PrepareImeFocus();}
        else{
            string syllable=DoublePinyin.Decode(firstCode,key);
            if(syllable==null){Tip("无效组合  "+firstCode+key);return;}
            firstCode="";doc.Type(syllable);Change();
        }
        panelDirty=true;
    }
    void ClearCode(){CloseRadial();if(firstCode=="")return;panelIme?.CancelPreparation();firstCode="";tipUntil=0;panelDirty=true;}
}