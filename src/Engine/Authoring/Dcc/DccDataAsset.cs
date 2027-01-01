using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ゲームのデータの中の数 1 つ。</summary>
/// <param name="Path">値の場所（例: <c>Waves.0.Hp</c>）。</param>
/// <param name="IsWhole">整数だけを書ける所か。</param>
public sealed record DccDataNumber(string Path,decimal Value,bool IsWhole){
    internal int Offset{get;init;}
    internal int Length{get;init;}
}

/// <summary>
/// ゲームのデータ（<c>.cgeasset</c>）の数を読み書きする。書く時は、その数字の所だけを替えるので、並び順、字下げ、注釈は残る。
/// </summary>
public sealed class DccDataAsset{
    public const string Extension=".cgeasset";
    private static readonly string[] WholeTypes=["int","uint","long","ulong","short","ushort","byte","sbyte","Int32","UInt32","Int64","UInt64","Int16","UInt16","Byte","SByte"];
    private static readonly UTF8Encoding Utf8=new(false);
    private readonly byte[] Bytes;

    public string RelativePath{get;}
    public string Type{get;}
    public IReadOnlyList<DccDataNumber> Numbers{get;}

    private DccDataAsset(string RelativePath,byte[] Bytes,string Type,IReadOnlyList<DccDataNumber> Numbers){
        (this.RelativePath,this.Bytes,this.Type,this.Numbers)=(RelativePath,Bytes,Type,Numbers);
    }

    public static IReadOnlyList<string> List(string GameDirectory)=>DccAiCommandService.AssetsOf(GameDirectory,Extension);

    public static DccDataAsset Load(string GameDirectory,string RelativePath){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(RelativePath);
        var Full=System.IO.Path.Combine(GameDirectory,RelativePath);
        if(!File.Exists(Full)){throw new FileNotFoundException($"ゲームのデータ「{RelativePath}」がありません。",Full);}
        var Bytes=File.ReadAllBytes(Full);
        try{
            var (Type,Numbers)=Read(Bytes);
            var Whole=WholeMembers(GameDirectory,Type);
            return new(RelativePath,Bytes,Type,[..Numbers.Select(Number=>Whole.TryGetValue(Number.Path,out var IsWhole)?Number with{IsWhole=IsWhole}:Number)]);
        }catch(JsonException Error){
            throw new InvalidDataException($"「{RelativePath}」の書き方に誤りがあります。{Error.Message}",Error);
        }
    }

    private static (string Type,List<DccDataNumber> Numbers) Read(byte[] Bytes){
        var Start=Bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble)?3:0;
        var Reader=new Utf8JsonReader(Bytes.AsSpan(Start),new JsonReaderOptions{CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true});
        var Numbers=new List<DccDataNumber>();
        var Type="";
        // 一覧の中では番号、組の中では名前を、場所の名前に使う
        var Levels=new Stack<(bool IsList,string Path,int Next)>();
        var Name="";
        string Enter(){
            if(Levels.Count==0){return "";}
            var Level=Levels.Pop();
            var Own=Name;
            if(Level.IsList){Own=Level.Next.ToString(CultureInfo.InvariantCulture);}
            Levels.Push(Level with{Next=Level.Next+1});
            return Level.Path.Length==0?Own:Level.Path+"."+Own;
        }
        while(Reader.Read()){
            switch(Reader.TokenType){
                case JsonTokenType.PropertyName:
                    Name=Reader.GetString()!;
                    break;
                case JsonTokenType.StartObject:
                    Levels.Push((false,Enter(),0));
                    break;
                case JsonTokenType.StartArray:
                    Levels.Push((true,Enter(),0));
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    Levels.Pop();
                    break;
                default:
                    var Path=Enter();
                    if(Path=="type"&&Reader.TokenType==JsonTokenType.String){Type=Reader.GetString()!;}
                    if(Reader.TokenType==JsonTokenType.Number&&Path.StartsWith("members.",StringComparison.Ordinal)&&Reader.TryGetDecimal(out var Value)){
                        var Text=Encoding.UTF8.GetString(Reader.ValueSpan);
                        Numbers.Add(new(Path["members.".Length..],Value,Text.AsSpan().IndexOfAny('.','e','E')<0){Offset=Start+(int)Reader.TokenStartIndex,Length=Text.Length});
                    }
                    break;
            }
        }
        if(Type.Length==0){throw new InvalidDataException("型の名前（type）がないので、ゲームのデータではありません。");}
        return (Type,Numbers);
    }

    /// <summary>C# の型を見て、一番上の値が整数かを調べる。見つからない値は返さない。</summary>
    private static Dictionary<string,bool> WholeMembers(string GameDirectory,string Type){
        var Name=Type[(Type.LastIndexOfAny(['.','+'])+1)..];
        var Result=new Dictionary<string,bool>(StringComparer.Ordinal);
        void Add(string Member,TypeSyntax Written)=>Result[Member]=WholeTypes.Contains(Written.ToString().TrimEnd('?').Split('.')[^1],StringComparer.Ordinal);
        foreach(var Source in Directory.EnumerateFiles(GameDirectory,"*.cs",SearchOption.AllDirectories)){
            var Parts=System.IO.Path.GetRelativePath(GameDirectory,Source).Split(System.IO.Path.DirectorySeparatorChar);
            if(Parts[0].StartsWith('.')||Parts.Any(static Part=>Part is "bin" or "obj")){continue;}
            var Text=File.ReadAllText(Source);
            if(!Text.Contains(Name,StringComparison.Ordinal)){continue;}
            foreach(var Found in CSharpSyntaxTree.ParseText(Text).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().Where(Node=>Node.Identifier.Text==Name)){
                foreach(var Member in Found.Members){
                    if(Member is PropertyDeclarationSyntax Property){Add(Property.Identifier.Text,Property.Type);}
                    if(Member is not FieldDeclarationSyntax Field){continue;}
                    foreach(var Variable in Field.Declaration.Variables){Add(Variable.Identifier.Text,Field.Declaration.Type);}
                }
            }
        }
        return Result;
    }

    /// <summary>この値を書ける形にする。整数だけの所では、いちばん近い整数にする。</summary>
    public decimal Fit(string Path,float Value){
        var Number=this.Number(Path);
        if(!float.IsFinite(Value)||MathF.Abs(Value)>1e15f){throw new InvalidOperationException($"「{Path}」に書けない数です。");}
        if(Number.IsWhole){return Math.Round((decimal)Value,MidpointRounding.AwayFromZero);}
        return Math.Round((decimal)Value,4);
    }

    public DccDataNumber Number(string Path)=>this.Numbers.FirstOrDefault(Number=>Number.Path==Path)
        ??throw new InvalidOperationException($"「{this.RelativePath}」に、数の値「{Path}」がありません。");

    /// <summary>読んだ後に、ほかで書き換えられていれば断る。</summary>
    public void RequireUnchanged(string GameDirectory){
        var Full=System.IO.Path.Combine(GameDirectory,this.RelativePath);
        if(!File.Exists(Full)||!File.ReadAllBytes(Full).AsSpan().SequenceEqual(this.Bytes)){
            throw new InvalidOperationException($"「{this.RelativePath}」は、読んだ後に書き換えられています。読み直してから、もう一度書き戻してください。");
        }
    }

    /// <returns>書いた後の中身。</returns>
    public DccDataAsset Save(string GameDirectory,IReadOnlyDictionary<string,decimal> Changes){
        ArgumentNullException.ThrowIfNull(Changes);
        this.RequireUnchanged(GameDirectory);
        var Places=Changes.Select(Change=>(Number:this.Number(Change.Key),Change.Value)).OrderBy(static Change=>Change.Number.Offset).ToArray();
        using var Result=new MemoryStream();
        var Position=0;
        foreach(var (Number,Value) in Places){
            if(Number.IsWhole&&Value!=decimal.Truncate(Value)){throw new InvalidOperationException($"「{Number.Path}」は整数だけを書ける所です。");}
            if(Value==Number.Value){continue;}
            Result.Write(this.Bytes.AsSpan(Position..Number.Offset));
            Result.Write(Utf8.GetBytes(Value.ToString("0.############################",CultureInfo.InvariantCulture)));
            Position=Number.Offset+Number.Length;
        }
        Result.Write(this.Bytes.AsSpan(Position));
        File.WriteAllBytes(System.IO.Path.Combine(GameDirectory,this.RelativePath),Result.ToArray());
        return Load(GameDirectory,this.RelativePath);
    }
}
