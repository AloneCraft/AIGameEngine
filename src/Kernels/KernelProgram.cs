using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.Kernels;

/// <summary>書き出す言語。Windows は HLSL、ブラウザーは WGSL、Android は GLSL ES 3.1 を使う。</summary>
public enum KernelLanguage { Hlsl,Wgsl,Glsl }

/// <summary>答え合わせのために、最適化を止められるようにする。ふだんは既定のまま使う。</summary>
public sealed class KernelOptions {
    /// <summary>粒ごとに独立した段を、1 回の計算にまとめる。</summary>
    public bool MergeStages { get; set; }=true;
    /// <summary>どの段も読まない値を、置き場から外す。</summary>
    public bool RemoveUnused { get; set; }=true;
}

/// <summary>粒の値 1 つの場所。粒の番号 I の W 番目の語は <c>Data[(Offset+W)*Capacity+I]</c> にある。</summary>
public readonly struct KernelField(string Name,int Offset,int Words) {
    public string Name { get; }=Name;
    public int Offset { get; }=Offset;
    /// <summary>32 ビットの語の数。</summary>
    public int Words { get; }=Words;
}

/// <summary>段へ渡す、粒によらない値。<see cref="KernelProgram.HeaderWords"/> の後ろに、宣言した順で隙間なく並べる。</summary>
public readonly struct KernelInput(string TypeName,int Offset,int Words) {
    public string TypeName { get; }=TypeName;
    /// <summary>見出しも含めた、先頭からの語の数。</summary>
    public int Offset { get; }=Offset;
    public int Words { get; }=Words;
}

/// <summary>格子 1 つの場所。目の番号 I の W 番目の語は <c>Cells[Offset+I*Words+W]</c> にある。</summary>
public readonly struct KernelCells(string TypeName,int Count,int Offset,int Words) {
    public string TypeName { get; }=TypeName;
    public int Count { get; }=Count;
    public int Offset { get; }=Offset;
    public int Words { get; }=Words;
}

/// <summary>GPU の計算 1 回。中の段は、1 つの粒について書いた順に続けて動く。</summary>
public sealed class KernelPass {
    internal KernelPass(ImmutableArray<string>Stages,string?DrawnTypeName,int DrawnWords,ImmutableArray<string>Loads,ImmutableArray<string>Stores,ImmutableArray<string>CellReads,ImmutableArray<string>CellAdds){
        this.Stages=Stages;
        this.DrawnTypeName=DrawnTypeName;
        this.DrawnWords=DrawnWords;
        this.Loads=Loads;
        this.Stores=Stores;
        this.CellReads=CellReads;
        this.CellAdds=CellAdds;
    }
    public ImmutableArray<string>Stages { get; }
    /// <summary>描く物を返す段なら、その型。粒の番号 I の W 番目の語は <c>Drawn[I*DrawnWords+W]</c> にある。</summary>
    public string?DrawnTypeName { get; }
    public int DrawnWords { get; }
    /// <summary>置き場から読む、粒の値。</summary>
    public ImmutableArray<string>Loads { get; }
    /// <summary>置き場へ戻す、粒の値。</summary>
    public ImmutableArray<string>Stores { get; }
    public ImmutableArray<string>CellReads { get; }
    public ImmutableArray<string>CellAdds { get; }
}

/// <summary>
/// 翻訳した視覚効果 1 つ。どの言語でも置き場の番号は同じで、0 が <c>Params</c>（定数。<c>uint4</c> の列）、
/// 1 が <c>Data</c>（粒）、2 が <c>Cells</c>（格子）、3 が <c>Drawn</c>（描く物）である。
/// </summary>
public sealed class KernelProgram {
    /// <summary>1 組で計算する粒の数。</summary>
    public const int GroupSize=64;
    /// <summary><c>Params</c> の見出し。語 0 が計算する粒の数、語 1 が置き場の粒の数。</summary>
    public const int HeaderWords=4;
    private readonly Dictionary<KernelPass,KernelPassBody>Bodies=[];

    internal KernelProgram(KernelContext Context,StageReader Reader,INamedTypeSymbol Effect,KernelOptions Options){
        this.Name=Effect.ToDisplayString();
        this.Capacity=CapacityOf(Effect);
        this.Element=Reader.Element!;
        this.StructTypes=[..Context.StructTypes];
        this.InputTypes=[..Reader.Inputs];
        var Analyzer=new ElementAccess.Analyzer();
        var Access=Reader.Stages.ToDictionary(static Stage=>Stage,Stage=>{
            var Place=Stage.Roles.Select(static Item=>Item.Role).ToList().IndexOf(StageRole.Element);
            return Analyzer.Of(Stage.Function,Place);
        });
        var Read=new HashSet<KernelMember>(Access.Values.SelectMany(static Item=>Item.Reads));
        var Kept=this.Element.Members.Where(Member=>!Options.RemoveUnused||Read.Contains(Member)).ToArray();
        var Fields=ImmutableArray.CreateBuilder<KernelField>();
        foreach(var Member in Kept){
            Fields.Add(new(Member.SourceName,this.Stride,Member.Type.Words));
            this.Stride+=Member.Type.Words;
        }
        this.Fields=Fields.ToImmutable();
        this.DroppedFields=[..this.Element.Members.Except(Kept).Select(static Member=>Member.SourceName)];
        var Inputs=ImmutableArray.CreateBuilder<KernelInput>();
        var Words=HeaderWords;
        foreach(var Type in Reader.Inputs){
            Inputs.Add(new(Type.SourceName,Words,Type.Words));
            Words+=Type.Words;
        }
        this.Inputs=Inputs.ToImmutable();
        this.ParameterWords=(Words+3)/4*4;
        this.Cells=[..Context.Grids.Select(static Grid=>new KernelCells(Grid.Cell.SourceName,Grid.Count,Grid.Offset,Grid.Cell.Words))];
        this.CellWords=Context.Grids.Sum(static Grid=>Grid.Count*Grid.Cell.Words);
        var Passes=ImmutableArray.CreateBuilder<KernelPass>();
        foreach(var Stages in PassPlanner.Plan(Reader.Stages,Options.MergeStages)){
            var Written=new HashSet<KernelMember>(Stages.SelectMany(Stage=>Access[Stage].Writes));
            var Touched=new HashSet<KernelMember>(Stages.SelectMany(Stage=>Access[Stage].Reads).Concat(Written));
            var Body=new KernelPassBody(Stages,[..Kept.Where(Touched.Contains)],[..Kept.Where(Written.Contains)]);
            var Drawn=Stages[0].Drawn;
            var Pass=new KernelPass([..Stages.Select(static Stage=>Stage.Name)],Drawn?.SourceName,Drawn?.Words??0,
                [..Body.Loads.Select(static Member=>Member.SourceName)],[..Body.Stores.Select(static Member=>Member.SourceName)],
                [..Body.ReadGrids.Select(static Grid=>Grid.Cell.SourceName)],[..Body.AddedGrids.Select(static Grid=>Grid.Cell.SourceName)]);
            Passes.Add(Pass);
            this.Bodies[Pass]=Body;
        }
        this.Passes=Passes.ToImmutable();
    }
    private static int CapacityOf(INamedTypeSymbol Effect){
        const int Default=1024;
        var Attribute=Effect.GetAttributes().FirstOrDefault(static Item=>KernelContext.IsEffectType(Item.AttributeClass,"EffectAttribute"));
        if(Attribute?.NamedArguments.FirstOrDefault(static Item=>Item.Key=="Capacity").Value.Value is int Capacity){ return Capacity; }
        return Default;
    }

    internal KernelType Element { get; }
    internal ImmutableArray<KernelType>StructTypes { get; }
    internal ImmutableArray<KernelType>InputTypes { get; }

    public string Name { get; }
    public int Capacity { get; }
    public ImmutableArray<KernelField>Fields { get; }
    /// <summary>粒 1 つの語の数。</summary>
    public int Stride { get; }
    /// <summary>どの段も読まないので、置き場から外した値。</summary>
    public ImmutableArray<string>DroppedFields { get; }
    public ImmutableArray<KernelInput>Inputs { get; }
    /// <summary>見出しも含めた <c>Params</c> の語の数。4 の倍数。</summary>
    public int ParameterWords { get; }
    public ImmutableArray<KernelCells>Cells { get; }
    public int CellWords { get; }
    /// <summary>動かす順。計算と計算の間では、前の書き込みが終わるのを待つ。</summary>
    public ImmutableArray<KernelPass>Passes { get; }

    /// <summary>計算 1 回分の文字列。入口の名前は <c>main</c>。</summary>
    public string Write(KernelPass Pass,KernelLanguage Language)=>KernelWriter.Create(Language).Write(this,this.Bodies[Pass]);
}

/// <summary>計算 1 回の中身。</summary>
internal sealed class KernelPassBody(IReadOnlyList<KernelStage>Stages,ImmutableArray<KernelMember>Loads,ImmutableArray<KernelMember>Stores) {
    internal IReadOnlyList<KernelStage>Stages { get; }=Stages;
    internal ImmutableArray<KernelMember>Loads { get; }=Loads;
    internal ImmutableArray<KernelMember>Stores { get; }=Stores;
    internal ImmutableArray<KernelGrid>ReadGrids { get; }=[..Stages.SelectMany(static Stage=>Stage.ReadGrids).Distinct().OrderBy(static Grid=>Grid.Number)];
    internal ImmutableArray<KernelGrid>AddedGrids { get; }=[..Stages.SelectMany(static Stage=>Stage.AddedGrids).Distinct().OrderBy(static Grid=>Grid.Number)];
}

/// <summary>翻訳の結果。<see cref="Diagnostics"/> にエラーがあれば、<see cref="Program"/> は空になる。</summary>
public sealed class KernelResult {
    internal KernelResult(KernelProgram?Program,ImmutableArray<Diagnostic>Diagnostics){
        this.Program=Program;
        this.Diagnostics=Diagnostics;
    }
    public KernelProgram?Program { get; }
    public ImmutableArray<Diagnostic>Diagnostics { get; }
}
