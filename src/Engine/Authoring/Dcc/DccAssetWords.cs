using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>1 つのファイルから読み取った、素材を指していそうな言葉。どの素材を指すかは <see cref="DccAssetDependencyAnalyzer"/> が決める。</summary>
internal sealed partial class DccAssetWords{
    /// <summary>組み立てて決まる名前の、中身が分からない所。</summary>
    internal const char Hole='\u0001';
    private static readonly JsonSerializerOptions Readable=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    /// <summary>文字列の中身。組み立てる文字列は、分からない所を <see cref="Hole"/> にする。</summary>
    internal List<string> Words{get;}=[];
    /// <summary>引用符のない行。注釈や説明のこともあるので、素材がなくても参照切れとは言わない。</summary>
    internal List<string> Loose{get;}=[];
    /// <summary><c>Assets.絵.村</c> のような、型付きの素材一覧の使い方。</summary>
    internal List<string[]> Members{get;}=[];
    /// <summary>名前がどこかに出ているか確かめるための、元の文字。</summary>
    internal string Raw{get;private init;}="";
    /// <summary>フォルダーの中身を並べる処理があるか。</summary>
    internal bool ListsFolders{get;private set;}
    /// <summary>「Assets」の場所だけを取り出しているか。続きは、ほかの所で決まる。</summary>
    internal bool TakesRoot{get;private set;}
    /// <summary>編集用の元データか。</summary>
    internal bool IsEditing{get;private init;}

    internal static DccAssetWords ReadCode(string Code){
        var Result=new DccAssetWords{Raw=Code};
        var Root=CSharpSyntaxTree.ParseText(Code).GetRoot();
        var Used=new HashSet<SyntaxNode>();
        foreach(var Node in Root.DescendantNodes()){
            switch(Node){
                case InvocationExpressionSyntax Call when CalledName(Call) is "Combine" or "Join":
                    Result.ReadCombine(Call,Used);
                    break;
                case InvocationExpressionSyntax Call when CalledName(Call) is "EnumerateFiles" or "GetFiles" or "EnumerateFileSystemEntries" or "GetFileSystemEntries" or "EnumerateFileSystemInfos" or "GetFileSystemInfos":
                    Result.ListsFolders=true;
                    break;
                case BinaryExpressionSyntax Add when Add.IsKind(SyntaxKind.AddExpression)&&!Add.Parent.IsKind(SyntaxKind.AddExpression)&&!Used.Contains(Add):
                    if(!Add.DescendantNodes().Any(IsText)){break;}
                    Result.Words.Add(TextOf(Add));
                    Used.UnionWith(Add.DescendantNodes().Where(IsText));
                    break;
                case InterpolatedStringExpressionSyntax or LiteralExpressionSyntax when IsText(Node)&&!Used.Contains(Node):
                    Result.Words.Add(TextOf((ExpressionSyntax)Node));
                    break;
                case MemberAccessExpressionSyntax or QualifiedNameSyntax when Node.Parent is not(MemberAccessExpressionSyntax or QualifiedNameSyntax):
                    Result.ReadMember(Node);
                    break;
                case UsingDirectiveSyntax or TypeOfExpressionSyntax when Node.ChildNodes().OfType<IdentifierNameSyntax>().Any(static Name=>Name.Identifier.ValueText=="Assets"):
                    Result.Members.Add(["Assets"]);
                    break;
                default:
                    break;
            }
        }
        foreach(var Word in Result.Words){
            if(Word.Trim('/','\\','.')=="Assets"){Result.TakesRoot=true;}
        }
        return Result;
    }

    /// <summary>引用符の中の文字を読む。JSON、地図、画面、計算のファイル、作業用のスクリプトに使う。</summary>
    internal static DccAssetWords ReadText(string Text){
        var Result=new DccAssetWords{Raw=Text};
        foreach(Match Found in Quoted().Matches(Text)){Result.Words.Add(Unescape(Found.Groups[1].Success?Found.Groups[1].Value:Found.Groups[2].Value));}
        // 引用符のない書き方（表、設定のファイル）は、行ごとに読む。
        foreach(var Line in Text.Split('\n')){
            if(Line.Contains("Assets",StringComparison.OrdinalIgnoreCase)&&!Line.Contains('"')&&!Line.Contains('\'')){Result.Loose.Add(Line.Trim());}
        }
        return Result;
    }

    /// <summary>編集用の元データを読む。道具が書き出した物の一覧は、使っていることにしない。</summary>
    internal static DccAssetWords ReadEditing(string Text){
        var Result=new DccAssetWords{IsEditing=true};
        try{
            if(JsonNode.Parse(Text) is JsonObject Data){
                Data.Remove("written");
                Text=Data.ToJsonString(Readable);
            }
        }catch(JsonException){
            // 壊れていても、書いてある名前は読む
        }
        foreach(Match Found in Quoted().Matches(Text)){Result.Words.Add(Unescape(Found.Groups[1].Value));}
        return Result;
    }

    /// <summary>人が読まない形式の中にある名前を読む。GLB は、外の絵を指す所だけを読む。</summary>
    internal static DccAssetWords ReadBinary(byte[] Bytes,bool IsGlb){
        if(IsGlb&&Bytes.Length>20&&BinaryPrimitives.ReadUInt32LittleEndian(Bytes)==0x46546C67){
            var Length=(int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(12)),(uint)(Bytes.Length-20));
            var Result=new DccAssetWords();
            foreach(Match Found in Uri().Matches(Encoding.UTF8.GetString(Bytes,20,Length))){Result.Words.Add(System.Uri.UnescapeDataString(Unescape(Found.Groups[1].Value)));}
            return Result;
        }
        return new DccAssetWords{Raw=Encoding.UTF8.GetString(Bytes)};
    }

    private static string CalledName(InvocationExpressionSyntax Call)=>Call.Expression switch{
        MemberAccessExpressionSyntax Member=>Member.Name.Identifier.ValueText,
        IdentifierNameSyntax Name=>Name.Identifier.ValueText,
        _=>"",
    };

    private static bool IsText(SyntaxNode Node)=>Node is InterpolatedStringExpressionSyntax||Node is LiteralExpressionSyntax Literal&&Literal.Token.Value is string;

    private static string TextOf(ExpressionSyntax Value){
        switch(Value){
            case LiteralExpressionSyntax Literal:
                return Literal.Token.Value is string Text?Text:Literal.Token.ValueText;
            case ParenthesizedExpressionSyntax Inner:
                return TextOf(Inner.Expression);
            case BinaryExpressionSyntax Add when Add.IsKind(SyntaxKind.AddExpression):
                return TextOf(Add.Left)+TextOf(Add.Right);
            case InterpolatedStringExpressionSyntax Joined:
                var Result=new StringBuilder();
                foreach(var Part in Joined.Contents){
                    if(Part is InterpolatedStringTextSyntax Plain){Result.Append(Plain.TextToken.ValueText);}
                    else{Result.Append(Hole);}
                }
                return Result.ToString();
            default:
                return Hole.ToString();
        }
    }

    /// <summary><c>Path.Combine(場所,"Assets","地図","村.cgemap")</c> を 1 つの名前にする。</summary>
    private void ReadCombine(InvocationExpressionSyntax Call,HashSet<SyntaxNode> Used){
        var Arguments=Call.ArgumentList.Arguments.Select(static Argument=>Argument.Expression).ToArray();
        var Parts=Array.ConvertAll(Arguments,TextOf);
        var Start=Array.FindIndex(Parts,static Part=>Part.Replace('\\','/').TrimStart('/') is {} Text&&(Text=="Assets"||Text.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)));
        if(Start<0){return;}
        this.Words.Add(string.Join('/',Parts.Skip(Start).Select(static Part=>Part.Trim('/','\\'))));
        foreach(var Argument in Arguments){
            Used.Add(Argument);
            Used.UnionWith(Argument.DescendantNodes().Where(IsText));
        }
    }

    private void ReadMember(SyntaxNode Node){
        var Names=new List<string>();
        var Current=Node;
        while(true){
            if(Current is MemberAccessExpressionSyntax Access){
                Names.Add(Access.Name.Identifier.ValueText);
                Current=Access.Expression;
            }else if(Current is QualifiedNameSyntax Qualified){
                Names.Add(Qualified.Right.Identifier.ValueText);
                Current=Qualified.Left;
            }else if(Current is AliasQualifiedNameSyntax Alias){
                Names.Add(Alias.Name.Identifier.ValueText);
                break;
            }else if(Current is IdentifierNameSyntax Name){
                Names.Add(Name.Identifier.ValueText);
                break;
            }else{
                return;
            }
        }
        Names.Reverse();
        if(Names[0]=="Assets"){this.Members.Add([..Names]);}
    }

    private static string Unescape(string Text){
        if(!Text.Contains('\\')){return Text;}
        try{
            return JsonSerializer.Deserialize<string>('"'+Text+'"')??Text;
        }catch(JsonException){
            return Text;
        }
    }

    [GeneratedRegex("\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"|'([^'\\r\\n]*)'")]
    private static partial Regex Quoted();

    [GeneratedRegex("\"uri\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex Uri();
}
