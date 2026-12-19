using System.Linq;
using System;
using VRPinyin.Kuaizi;

class SlipTests {
    static bool hive;
    static void Require(bool ok,string error){if(!ok)throw new Exception(error);}
    static int Find(Slip s,string label){
        for(int i=0;i<Slip.Count;i++)if(s.Label(i)==label)return i;
        throw new Exception("Missing "+label+" after "+s.Preview);
    }
    static string Input(Slip s,params string[] path) {
        foreach(string part in path)s.Move(Find(s,part));
        return s.Release();
    }
    static void CheckPage(Slip s,bool sliding){
        for(int i=0;i<Slip.Count;i++){
            if(s.Label(i)==null)continue;
            s.Position(i,true,sliding,out float x,out float y);
            Require(Math.Abs(x)<=6 && y<2.86f && y>(hive?-3.26f:-2.86f),"bounds "+s.Label(i));
            for(int j=0;j<i;j++){
                if(s.Label(j)==null)continue;
                s.Position(j,true,sliding,out float u,out float v);
                Require((x-u)*(x-u)+(y-v)*(y-v)>.99f,"collision "+s.Preview+" "+s.Label(i)+" "+s.Label(j));
            }
        }
    }
    static int Hit(Slip s,float x,float y){
        float best=.334f;int hit=-1;
        for(int i=0;i<Slip.Count;i++){
            if(s.Label(i)==null)continue;
            s.Position(i,true,true,out float a,out float b);
            float d=(x-a)*(x-a)+(y-b)*(y-b);
            if(d<best && s.AcceptHit(i,d)){best=d;hit=i;}
        }
        return hit;
    }
    static void Straight(Slip s,int target,ref float x,ref float y,float start=0,float duration=.2f){
        s.Position(target,true,true,out float a,out float b);
        for(int i=1;i<=100;i++){
            float u=x+(a-x)*i/100,v=y+(b-y)*i/100;
            s.CheckDirectGlide(true,u,v,start+duration*i/100);
            int hit=Hit(s,u,v);
            if(hive)Require(hit<0 || hit==s.Selected || hit==target,"intercept "+s.Preview+" by "+s.Label(hit));
            s.Move(hit);
            s.ObserveGlide(u,v,start+duration*i/100);
        }
        x=a;y=b;
    }
    static string Glide(string root,string via,string end,float pause){
        var s=new Slip{Hive=hive};
        int first=Find(s,root),mid=Find(s,via),last=Find(s,end);
        s.Position(first,true,false,out float x,out float y);
        s.Move(first);
        Straight(s,mid,ref x,ref y);
        s.ObserveGlide(x,y,.20f+pause);
        CheckPage(s,true);
        Straight(s,last,ref x,ref y,.20f+pause);
        return s.Release();
    }
    static void CheckDetour(float x,float y,float seconds,string reason,bool tracked=true){
        var s=new Slip{Hive=hive};
        int i=Find(s,"i");
        s.Move(Find(s,"sh"));
        s.Move(Find(s,"u"));
        s.ObserveGlide(1.5f,1.299f,0);
        s.ObserveGlide(1.5f,1.299f,.08f);
        Require(s.Label(i)=="shui","armed "+reason);
        s.CheckDirectGlide(true,2.03f,1.299f,.09f);
        s.CheckDirectGlide(tracked,x,y,seconds+.08f);
        Require(s.Label(i)=="i","restore "+reason);
        s.CheckDirectGlide(true,2.5f,1.299f,seconds+.09f);
        s.Move(Hit(s,2.5f,1.299f));
        Require(s.Release()=="SHI","late arrival "+reason);
    }
    static void CheckLifetime(string word){
        var s=new Slip{Hive=hive};
        string root=word.Substring(0,word.Length-2);
        string via=word.Substring(root.Length,1);
        int from=Find(s,via),to=Find(s,word.Substring(root.Length+1));
        s.Position(from,true,false,out float x,out float y);
        s.Position(to,true,false,out float tx,out float ty);
        s.Move(Find(s,root));s.Move(from);
        string normal=s.Label(to);
        s.ObserveGlide(x,y,0);
        s.ObserveGlide(x,y,.07f);
        Require(s.Label(to)==normal,"early activation "+word);
        s.ObserveGlide(x,y,.08f);
        Require(s.Label(to)==word,"dwell "+word);
        s.CheckDirectGlide(true,x,y-.55f,.1f);
        Require(s.Label(to)==normal,"detour "+word);
        s.ObserveGlide(x,y,.2f);
        Require(s.Label(to)==normal,"must dwell again "+word);
        s.ObserveGlide(x,y,.29f);
        Straight(s,to,ref x,ref y,.29f);
        Require(s.Preview==word,"direct "+word);
        s.CheckDirectGlide(true,tx,ty,.6f);
        Require(s.Preview==word,"hold target "+word);
        s.CheckDirectGlide(true,tx,ty-.55f,.61f);
        Require(s.Label(to)==normal && s.Preview==root+via,"leave target "+word);
        s.CheckDirectGlide(true,tx,ty,.65f);
        s.Move(Hit(s,tx,ty));
        Require(s.Release()!=word.ToUpperInvariant(),"no stale shortcut "+word);
    }
    static void CheckHiveNeighbors(){
        var s=new Slip{Hive=true};
        var homes=new System.Collections.Generic.Dictionary<string,(float x,float y)>();
        for(int i=0;i<Slip.Count;i++){
            if(s.Label(i)==null)continue;
            s.Position(i,true,false,out float x,out float y);
            homes.Add(s.Label(i),(x,y));
        }
        homes["u"]=homes["zh"];homes["i"]=homes["sh"];
        int real=0,logical=0;
        foreach(var root in homes){
            if(root.Key=="u" || root.Key=="i")continue;
            int start=Find(s,root.Key);
            if(!s.Move(start))continue;
            for(int i=0;i<Slip.Count;i++){
                var key=s.Label(i);
                if(key==null)continue;
                if(s.Level(i)!=4)key=key.Substring(0,1);
                if(!homes.TryGetValue(key,out var home))continue;
                float dx=home.x-root.Value.x,dy=home.y-root.Value.y;
                if(Math.Abs(dx*dx+dy*dy-1)>.001f)continue;
                s.Position(i,true,true,out float actualX,out float actualY);
                Require(Math.Abs(actualX-home.x)<.001f && Math.Abs(actualY-home.y)<.001f,
                    "hive neighbor moved "+root.Key+" -> "+key);
                if(key=="u" || key=="i")logical++;else real++;
            }
            s.Reset();
        }
        Require(real==12 && logical==6,"hive neighbor coverage "+real+" physical / "+logical+" logical");
        void CheckOffset(string root,string key,float dx,float dy){
            int i=Find(s,root);
            s.Position(i,true,false,out float x,out float y);
            s.Move(i);
            s.Position(Find(s,key),true,true,out float u,out float v);
            Require(Math.Abs(u-x-dx)<.001f && Math.Abs(v-y-dy)<.001f,"hive heading "+root+" -> "+key);
            s.Reset();
        }
        CheckOffset("w","e",1,0);
        CheckOffset("w","a",-.5f,-.8660254f);
        CheckOffset("zh","e",-1,0);
        CheckOffset("zh","a",-.5f,-.8660254f);
        CheckOffset("z","zh",1,0);
        CheckOffset("s","sh",1,0);
        Console.WriteLine(real+" physical and "+logical+" logical adjacent hive continuations remain on their home cells");
    }
    static void CheckHivePlacement(){
        CheckHiveNeighbors();
        var s=new Slip{Hive=true};
        s.Move(Find(s,"f"));
        float previous=float.NegativeInfinity;
        foreach(string letter in new[]{"a","e","u","o"}){
            s.Position(Find(s,letter),true,true,out float x,out _);
            Require(x>previous,"F must order A E U O");
            previous=x;
        }
        s.Reset();
        foreach(var roots in new[]{"z","s"}){
            string alias=roots+"h";
            foreach(string word in Slip.Syllables.Split(' ')){
                if(!word.StartsWith(alias,StringComparison.Ordinal))continue;
                int root=Find(s,roots);
                s.Position(root,true,false,out float x,out float y);
                s.Move(root);
                Straight(s,Find(s,alias),ref x,ref y);
                Require(s.Preview==alias && !s.Complete,"alias initial "+word);
                Require(Hit(s,x,y)<0,"alias self hit "+word);
                CheckPage(s,true);
                string tail=word.Substring(alias.Length);
                int next;
                for(next=0;next<Slip.Count && s.Label(next)!=tail;next++){}
                Straight(s,next<Slip.Count?next:Find(s,tail.Substring(0,1)),ref x,ref y,.2f);
                CheckPage(s,true);
                if(s.Preview!=word)Straight(s,Find(s,word),ref x,ref y,.4f);
                Require(s.Release()==word.ToUpperInvariant(),"via "+roots+" "+word);
            }
            int start=Find(s,roots);
            s.Position(start,true,false,out float a,out float b);
            s.Move(start);
            Straight(s,Find(s,alias),ref a,ref b);
            Straight(s,Find(s,"u"),ref a,ref b,.2f);
            Straight(s,Slip.BackSlot,ref a,ref b,.4f);
            Require(s.Preview==alias && s.Label(Slip.BackSlot)==roots,"back to alias "+roots);
            Straight(s,Slip.BackSlot,ref a,ref b,.6f);
            Require(s.Preview==roots && s.Label(Slip.BackSlot)==null,"back to plain "+roots);
            Straight(s,Find(s,"i"),ref a,ref b,.8f);
            Require(s.Release()==(roots+"i").ToUpperInvariant(),"plain branch "+roots);
        }
        s.Move(Find(s,"c"));
        for(int i=0;i<Slip.Count;i++)Require(s.Label(i)!="ch","C must not have an extra CH");
        s.Reset();
        var normal=new Slip();
        foreach(string root in new[]{"z","s","c"}){
            normal.Move(Find(normal,root));
            for(int i=0;i<Slip.Count;i++)Require(normal.Label(i)!=root+"h","alias leaked to other layout "+root);
            normal.Reset();
        }
        Console.WriteLine("Hive QWERTY positions, all aliases and both stages of backtracking passed");
    }
    static void AuditHiveContinuity(){
        var candidates=Slip.Syllables.Split(' ');
        int anchors=0;
        foreach(string mode in new[]{"","z","s"}){
            var probe=new Slip{Hive=true};
            for(int root=0;root<Slip.Count;root++){
                string name=probe.Label(root);
                if(name==null || mode!="" && name!=mode)continue;
                Action<Slip> start=v=>{
                    v.Move(root);
                    if(mode!="")v.Move(Find(v,mode+"h"));
                };
                var s=new Slip{Hive=true};start(s);
                if(mode!="")name+="h";
                for(int key=0;key<Slip.Count;key++){
                    var vowel=s.Label(key);
                    if(vowel==null || s.Level(key)!=1)continue;
                    var prefix=name+vowel;
                    var desired=candidates.Where(w=>w.StartsWith(prefix,StringComparison.Ordinal) && w.Length>prefix.Length)
                        .OrderBy(w=>w.Length).ThenBy(w=>w,StringComparer.Ordinal)
                        .GroupBy(w=>w[prefix.Length]).Select(g=>g.First());
                    s.Position(key,true,true,out float ux,out float uy);
                    foreach(string word in desired){
                        int match=-1;
                        for(int j=0;j<Slip.Count;j++){
                            var label=s.Label(j);
                            if(label!=null && s.Level(j)==1 && label[0]==word[prefix.Length]){match=j;break;}
                        }
                        if(match<0 || match==key)continue;
                        s.Position(match,true,true,out float x,out float y);
                        float dx=x-ux,dy=y-uy,dist=dx*dx+dy*dy;
                        if(dist<.9f || dist>1.001f)continue;
                        var next=new Slip{Hive=true};start(next);next.Move(key);
                        int idx=Find(next,word);
                        next.Position(idx,true,true,out float nx,out float ny);
                        Require(Math.Abs(x-nx)<.001f && Math.Abs(y-ny)<.001f,"exact previous target "+word+" via "+mode+" wanted "+x+","+y+" got "+nx+","+ny);
                        float px=ux,py=uy;
                        Straight(next,idx,ref px,ref py,.2f);
                        Require(next.Release()==word.Replace('\u00fc','v').ToUpperInvariant(),"straight anchored "+word);
                        anchors++;
                    }
                }
            }
        }
        Require(anchors>20,"continuity anchor audit "+anchors);
        var d=new Slip{Hive=true};d.Move(Find(d,"d"));
        d.Position(Find(d,"o"),true,true,out float ox,out float oy);
        d.Move(Find(d,"u"));
        Require(Hit(d,ox,oy)==Find(d,"duo"),"D U O previous key location");
        foreach(bool viaAlias in new[]{false,true}){
            var sh=new Slip{Hive=true};
            if(viaAlias)sh.Move(Find(sh,"s"));
            sh.Move(Find(sh,"sh"));
            int old=Enumerable.Range(0,Slip.Count).Single(k=>sh.Level(k)==1 && (sh.Label(k)??"").StartsWith("o",StringComparison.Ordinal));
            sh.Position(old,true,true,out float formerX,out float formerY);
            int u=Find(sh,"u");sh.Position(u,true,true,out float uX,out float uY);sh.Move(u);
            int target=Find(sh,"shuo");
            sh.Position(target,true,true,out float x,out float y);
            Require(Math.Abs((x-uX)*(x-uX)+(y-uY)*(y-uY)-1)<.001f,"SHUO takes available neighbor");
            if(!viaAlias)Require((x-uX)*(formerX-uX)+(y-uY)*(formerY-uY)>0,"SHUO prior side after global assignment");
            Straight(sh,target,ref uX,ref uY,.2f);
            Require(sh.Release()=="SHUO","SH U O reachable alias="+viaAlias+" target="+x+","+y);
        }
        Console.WriteLine("Exact visible continuity anchors checked: "+anchors);
    }
    static void CheckHiveReturn(){
        var s=new Slip{Hive=true};
        for(int root=0;root<Slip.Count;root++){
            string name=s.Label(root);
            if(name==null || !s.Move(root))continue;
            s.Position(root,true,false,out float x,out float y);
            int branches=0;
            for(int i=0;i<Slip.Count;i++){
                if(s.Label(i)==null)continue;
                branches++;
                Straight(s,i,ref x,ref y);
                Require(s.Label(Slip.BackSlot)==name,"back key "+name);
                Straight(s,Slip.BackSlot,ref x,ref y,.2f);
                Require(s.Preview==name && s.Label(Slip.BackSlot)==null,"back "+name);
            }
            Require(branches>0 && branches<=6,"branch count "+name);
            s.Reset();
        }
        s.Move(Find(s,"sh"));s.Move(Find(s,"u"));
        foreach(string word in new[]{"shua","shuai","shuan","shuang","shui","shuo","shun"})
            Require(s.Level(Find(s,word))==2,"shu "+word);
        Require(s.Release()=="SHU","release on vowel");
        Require(Input(s,"sh","u","sh","a","shang")=="SHANG","reselect");
        Console.WriteLine("All hive backtracks and seven shu choices passed");
    }
    static int Main(){
        try {
            Run();
            hive=true;Run();
            return 0;
        } catch(Exception error) {
            Console.Error.WriteLine("SlipTests failed: "+error.GetType().Name+" - "+error.Message);
            return 1;
        }
    }
    static void Run(){
        var s=new Slip{Hive=hive};
        CheckPage(s,false);
        if(hive){
            int visible=0;
            for(int i=0;i<Slip.Count;i++)if(s.Label(i)!=null)visible++;
            Require(visible==26,"compact keyboard");
            foreach(string key in new[]{"zh","sh","ch"}){
                s.Position(Find(s,key),true,false,out float x,out float y);
                Require(x==(key=="zh"?1.5f:key=="sh"?2.5f:-.5f) &&
                    Math.Abs(y-(key=="ch"?-.649519f:1.082532f))<.001f,"home "+key);
            }
        }else foreach(var label in new[]{"a","e","ü","u","i","o"}){
            int k=Find(s,label);
            s.Position(k,true,false,out float x,out float y);
            s.Position(k,true,true,out float a1,out float b1);
            Require(x==a1 && y==b1,"stable "+label);
        }
        int firstSteps=0;double firstLength=0;
        int count=0,steps=0;double total=0,longest=0;
        int a=Find(s,"a"),e=Find(s,"e");
        Require(e/8==a/8+1 && Slip.Column(e)==Slip.Column(a)+.5f,"E below right of A");
        foreach(string word in Slip.Syllables.Split(' ')){
            int n=word.StartsWith("zh")||word.StartsWith("sh")||word.StartsWith("ch")?2:1;
            int root=Find(s,word.Substring(0,n));
            s.Position(root,true,false,out float px,out float py);
            s.Move(root);
            Require(Hit(s,px,py)<0,"auto "+word);
            CheckPage(s,true);
            if(word.Length>n){
                string tail=word.Substring(n);
                int i=0;
                while(i<Slip.Count && s.Label(i)!=tail)i++;
                float initialX=px,initialY=py;
                Straight(s,i<Slip.Count?i:Find(s,tail.Substring(0,1)),ref px,ref py);
                firstSteps++;
                firstLength+=Math.Sqrt((px-initialX)*(px-initialX)+(py-initialY)*(py-initialY));
                CheckPage(s,true);
                if(s.Preview!=word){
                    int original=Find(s,word);
                    for(int j=original+1;j<Slip.Count;j++)if(s.Label(j)==word)original=j;
                    s.Position(original,true,true,out float tx,out float ty);
                    double distance=Math.Sqrt((tx-px)*(tx-px)+(ty-py)*(ty-py));
                    steps++;total+=distance;longest=Math.Max(longest,distance);
                    Straight(s,original,ref px,ref py,.2f);
                }
            }
            Require(s.Release()==word.Replace('ü','v').ToUpperInvariant(),word);
            count++;
        }
        Require(count==409,"inventory");
        Console.WriteLine("hive="+hive+" first="+firstLength/firstSteps+" total="+(firstLength+total));
        Require(steps==313,"completion count "+steps);
        Console.WriteLine("mean="+total/steps+" max="+longest);
        Require(longest<1.74 && total/steps<1.5,"travel");
        if(hive){
            Require(Math.Abs(firstLength-firstSteps)<.001,"first ring");
            CheckHiveReturn();
            AuditHiveContinuity();
            CheckHivePlacement();
            return;
        }
        CheckDetour(2f,.75f,.03f,"down");
        CheckDetour(1.7f,1.299f,.03f,"backtrack");
        CheckDetour(2.04f,1.299f,.25f,"gap timeout");
        CheckDetour(0,0,.03f,"tracking lost",false);
        Require(Input(s,"c","a","cai")=="CAI","original cai");
        int neighbours=0;
        foreach(string word in Slip.Syllables.Split(' ')){
            if(!word.EndsWith("iu") && !word.EndsWith("ui"))continue;
            string root=word.Substring(0,word.Length-2);
            Require(Glide(root,word.Substring(root.Length,1),word.Substring(root.Length+1),.09f)==word.ToUpperInvariant(),"glide "+word);
            Require(Glide(root,word.Substring(root.Length,1),word.Substring(root.Length+1),0)!=word.ToUpperInvariant(),"no dwell "+word);
            CheckLifetime(word);
            neighbours++;
        }
        Require(neighbours==19,"neighbours");
        int originalI=Find(s,"i");
        s.Move(Find(s,"t"));s.Move(Find(s,"u"));
        s.ObserveGlide(1.5f,1.299f,0);
        s.ObserveGlide(1.5f,1.299f,.09f);
        Require(s.Label(originalI)=="tui","arm tui");
        float ux=1.5f,uy=1.299f;
        Straight(s,Find(s,"tuan"),ref ux,ref uy,.1f);
        Require(s.Label(originalI)=="i" && s.Release()=="TUAN","tuan restores I");
        Require(Glide("sh","u","i",0)=="SHI","quick shi");
        Require(Glide("j","i","u",0)=="JU","quick ju");
        Require(Glide("t","u","i",0)=="TI","pass through U");
        Require(Glide("s","u","i",0)=="SI","pass through U from S");
        foreach(string word in new[]{"ti","si","di","zi","ri","li","shi"}){
            int first=Find(s,word.Substring(0,word.Length-1)),last=Find(s,"i");
            s.Position(first,true,false,out float x,out float y);
            s.Move(first);
            Straight(s,last,ref x,ref y,0,1.2f);
            Require(s.Release()==word.ToUpperInvariant(),"slow "+word);
        }
        int neighbour=Find(s,"i");
        s.Move(Find(s,"sh"));s.Move(Find(s,"u"));
        s.ObserveGlide(1.5f,1.299f,0);
        s.ObserveGlide(1.5f,1.299f,.08f);
        Require(s.Label(neighbour)=="shui","shortcut");
        Require(!s.AcceptHit(neighbour,.48f*.48f),"edge graze");
        s.Move(neighbour);
        Require(s.Preview=="shui","neighbour preview");
        s.Move(Find(s,"shuang"));
        Require(s.Release()=="SHUANG","continue to full syllable");
        Console.WriteLine(neighbours+" neighbouring-key shortcuts passed");
        foreach(string key in new[]{"fiao","kei","rua","hm","hng","ng"})
            Require(!(" "+Slip.Syllables+" ").Contains(" "+key+" "),"unexpected "+key);
        foreach(string initial in new[]{"h","m","n"}){
            s.Move(Find(s,initial));
            for(int k=0;k<Slip.Count;k++)
                Require(s.Label(k)!="m" && s.Label(k)!="ng" && s.Label(k)!="g","unexpected branch "+initial);
            Require(s.Release()=="","incomplete "+initial);
        }
        Require(Input(s,"m","a")=="MA" && Input(s,"n","a")=="NA","initials");
        Require(Input(s,"e","n")=="EN" && Input(s,"h","e","heng")=="HENG","interjections");
        Require(Input(s,"n","i")+Input(s,"h","a","hao")=="NIHAO","nihao");
        Require(Input(s,"k","a","kan")+Input(s,"k","a","kan")=="KANKAN","kankan");
        Require(Input(s,"zh","o","zhong")+Input(s,"g","u","guo")=="ZHONGGUO","zhongguo");
        Require(Input(s,"sh","u","shuang","shui")=="SHUI","replace");
        Require(Input(s,"zh","u","i")=="ZHI","change branch");
        Require(Input(s,"k","u","kuai")=="KUAI","kuai");
        Require(Input(s,"x")=="" && Input(s,"n","ü","nüe")=="NVE","invalid or umlaut");
        s.Move(38);Require(!s.Move(-1) && !s.Move(38),"blank or duplicate");
        s.Reset();Require(s.Release()=="","cancel");
        Console.WriteLine(count+" syllables + phrase and correction checks passed");
    }
}

