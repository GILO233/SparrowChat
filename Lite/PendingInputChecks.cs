using System;
using System.Numerics;
using VRPinyin.Kuaizi;

sealed partial class App {
    void VerifyPendingInput(){
        doc.Clear();doc.Literal("a");doc.Literal("b");doc.Literal("c");
        Command("\u5220");
        if(doc.Text!="ab")throw new Exception("Short delete");
        held=true;heldKey=hover=1;
        repeat.Start(HoldSource.Board,"\u5220",Time-1);
        Repeat(false,false);
        if(doc.Count!=0 || repeat.Source!=HoldSource.None)throw new Exception("Long delete clears exactly once");
        doc.Literal("x");Repeat(false,false);
        if(doc.Text!="x")throw new Exception("Held delete repeated");
        doc.Clear();held=false;heldKey=hover=-1;
        for(int i=0;i<65;i++)doc.Literal("x");
        var rows=PreviewLines(out int caret,out int first);
        if(rows.Count!=5 || caret!=4 || first!=2 || PreviewCount(rows.Count)!=3 || doc.Count!=65)
            throw new Exception("Three-row bounded viewport");
        PaintPanel();
        if(InTextBox(new Vector2(500,paintedPreviewTop-20)) || !InTextBox(new Vector2(500,PreviewExtra+108)) ||
           InTextBox(new Vector2(500,PreviewExtra+170)))throw new Exception("Preview guide captured scroll");
        PreviewStick(Vector2.Zero,true,0);
        PreviewStick(Vector2.UnitY,true,.1f);
        PreviewLines(out _,out int upper);
        if(upper!=0 || doc.Cursor!=65)throw new Exception("Scroll up moved caret or failed");
        PreviewStick(Vector2.Zero,true,.2f);
        PreviewStick(-Vector2.UnitY,true,.3f);
        PreviewLines(out _,out int lower);
        if(lower!=2)throw new Exception("Scroll down failed");
        EditPreview(new Vector2(PreviewCenter,PreviewY(0,3)));
        if(doc.Cursor!=40)throw new Exception("Wrapped preview hit testing");
        PaintPanel();
        if(panel.Region.Y!=0)throw new Exception("Preview must grow upward");
        doc.Clear();doc.Literal("a");doc.Literal("\n");doc.Literal("b");
        rows=PreviewLines(out caret,out first);
        if(rows.Count!=2 || rows[1].From!=2)throw new Exception("Explicit line break");
        doc.Clear();Change();
        var realSend=sendChat;
        bool oldOsc=osc;
        try{
            osc=true;
            string prefix=new string('字',143),suffix="😀"+new string('好',142);
            string sent="";
            doc.ReplaceDictation(0,0,prefix+suffix);
            sendChat=_=>throw new System.IO.IOException();
            Command("发送");
            if(doc.Text!=prefix+suffix)throw new Exception("Failed send consumed text");
            sendChat=s=>{Chatbox.Packet(s);sent+=s;};
            Command("发送");
            if(sent!=prefix || doc.Text!=suffix || doc.Cursor!=doc.Count ||
                tip!="超出允许的最大长度，已分段发送并保留剩余文本")throw new Exception("Split at emoji boundary");
            Command("发送");
            if(sent!=prefix+suffix || doc.Count!=0)throw new Exception("Exact length send");
        }finally{sendChat=realSend;osc=oldOsc;tipUntil=0;doc.Clear();Change();}
        Log("Short/long delete, no repeat, multiline/caret hit mapping and preserved full input passed");
    }
}
