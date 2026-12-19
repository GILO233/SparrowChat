namespace VRPinyin.Kuaizi {
    public enum HoldSource { None, Board, Menu, Delete, Desktop }
    public struct KeyRepeat {
        public HoldSource Source {get;private set;}
        public string Key {get;private set;}
        float next;
        public static bool CanRepeat(string key)=>key=="删" || key=="删字" || key=="空格";
        public void Start(HoldSource source,string key,float now){
            Stop();
            if(!CanRepeat(key))return;
            Source=source;Key=key;next=now+.45f;
        }
        public void Stop(){Source=HoldSource.None;Key=null;}
        public bool Due(bool held,float now){
            if(!held){Stop();return false;}
            if(Source==HoldSource.None || now<next)return false;
            next=now+.09f; // Never replay a backlog after a slow frame.
            return true;
        }
    }
    public static class Latin {
        public static readonly string[] Keys=(
            "` 1 2 3 4 5 6 7 8 9 0 - = 删 "+
            "q w e r t y u i o p [ ] \\ "+
            "Caps a s d f g h j k l ; ' 回车 "+
            "z x c v b n m , . / 空格").Split(' ');
        const string Plain="`1234567890-=[]\\;',./";
        const string Shift="~!@#$%^&*()_+{}|:\"<>?";
        public static string Key(int i,bool upper){
            if(i>=Keys.Length)return null;
            string k=Keys[i];
            if(!upper || k.Length!=1)return k;
            int j=Plain.IndexOf(k[0]);
            return j<0?k.ToUpperInvariant():Shift[j].ToString();
        }
        public static readonly string[] Pad="删 / * - 7 8 9 + 4 5 6 1 2 3 = 0 .".Split(' ');
    }
}
