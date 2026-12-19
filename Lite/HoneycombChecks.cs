using System;
sealed partial class App {
    void VerifyHoneycombContinuity(){
        if(new Options().Layout!=Options.HoneycombLayout || new Options{Layout=-1}.Upgrade().Layout!=Options.HoneycombLayout)
            throw new Exception("Honeycomb default layout");
        foreach(int saved in new[]{0,2,3})
            if(Options.Decode(Options.Encode(new Options{Layout=saved})).Upgrade().Layout!=saved)
                throw new Exception("Explicit keyboard preference");
        SetLayout(Options.HoneycombLayout);
        int d=Array.IndexOf(labels,"d");
        if(d<0 || !slip.Move(d))throw new Exception("Honeycomb D key");
        drawing=true;Arrange();
        var prior=xy[Array.IndexOf(labels,"o")];
        if(!slip.Move(Array.IndexOf(labels,"u")))throw new Exception("Honeycomb U key");
        Arrange();
        int hit=Hit(prior);
        if(hit<0 || labels[hit]!="duo" || !slip.Move(hit) || slip.Release()!="DUO")
            throw new Exception("Prior O coordinate must hit DUO");
        drawing=false;ResetStroke();
        VerifyHiveRingPaths();
        Log("Honeycomb default, saved layout choices and D-U-O via actual keyboard hit path passed");
    }
    void VerifyHiveRingPaths(){
        int pages=0,adjacent=0,outer=0;
        double backMin=99,otherMin=99;
        foreach(string alias in new[]{"","z","s"}){
            for(int root=0;root<VRPinyin.Kuaizi.Slip.Count;root++){
                slip.Reset();
                string initial=slip.Label(root);
                if(initial==null || alias!="" && initial!=alias)continue;
                Action open=()=>{
                    slip.Reset();slip.Move(root);
                    if(alias!="")for(int i=0;i<VRPinyin.Kuaizi.Slip.Count;i++)
                        if(slip.Level(i)==4){slip.Move(i);break;}
                };
                open();
                for(int v=0;v<VRPinyin.Kuaizi.Slip.Count;v++){
                    open();
                    if(slip.Label(v)==null || slip.Level(v)!=1)continue;
                    slip.Move(v);drawing=true;Arrange();
                    var from=xy[v];
                    int back=VRPinyin.Kuaizi.Slip.BackSlot,n=0,inner=0,free=0;
                    for(int site=0;site<6;site++){
                        double rad=site*Math.PI/3;
                        var cell=from+new System.Numerics.Vector2(Pitch*(float)Math.Cos(rad),Pitch*(float)Math.Sin(rad));
                        float hx=(cell.X-520)/Pitch,hy=(330-cell.Y)/Pitch;
                        if(Math.Abs(hx)>6.001f || hy<=-3.26f || hy>=2.86f || System.Numerics.Vector2.Distance(cell,xy[back])<.01f)continue;
                        free++;
                    }
                    for(int k=0;k<VRPinyin.Kuaizi.Slip.Count;k++){
                        if(slip.Label(k)==null || slip.Level(k)!=2)continue;
                        n++;
                        var path=xy[k]-from;
                        float length=path.Length()/Pitch;
                        bool isInner=length<1.01f;
                        if(isInner)inner++;
                        else if(Math.Abs(length-1.7320508f)>.002f)throw new Exception("Honeycomb unsupported outer seat");
                        for(int q=0;q<VRPinyin.Kuaizi.Slip.Count;q++){
                            if(q==v || q==k || slip.Label(q)==null)continue;
                            var delta=xy[q]-from;
                            float t=Math.Max(0,Math.Min(1,System.Numerics.Vector2.Dot(path,delta)/path.LengthSquared()));
                            double gap=(delta-t*path).Length()/Pitch;
                            if(q==back)backMin=Math.Min(backMin,gap);
                            else otherMin=Math.Min(otherMin,gap);
                            if(gap<.48 || !isInner && q==back && gap<.9)
                                throw new Exception("Unsafe hive route to "+slip.Label(k));
                        }
                        // Use the actual application hit mapper, not only analytic geometry.
                        for(int step=1;step<=96;step++){
                            int hit=Hit(from+path*(step/96f));
                            if(hit>=0 && hit!=v && hit!=k || step==96 && hit!=k)
                                throw new Exception("Honeycomb path intercepted before "+slip.Label(k));
                        }
                    }
                    if(n==0)continue;
                    if(inner!=Math.Min(n,free))throw new Exception("Honeycomb adjacent capacity not used");
                    pages++;adjacent+=inner;outer+=n-inner;
                }
            }
        }
        if(pages!=96 || adjacent!=308 || outer!=35)
            throw new Exception("Honeycomb audit inventory "+pages+"/"+adjacent+"/"+outer);
        drawing=false;ResetStroke();
        Log("Honeycomb "+pages+" finish pages: "+adjacent+" adjacent, "+outer+" overflow; actual Hit paths and Back clearance checked");
    }
}
