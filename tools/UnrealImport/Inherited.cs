using System.Globalization;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// 受け継いだ値に、書き出した値を重ねる。UE が書くのは、親（ひな形）と違う所だけ。
/// まとまりの値は違う項目だけ、並びは違う番号だけを書き、減った番号は <c>名前.RemoveIndex(番号)</c>、空にした並びは <c>名前=</c> と書く。
/// </summary>
internal static class Inherited{
    private const string Removed=".RemoveIndex(";
    /// <summary>並びとまとまりの値 1 つを重ねる。項目に名前が無い値（中の並び、数、文字）は、書いた値をそのまま使う。</summary>
    internal static string Over(string? Under,string Written){
        var (Old,New)=(UnrealText.Struct(Under),UnrealText.Struct(Written));
        if(Old.Count==0||New.Count==0||!Named(Old)||!Named(New)){ return Written; }
        foreach(var (Name,Value) in New){ Old[Name]=Over(Old.GetValueOrDefault(Name),Value); }
        return "("+string.Join(',',Old.Select(static Item=>Item.Key+"="+Item.Value))+")";
    }
    private static bool Named(Dictionary<string,string> Values)=>Values.Keys.All(static Key=>Key.Length>0&&!char.IsAsciiDigit(Key[0]));
    /// <summary>物 1 つの、書いてある値を全部重ねる。</summary>
    internal static void Apply(Dictionary<string,string> Values,UnrealObject Object)=>Apply(Values,Object,static _=>true);
    private static void Apply(Dictionary<string,string> Values,UnrealObject Object,Func<string,bool> Wanted){
        foreach(var (Key,Value) in Object.Properties){
            if(!Wanted(Head(Key))){ continue; }
            if(Value.Length==0){
                foreach(var Row in Values.Keys.Where(Item=>Item.StartsWith(Key+"(",StringComparison.Ordinal)).ToArray()){ Values.Remove(Row); }
            }
            Values[Key]=Over(Values.GetValueOrDefault(Key),Value);
        }
        foreach(var Line in Object.Lines){
            if(RemovedFrom(Line) is { } Name&&Wanted(Name)){ Values.Remove(Name+"("+Line[(Name.Length+Removed.Length)..]); }
        }
    }
    private static string Head(string Key){
        var Open=Key.IndexOf('(');
        if(Open<0){ return Key; }
        return Key[..Open];
    }
    private static string? RemovedFrom(string Line){
        var At=Line.IndexOf(Removed,StringComparison.Ordinal);
        if(At<=0||Line[^1]!=')'){ return null; }
        return Line[..At];
    }
    /// <summary>並びの値を、番号の順に並べる。書いていない番号は、その型の既定なので空の文字にする。</summary>
    internal static List<string> Rows(Dictionary<string,string> Values,string Name){
        var Result=new List<string>();
        foreach(var (Key,Value) in Values){
            if(Key.Length<Name.Length+3||Key[Name.Length]!='('||!Key.StartsWith(Name,StringComparison.Ordinal)){ continue; }
            if(!int.TryParse(Key.AsSpan(Name.Length+1,Key.Length-Name.Length-2),NumberStyles.None,CultureInfo.InvariantCulture,out var Index)){ continue; }
            while(Result.Count<=Index){ Result.Add(""); }
            Result[Index]=Value;
        }
        return Result;
    }
    /// <summary>この物に、その名前の値が書いてあるか。</summary>
    internal static bool Has(UnrealObject? Object,string Name)=>Object is not null&&(Object.Properties.Exists(Item=>Head(Item.Key)==Name)||Object.Lines.Exists(Line=>RemovedFrom(Line)==Name));
    /// <summary>重ねた後の、値 1 つ。並びは <c>(値,値)</c> にまとめる。どこにも書いていなければ null。</summary>
    /// <param name="Layers">値を持つ物。先の物が勝つ。</param>
    internal static string? Read(IEnumerable<UnrealObject?> Layers,string Name){
        var Values=new Dictionary<string,string>(StringComparer.Ordinal);
        var Found=false;
        foreach(var Object in Layers.Reverse()){
            if(!Has(Object,Name)){ continue; }
            Found=true;
            Apply(Values,Object!,Item=>Item==Name);
        }
        if(!Found){ return null; }
        if(Values.GetValueOrDefault(Name) is { Length:>0 } Single){ return Single; }
        return "("+string.Join(',',Rows(Values,Name))+")";
    }
}
