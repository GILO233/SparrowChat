using System;
using System.Drawing;

sealed partial class App {
    // Keep the pose, scale, document and selection. Surface data can be rebuilt.
    bool sleeping=true;
    void SelectEngine(int selection){
        SleepEngine();
        if(Visible || steam?.Visible==true)StartEngine(selection);
    }
    void SleepEngine(){
        long started=Surface.Recording && rime!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
        rime?.Dispose();rime=null;waiting=false;
        Surface.Timing("Input worker shutdown",started);
        currentEngine=-1;sleeping=true;
    }
    void PreparePointer(){
        if(dot.Allocated && beam.Allocated)return;
        using(var g=dot.VisualPaint()){
            using(var rim=new SolidBrush(Deep))g.FillEllipse(rim,1,1,38,38);
            using(var b=new SolidBrush(Color.White))g.FillEllipse(b,4,4,32,32);
            using(var b=new SolidBrush(Color.FromArgb(21,157,174)))g.FillEllipse(b,9,9,22,22);
        }
        using(var g=beam.VisualPaint())using(var b=new SolidBrush(Gold))g.FillRectangle(b,0,1,512,2);
    }
    void EnsureKeyboard(){
        bool reopening=hiddenSince>=0;
        hiddenSince=-1;
        if(steam?.Visible==true)PreparePointer();
        if(scan==null)Compact(false);
        // A failed worker must not poison future opens or cause retries on every tick.
        if(rime==null && (sleeping || reopening))StartEngine(options.ChineseEngine);
    }
    void ReleaseKeyboard(){
        hiddenSince=-1;
        Compact(true);
        foreach(var t in surfaces)t.ReleaseBitmap();
        tile=Array.Empty<byte>();
        ClearPixelFonts();
        foreach(var path in glyphs.Values)path.Dispose();
        glyphs.Clear();
        mirror=Rectangle.Empty;
    }
    float hiddenSince=-1;
    // Release after the last fade frame. Keep the device and document.
    void ParkKeyboard(float now){
        if(hiddenSince>=0)return;
        quickInsertedText=null;
        if(dictating)CommitDictation();
        StopFeatures();featuresWereOpen=false;
        ClearTrace();FinishWheel();
        if(tipUntil>0)panelDirty=true;
        if(photoNotice==null)installedOcr=null;
        spoken="";tip="";tipUntil=0;
        ReleaseKeyboard();
        SleepEngine();
        hiddenSince=now;
        MemoryEvent("closed");
    }
    bool StayHidden(bool vrVisible,bool desktop,float fade,float now){
        // Always finish the close transition before allowing a fast return.
        if(vrVisible || desktop || fade>0 || hiddenSince<0 || scan!=null || featuresWereOpen)return false;
        // Retry only failed SteamVR releases. Do not trim or recreate the device.
        if(now>=retryReleaseAt){
            retryReleaseAt=now+1;
            foreach(var t in surfaces)if(t.HasTexture)t.DropTextures();
        }
        return true;
    }
    float retryReleaseAt;
}
