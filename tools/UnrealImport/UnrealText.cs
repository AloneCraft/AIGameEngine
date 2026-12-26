using System.Globalization;
using System.Text;
namespace AIGameEngine.UnrealImport;
/// <summary>UE の文字の形（T3D）の <c>Begin … End</c> 1 つ分。</summary>
internal sealed class UnrealObject{
    /// <summary><c>Actor</c>、<c>Object</c>、<c>CustomProperties</c> など、Begin の次の語。</summary>
    internal required string Kind { get; init; }
    internal string Class { get; set; }="";
    /// <summary>ひな形の場所。書いてあるのは、ひな形と違う値だけ。</summary>
    internal string Archetype { get; set; }="";
    internal string Name { get; init; }="";
    internal List<KeyValuePair<string,string>> Properties { get; }=[];
    /// <summary><c>CustomProperties Pin (…)</c> のような、名前の無い行。</summary>
    internal List<string> Lines { get; }=[];
    internal List<UnrealObject> Children { get; }=[];
    internal string? Get(string Name){
        for(var Index=this.Properties.Count-1;Index>=0;Index--){
            if(this.Properties[Index].Key==Name){ return this.Properties[Index].Value; }
        }
        return null;
    }
    internal IEnumerable<UnrealObject> All(){
        yield return this;
        foreach(var Child in this.Children){
            foreach(var Item in Child.All()){ yield return Item; }
        }
    }
}
/// <summary>
/// UE の文字の形を読む。UE は、入れ子の物を「宣言」（Class つき、中身は空）と「値」（同じ Name、Class なし）の 2 回に分けて書くので、1 つにまとめる。
/// </summary>
internal static class UnrealText{
    internal static string ReadFile(string Path){
        var Bytes=File.ReadAllBytes(Path);
        if(Bytes.Length>=2&&Bytes[0]==0xFF&&Bytes[1]==0xFE){ return Encoding.Unicode.GetString(Bytes,2,Bytes.Length-2); }
        return Encoding.UTF8.GetString(Bytes);
    }
    internal static UnrealObject Parse(string Text){
        var Root=new UnrealObject{ Kind="File" };
        var Stack=new Stack<UnrealObject>();
        Stack.Push(Root);
        foreach(var Raw in Text.AsSpan().EnumerateLines()){
            var Line=Raw.Trim();
            if(Line.IsEmpty){ continue; }
            if(Line.StartsWith("Begin ",StringComparison.Ordinal)){
                var Header=Line[6..].ToString();
                var Space=Header.IndexOf(' ');
                var Kind=Header;
                if(Space>=0){ Kind=Header[..Space]; }
                var Class=HeaderValue(Header,"Class");
                var Name=HeaderValue(Header,"Name");
                var Known=Stack.Peek().Children.Find(Item=>Item.Kind==Kind&&Name.Length>0&&Item.Name==Name);
                if(Known is null){
                    Known=new(){ Kind=Kind,Class=Class,Name=Name };
                    Stack.Peek().Children.Add(Known);
                }
                var Archetype=HeaderValue(Header,"Archetype");
                if(Archetype.Length>0){ Known.Archetype=Archetype; }
                Stack.Push(Known);
            } else if(Line.StartsWith("End ",StringComparison.Ordinal)){
                if(Stack.Count>1){ Stack.Pop(); }
            } else {
                var Equal=Line.IndexOf('=');
                if(Equal>0&&IsKey(Line[..Equal])){
                    Stack.Peek().Properties.Add(new(Line[..Equal].ToString(),Line[(Equal+1)..].ToString()));
                } else {
                    Stack.Peek().Lines.Add(Line.ToString());
                }
            }
        }
        return Root;
    }
    private static bool IsKey(ReadOnlySpan<char> Key)=>!Key.StartsWith("CustomProperties ",StringComparison.Ordinal)&&Key.IndexOf('(') is var Open&&(Open<0||Key[^1]==')');
    private static string HeaderValue(string Header,string Name){
        var At=Header.IndexOf(" "+Name+"=",StringComparison.Ordinal);
        if(At<0){ return ""; }
        At+=Name.Length+2;
        if(At<Header.Length&&Header[At]=='"'){
            var Close=Header.IndexOf('"',At+1);
            if(Close<0){ return Header[(At+1)..]; }
            return Header[(At+1)..Close];
        }
        var End=Header.IndexOf(' ',At);
        if(End<0){ return Header[At..]; }
        return Header[At..End];
    }
    /// <summary><c>(A=1,B=(X=2),C="文字")</c> を、名前と値の組に分ける。名前の無い値は、番号を名前にする。</summary>
    internal static Dictionary<string,string> Struct(string? Text){
        var Result=new Dictionary<string,string>(StringComparer.Ordinal);
        if(string.IsNullOrEmpty(Text)||Text[0]!='('||Text[^1]!=')'){ return Result; }
        var Number=0;
        foreach(var Part in Split(Text[1..^1])){
            var Equal=TopLevelEqual(Part);
            if(Equal<0){ Result[Number.ToString(CultureInfo.InvariantCulture)]=Part; } else { Result[Part[..Equal].Trim()]=Part[(Equal+1)..].Trim(); }
            Number++;
        }
        return Result;
    }
    /// <summary>かっこと引用符の外の「,」で分ける。</summary>
    internal static List<string> Split(string Text){
        var Parts=new List<string>();
        var Depth=0;
        var Quoted=false;
        var Start=0;
        for(var Index=0;Index<Text.Length;Index++){
            var Character=Text[Index];
            if(Quoted){
                if(Character=='\\'){ Index++; } else if(Character=='"'){ Quoted=false; }
                continue;
            }
            if(Character=='"'){ Quoted=true; }
            if(Character=='('){ Depth++; }
            if(Character==')'){ Depth--; }
            if(Character==','&&Depth==0){
                Parts.Add(Text[Start..Index].Trim());
                Start=Index+1;
            }
        }
        if(Start<Text.Length){ Parts.Add(Text[Start..].Trim()); }
        return Parts;
    }
    private static int TopLevelEqual(string Part){
        for(var Index=0;Index<Part.Length;Index++){
            if(Part[Index]=='"'||Part[Index]=='('){ return -1; }
            if(Part[Index]=='='){ return Index; }
        }
        return -1;
    }
    internal static double Number(string? Text,double Fallback){
        if(Text is not null&&double.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)){ return Value; }
        return Fallback;
    }
    internal static bool Bool(string? Text,bool Fallback){
        if(Text is null){ return Fallback; }
        return Text.Equals("True",StringComparison.OrdinalIgnoreCase);
    }
    /// <summary><c>"/Script/Engine.StaticMesh'/Game/A.A'"</c> から <c>/Game/A.A</c> を取り出す。</summary>
    internal static string? Reference(string? Text){
        if(Text is null or "None"){ return null; }
        var Value=Text.Trim('"');
        var Open=Value.IndexOf('\'');
        if(Open>=0){ Value=Value[(Open+1)..].TrimEnd('\''); }
        if(Value.Length==0){ return null; }
        return Value;
    }
    internal static string Unquote(string Text){
        if(Text.Length<2||Text[0]!='"'||Text[^1]!='"'){ return Text; }
        var Result=new StringBuilder();
        for(var Index=1;Index<Text.Length-1;Index++){
            if(Text[Index]!='\\'||Index+1>=Text.Length-1){ Result.Append(Text[Index]); continue; }
            Index++;
            switch(Text[Index]){
                case 'n':Result.Append('\n');break;
                case 'r':break;
                case 't':Result.Append('\t');break;
                default:Result.Append(Text[Index]);break;
            }
        }
        return Result.ToString();
    }
}
internal static class ArrayText{
    /// <summary><c>Name(0)</c>、<c>Name(1)</c> と並ぶ項目。UE は既定と同じ項目を書かないので、番号は飛ぶことがある。</summary>
    internal static IEnumerable<(int Index,string Text)> Rows(this UnrealObject Object,string Name)=>Object.Properties
        .Where(Item=>Item.Key.StartsWith(Name+"(",StringComparison.Ordinal))
        .Select(Item=>((int)UnrealText.Number(Item.Key[(Name.Length+1)..^1],0),Item.Value)).OrderBy(static Item=>Item.Item1);
}
