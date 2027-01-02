using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Compiler;

/// <summary>最後に全体を書き出した版との違い。その版を読み込んだ直後、何も動かす前に当てる。</summary>
public sealed record GameDelta(byte[] Metadata,byte[] Code,byte[] Symbols);

/// <summary>最後に全体を書き出した版。メソッドの中身だけが変わったときは、これとの違いだけを書き出す。</summary>
internal sealed class GameBase(CSharpCompilation Compilation,byte[] Assembly,byte[] Symbols):IDisposable{
    // 調べた型などの記憶は持たず、構文だけを残す。
    private readonly CSharpCompilation Compilation=Compilation.Clone();
    private ModuleMetadata? Module;
    private EmitBaseline? Start;
    private MetadataReader? Whole;
    internal byte[] Assembly{get;}=Assembly;
    internal byte[] Symbols{get;}=Symbols;

    /// <summary>違いの書き出しに使う表を、先に作る。</summary>
    internal void Ready()=>this.Start??=this.Open();
    /// <returns>違い。中身だけの違いで表せないか、作れなければ null。そのときは全体を作る。C# に誤りがあれば、違いは空で、結果に誤りが入る。</returns>
    internal (GameDelta? Delta,EmitDifferenceResult Result)? Difference(CSharpCompilation Now,Func<SyntaxTree,bool> Written,CancellationToken Token){
        try{return this.Emit(Now,Written,Token);}
        catch(Exception Error)when(Error is not (OperationCanceledException or OutOfMemoryException)){
            // 書き出せない違いの一部は、結果ではなく例外で届く。利用者の C# の誤りではない。
            Console.Error.WriteLine(T("違いだけの版を作れないので、全体を作る。 ","Cannot build a delta version, so building everything. ","No se puede crear una versión de solo diferencias; se compila todo. ","无法生成仅差异版本，改为生成完整版本。 ","차이만 담은 버전을 만들 수 없어 전체를 만듭니다. ")+Error);
            return null;
        }
    }
    private (GameDelta? Delta,EmitDifferenceResult Result)? Emit(CSharpCompilation Now,Func<SyntaxTree,bool> Written,CancellationToken Token){
        if(MethodEdits.Find(this.Compilation,Now,Written,Token) is not {} Edits){return null;}
        this.Ready();
        using var Metadata=new MemoryStream();
        using var Code=new MemoryStream();
        using var Lines=new MemoryStream();
        var Result=Now.EmitDifference(this.Start!,Edits,static _=>false,Metadata,Code,Lines,Token);
        // 変わったのは中身だけなので、誤りも変わった中身にしかない。全体を作っても同じ誤りになる。
        if(!Result.Success&&IsMistake(Now,Written,Result,Token)){return (null,Result);}
        if(!Result.Success||this.AddsStorage(Metadata.ToArray())){return null;}
        return (new(Metadata.ToArray(),Code.ToArray(),Lines.ToArray()),Result);
    }
    /// <summary>書き出せない理由が、どれも利用者の C# の誤りか。違いの書き出しだけの都合なら、全体は作れる。</summary>
    private static bool IsMistake(CSharpCompilation Now,Func<SyntaxTree,bool> Written,EmitDifferenceResult Result,CancellationToken Token){
        var Errors=Result.Diagnostics.Where(static Item=>Item.Severity==DiagnosticSeverity.Error).ToArray();
        return Errors.Length>0&&Errors.All(Item=>Item.Location.SourceTree is {} Tree&&Written(Tree)&&
            Now.GetSemanticModel(Tree).GetDiagnostics(Item.Location.SourceSpan,Token).Any(Found=>Found.Id==Item.Id&&Found.Location==Item.Location));
    }
    /// <summary>
    /// 前からある型に、値の置き場が増えたか。型の引数や <c>field</c> を中身から使い始めると増える。
    /// 値を入れるコンストラクターなどは作り直されないので、そのままでは初めの値が入らない。
    /// </summary>
    private bool AddsStorage(byte[] Metadata){
        using var Made=MetadataReaderProvider.FromMetadataImage(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(Metadata));
        var Before=this.Whole!;
        var Types=Before.GetTableRowCount(TableIndex.TypeDef);
        foreach(var Entry in Made.GetMetadataReader().GetEditAndContinueLogEntries()){
            if(Entry.Operation!=EditAndContinueOperation.AddField||Entry.Handle.Kind!=HandleKind.TypeDefinition){continue;}
            var Row=MetadataTokens.GetRowNumber(Entry.Handle);
            // ラムダや待つ処理のためにコンパイラーが作った型は、使う所が自分で値を入れる。
            if(Row<=Types&&!Before.GetString(Before.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(Row)).Name).StartsWith('<')){return true;}
        }
        return false;
    }
    private EmitBaseline Open(){
        this.Module=ModuleMetadata.CreateFromImage(this.Assembly);
        var Image=new PEReader(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(this.Assembly));
        var Reader=this.Whole=Image.GetMetadataReader();
        return EmitBaseline.CreateInitialBaseline(this.Compilation,this.Module,
            // 動いている途中のメソッドには当てないので、変数やラムダの前の置き場は引き継がない。
            static _=>default,
            Method=>{
                var Address=Reader.GetMethodDefinition(Method).RelativeVirtualAddress;
                return Address==0?default:Image.GetMethodBody(Address).LocalSignature;
            },hasPortableDebugInformation:true);
    }
    public void Dispose()=>this.Module?.Dispose();
}
