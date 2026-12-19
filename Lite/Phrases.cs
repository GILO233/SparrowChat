using System;
using System.Globalization;
using System.Windows.Forms;

sealed partial class App {
    const int PhraseLimit=8192;
    Action<string> writeClipboard=text=>System.Windows.Forms.Clipboard.SetText(text,System.Windows.Forms.TextDataFormat.UnicodeText);
    string CopyText(string text,string label){
        try{writeClipboard(text);return "已复制"+label;}
        catch(System.Runtime.InteropServices.ExternalException){return "剪贴板被占用，请重试";}
    }
    Func<string> readClipboard=()=>Clipboard.GetText(TextDataFormat.UnicodeText);
    string PhrasePreview(int i,int count=4){
        if(i<0 || i>=8)return "";
        string text=options.Phrases[i];
        if(string.IsNullOrWhiteSpace(text))return "—";
        text=text.TrimStart();
        if(text.StartsWith("https://",StringComparison.OrdinalIgnoreCase))text=text.Substring(8);
        else if(text.StartsWith("http://",StringComparison.OrdinalIgnoreCase))text=text.Substring(7);
        var it=StringInfo.GetTextElementEnumerator(text);
        var result=new System.Text.StringBuilder();
        while(it.MoveNext()){
            if(count--==0){result.Append("…");break;}
            result.Append(it.GetTextElement());
        }
        return result.ToString().Replace('\n',' ').Replace('\r',' ');
    }
    void UsePhrase(int i){
        string text=options.Phrases[i];
        if(string.IsNullOrWhiteSpace(text)){Tip("此位置为空，请在设置中添加常用语");return;}
        CloseSubmenu();
        if(InsertClipboardText(text) && options.CopyPhrase)Tip(CopyText(text,"常用语"));
    }
    bool InsertClipboardText(string text){
        if(string.IsNullOrEmpty(text)){Tip("剪贴板中没有文字");return false;}
        if(text.Length>PhraseLimit || text.IndexOf('\0')>=0){Tip("文本无效或超过 8192 字符");return false;}
        if(activity!=""){Tip("请先结束当前任务");return false;}
        ClearCode();doc.ReplaceDictation(doc.Cursor,0,text);typing.Edit(Time);Change();
        return true;
    }
    void PasteText(){
        string value;
        try{value=readClipboard();}catch(System.Runtime.InteropServices.ExternalException){Tip("剪贴板不可用，请重试");return;}
        InsertClipboardText(value);
    }
}
