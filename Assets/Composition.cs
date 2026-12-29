using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using VRPinyin.Kuaizi;

public sealed class Composition {
    sealed class Cell {
        public string key,text,anchor;
        public bool confirmed,unresolved;
    }
    readonly List<Cell> cells=new List<Cell>();
    readonly List<string[]> choices=new List<string[]>();
    readonly List<string> labels=new List<string>();
    readonly HashSet<string> unique=new HashSet<string>();
    bool editing;
    public IReadOnlyList<string> Labels=>labels;
    public int Cursor {get;private set;}
    public int Target {get;private set;}=-1;
    public int Start {get;private set;}=-1;
    public int Count=>cells.Count;
    public bool NeedsSelection=>cells.Any(c=>c.unresolved);
    public string Text=>string.Concat(cells.Select(c=>c.text));
    public string At(int i)=>cells[i].text;
    public string Spelling {get;private set;}="";
    public bool Pending(int i)=>Start>=0 && i>=Start && i<Cursor;
    public int Size(int n)=>choices[n].Length;
    public string Preview(int i,int n){
        if(n<0 || n>=choices.Count)return At(i);
        var words=choices[n];
        int pos=i-Start;
        return pos>=0 && pos<words.Length?words[pos]:At(i);
    }
    public int Difference(int n){
        var words=choices[n];
        for(int i=0;i<words.Length;i++){
            int at=Start+i;
            if(words[i]!=At(at))return at;
        }
        return Start;
    }
    public void Dismiss(){
        editing=false;Start=Target=-1;Spelling="";
        choices.Clear();labels.Clear();unique.Clear();
    }
    public void ReplaceDictation(int start,int length,string value){
        Dismiss();
        cells.RemoveRange(start,length);
        Cursor=start;
        var it=StringInfo.GetTextElementEnumerator(value);
        // Move the existing suffix once even for a long paste in the middle.
        var inserted=new List<Cell>(value.Length);
        while(it.MoveNext())inserted.Add(new Cell{text=it.GetTextElement(),confirmed=true});
        cells.InsertRange(start,inserted);
        Cursor+=inserted.Count;
    }
    public void Clear(){Dismiss();cells.Clear();Cursor=0;}
    public void Position(int i){Dismiss();Cursor=Math.Max(0,Math.Min(Count,i));}
    public void Edit(int i){
        if(i<0 || i>=Count)return;
        Position(i+1);
        editing=true;
        Start=Target=i;
        var c=cells[i];
        if(c.key==null)return;
        Spelling=Spell(c.key);
    }
    static string Spell(string key)=>key.Replace('V','Ü').ToLowerInvariant();
    public void Delete(){
        if(Cursor<=0)return;
        cells.RemoveAt(--Cursor);
        Dismiss();
        Rebuild();
    }
    void Insert(Cell c){
        if(editing)cells[Target]=c;
        else cells.Insert(Cursor++,c);
        Dismiss();
    }
    public void Literal(string s)=>Insert(new Cell{text=s,confirmed=true});
    // Only the numeric run immediately before the caret is eligible.
    public void EqualsKey(){
        int start=Cursor;
        while(start>0 && At(start-1).Length==1 && "0123456789.+-*/".Contains(At(start-1)))start--;
        string expr=string.Concat(cells.Skip(start).Take(Cursor-start).Select(c=>c.text));
        if(!Evaluate(expr,out var value)){Literal("=");return;}
        Dismiss();
        cells.RemoveRange(start,Cursor-start);
        Cursor=start;
        foreach(char c in value.ToString("0.############################",CultureInfo.InvariantCulture))
            Literal(c.ToString());
    }
    static bool Evaluate(string expr,out decimal value){
        value=0;
        decimal term=0;
        int i=0;
        char op='+';
        bool binary=false;
        try{
            while(i<expr.Length){
                int begin=i;
                if(expr[i]=='-')i++;
                while(i<expr.Length && (char.IsDigit(expr[i]) || expr[i]=='.'))i++;
                if(!decimal.TryParse(expr.Substring(begin,i-begin),
                    NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var number))return false;
                if(op=='*')term*=number;
                else if(op=='/')term/=number;
                else{value+=term;term=op=='-'?-number:number;}
                if(i==expr.Length){value+=term;return binary;}
                op=expr[i++];
                binary=true;
            }
        }catch(ArithmeticException){return false;}
        return false;
    }
    void Add(string[] words){
        string label=string.Concat(words);
        if(!unique.Add(label))return;
        labels.Add(label);
        choices.Add(words);
    }
    public string RadialAnchor=>!editing && Cursor>0 && Pending(Cursor-1) && !cells[Cursor-1].confirmed?cells[Cursor-1].anchor:null;
    public void Type(string key,string anchor=null){
        var c=new Cell{key=key,text="…",anchor=anchor};
        Insert(c);
        Rebuild();
    }
    void Rebuild(){
        if(Cursor==0 || cells[Cursor-1].confirmed)return;
        Start=Target=Cursor-1;
        while(Start>0 && !cells[Start-1].confirmed)Start--;
        var keys=cells.GetRange(Start,Cursor-Start).Select(c=>c.key).ToArray();
        Spelling=string.Join(" ",keys.Select(Spell));
    }
    // A separator keeps each VR gesture as a separate syllable (xi'an vs xian).
    public string RimeCode=>Spelling.Length>0
        ? Spelling.Replace('ü','v').Replace(' ',(char)39) : null;

    int PriorCount(){
        int n=0;
        while(n<Start && n<8){
            var c=cells[Start-n-1];
            if(!c.confirmed || c.key==null)break;
            n++;
        }
        return n;
    }
    public string RimeContext {
        get{
            int n=PriorCount();
            if(editing || n==0 || RimeCode==null)return null;
            var codes=cells.GetRange(Start-n,n).Select(c=>c.key.ToLowerInvariant());
            return string.Join("'",codes)+"'"+RimeCode;
        }
    }
    public bool ApplyRime(string[] ranked,string contextual=null,bool allowPrefix=false){
        if(RimeCode==null || ranked==null)return false;
        int length=Cursor-Start;
        // A contextual suggestion is safe only if it preserves the exact committed prefix.
        int n=PriorCount();
        if(n>0 && !string.IsNullOrEmpty(contextual)){
            string before=string.Concat(cells.GetRange(Start-n,n).Select(c=>c.text));
            if(contextual.StartsWith(before,StringComparison.Ordinal)
               && new StringInfo(contextual).LengthInTextElements==n+length)
                ranked=new[]{contextual.Substring(before.Length)}.Concat(ranked).ToArray();
        }
        var native=ranked.Where(t=>!string.IsNullOrEmpty(t)).Select(Split)
            .Where(w=>w.Length>0 && w.Length<=length).ToArray();
        if(!native.Any(w=>w.Length==length)){
            if(!allowPrefix || native.Length==0 || editing)return false;
            labels.Clear();unique.Clear();choices.Clear();
            foreach(var w in native)Add(w);
            var best=choices[0];
            for(int i=0;i<length;i++){
                var cell=cells[Start+i];
                cell.unresolved=i>=best.Length;
                cell.text=cell.unresolved?Spell(cell.key):best[i];
            }
            return true;
        }
        labels.Clear();unique.Clear();choices.Clear();
        if(editing && !cells[Start].unresolved)Add(new[]{cells[Start].text});
        // Wanxiang lists 嗯 under n/ng, which have no standalone VR gesture.
        if(length==1 && cells[Start].key=="EN"){
            Add(native[0]);
            Add(Split("嗯"));
        }
        foreach(var w in native.Where(w=>w.Length==length).Take(length==1 || allowPrefix?160:3))Add(w);
        if(editing)return true;
        if(length>1){
            foreach(var w in native.Where(w=>w.Length>1 && w.Length<length).Take(allowPrefix?160:8))Add(w);
            Add(new[]{choices[0][0]});
            foreach(var w in native.Where(w=>w.Length==1))Add(w);
        }
        for(int i=0;i<length;i++){
            var c=cells[Start+i];
            c.unresolved=false;c.text=choices[0][i];
        }
        return true;
    }
    // Preserve the active wheel index and preview when an IME publishes another page.
    public int AppendImePage(string[] words){
        if(Start<0 || choices.Count==0 || words==null)return 0;
        int before=choices.Count;
        foreach(var word in words){
            if(choices.Count>=160)break;
            if(string.IsNullOrEmpty(word))continue;
            var parts=Split(word);
            if(parts.Length<=Cursor-Start)Add(parts);
        }
        return choices.Count-before;
    }
    static string[] Split(string text){
        var result=new List<string>();
        var iter=StringInfo.GetTextElementEnumerator(text);
        while(iter.MoveNext())result.Add(iter.GetTextElement());
        return result.ToArray();
    }
    public void Choose(int index){
        if(index<0 || index>=choices.Count)return;
        var words=choices[index];
        bool more=Start+words.Length<Cursor;
        for(int j=0;j<words.Length;j++){
            var c=cells[Start+j];
            c.unresolved=false;c.confirmed=true;
            c.text=words[j];
        }
        Dismiss();
        if(more)Rebuild();
    }
}

public sealed class Spiral {
    // Angles are clockwise in eighths of a turn. Only Travel counts revolutions.
    public int Index {get;private set;}
    public int Offset=>Math.Max(0,Index-6);
    public double Travel {get;private set;}
    public double Direction {get;private set;}
    public int Origin {get;private set;}
    public bool Pointing {get;private set;}=true;
    bool active;
    int lastTool;
    static int Sector(double a)=>(int)Math.Floor(a+.5);
    static double Wrap(double a)=>a-8*Math.Floor(a/8);

    public void Reset(){
        active=false;
        lastTool=0;
        Rebind(true);
    }
    public void Rebind(bool tools,bool continuation=false){
        // A fresh suffix starts with its best prediction under the existing pointer.
        if(tools){
            Origin=0;
            if(active)lastTool=Sector(Direction)%8;
            Index=lastTool;
        }else{
            Origin=active || continuation ? Sector(Direction)%8 : 0;
            Index=0;
        }
        Travel=Index;
        if(!active)Direction=Wrap(Origin+Index);
        Pointing=true;
    }
    public void SelectTool(int n){
        lastTool=Index=n;
        Travel=Direction=n;
        Pointing=true;
    }
    public void Scroll(double steps,int count){
        Travel=Math.Max(0,Math.Min(count-1,Travel+steps));
        Index=Sector(Travel);
        Direction=Wrap(Origin+Travel);
        Pointing=true;
    }
    public void Step(float x,float y,int count,bool basic=false){
        if(count==0)return;
        if(x*x+y*y<(active ? .09f:.30f)){
            active=false;
            // Keep the last valid sector, including its turn, when the stick is released.
            Travel=Index;
            Direction=Wrap(Origin+Index);
            Pointing=true;
            return;
        }
        double a=Wrap(Math.Atan2(x,y)*4/Math.PI);
        if(basic){
            lastTool=Index=Sector(a)%8;
            Travel=Index;
            Pointing=true;
        }else{
            double relative=Wrap(a-Origin);
            double next=relative+8*Math.Round((Travel-relative)/8);
            if(!active){
                // A new deflection can address any occupied sector on the nearest turn.
                if(Sector(next)<0)next+=8;
                if(Sector(next)>=count)next-=8;
            }
            Pointing=Sector(next)>=0 && Sector(next)<count;
            if(Pointing){
                Travel=next;
                Index=Sector(next);
            }
        }
        Direction=a;
        active=true;
    }
}
