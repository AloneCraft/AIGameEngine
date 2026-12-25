using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>UE の型・名前・値を、C# と場面の書き方に直す。</summary>
internal sealed partial class Names(Library Library){
    /// <summary>自作の構造体。UE の場所から、C# の名前と項目へ。</summary>
    internal Dictionary<string,(string Name,List<(string Name,GraphType Type,string Default)> Members)> Structs { get; }=new(StringComparer.Ordinal);
    internal const string Unknown="未対応の値";
    /// <summary>エンジンの数。UE の実数は、すべてこの固定小数点で持つ。</summary>
    internal const string Real="LogicalScalar";
    /// <summary>値の中で指している素材の場所。取り込みの道具が、あとで素材ごと取り込む。</summary>
    internal HashSet<string> Assets { get; }=new(StringComparer.Ordinal);
    [GeneratedRegex("_\\d+_[0-9A-F]{32}$")]private static partial Regex Suffix();
    /// <summary>自作の構造体の項目には、UE が番号と鍵を付けている。</summary>
    internal static string Plain(string Name)=>Suffix().Replace(Name,"");
    internal static string Identifier(string Name){
        var Text=Source.Identifier(Plain(Name));
        if(SyntaxFacts.GetKeywordKind(Text)!=SyntaxKind.None||SyntaxFacts.GetContextualKeywordKind(Text)!=SyntaxKind.None){ return "@"+Text; }
        return Text;
    }
    internal string Type(GraphType Type){
        var Inside=this.Single(Type);
        switch(Type.Container){
            case "Array":
            case "Set":return "List<"+Inside+">";
            case "Map":return "Dictionary<"+Inside+","+this.Single(Type.Value??new("wildcard"))+">";
            default:return Inside;
        }
    }
    private string Single(GraphType Type){
        switch(Type.Category.ToLowerInvariant()){
            case "bool":return "bool";
            case "int":return "int";
            case "int64":return "long";
            case "real":
            case "float":
            case "double":return Real;
            case "byte":
            case "enum":
                if(Type.Object.Length>0){ return "string"; }
                return "int";
            case "name":
            case "string":
            case "text":return "string";
            case "object":
            case "class":
            case "interface":
            case "softobject":
            case "softclass":return "物";
            case "delegate":return "通知先";
            case "mcdelegate":return "List<通知先>";
            case "struct":
                if(this.Structs.TryGetValue(Source.Package(Type.Object),out var Own)){ return Own.Name; }
                if(OnlyName(Type)){ return "string"; }
                if(Library.Structs.ContainsKey(Type.ObjectName)){ return Type.ObjectName; }
                return Unknown;
            default:return Unknown;
        }
    }
    /// <summary>中身が名前 1 つだけの構造体。文字として扱う。</summary>
    private static bool OnlyName(GraphType Type)=>Type.Category.Equals("struct",StringComparison.OrdinalIgnoreCase)&&Type.ObjectName is "Key" or "LiveLinkSubjectName";
    /// <summary>名前 1 つだけの構造体の値。「名前」か「(KeyName="名前")」と書かれる。</summary>
    private static string Inside(string Text){
        if(Text.StartsWith('(')){ Text=UnrealText.Unquote(UnrealText.Struct(Text).Values.FirstOrDefault("")); }
        if(Text=="None"){ return ""; }
        return Text;
    }
    internal static string Quote(string Text)=>SymbolDisplay.FormatLiteral(Text,true);
    /// <summary>実数の値。2 進の小数で書き切れない値（0.1 など）は、分数で書く。</summary>
    internal static string Number(double Value){
        if(double.IsNaN(Value)||double.IsInfinity(Value)){ Value=0; }
        var Text=Value.ToString("0.###############",CultureInfo.InvariantCulture);
        var Dot=Text.IndexOf('.');
        if(Dot<0){
            if(Math.Abs(Value)<=int.MaxValue){ return "数学.数("+Text+")"; }
            return "数学.数("+Text+"f)";
        }
        if((float)Value==Value){ return "数学.数("+Text+"f)"; }
        var Digits=Text.Remove(Dot,1);
        if(Digits.Length>18){ return "数学.数("+((float)Value).ToString("R",CultureInfo.InvariantCulture)+"f)"; }
        return "数学.数("+long.Parse(Digits,CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)+",1"+new string('0',Text.Length-Dot-1)+")";
    }
    internal static string Enum(string Text){
        var Colon=Text.LastIndexOf(':');
        if(Colon>=0){ Text=Text[(Colon+1)..]; }
        if(Text.Length==0){ return "None"; }
        return Text;
    }
    /// <summary>値の文字を C# の式にする。</summary>
    internal string Literal(GraphType Type,string Text,string Object=""){
        if(Type.Container!="None"){
            var Items=UnrealText.Struct(Text).Values;
            if(Type.Container=="Map"){ return "new "+this.Type(Type)+"()"; }
            return "new "+this.Type(Type)+"{"+string.Join(",",Items.Select(Item=>this.Literal(Type.Element,Item)))+"}";
        }
        var Kind=this.Single(Type);
        switch(Kind){
            case "bool":
                if(UnrealText.Bool(Text,false)){ return "true"; }
                return "false";
            case "int":
            case "long":return ((long)UnrealText.Number(Text,0)).ToString(CultureInfo.InvariantCulture);
            case Real:return Number(UnrealText.Number(Text,0));
            case "string":
                if(Type.Object.Length>0&&Type.Category.ToLowerInvariant() is "byte" or "enum"){ return Quote(Enum(Text)); }
                if(Type.Category=="name"&&Text is "None"){ return "\"\""; }
                if(OnlyName(Type)){ return Quote(Inside(Text)); }
                return Quote(Graph.LocalizedText(Text));
            case "物":
                if(Object.Length==0){ Object=UnrealText.Reference(Text)??""; }
                if(Object.Length==0){ return "default"; }
                this.Assets.Add(Source.Package(Object));
                return "物.素材("+Quote(Object)+")";
            case "通知先":
            case Unknown:return "default("+Kind+")";
            case "List<通知先>":return "new List<通知先>()";
            default:{
                var Members=this.Members(Type);
                var Values=Fields(Kind,Text);
                var Written=new List<string>();
                foreach(var (Name,Value) in Values){
                    if(Members.Find(Item=>Identifier(Item.Name)==Identifier(Name)) is { Name.Length:>0 } Member){ Written.Add(Identifier(Name)+"="+this.Literal(Member.Type,Value)); }
                }
                if(Written.Count==0){ return "new "+Kind+"()"; }
                return "new "+Kind+"{"+string.Join(",",Written)+"}";
            }
        }
    }
    /// <summary>線の既定値は、位置と回転だけ「1,2,3」の形で書かれる。</summary>
    private static Dictionary<string,string> Fields(string Kind,string Text){
        if(Kind=="Transform"){ return Placement(Text); }
        if(Text.StartsWith('(')){ return UnrealText.Struct(Text); }
        var Values=Text.Split(',');
        if(Values.Length!=3||Kind is not("Vector" or "Rotator")){ return []; }
        if(Kind=="Rotator"){ return new(){ ["Pitch"]=Values[0],["Yaw"]=Values[1],["Roll"]=Values[2] }; }
        return new(){ ["X"]=Values[0],["Y"]=Values[1],["Z"]=Values[2] };
    }
    /// <summary>置き方は、値の欄では「位置|回転|大きさ」、書き出しでは (Rotation=四元数,Translation=…,Scale3D=…) の形で書かれる。</summary>
    private static Dictionary<string,string> Placement(string Text){
        var Result=new Dictionary<string,string>(StringComparer.Ordinal);
        if(!Text.StartsWith('(')){
            var Parts=Text.Split('|');
            if(Parts.Length==3){ (Result["Location"],Result["Rotation"],Result["Scale"])=(Parts[0],Parts[1],Parts[2]); }
            return Result;
        }
        var Values=UnrealText.Struct(Text);
        if(Values.TryGetValue("Translation",out var Location)){ Result["Location"]=Location; }
        if(Values.TryGetValue("Scale3D",out var Scale)){ Result["Scale"]=Scale; }
        if(Values.TryGetValue("Rotation",out var Rotation)){
            var Quaternion=UnrealText.Struct(Rotation);
            double Part(string Name,double Fallback)=>UnrealText.Number(Quaternion.GetValueOrDefault(Name),Fallback);
            var (Pitch,Yaw,Roll)=Degrees(Part("X",0),Part("Y",0),Part("Z",0),Part("W",1));
            Result["Rotation"]=string.Create(CultureInfo.InvariantCulture,$"(Pitch={Pitch:0.######},Yaw={Yaw:0.######},Roll={Roll:0.######})");
        }
        return Result;
    }
    /// <summary>UE の四元数を、上下・左右・ひねりの角度にする。</summary>
    internal static (double Pitch,double Yaw,double Roll) Degrees(double X,double Y,double Z,double W){
        const double Turn=180/Math.PI;
        var Test=Z*X-W*Y;
        var Yaw=Math.Atan2(2*(W*Z+X*Y),1-2*(Y*Y+Z*Z))*Turn;
        if(Test<-0.4999995){ return (-90,Yaw,-Yaw-2*Math.Atan2(X,W)*Turn); }
        if(Test>0.4999995){ return (90,Yaw,Yaw-2*Math.Atan2(X,W)*Turn); }
        return (Math.Asin(Math.Clamp(2*Test,-1,1))*Turn,Yaw,Math.Atan2(-2*(W*X+Y*Z),1-2*(X*X+Y*Y))*Turn);
    }
    /// <summary>構造体の項目。用意した構造体は、C# の型から UE の型へ戻す。</summary>
    internal List<(string Name,GraphType Type,string Default)> Members(GraphType Type){
        if(this.Structs.TryGetValue(Source.Package(Type.Object),out var Own)){ return Own.Members; }
        if(!Library.Structs.TryGetValue(Type.ObjectName,out var Members)){ return []; }
        return [.. Members.Select(static Item=>(Item.Key,Back(Item.Value),""))];
    }
    internal static GraphType Back(string Type){
        if(Type.StartsWith("List<",StringComparison.Ordinal)){ return Back(Type[5..^1]) with { Container="Array" }; }
        if(Type.StartsWith("Dictionary<string,",StringComparison.Ordinal)){ return new("string",Container:"Map",Value:Back(Type[18..^1])); }
        return Type switch{
            "bool"=>new("bool"),"int"=>new("int"),"long"=>new("int64"),Real=>new("real"),"string"=>new("string"),"物"=>new("object"),"通知先"=>new("delegate"),
            _=>new("struct","/Script/."+Type),
        };
    }
    /// <summary>値の文字を、場面の JSON の値にする。既定と同じで書かなくてよいなら null。</summary>
    internal JsonNode? Json(GraphType Type,string Text){
        if(Type.Container=="Map"){ return null; }
        if(Type.Container!="None"){
            var Items=new JsonArray();
            foreach(var Item in UnrealText.Struct(Text).Values){ Items.Add(this.Json(Type.Element,Item)??this.Empty(Type.Element)); }
            if(Items.Count==0){ return null; }
            return Items;
        }
        var Kind=this.Single(Type);
        switch(Kind){
            case "bool":return UnrealText.Bool(Text,false);
            case "int":
            case "long":return (long)UnrealText.Number(Text,0);
            case Real:return UnrealText.Number(Text,0);
            case "string":
                if(Type.Object.Length>0&&Type.Category.ToLowerInvariant() is "byte" or "enum"){ return Enum(Text); }
                if(Type.Category=="name"&&Text is "None"){ return ""; }
                if(OnlyName(Type)){ return Inside(Text); }
                return Graph.LocalizedText(Text);
            case "物":
                if(UnrealText.Reference(Text) is not { } Path){ return null; }
                if(!Path.Contains(":PersistentLevel.",StringComparison.Ordinal)){ this.Assets.Add(Source.Package(Path)); }
                return new JsonObject{ ["名"]=ObjectName(Path) };
            case "通知先":
            case "List<通知先>":
            case Unknown:return null;
            default:{
                var Members=this.Members(Type);
                var Result=new JsonObject();
                foreach(var (Name,Value) in Fields(Kind,Text)){
                    if(Members.Find(Item=>Identifier(Item.Name)==Identifier(Name)) is { Name.Length:>0 } Member&&this.Json(Member.Type,Value) is { } Written){ Result[Identifier(Name)]=Written; }
                }
                return Result;
            }
        }
    }
    private JsonNode Empty(GraphType Type){
        switch(this.Single(Type)){
            case "bool":return false;
            case "int":
            case "long":
            case Real:return 0;
            case "string":return "";
            default:return new JsonObject();
        }
    }
    /// <summary>素材は場所のまま、マップに置いた物は「物の名前」か「物の名前.部品の名前」にする。</summary>
    internal static string ObjectName(string Path){
        var Level=Path.LastIndexOf(":PersistentLevel.",StringComparison.Ordinal);
        if(Level<0){ return Path; }
        return Path[(Level+17)..];
    }
}
