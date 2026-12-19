/*
 * 筷字输入法 - 高效编辑需要又好又快的输入法
 * Copyright (C) 2025 Crazydan Studio <https://studio.crazydan.org>
 * SPDX-License-Identifier: LGPL-3.0-or-later
 * Modified 2026-12-11 for VRPinyin. C# port of PinyinKeyTable, PinyinCharsTree
 * and the slip path of PinyinKeyboard. No warranty. See StreamingAssets/Kuaizi.
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace VRPinyin.Kuaizi {
    public sealed class Slip {
        // Row-major, including the unbound Android control and punctuation slots.
        static readonly string[] Base = (
            "- - - ü i u o j " +
            "- - d m x q a - " +
            "- - - b l y p e " +
            "- - s t - r h - " +
            "- - - c z f n k " +
            "- - sh ch zh g w -").Split(' ');
        public const int Count=48;
        public static float Column(int i)=>i%8+.5f*((i/8)%2);
        public const string Syllables="a ai an ang ao ba bai ban bang bao bei ben beng bi bian biao bie bin bing bo bu ca cai can cang cao ce cen ceng cha chai chan chang chao che chen cheng chi chong chou chu chua chuai chuan chuang chui chun chuo ci cong cou cu cuan cui cun cuo da dai dan dang dao de dei den deng di dia dian diao die ding diu dong dou du duan dui dun duo e ei en eng er fa fan fang fei fen feng fo fou fu ga gai gan gang gao ge gei gen geng gong gou gu gua guai guan guang gui gun guo ha hai han hang hao he hei hen heng hong hou hu hua huai huan huang hui hun huo ji jia jian jiang jiao jie jin jing jiong jiu ju juan jue jun ka kai kan kang kao ke ken keng kong kou ku kua kuai kuan kuang kui kun kuo la lai lan lang lao le lei leng li lia lian liang liao lie lin ling liu lo long lou lu luan lun luo lü lüe ma mai man mang mao me mei men meng mi mian miao mie min ming miu mo mou mu na nai nan nang nao ne nei nen neng ni nian niang niao nie nin ning niu nong nou nu nuan nun nuo nü nüe o ou pa pai pan pang pao pei pen peng pi pian piao pie pin ping po pou pu qi qia qian qiang qiao qie qin qing qiong qiu qu quan que qun ran rang rao re ren reng ri rong rou ru ruan rui run ruo sa sai san sang sao se sen seng sha shai shan shang shao she shei shen sheng shi shou shu shua shuai shuan shuang shui shun shuo si song sou su suan sui sun suo ta tai tan tang tao te teng ti tian tiao tie ting tong tou tu tuan tui tun tuo wa wai wan wang wei wen weng wo wu xi xia xian xiang xiao xie xin xing xiong xiu xu xuan xue xun ya yan yang yao ye yi yin ying yo yong you yu yuan yue yun za zai zan zang zao ze zei zen zeng zha zhai zhan zhang zhao zhe zhei zhen zheng zhi zhong zhou zhu zhua zhuai zhuan zhuang zhui zhun zhuo zi zong zou zu zuan zui zun zuo";
        static readonly HashSet<string> Valid=new HashSet<string>(Syllables.Split(' '));
        static string Initial(string s) {
            return s.Substring(0,s.Length>1 && s[1]=='h' && "zcs".Contains(s[0].ToString()) ? 2 : 1);
        }

        // Cache all continuation boards so crossing a cell does no dictionary scanning.
        sealed class Grid {
            public int via=-1,neighbour=-1;
            public string shortcut;
            public readonly string[] labels=new string[Count];
            public readonly int[] levels=new int[Count];
            public float[] nearX,nearY;
            public Grid[] next;
            public Grid back;
            public string backPrefix;
            public void Set(int i,string text,int level) {
                if(labels[i]!=null)throw new InvalidOperationException("Collision at "+i+" "+text);
                labels[i]=text;
                levels[i]=level;
            }
            public Grid Copy() {
                var g=new Grid();
                labels.CopyTo(g.labels,0);
                levels.CopyTo(g.levels,0);
                return g;
            }
        }
        // Physical home coordinates are independent of the Android page slots.
        // All transition tables and the selected slot continue to use Base indices.
        static readonly float[] homeX=new float[Count],homeY=new float[Count];
        static readonly bool[] hiveKeys=new bool[Count];
        static readonly float[] hiveX=new float[Count],hiveY=new float[Count];
        static void HomeRow(int row,float x,string labels,bool hive=false){
            foreach(string label in labels.Split(' ')){
                int i=Array.IndexOf(Base,label);
                if(hive){hiveKeys[i]=true;hiveX[i]=x++;hiveY[i]=(1.25f-row)*.8660254f;}
                else{homeX[i]=x++;homeY[i]=(1.5f-row)*.8660254f;}
            }
        }
        public const int BackSlot=0;
        public bool Hive {get;set;}
        public void Position(int i,bool qwerty,bool sliding,out float x,out float y){
            if(Hive && qwerty && (!sliding || grid==home)){x=hiveX[i];y=hiveY[i];return;}
            if(qwerty && sliding && grid!=home && (Hive || grid.levels[i]==2)){
                x=grid.nearX[i];y=grid.nearY[i];
                return;
            }
            DefaultPosition(i,qwerty,sliding,out x,out y);
        }
        static void DefaultPosition(int i,bool qwerty,bool sliding,out float x,out float y){
            x=Column(i)-4.75f;
            y=(2.5f-i/8)*.8660254f;
            if(!qwerty)return;
            if(sliding){
                switch(i){
                    case 21:i=29;break; // r
                    case 13:i=4;break; // i
                }
            }
            x=homeX[i];y=homeY[i];
        }
        public bool AcceptHit(int i,float squaredPitch){
            if(Hive && grid!=home)return squaredPitch<.46f*.46f;
            // Crossing a neighbouring vowel's edge should not replace a chosen branch.
            if(i==shortcut && i>=0 && Selected!=i)return squaredPitch<.43f*.43f;
            // A path to the second ring clears the adjacent first-ring centres
            // by half a pitch. Ignore their edges and grazed vowel keys.
            if(Selected>=0 && i!=Selected && grid.nearX!=null){
                if(Level(i)==2)return squaredPitch<.46f*.46f;
                if(Level(i)==1)return squaredPitch<.32f*.32f;
            }
            return Selected<0 || Level(Selected)!=1 || Level(i)!=1 || i==Selected
                || squaredPitch<.32f*.32f;
        }
        static readonly Grid home=new Grid();
        static readonly Dictionary<string,Grid> pages=new Dictionary<string,Grid>();
        static readonly int[] compact={27,36,35,43,26};
        static readonly int[][] byLength={null,null,new[]{18,26,35,43},new[]{25,34,42},new[]{27,36}};

        // Fixed offsets in a pointy hex grid. Keep the horizontal U/I/O lane
        // clear. The outer targets sit between inner spokes, never behind them.
        static void ArrangeNearby(Grid page,string root,string vowel){
            int center=Array.IndexOf(Base,vowel);
            page.nearX=new float[Count];page.nearY=new float[Count];
            for(int i=0;i<Count;i++){
                if(page.levels[i]!=2)continue;
                string tail=page.labels[i].Substring(root.Length);
                float dx,dy;
                switch(tail){
                    case "an":case "en":case "in":case "un":case "ou":
                        dx=-.5f;dy=-1;break;
                    case "ang":case "eng":case "ing":case "ong":case "ng":case "uo":
                        dx=.5f;dy=-1;break;
                    case "ai":case "ei":case "ian":case "uan":
                        dx=-.5f;dy=1;break;
                    case "ao":case "iao":case "ui":case "üe":case "ue":
                        dx=.5f;dy=1;break;
                    case "iu":case "ua":
                        dx=-1.5f;dy=1;break;
                    case "ie":
                        dx=1.5f;dy=1;break;
                    case "iang":case "uang":
                        dx=-1.5f;dy=-1;break;
                    case "iong":case "uai":
                        dx=1.5f;dy=-1;break;
                    case "ia":
                        dx=0;dy=-2;break;
                    default:throw new InvalidOperationException("Missing nearby key: "+tail);
                }
                page.nearX[i]=homeX[center]+dx;
                page.nearY[i]=homeY[center]+dy*.8660254f;
            }
        }

        // QWERTY only. Keep the original completion and offer an extra landing
        // on the next letter. A straight stroke to e.g. ti also crosses U.
        static void LinkNeighbour(Grid page,string root,string vowel){
            if(vowel!="i" && vowel!="u")return;
            string last=vowel=="i"?"u":"i";
            string word=root+vowel+last;
            int completion=Array.IndexOf(page.labels,word);
            int target=Array.IndexOf(Base,last);
            if(completion<0)return;
            page.via=Array.IndexOf(Base,vowel);
            page.neighbour=target;
            page.shortcut=word;
        }
        // A local six-cell ring, with one spoke reserved when returning from z/zh or s/sh.
        const float HexY=.8660254f;
        static readonly float[] hx={1,.5f,-.5f,-1,-.5f,.5f};
        static readonly float[] hy={0,HexY,HexY,0,-HexY,-HexY};
        static readonly Dictionary<string,Grid> hivePages=new Dictionary<string,Grid>();
        // Even steps denote neighbouring cells, odd steps the intervening
        // second-ring cells. The same final always uses the same direction.
        static int Spoke(string tail){
            switch(tail){
                case "an":case "in":case "un":case "ong":return -2;
                case "ang":case "ing":case "ng":case "uo":return 0;
                case "ai":case "en":case "ian":case "uan":return 2;
                case "ao":case "iao":case "ui":case "üe":case "ue":case "ou":case "ei":return -4;
                case "iu":case "ua":case "eng":return 4;
                case "ie":return -3;
                case "iang":case "uang":return 1;
                case "iong":return -1;
                case "ia":case "uai":return 3;
                default:throw new InvalidOperationException("Unknown tail "+tail);
            }
        }
        static Grid LocalGrid()=>new Grid{nearX=new float[Count],nearY=new float[Count]};
        static void Put(Grid page,int slot,string label,int level,float x,float y){
            page.Set(slot,label,level);
            page.nearX[slot]=x;page.nearY[slot]=y;
        }
        static void EndOffset(int dir,int step,out float dx,out float dy){
            int spoke=dir*2+12+step,a=spoke/2%6,b=(spoke+1)/2%6;
            dx=hx[a]+(a==b?0:hx[b]);dy=hy[a]+(a==b?0:hy[b]);
        }
        // Match the familiar keyboard geometry without spilling any dynamic
        // keys or their follow-up syllables past the keyboard deck.
        static bool FitsHive(float x,float y)=>Math.Abs(x)<=6.001f && y>-3.26f && y<2.86f;
        static float HomeOrderX(string key){
            // U and I's logical QWERTY locations hold the dedicated ZH/SH at rest.
            if(key=="ü")return hiveX[Array.IndexOf(Base,"zh")]+.25f;
            return hiveX[Array.IndexOf(Base,key=="u"?"zh":key=="i"?"sh":key)];
        }
        static float HomeOrderY(string key)=>hiveY[Array.IndexOf(Base,key=="u" || key=="ü"?"zh":key=="i"?"sh":key)];
        static string HiveAlias(string root)=>root=="z"?"zh":root=="s"?"sh":null;
        static int HomeHeading(float dx,float dy){
            // The row is part of a remembered direction: a same-row key is
            // left/right, even if a key in another row is just as far sideways.
            if(Math.Abs(dy)<.001f)return Math.Abs(dx)<.001f?-1:dx>0?0:3;
            return dy>0?(dx>=0?1:2):(dx>=0?5:4);
        }
        // With at most six branches, no number of lower-rank penalties
        // can outweigh one higher-rank decision.
        const int MoveRealNeighbor=1<<24,MoveLogicalNeighbor=1<<20,MoveAlias=1<<18,
            WrongSide=1<<15,WrongHeading=1<<10,ReverseOrder=1<<5,ShareColumn=1;
        static int[] HiveDirections(string root,float x,float y,int back=-1){
            var page=pages[root];
            string alias=HiveAlias(root);
            var slots=Enumerable.Range(0,Count).Where(i=>page.labels[i]!=null).ToList();
            if(alias!=null)slots.Add(Array.IndexOf(Base,alias));
            var ranks=new int[slots.Count,6];
            var angles=new float[slots.Count,6];
            var results=new int[Count];
            var targetX=new float[slots.Count];
            var chosen=new int[slots.Count];
            for(int row=0;row<slots.Count;row++){
                string key=page.labels[slots[row]];
                string homeKey=key==null?alias:key.Substring(0,1);
                float dx=HomeOrderX(homeKey)-x,dy=HomeOrderY(homeKey)-y;
                targetX[row]=dx;
                int heading=HomeHeading(dx,dy);
                bool adjacent=heading>=0 && Math.Abs(dx-hx[heading])<.001f && Math.Abs(dy-hy[heading])<.001f;
                // U/I borrow the resting ZH/SH positions; no synthetic neighbor
                // can displace a physical key from its actual location.
                bool logical=homeKey=="u" || homeKey=="i" || homeKey=="ü";
                float length=Math.Max(1,(float)Math.Sqrt(dx*dx+dy*dy));
                for(int dir=0;dir<6;dir++){
                    ranks[row,dir]=int.MaxValue;
                    float u=x+hx[dir],v=y+hy[dir];
                    if(dir==back || !FitsHive(u,v))continue;
                    if(key==null){
                        if(HiveDirections(alias,u,v,(dir+3)%6)==null)continue;
                    }else if(pages.TryGetValue(root+"/"+key,out var finish)){
                        bool fits=true;
                        for(int k=0;k<Count;k++){
                            if(finish.levels[k]!=2)continue;
                            EndOffset(dir,Spoke(finish.labels[k].Substring(root.Length)),out float ex,out float ey);
                            if(!FitsHive(u+ex,v+ey)){fits=false;break;}
                        }
                        if(!fits)continue;
                    }
                    int rank=0;
                    if(adjacent && dir!=heading)rank+=logical?MoveLogicalNeighbor:MoveRealNeighbor;
                    // Keep the established right-hand Z→ZH / S→SH hop when
                    // it doesn't displace an actual neighbor or break a finish.
                    if(key==null && dir!=0)rank+=(hx[dir]>0?1:2)*MoveAlias;
                    if(dx*hx[dir]<-.001f)rank+=WrongSide;
                    if(heading>=0 && dir!=heading)
                        rank+=(Math.Abs(dx)<.001f || dx*hx[dir]>0?1:2)*WrongHeading;
                    ranks[row,dir]=rank;
                    float a=dx/length-hx[dir],b=dy/length-hy[dir];
                    angles[row,dir]=(key==null?4:1)*(a*a+b*b);
                }
            }
            int bestRank=int.MaxValue;
            float bestAngle=float.PositiveInfinity;
            void Place(int row,int used,int rank,float angle){
                if(rank>bestRank || rank==bestRank && angle>=bestAngle)return;
                if(row==slots.Count){
                    bestRank=rank;bestAngle=angle;
                    for(int j=0;j<slots.Count;j++)results[slots[j]]=chosen[j];
                    return;
                }
                bool vowel=page.labels[slots[row]]!=null;
                for(int dir=0;dir<6;dir++){
                    if((used&(1<<dir))!=0 || ranks[row,dir]==int.MaxValue)continue;
                    int next=rank+ranks[row,dir];
                    if(vowel)for(int p=0;p<row;p++){
                        float order=targetX[row]-targetX[p];
                        if(order==0)continue;
                        float delta=hx[dir]-hx[chosen[p]];
                        next+=order*delta<0?ReverseOrder:delta==0?ShareColumn:0;
                    }
                    chosen[row]=dir;
                    Place(row+1,used|(1<<dir),next,angle+angles[row,dir]);
                }
            }
            Place(0,0,0,0);
            return bestRank==int.MaxValue?null:results;
        }
        static void Back(Grid page,Grid parent,string prefix,float x,float y){
            page.back=parent;page.backPrefix=prefix;
            Put(page,BackSlot,prefix,3,x,y);
        }
        // All legal sites are in the six adjacent spokes or the six
        // interleaved sites between spokes. An outer ray must clear the
        // .46 hit discs, including the preceding syllable's return key.
        const float HiveRouteClearance=.48f;
        static float SegmentGap2(float dx,float dy,float x,float y){
            float t=Math.Max(0,Math.Min(1,(dx*x+dy*y)/(dx*dx+dy*dy)));
            float a=x-dx*t,b=y-dy*t;
            return a*a+b*b;
        }
        static float FinishGap(Grid grid,float dx,float dy,float u,float v){
            float best=4;
            for(int i=0;i<Count;i++){
                if(grid.labels[i]==null)continue;
                float x=grid.nearX[i]-u,y=grid.nearY[i]-v;
                float sep=(x-dx)*(x-dx)+(y-dy)*(y-dy);
                if(sep<.01f)return 0;
                if(x*x+y*y<.01f)continue; // the selected vowel is the origin, not an obstacle
                best=Math.Min(best,SegmentGap2(dx,dy,x,y));
                if(grid.levels[i]==2)best=Math.Min(best,SegmentGap2(x,y,dx,dy));
            }
            return best;
        }
        static void FinishHive(Grid finish,Grid around,Grid options,string root,string key,int dir,float u,float v){
            var words=Enumerable.Range(0,Count).Where(i=>options.levels[i]==2)
                .OrderBy(i=>options.labels[i].Length).ThenBy(i=>options.labels[i],StringComparer.Ordinal).ToList();
            int next=root.Length+key.Length;
            var desired=new float[Count,2];
            var known=new bool[Count];
            var anchorPriority=new int[Count];
            for(int i=0;i<words.Count;i++)anchorPriority[words[i]]=i;

            foreach(int k in words){
                string word=options.labels[k];char letter=word[next];
                for(int j=0;j<Count;j++){
                    string previous=around.labels[j];
                    if(around.levels[j]!=1 || previous==null || previous[0]!=letter)continue;
                    desired[k,0]=around.nearX[j]-u;desired[k,1]=around.nearY[j]-v;known[k]=true;break;
                }
                if(known[k])continue;
                int previousKey=Array.IndexOf(Base,letter.ToString());
                if(previousKey>=0 && hiveKeys[previousKey]){
                    desired[k,0]=hiveX[previousKey]-u;desired[k,1]=hiveY[previousKey]-v;
                }else EndOffset(dir,Spoke(word.Substring(root.Length)),out desired[k,0],out desired[k,1]);
            }
            float Rank(int k,float dx,float dy){
                float x=desired[k,0],y=desired[k,1],size=(float)Math.Sqrt(dx*dx+dy*dy);
                float wanted=(float)Math.Sqrt(x*x+y*y);
                float a=x-dx,b=y-dy,distance=a*a+b*b;
                float heading=wanted>.01f?(x*dx+y*dy)/(wanted*size):0;
                return (known[k] && distance<.0001f?-100+anchorPriority[k]*.01f:0)+(1-heading)*(known[k]?4:2)+Math.Min(12,distance)*.01f;
            }
            var placed=new List<int>(words.Count);
            for(int ring=0;ring<2 && words.Count>0;ring++){
                while(words.Count>0){
                    int chosen=-1;
                    float bestClear=-1,bestRank=float.PositiveInfinity,bestX=0,bestY=0;
                    foreach(int k in words){
                        for(int site=0;site<6;site++){
                            EndOffset(dir,site*2+ring,out float dx,out float dy);
                            if(!FitsHive(u+dx,v+dy))continue;
                            float clear=FinishGap(finish,dx,dy,u,v);
                            if(clear<HiveRouteClearance*HiveRouteClearance)continue;
                            // All safe first-ring seats come before any outer
                            // site. In the outer ring maximize route clearance
                            // before considering direction or continuity.
                            float back=SegmentGap2(dx,dy,finish.nearX[BackSlot]-u,finish.nearY[BackSlot]-v);
                            // A .50-pitch gap next to Back is too narrow
                            // even if it would technically miss the hit disc.
                            if(ring!=0 && back<.9f*.9f)continue;
                            float width=ring==0?1:clear;
                            float rank=Rank(k,dx,dy);
                            if(width<bestClear-.0001f || Math.Abs(width-bestClear)<.0001f && rank>=bestRank-.0001f)continue;
                            chosen=k;bestRank=rank;bestClear=width;bestX=dx;bestY=dy;
                        }
                    }
                    if(chosen<0)break;
                    Put(finish,chosen,options.labels[chosen],2,u+bestX,v+bestY);
                    placed.Add(chosen);words.Remove(chosen);
                }
            }
            if(words.Count>0)throw new InvalidOperationException("No safe hive finish for "+options.labels[words[0]]);
            // Solve the label assignment for each set of safe seats as a
            // whole (at most 5! adjacent assignments). Exact previous anchors
            // outrank direction, and no permutation changes route geometry.
            for(int ring=0;ring<2;ring++){
                var ids=placed.Where(i=>(Math.Abs(finish.nearX[i]-u)*Math.Abs(finish.nearX[i]-u)+
                    Math.Abs(finish.nearY[i]-v)*Math.Abs(finish.nearY[i]-v)<1.01f)==(ring==0))
                    .OrderBy(i=>options.labels[i].Length).ThenBy(i=>options.labels[i],StringComparer.Ordinal).ToArray();
                var xs=ids.Select(i=>finish.nearX[i]-u).ToArray();
                var ys=ids.Select(i=>finish.nearY[i]-v).ToArray();
                var bestOrder=new int[ids.Length];
                var trial=new int[ids.Length];
                float best=float.PositiveInfinity;
                void Assign(int row,int used,float score){
                    if(row==ids.Length){
                        if(score>=best-.0001f)return;
                        best=score;trial.CopyTo(bestOrder,0);return;
                    }
                    for(int site=0;site<ids.Length;site++){
                        if((used&(1<<site))!=0)continue;
                        trial[row]=site;
                        Assign(row+1,used|(1<<site),score+Rank(ids[row],xs[site],ys[site]));
                    }
                }
                Assign(0,0,0);
                for(int i=0;i<ids.Length;i++){
                    finish.nearX[ids[i]]=u+xs[bestOrder[i]];
                    finish.nearY[ids[i]]=v+ys[bestOrder[i]];
                }
            }

        }
        static Grid BuildHive(string root,float x,float y,int back=-1,Grid parent=null,string prefix=null,float bx=0,float by=0){
            var order=HiveDirections(root,x,y,back);
            if(order==null)throw new InvalidOperationException("No hive placement for "+root);
            var around=LocalGrid();
            around.next=new Grid[Count];
            if(parent!=null)Back(around,parent,prefix,bx,by);
            var source=pages[root];
            string alias=HiveAlias(root);
            for(int i=0;i<Count;i++){
                string key=source.labels[i];
                bool bridge=key==null && alias!=null && Base[i]==alias;
                if(key==null && !bridge)continue;
                int dir=order[i];
                float u=x+hx[dir],v=y+hy[dir];
                if(bridge){
                    Put(around,i,alias,4,u,v);
                    around.next[i]=BuildHive(alias,u,v,(dir+3)%6,around,root,x,y);
                    continue;
                }
                Put(around,i,key,1,u,v);
                var finish=around.next[i]=LocalGrid();
                Back(finish,around,root,x,y);
                Put(finish,i,key,1,u,v);
            }
            // Fill the finishes only after the complete previous page exists,
            // so branches at higher numbered slots are visible to every match.
            for(int i=0;i<Count;i++){
                string key=source.labels[i];
                if(key!=null && pages.TryGetValue(root+"/"+key,out var options))
                    FinishHive(around.next[i],around,options,root,key,order[i],around.nearX[i],around.nearY[i]);
            }
            return around;
        }
        static Slip() {
            HomeRow(0,-4.5f,"q w e r t y zh sh o p",true);
            HomeRow(1,-4,"a s d f g h j k l",true);
            HomeRow(2,-3.5f,"z x c ch b n m",true);
            HomeRow(0,-4.5f,"q w e r t y u i o p");
            HomeRow(1,-4,"a s d f g h j k l");
            HomeRow(2,-2.5f,"z x c b n m");
            HomeRow(3,-1,"sh ch zh ü");
            for(int i=0;i<Count;i++)if(Base[i]!="-")home.Set(i,Base[i],0);
            foreach(var group in Valid.GroupBy(Initial)) {
                string root=group.Key;
                var page=pages[root]=new Grid();
                var branches=group.Select(s=>s.Substring(root.Length)).Where(t=>t.Length>0)
                    .GroupBy(t=>t.Substring(0,1)).ToArray();
                foreach(var branch in branches) {
                    string key=branch.Count()==1 ? branch.First() : branch.Key;
                    int slot=Array.IndexOf(Base,branch.Key);
                    switch(root+key) {
                        case "er": slot=21; break;
                        case "ei": slot=13; break;
                    }
                    page.Set(slot,key,1);
                }
                foreach(var branch in branches) {
                    var tails=branch.Where(t=>t.Length>1).OrderBy(t=>t.Length)
                        .ThenBy(t=>t,StringComparer.Ordinal).ToArray();
                    if(branch.Count()==1 || tails.Length==0)continue;
                    var next=pages[root+"/"+branch.Key]=page.Copy();
                    var groups=tails.GroupBy(t=>t.Length).ToArray();
                    if(groups.Length<=2 && tails.Length<=5) {
                        for(int i=0;i<tails.Length;i++)
                            next.Set(compact[tails.Length==1?1:i],root+tails[i],2);
                    } else foreach(var bucket in groups) {
                        var slots=byLength[bucket.Key];
                        int n=slots.Length-bucket.Count();
                        foreach(var tail in bucket)next.Set(slots[n++],root+tail,2);
                    }
                    ArrangeNearby(next,root,branch.Key);
                    LinkNeighbour(next,root,branch.Key);
                }
            }
            foreach(string root in pages.Keys.Where(k=>!k.Contains("/"))){
                int i=Array.IndexOf(Base,root);
                hivePages[root]=BuildHive(root,hiveX[i],hiveY[i]);
            }
        }
        Grid grid=home;
        string first="";
        public string Preview {get; private set;}="";
        public bool Complete => Valid.Contains(Preview);
        public int Selected {get; private set;}=-1;
        int shortcut=-1;
        float entered=-1,anchorX,anchorY;
        float departed=-1,progress;
        // Validate before hit testing, including gaps where there is no key hit.
        public void CheckDirectGlide(bool tracked,float x,float y,float seconds){
            if(!tracked)entered=-1;
            if(shortcut<0)return;
            float dx=x-homeX[Selected],dy=y-homeY[Selected];
            bool inside=dx*dx+dy*dy<=.5f*.5f;
            if(Selected==shortcut){
                if(tracked && inside)return;
                // Leaving the shortcut restores the original vowel page and preview.
                Selected=grid.via;
                Preview=first+grid.labels[Selected];
            }else if(tracked){
                if(departed<0 && inside)return;
                if(departed<0)departed=seconds;
                // Project onto the direction of travel (U -> I or I -> U).
                float forward=dx*(homeX[shortcut]-homeX[Selected]);
                if(forward>=.30f && forward<=1.43f && Math.Abs(dy)<=.36f &&
                   forward>=progress-.12f && seconds-departed<=.20f){
                    progress=Math.Max(progress,forward);
                    return;
                }
            }
            shortcut=-1;
            entered=-1;
        }
        public string Label(int i){
            if(i<0 || i>=Count)return null;
            if(Hive && grid==home && !hiveKeys[i])return null;
            return i==shortcut?grid.shortcut:grid.labels[i];
        }
        public int Level(int i)=>i==shortcut && i>=0?2:grid.levels[i];
        // Observe even unchanged hits: dwell is counted inside the key centre only.
        public void ObserveGlide(float x,float y,float seconds){
            if(shortcut>=0 || Selected<0 || Selected!=grid.via)return;
            float dx=x-homeX[Selected],dy=y-homeY[Selected];
            if(dx*dx+dy*dy>.39f*.39f){entered=-1;return;}
            // A slow continuous traverse is not a pause.
            float mx=x-anchorX,my=y-anchorY;
            if(entered<0 || mx*mx+my*my>.15f*.15f){
                entered=seconds;anchorX=x;anchorY=y;
            }
            if(seconds-entered>=.075f){
                shortcut=grid.neighbour;
                departed=-1;
                progress=0;
            }
        }
        public bool Move(int i) {
            string key=Label(i);
            if(key==null || Selected==i)return false;
            entered=-1;
            if(i!=shortcut)shortcut=-1;
            var layouts=Hive?hivePages:pages;
            switch(Level(i)) {
                case 0:
                    if(!layouts.TryGetValue(key,out var start))return false;
                    first=Preview=key;
                    grid=start;
                    break;
                case 1:
                    Preview=first+key;
                    if(Hive)grid=grid.next?[i]??grid;
                    else grid=layouts.TryGetValue(first+"/"+key,out var next)?next:layouts[first];
                    break;
                case 3:
                    first=Preview=grid.backPrefix;
                    grid=grid.back;
                    // A second back key may exist at another position on the parent page.
                    Selected=-1;
                    return true;
                case 4:
                    first=Preview=key;
                    grid=grid.next[i];
                    break;
                case 2:
                    Preview=key;
                    break;
            }
            Selected=i;
            return true;
        }
        public string Release() {
            string value=Complete ? Preview.Replace('ü','v').ToUpperInvariant() : "";
            Reset();
            return value;
        }
        public void Reset(){shortcut=-1;entered=-1;grid=home;first=Preview="";Selected=-1;}
    }
}
