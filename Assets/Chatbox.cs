using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal static class Chatbox {
    internal const int MessageLimit=144;
    internal const int DefaultPort=9000;
    static byte[] Field(string value){
        byte[] utf=Encoding.UTF8.GetBytes(value);
        Array.Resize(ref utf,(utf.Length+4)&~3);
        return utf;
    }
    internal static byte[] Packet(string text,bool notify=true){
        if(string.IsNullOrWhiteSpace(text) || text.Length>MessageLimit || text.IndexOf('\0')>=0)
            throw new ArgumentException("请输入 1 至 144 个字符");
        var address=Field("/chatbox/input");
        var types=Field(notify?",sTT":",sTF");
        var body=Field(text);
        var packet=new byte[address.Length+types.Length+body.Length];
        address.CopyTo(packet,0);types.CopyTo(packet,address.Length);
        body.CopyTo(packet,address.Length+types.Length);
        return packet;
    }
    internal static byte[] TypingPacket(bool active){
        return Encoding.ASCII.GetBytes("/chatbox/typing\0,"+(active?"T":"F")+"\0\0");
    }
    public static void Typing(bool active,int port)=>SendPacket(TypingPacket(active),port);
    public static void Send(string text,int port,bool notify)=>SendPacket(Packet(text,notify),port);
    static void SendPacket(byte[] packet,int port){
        if(port<1 || port>65535)throw new ArgumentOutOfRangeException(nameof(port));
        using(var client=new UdpClient(AddressFamily.InterNetwork))
            client.Send(packet,packet.Length,new IPEndPoint(IPAddress.Loopback,port));
    }
}
