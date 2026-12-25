using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>UE の関数と同じ名前の C# のメソッド 1 つ。</summary>
internal sealed record LibraryMethod(string Class,string Name,IReadOnlyList<LibraryParameter> Parameters,string Returns,IReadOnlyList<string> Parts){
    /// <summary>時間がたってから続きを動かす関数。続きの名前を渡す。</summary>
    internal bool Latent=>this.Parameters.Any(static Item=>Item.Name=="続き");
}
internal sealed record LibraryParameter(string Name,string Type,bool Optional);
/// <summary>ゲームが用意した「UE と同じ名前の関数」の一覧。ソースを読むだけなので、組み立てなくても使える。</summary>
internal sealed partial class Library{
    [GeneratedRegex(@"(?<=\s)(\w+):(\w+)(?=\s)")]private static partial Regex Family();
    /// <summary>UE に始めからあるクラスの親。</summary>
    private readonly Dictionary<string,string> Parents=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Class,string Name),LibraryMethod> Methods=[];
    private readonly Dictionary<string,LibraryMethod> ByName=new(StringComparer.Ordinal);
    /// <summary>元になる動きのクラスが持つ、上書きできる出来事。</summary>
    internal Dictionary<string,LibraryMethod> Events { get; }=new(StringComparer.Ordinal);
    /// <summary>用意してある構造体と、その項目の名前と型。</summary>
    internal Dictionary<string,Dictionary<string,string>> Structs { get; }=new(StringComparer.Ordinal);
    internal const string EventClass="物の動き";
    internal static Library Read(string Folder){
        var Result=new Library();
        if(!Directory.Exists(Folder)){ return Result; }
        foreach(var File_ in Directory.EnumerateFiles(Folder,"*.cs",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            var Text=File.ReadAllText(File_);
            if(Path.GetFileName(File_)=="クラスの系図.cs"){
                foreach(Match Match in Family().Matches(Text)){ Result.Parents.TryAdd(Match.Groups[1].Value,Match.Groups[2].Value); }
            }
            var Root=CSharpSyntaxTree.ParseText(Text).GetRoot();
            foreach(var Type in Root.DescendantNodes().OfType<TypeDeclarationSyntax>()){
                var Name=Type.Identifier.ValueText;
                if(Type is StructDeclarationSyntax or RecordDeclarationSyntax{ ClassOrStructKeyword.RawKind:(int)SyntaxKind.StructKeyword }){ Result.AddStruct(Name,Type); }
                foreach(var Method in Type.Members.OfType<MethodDeclarationSyntax>()){
                    var Entry=Describe(Name,Method);
                    if(Name==EventClass&&Method.Modifiers.Any(SyntaxKind.VirtualKeyword)){
                        Result.Events.TryAdd(Entry.Name,Entry);
                    } else if(Type.Modifiers.Any(SyntaxKind.StaticKeyword)&&Method.Modifiers.Any(SyntaxKind.InternalKeyword)){
                        Result.Methods.TryAdd((Name,Entry.Name),Entry);
                        // 操る図の節は、Blueprint から名前だけで呼ばれる関数ではない。
                        if(Name!=ControlRigs.Works){ Result.ByName.TryAdd(Entry.Name,Entry); }
                    }
                }
            }
        }
        return Result;
    }
    internal LibraryMethod? Exact(string Class,string Name)=>this.Methods.GetValueOrDefault((Class,Name));
    private void AddStruct(string Name,TypeDeclarationSyntax Type){
        var Members=new Dictionary<string,string>(StringComparer.Ordinal);
        if(Type is RecordDeclarationSyntax{ ParameterList: { } Parameters }){
            foreach(var Item in Parameters.Parameters){ Members[Item.Identifier.ValueText]=Item.Type!.ToString(); }
        }
        foreach(var Field in Type.Members.OfType<FieldDeclarationSyntax>().Where(static Item=>!Item.Modifiers.Any(SyntaxKind.StaticKeyword))){
            foreach(var Variable in Field.Declaration.Variables){ Members[Variable.Identifier.ValueText]=Field.Declaration.Type.ToString(); }
        }
        this.Structs.TryAdd(Name,Members);
    }
    private static LibraryMethod Describe(string Class,MethodDeclarationSyntax Method){
        var Parts=new List<string>();
        if(Method.ReturnType is TupleTypeSyntax Tuple){ Parts.AddRange(Tuple.Elements.Select(static Item=>Item.Identifier.ValueText)); }
        return new(Class,Method.Identifier.ValueText,
            [.. Method.ParameterList.Parameters.Select(static Item=>new LibraryParameter(Item.Identifier.ValueText,Plain(Item.Type!.ToString()),Item.Default is not null))],
            Method.ReturnType.ToString(),Parts);
    }
    /// <summary>省ける実数の引数は「LogicalScalar?」と書く。渡す側は、ふつうの実数でよい。</summary>
    private static string Plain(string Type){
        if(Type.EndsWith('?')){ return Type[..^1]; }
        return Type;
    }
    private bool Inherits(string Class,string Parent){
        for(var Now=Class;Now is not null;Now=this.Parents.GetValueOrDefault(Now)){
            if(Now==Parent){ return true; }
        }
        return false;
    }
    /// <summary>
    /// クラスと名前で探し、無ければ、親か子のクラスの同じ名前の関数を使う。クラスが分からないときは名前だけで探す
    /// （Blueprint は、親の関数を自分の関数として書くことがあるため）。血のつながりの無いクラスの関数は、名前が同じでも使わない。
    /// </summary>
    internal LibraryMethod? Find(string Class,string Name){
        if(this.Methods.TryGetValue((Class,Name),out var Exact)){ return Exact; }
        for(var Parent=this.Parents.GetValueOrDefault(Class);Parent is not null;Parent=this.Parents.GetValueOrDefault(Parent)){
            if(this.Methods.TryGetValue((Parent,Name),out var Above)){ return Above; }
        }
        if(!this.ByName.TryGetValue(Name,out var Other)){ return null; }
        if(Class.Length==0||this.Inherits(Other.Class,Class)){ return Other; }
        return null;
    }
}
