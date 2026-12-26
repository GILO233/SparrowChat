using System;
using System.Text;

class ChatboxTests {
    static int Main(){
        try{
            foreach(string text in new[]{"吃火锅","hello","你好吗？",new string('字',144)}){
                var bytes=Chatbox.Packet(text);
                var muted=Chatbox.Packet(text,false);
                if(Encoding.ASCII.GetString(muted,16,4)!=",sTF")throw new Exception("Muted chatbox sound");
                if(bytes.Length%4!=0 || Encoding.ASCII.GetString(bytes,0,16)!="/chatbox/input\0\0"
                    || Encoding.ASCII.GetString(bytes,16,8)!=",sTT\0\0\0\0"
                    || Encoding.UTF8.GetString(bytes,24,bytes.Length-24).TrimEnd('\0')!=text
                    || bytes[bytes.Length-1]!=0)throw new Exception("Bad OSC encoding");
            }
            foreach(var invalid in new[]{"","  ","bad\0string",new string('a',145)}){
                try{Chatbox.Packet(invalid);return 1;}catch(ArgumentException){}
            }
            Console.WriteLine("OSC encoding and length checks passed (offline)");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
