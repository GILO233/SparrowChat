using System;
using System.Drawing;
using System.IO;
using System.Numerics;
using VRPinyin.Kuaizi;

sealed partial class App {
    void VerifyDoubleAndWheel(){
        if(DoublePinyin.Covered!=Slip.Syllables.Split(' ').Length-1)throw new Exception("Incomplete shuangpin map");
        foreach(string example in new[]{"ni:NI","hc:HAO","ui:SHI","uv:SHUI","vh:ZHANG","ig:CHENG","lo:LUO","vi:ZHI","ii:CHI",
            "aa:A","er:ER","ah:ANG","ou:OU","ai:AI","lv:LV","nt:NVE","qt:QUE","jx:JIA","jq:JIU"}){
            var parts=example.Split(':');
            if(DoublePinyin.Decode(parts[0].Substring(0,1),parts[0].Substring(1))!=parts[1])
                throw new Exception("Shuangpin "+example);
        }
        var off=new Vector2(-2000);
        void Tap(string key){
            var point=xy[Array.IndexOf(labels,key)];
            Pointer(point,off,true);Pointer(point,off,false);
        }
        void Snapshot(string name){
            pageAt=-1;Render();FinishWheel();
            using(var image=new Bitmap(Width,Height)){
                DrawToBitmap(image,new Rectangle(0,0,Width,Height));
                SnapshotImage(image,name+".png");
            }
        }
        doc.Clear();Change();SetLayout(2);
        if(!osc || WheelText(6)!="，" || WheelText(7)!="？")throw new Exception("OSC default or punctuation");
        PaintWheel();
        if(WheelText(1)!="语音" || WheelText(5)!="英文")throw new Exception("Voice and keyboard positions");
        SnapshotImage(wheel.Image,"wheel-home.png");
        Choose(5);
        if(language!=1)throw new Exception("Keyboard slot");
        Choose(5);Choose(5);
        if(language!=0)throw new Exception("Keyboard cycle");
        Snapshot("kuaizi");
        spiral.SelectTool(7);redraw=true;Snapshot("question");
        spiral.SelectTool(6);redraw=true;Snapshot("comma");
        spiral.Reset();redraw=true;
        Tap("空格");if(doc.Text!=" ")throw new Exception("Kuaizi space");
        doc.Clear();Command("英文");Snapshot("latin-icons");
        Tap("Caps");Tap("A");Tap("空格");Tap("回车");
        if(doc.Text!="A \n")throw new Exception("Caps, space or return icon");
        Tap("删");Tap("Caps");
        if(doc.Text!="A " || caps)throw new Exception("Backspace or Caps release");
        Command("数字");Snapshot("pad-icons");Tap("删");
        if(doc.Text!="A")throw new Exception("Numeric backspace");
        Command("中文");Log("Keyboard function icon click checks passed");
        doc.Clear();Change();SetLayout(0);Snapshot("hive");
        Vector2 PressHive(string key){
            int i=Array.IndexOf(labels,key);
            if(i<0)throw new Exception("Missing hive key "+key);
            var pt=xy[i];Pointer(pt,off,true);return pt;
        }
        void CheckHiveHeading(string root,string key,float dx,float dy,string snapshot=null){
            var origin=PressHive(root);
            int i=Array.IndexOf(labels,key);
            if(i<0 || Vector2.Distance(xy[i]-origin,new Vector2(dx,dy)*Pitch)>.01f)
                throw new Exception("Hive heading "+root+" -> "+key);
            if(snapshot!=null && snapshotDir!=null)Snapshot(snapshot);
            Pointer(off,off,false);
        }
        CheckHiveHeading("w","e",1,0,"hive-glide-w");
        CheckHiveHeading("w","a",-.5f,.8660254f);
        CheckHiveHeading("zh","e",-1,0,"hive-glide-zh");
        CheckHiveHeading("zh","a",-.5f,.8660254f);
        PressHive("f");
        float left=float.NegativeInfinity;
        foreach(string key in new[]{"a","e","u","o"}){
            int i=Array.IndexOf(labels,key);
            if(i<0 || xy[i].X<=left)throw new Exception("Hive F continuation order");
            left=xy[i].X;
        }
        Pointer(off,off,false);
        foreach(var path in new[]{new[]{"z","zh","u","zhuang"},new[]{"s","sh","u","shuang"},
                                  new[]{"z","i"},new[]{"s","i"}, new[]{"c","i"},new[]{"ch","i"}}){
            Vector2 pt=off;
            foreach(string key in path)pt=PressHive(key);
            string wanted=path.Length==4?path[3]:path[0]+path[1];
            if(slip.Preview!=wanted || !slip.Complete)throw new Exception("Hive pointer stroke "+wanted);
            Pointer(pt,off,false);
            if(drawing || slip.Preview!="")throw new Exception("Hive pointer release "+wanted);
        }
        Log("Hive W/E adjacency, ZH row directions, F left-to-right, Z/ZH, S/SH, and unchanged C/CH pointer-to-syllable passed");
        doc.Clear();Change();
        Tap("空格");if(doc.Text!=" ")throw new Exception("Hive space");
        doc.Clear();Change();SetLayout(3);
        Tap("空格");if(doc.Text!=" ")throw new Exception("Double space");
        doc.Clear();Change();
        foreach(char c in DoublePinyin.Keys){
            Tap(c.ToString());
            if(firstCode!=c.ToString() || string.Concat(labels)!=DoublePinyin.Keys+"空格")
                throw new Exception("Nonstandard double pinyin layout");
            ClearCode();
        }
        doc.Literal("前");Tap("n");Choose(3);
        if(doc.Text!="前" || firstCode!="" || !choosingPhrases)throw new Exception("Phrase menu");
        BackAction();
        var savedOptions=options;var savedWrite=writeClipboard;var savedRead=readClipboard;
        try{
            var sample=new Composition();
            var tail=new string('x',PhraseLimit);
            sample.ReplaceDictation(0,0,tail);
            sample.ReplaceDictation(0,0,"😀e\u0301"+tail);
            if(sample.Cursor!=PhraseLimit+2 || sample.Count!=PhraseLimit*2+2)throw new Exception("Text element boundaries");
            sample.ReplaceDictation(0,sample.Cursor,"好");
            if(sample.Cursor!=1 || sample.Text!="好"+tail)throw new Exception("Replacement suffix");
            string clipboard="保留";
            readClipboard=()=>clipboard;writeClipboard=t=>clipboard=t;
            string link="https://example.org/"+new string('x',PhraseLimit-20);
            options=new Options{Phrases=new[]{"大家好！","等我一下","谢谢你","晚安","很高兴认识你","我先走啦",link,""}};
            options=Options.Decode(Options.Encode(options)).Upgrade();
            Choose(3);Snapshot("phrase-wheel");
            if(Count!=8 || WheelText(6)!="exam…")throw new Exception("Phrase preview");
            Choose(7);if(!choosingPhrases || doc.Text!="前")throw new Exception("Empty slot");
            Choose(0);if(doc.Text!="前大家好！" || clipboard!="保留" || Submenu)throw new Exception("Phrase insertion");
            doc.Position(1);options.CopyPhrase=true;Choose(3);Choose(6);
            if(clipboard!=link || doc.Text!="前"+link+"大家好！")throw new Exception("Long phrase");
            for(int button=0;button<6;button++){
                int[] map=new int[6];map[button]=PadMap.Copy;DispatchPad(PadMap.Actions(map,1<<button),false);DispatchPad(0,false);
                if(clipboard!=doc.Text)throw new Exception("Full copy");
                doc.Clear();clipboard="测试😀";map[button]=PadMap.Paste;
                for(int n=0;n<2;n++)DispatchPad(PadMap.Actions(map,1<<button),false);
                DispatchPad(0,false);
                if(doc.Text!=clipboard || doc.Count!=3)throw new Exception("Paste edge");
            }
            Log("8 phrase slots, 8192 character link, auto-copy and six bindings passed");
        }finally{options=savedOptions;writeClipboard=savedWrite;readClipboard=savedRead;CloseSubmenu();doc.Clear();Change();}
        repeat.Stop();doc.Clear();Tap("n");Command("删");
        if(firstCode!="" || doc.Count!=0)throw new Exception("Pending delete");
        Pointer(xy[0],off,true);
        if(firstCode!=labels[0])throw new Exception("Missing trigger-down input");
        Pointer(xy[3],off,false);
        if(firstCode!=labels[0] || doc.Count!=0 || drawing)throw new Exception("Moved release changed input");
        ClearCode();
        foreach(char c in "iihogo")Tap(c.ToString());
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(waiting && watch.ElapsedMilliseconds<5000){System.Threading.Thread.Sleep(10);PollEngine();}
        if(doc.Text!="吃火锅")throw new Exception("Shuangpin Rime "+doc.Text);
        Snapshot("shuangpin");
        options.Target="日语";OpenLanguages();
        if(spiral.Index!=0 || WheelText(1)!="日语")throw new Exception("Initial language");
        waitForCenter=true;openingStick=new Vector2(1,0);
        StepWheel(1,0);if(spiral.Index!=0)throw new Exception("Default language drift");
        StepWheel(0,-1);
        if(spiral.Index!=4 || options.ForTarget(targets[4]).Target!="繁体中文" || options.Target!="日语")
            throw new Exception("One-time language");
        Snapshot("language-wheel");
        BackAction();
        if(choosingLanguage || doc.Text!="吃火锅" || Basic)throw new Exception("Translation cancel");
        var defaults=PadMap.Default();
        if(!PadMap.Valid(defaults) || PadMap.Valid(new int[6]))throw new Exception("Controls");
        defaults[0]=PadMap.Layout;
        var action=PadMap.Actions(defaults,1);
        DispatchPad(action,false);DispatchPad(action,false);DispatchPad(0,false);
        if(layout!=4)throw new Exception("Controller edge");
        options.Target="英语";redraw=true;
        Log("Shuangpin "+DoublePinyin.Covered+" syllables, click-to-Rime, language wheel and mappings passed");
    }
}