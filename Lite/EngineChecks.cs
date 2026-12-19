using System;
using System.Diagnostics;
using System.Threading;

sealed partial class App {
    int VerifyEngines(){
        testing=true;
        void Check(int expected){
            var watch=Stopwatch.StartNew();
            do{
                Thread.Sleep(10);
                PollEngine();
            }while(rime!=null && (!rime.Ready || waiting) && watch.ElapsedMilliseconds<12000);
            if(rime==null || !rime.Ready || waiting || currentEngine!=expected || (expected==WindowsEngine?doc.Text.Length!=3 || doc.Text.Contains("…"):doc.Text!="吃火锅"))
                throw new Exception("Engine "+expected+" check failed: "+Engine+" "+doc.Text);
            Log("Engine check passed "+Engine);
        }
        void Switch(int next){
            using(var previous=Process.GetProcessById(rime.WorkerId)){
                StartEngine(next);
                if(!previous.HasExited)throw new Exception("Previous engine still running");
            }
        }
        doc.Clear();
        foreach(var key in new[]{"CHI","HUO","GUO"})doc.Type(key);
        Change();
        Check(LightEngine);
        Switch(FullEngine);
        Check(ModelStore.Location()==null?LightEngine:FullEngine);
        Switch(WindowsEngine);
        var timer=Stopwatch.StartNew();
        while(currentEngine==WindowsEngine && !rime.Ready && timer.ElapsedMilliseconds<9500){
            Thread.Sleep(10);PollEngine();
        }
        if(currentEngine!=LightEngine && currentEngine!=WindowsEngine)throw new Exception("Unexpected fallback");
        Check(currentEngine);
        Switch(LightEngine);
        Check(LightEngine);
        return 0;
    }
}
