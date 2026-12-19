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
        EditPreview(new Vector2(PreviewCenter,PreviewY(0,3)));
        if(doc.Cursor!=40)throw new Exception("Wrapped preview hit testing");
        PaintPanel();
        if(panel.Region.Y!=0)throw new Exception("Preview must grow upward");
        doc.Clear();doc.Literal("a");doc.Literal("\n");doc.Literal("b");
        rows=PreviewLines(out caret,out first);
        if(rows.Count!=2 || rows[1].From!=2)throw new Exception("Explicit line break");
        doc.Clear();Change();
        Log("Short/long delete, no repeat, multiline/caret hit mapping and preserved full input passed");
    }
}
