using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

// A separate process keeps PDH enumeration and file I/O outside the keyboard's CPU counter.
sealed class Gpu:IDisposable {
    IntPtr query,counter;
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQueryW(string source,IntPtr user,out IntPtr q);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q,string name,IntPtr user,out IntPtr c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr c,uint format,ref uint bytes,ref uint count,IntPtr array);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
    [StructLayout(LayoutKind.Sequential)]struct Item { public IntPtr name;public uint status;public double value; }
    public Gpu(){
        if(PdhOpenQueryW(null,IntPtr.Zero,out query)==0 &&
            PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out counter)==0)
            PdhCollectQueryData(query);
    }
    public unsafe Dictionary<int,double> Read(){
        var peaks=new Dictionary<int,double>();
        if(counter==IntPtr.Zero || PdhCollectQueryData(query)!=0)return peaks;
        uint bytes=0,n=0;
        const uint more=0x800007d2;
        if(PdhGetFormattedCounterArrayW(counter,512,ref bytes,ref n,IntPtr.Zero)!=more)return peaks;
        for(int attempt=0;attempt<2;attempt++){
            if(bytes==0 || bytes>64000000)return peaks;
            var buffer=Marshal.AllocHGlobal((int)bytes);
            try{
                uint result=PdhGetFormattedCounterArrayW(counter,512,ref bytes,ref n,buffer);
                if(result==more)continue;
                if(result!=0)return peaks;
                for(int i=0;i<n;i++){
                    var entry=((Item*)buffer)[i];
                    if(entry.status>1 || entry.name==IntPtr.Zero)continue;
                    var name=Marshal.PtrToStringUni(entry.name);
                    if(!name.StartsWith("pid_",StringComparison.OrdinalIgnoreCase))continue;
                    int end=name.IndexOf('_',4);
                    if(end<=4 || !int.TryParse(name.Substring(4,end-4),out int pid))continue;
                    if(!peaks.TryGetValue(pid,out double prev) || entry.value>prev)peaks[pid]=entry.value;
                }
                break;
            }finally{Marshal.FreeHGlobal(buffer);}
        }
        return peaks;
    }
    public void Dispose(){if(query!=IntPtr.Zero)PdhCloseQuery(query);}
}
sealed class Target:IDisposable {
    Process p;
    [DllImport("kernel32.dll")]static extern bool QueryProcessCycleTime(IntPtr handle,out ulong count);
    [DllImport("kernel32.dll")]static extern bool GetProcessTimes(IntPtr handle,out long creation,out long end,out long kernel,out long user);
    long CpuTicks(){
        if(!GetProcessTimes(p.Handle,out _,out _,out long kernel,out long user))throw new System.ComponentModel.Win32Exception();
        return kernel+user;
    }
    ulong cycles;
    bool cycleValid;
    public double MillionCycles=double.NaN;
    long last;
    double time;
    [DllImport("kernel32.dll")]static extern bool K32GetProcessMemoryInfo(IntPtr process,[Out]ulong[] counters,int size);
    // PROCESS_MEMORY_COUNTERS_EX2 on x64, PrivateWorkingSetSize at offset 80.
    public double PrivateWorkingSet(){
        if(p==null)return double.NaN;
        try{
            var counters=new ulong[12];
            return K32GetProcessMemoryInfo(p.Handle,counters,96)?counters[10]/1048576.0:double.NaN;
        }catch{return double.NaN;}
    }
    public double Memory(bool working){
        try{
            if(p==null)return double.NaN;
            p.Refresh();return (working?p.WorkingSet64:p.PrivateMemorySize64)/1048576.0;
        }catch{return double.NaN;}
    }
    public int Id=>p==null?0:p.Id;
    public void Bind(int pid,double now){
        if(Id==pid)return;
        Dispose();
        if(pid==0)return;
        try{p=Process.GetProcessById(pid);last=CpuTicks();cycleValid=QueryProcessCycleTime(p.Handle,out cycles);time=now;}
        catch{Dispose();}
    }
    public double Read(double now){
        MillionCycles=double.NaN;
        if(p==null || now<=time)return double.NaN;
        try{
            if(p.HasExited){Dispose();return double.NaN;}
            long ticks=CpuTicks();
            bool valid=QueryProcessCycleTime(p.Handle,out ulong current);
            if(valid && cycleValid && current>=cycles)MillionCycles=(current-cycles)/1e6/(now-time);
            cycleValid=valid;cycles=current;
            // A zero time delta with advancing cycles is below the timer resolution.
            bool noTime=ticks==last && MillionCycles>0;
            double cpu=(ticks-last)*.00001/(now-time)/Environment.ProcessorCount;
            last=ticks;time=now;return noTime?double.NaN:cpu;
        }catch{Dispose();return double.NaN;}
    }
    public void Dispose(){p?.Dispose();p=null;}
}
static class Record {
    static int Compositor(){
        int id=0;
        foreach(var p in Process.GetProcessesByName("vrcompositor"))using(p)id=p.Id;
        return id;
    }
    static string F(double n)=>double.IsNaN(n)?"":n.ToString("0.000",CultureInfo.InvariantCulture);
    static double Get(Dictionary<int,double> gpu,int pid)=>pid>0 && gpu.TryGetValue(pid,out double n)?n:double.NaN;
    static readonly string[] names={"主程序CPU%","词库CPU%","合成器CPU%","主程序GPU%","词库GPU%","合成器GPU%","合成器GPU毫秒每帧","合成器CPU毫秒每帧","界面重绘毫秒每秒","叠加层提交毫秒每秒","纹理提交次数每秒","键盘提交每秒","预览提交每秒","左手菜单提交每秒","主程序百万周期每秒","词库百万周期每秒","合成器百万周期每秒",
        "桌面绘制毫秒每秒","D3D更新毫秒每秒","SteamVR提交毫秒每秒","单次上传峰值毫秒","轨迹提交每秒","桌面可见","OSC开启",
        "输入循环每秒","循环最长间隔毫秒","共享提交每秒","接管请求","场景客户端采样帧间隔毫秒","键盘倍率","主程序工作集MiB","主程序私有MiB","词库工作集MiB","主程序专用工作集MiB","词库专用工作集MiB"};
    static readonly string[] states={"桌面静置","桌面操作","已收起","已展开静置","已展开操作","等待追踪或暂停","切换中","展开指向或浏览"};
    static int Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        try{
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Performance",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var rows=new List<Tuple<int,double[]>>();
            using(var writer=new StreamWriter(path+".csv",false,new UTF8Encoding(true)))
            using(var gpu=new Gpu())
            using(var app=new Target())
            using(var dict=new Target())
            using(var comp=new Target()){
                writer.AutoFlush=true;
                writer.WriteLine("时间,状态,间隔秒,"+string.Join(",",names)+",帧计时采样数");
                var clock=Stopwatch.StartNew();
                app.Bind(int.Parse(args[0]),0);dict.Bind(int.Parse(args[1]),0);comp.Bind(Compositor(),0);
                double prev=0;
                string line;
                while((line=Console.ReadLine())!=null){
                    if(line=="stop")break;
                    var fields=line.Split(',');
                    double now=clock.Elapsed.TotalSeconds,dt=now-prev;prev=now;
                    int phase=int.Parse(fields[0]),samples=int.Parse(fields[4]);
                    dict.Bind(int.Parse(fields[1]),now);
                    if(comp.Id==0)comp.Bind(Compositor(),now);
                    double a=app.Read(now),b=dict.Read(now),c=comp.Read(now);
                    var engines=gpu.Read();
                    if(dt<.5)continue;
                    double Extra(int index)=>fields.Length>index?double.Parse(fields[index]):double.NaN;
                    double[] values={a,b,c,Get(engines,app.Id),Get(engines,dict.Id),Get(engines,comp.Id),
                        samples>0?double.Parse(fields[2])/samples:double.NaN,samples>0?double.Parse(fields[3])/samples:double.NaN,
                        double.Parse(fields[5])/dt,double.Parse(fields[6])/dt,double.Parse(fields[7])/dt,
                        fields.Length>=11?double.Parse(fields[8])/dt:double.NaN,
                        fields.Length>=11?double.Parse(fields[9])/dt:double.NaN,
                        fields.Length>=11?double.Parse(fields[10])/dt:double.NaN,
                        app.MillionCycles,dict.MillionCycles,comp.MillionCycles,
                        Extra(11)/dt,Extra(12)/dt,Extra(13)/dt,Extra(14),Extra(15)/dt,Extra(16),Extra(17),Extra(18)/dt,
                        Extra(19),Extra(20)/dt,Extra(21),Extra(22),Extra(23),app.Memory(true),app.Memory(false),dict.Memory(true),app.PrivateWorkingSet(),dict.PrivateWorkingSet()};
                    rows.Add(Tuple.Create(phase,values));
                    writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff")+","+states[phase]+","+F(dt)+","+string.Join(",",values.Select(F))+","+samples);
                }
            }
            using(var w=new StreamWriter(path+".txt",false,new UTF8Encoding(true))){
                w.WriteLine("雀语输入法 · SparrowChat 性能记录   "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                w.WriteLine("每秒采样。CPU 按整机归一化，GPU 为进程最忙引擎。缺失表示没有有效计数，不能当成零。");
                w.WriteLine("若 CPU 时间无增量但周期数增加，该秒 CPU 百分比留空。周期数用于同机对照，不等于使用率。");
                w.WriteLine("合成器包含游戏及其他叠加层。请在同一场景对比收起与展开。重绘和提交是调用耗时，不是 GPU 帧时间。");
                if(rows.Count==0)w.WriteLine("记录时间太短，请至少录制几秒。");
                foreach(var group in rows.GroupBy(x=>x.Item1).OrderBy(x=>x.Key)){
                    w.WriteLine("\n"+states[group.Key]+"   "+group.Count()+" 个样本       平均值 / P95");
                    for(int i=0;i<names.Length;i++){
                        var data=group.Select(x=>x.Item2[i]).Where(x=>!double.IsNaN(x)).OrderBy(x=>x).ToArray();
                        w.WriteLine(names[i]+"    "+(i<3 && data.Length<group.Count()?"采样不足，请看周期数":data.Length==0?"缺失":F(data.Average())+" / "+F(data[(int)Math.Ceiling(data.Length*.95)-1])+"    ("+data.Length+")"));
                    }
                }
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
