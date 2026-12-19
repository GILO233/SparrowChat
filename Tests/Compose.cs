using System;
using System.Linq;
using VRPinyin.Kuaizi;
class Tests {
    static void Require(bool ok,string label){if(!ok)throw new Exception(label);}
    static int Main(){
        try { Run(); return 0; }
        catch(Exception ex){ Console.Error.WriteLine(ex.Message); return 1; }
    }
    static void Run(){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var repeat=new KeyRepeat();
        foreach(string key in new[]{"删","删字","空格"}){
            repeat.Start(HoldSource.Board,key,0);
            Require(!repeat.Due(true,.44f) && repeat.Due(true,.46f),"initial delay");
            Require(!repeat.Due(true,.54f) && repeat.Due(true,.56f),"repeat interval");
            Require(repeat.Due(true,2) && !repeat.Due(true,2.01f),"slow frame");
            Require(!repeat.Due(false,3) && !repeat.Due(true,4),"release");
        }
        repeat.Start(HoldSource.Menu,"发送",0);
        Require(!repeat.Due(true,1),"single action");
        var doc=new Composition();
        foreach(var key in Slip.Syllables.Split(' ')){
            doc.Clear();doc.Type(key.Replace('ü','v').ToUpperInvariant());
            Require(doc.RimeCode==key.Replace('ü','v') && doc.Labels.Count==0,key);
        }
        doc.Clear();
        foreach(var key in "CHI HUO GUO".Split(' '))doc.Type(key);
        Require(doc.ApplyRime(new[]{"吃火锅","吃"}) && doc.Text=="吃火锅","sentence");
        doc.Choose(1);
        Require(doc.Spelling=="huo guo" && doc.ApplyRime(new[]{"火锅","火"}),"suffix");
        doc.Choose(0);doc.Edit(2);
        Require(doc.ApplyRime(new[]{"国","锅"}) && doc.Text=="吃火锅","preserve original");
        doc.Choose(1);
        Require(doc.Text=="吃火国","edit");
        doc.Delete();doc.Position(1);doc.Literal("5");
        Require(doc.Text=="吃5火","insert");
        var spiral=new Spiral();
        for(int i=0;i<38;i++){
            spiral.Step((float)Math.Sin(Math.PI*i/4),(float)Math.Cos(Math.PI*i/4),40);
            Require(spiral.Index==i,"spiral "+i);
        }
        for(int i=36;i>=0;i--){
            spiral.Step((float)Math.Sin(Math.PI*i/4),(float)Math.Cos(Math.PI*i/4),40);
            Require(spiral.Index==i,"reverse "+i);
        }
        spiral.Reset();
        spiral.Scroll(15.25,40);
        Require(spiral.Offset==9 && spiral.Travel==15.25,"continuous before 16");
        spiral.Scroll(.75,40);
        Require(spiral.Offset==10 && spiral.Index==16,"no page jump");
        spiral.Reset();
        spiral.Step(0,1,8,true);
        spiral.Step(-1,0,8,true);
        Require(spiral.Index==6,"tools wrap");
        spiral.Step(0,0,8,true);
        spiral.Rebind(true);
        Require(spiral.Index==6 && spiral.Direction==6,"keep last tool");
        spiral.Rebind(false);
        Require(spiral.Index==0 && spiral.Direction==0,"new neutral input");
        spiral.Step(1,0,40);
        Require(spiral.Direction==2 && spiral.Index==2,"point right");
        spiral.Step(1,-.2f,40);
        Require(spiral.Direction>2 && spiral.Direction<2.5 && spiral.Index==2,"subsector motion");
        spiral.Rebind(false,true);
        Require(spiral.Origin==2 && spiral.Index==0,"suffix under pointer");
        spiral.Step(1,0,40);
        Require(spiral.Direction==2 && spiral.Index==0,"held across confirmation");
        spiral.Step(0,-1,40);
        Require(spiral.Direction==4 && spiral.Index==2,"suffix relative motion");
        spiral.Step(0,0,40);
        spiral.Rebind(false,true);
        Require(spiral.Direction==4 && spiral.Origin==4 && spiral.Index==0,"suffix after recenter");
        spiral.Rebind(true);
        Require(spiral.Index==6,"restore independent tools");
        spiral.Rebind(false);
        spiral.Step(-1,0,40);
        Require(spiral.Index==6 && spiral.Direction==6,"direct left from rest");
        spiral.Step(0,1,40);
        Require(spiral.Index==8 && spiral.Direction==0,"second turn");
        spiral.Step(0,0,40);
        spiral.Step(1,0,40);
        Require(spiral.Index==10 && spiral.Direction==2,"resume nearest turn");
        spiral.Rebind(true);
        Require(spiral.Index==2,"held direction takes priority");
        spiral.Reset();
        spiral.Step(-1,0,3);
        Require(!spiral.Pointing && spiral.Direction==6,"empty sector cannot commit");
        spiral.Step(0,0,3);
        Require(spiral.Pointing && spiral.Index==0,"recover from empty");
        Require(Latin.Keys.Length==51 && Latin.Pad.Length==17,"layouts");
        Require(Latin.Key(Array.IndexOf(Latin.Keys,";"),true)==":" && Latin.Key(1,true)=="!","shift");
        foreach(string sample in new[]{"2+3*4|14","-2.5*-4|10","12/4-5|-2","42|42=","|=","5/0|5/0=","2+|2+=","0.1+0.2|0.3"}){
            doc.Clear();
            var pair=sample.Split('|');
            foreach(char c in "共"+pair[0]+"元")doc.Literal(c.ToString());
            doc.Position(doc.Count-1);
            doc.EqualsKey();
            Require(doc.Text=="共"+pair[1]+"元" && doc.Cursor==doc.Count-1,sample);
        }
        Console.WriteLine("Passed "+Slip.Syllables.Split(' ').Length+" syllables, editing and spiral");
    }
}
