using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace AIGameEngine.Kernels;

/// <summary>
/// 翻訳した視覚効果 1 つ。どの言語でも置き場の番号は同じで、0 が <c>Params</c>（定数。<c>uint4</c> の列）、
/// 1 が <c>Data</c>（粒）、2 が <c>Cells</c>（格子）、3 が <c>Drawn</c>（描く物）である。粒が生まれる効果では、
/// 4 の <c>Given</c>（CPU が書く値）と 5 の <c>Args</c>（間接の呼び出しの引数）も使う。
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
            // 粒を返す段は、粒を受けない。
            if(Place<0){ return new(); }
            return Analyzer.Of(Stage.Function,Place);
        });
        var Read=new HashSet<KernelMember>(Access.Values.SelectMany(static Item=>Item.Reads));
        if(Reader.HasBirth){
            Read=[..Reader.Stages.Where(static Stage=>Stage.Birth==null).SelectMany(Stage=>Access[Stage].Reads)];
            Read.Add(this.Element.Find("Age")!);
            Read.Add(this.Element.Find("Life")!);
        }
        var Kept=this.Element.Members.Where(Member=>!Options.RemoveUnused||Read.Contains(Member)).ToArray();
        if(Reader.IsStill){ Kept=[]; }
        var Fields=ImmutableArray.CreateBuilder<KernelField>();
        foreach(var Member in Kept){
            Fields.Add(new(Member.SourceName,this.Stride,Member.Type.Words));
            this.Stride+=Member.Type.Words;
        }
        if(Reader.HasBirth){
            foreach(var Name in new[]{ KernelParticles.Owner,KernelParticles.Serial }){ Fields.Add(new(Name,this.Stride++,1)); }
        }
        this.Fields=Fields.ToImmutable();
        this.DroppedFields=[..this.Element.Members.Where(_=>!Reader.IsStill).Except(Kept).Select(static Member=>Member.SourceName)];
        var Inputs=ImmutableArray.CreateBuilder<KernelInput>();
        var Words=HeaderWords;
        if(Reader.IsManaged){ Words=KernelParticles.RowHeaderWords; }
        foreach(var Type in Reader.Inputs){
            Inputs.Add(new(Type.SourceName,Words,Type.Words));
            Words+=Type.Words;
        }
        if(Context.Volume!=null){
            this.BoxWord=Words;
            Words+=KernelVolume.RowWords;
        }
        this.Inputs=Inputs.ToImmutable();
        this.ParameterWords=(Words+3)/4*4;
        if(Reader.IsManaged){
            this.ParameterWords=EffectPlanLayout.Words;
            KernelLoopStage?Loop=null;
            if(Reader.Stages.FirstOrDefault(static Stage=>Stage.Loop!=null)?.Loop is { } Found){ Loop=new(Found.Count,Found.Life); }
            this.Particles=new([..Reader.Stages.Where(static Stage=>Stage.Birth!=null).Select(static Stage=>new KernelBirthStage(Stage.Name,Stage.Birth!.PerSecond,Stage.Birth.Count,KernelStruct.Of(Stage.Birth.Event)))],
                [..Reader.Inputs.Select(static Type=>KernelStruct.Of(Type)!)],Words,this.PlaceOf("Age"),this.PlaceOf("Life"),this.PlaceOf(KernelParticles.Owner),
                [..Reader.Stages.Where(static Stage=>Stage.Drawn!=null).Select(static Stage=>Stage.IsSorted)],
                [..Reader.Stages.Where(static Stage=>Stage.Drawn!=null).Select(static Stage=>new KernelDrawing(Stage.Look,Stage.Mesh,Stage.Color,Stage.Strength))],Loop);
        }
        this.Cells=[..Context.Grids.Select(static Grid=>new KernelCells(Grid.Cell.SourceName,Grid.Count,Grid.Offset,Grid.Cell.Words))];
        this.CellWords=Context.Grids.Sum(static Grid=>Grid.Count*Grid.Cell.Words);
        var Passes=ImmutableArray.CreateBuilder<KernelPass>();
        var Order=PassPlanner.Plan(Reader,Options.MergeStages).ToArray();
        var Boxes=new Dictionary<IReadOnlyList<KernelStage>,VolumeUse>();
        if(Context.Volume is { } Volume){
            this.Volume=Volume;
            // 書いた値を同じ段の隣が読むときは、別の置き場へ書いて、入れ替える。
            var HasMoved=false;
            foreach(var (Kind,Stages) in Order){
                var Use=new VolumeUse();
                Boxes.Add(Stages,Use);
                HasMoved|=Kind==KernelPassKind.Cells;
                Use.IsBeforeMove=!HasMoved&&Stages.Any(static Stage=>Stage.ReadsVolume);
                if(Kind is KernelPassKind.Fog or KernelPassKind.Draw or KernelPassKind.Key){ continue; }
                foreach(var Member in Volume.Swaps){ Use.Sides[Member.Key]=Member.Value&1; }
                if(Kind!=KernelPassKind.Cells||Stages[0].IsCheckerboard){ continue; }
                Use.Swapped.UnionWith(Access[Stages[0]].Writes);
                Use.Swapped.IntersectWith(VolumeAccess.ReadsOf(Stages[0].Function));
                foreach(var Member in Use.Swapped){
                    Volume.Swaps.TryGetValue(Member,out var Known);
                    Volume.Swaps[Member]=Known+Stages[0].Turns;
                }
            }
            this.Boxes=new(Volume.DataWords,Volume.SumWords,Volume.Cells,Volume.Boxes,Volume.Size,Volume.Resolution);
        }
        foreach(var (Kind,Stages) in Order){
            var Written=new HashSet<KernelMember>(Stages.SelectMany(Stage=>Access[Stage].Writes));
            var Touched=new HashSet<KernelMember>(Stages.SelectMany(Stage=>Access[Stage].Reads).Concat(Written));
            // 置き場を移すので、触らない値も写す。
            if(Kind==KernelPassKind.Update){ Written=Touched=[..Kept]; }
            var Own=(IEnumerable<KernelMember>)Kept;
            if(Kind is KernelPassKind.Cells or KernelPassKind.Fog){ Own=this.Volume!.Cell.Members; }
            var Body=new KernelPassBody(Kind,Stages,[..Own.Where(Touched.Contains)],[..Own.Where(Written.Contains)]);
            if(Boxes.TryGetValue(Stages,out var Box)){ Body.Box=Box; }
            var Drawn=Stages.LastOrDefault()?.Drawn;
            var Pass=new KernelPass(Kind,[..Stages.Select(static Stage=>Stage.Name)],Drawn?.SourceName,Drawn?.Words??0,
                [..Body.Loads.Select(static Member=>Member.SourceName)],[..Body.Stores.Select(static Member=>Member.SourceName)],
                [..Body.ReadGrids.Select(static Grid=>Grid.Cell.SourceName)],[..Body.AddedGrids.Select(static Grid=>Grid.Cell.SourceName)]);
            if(Kind==KernelPassKind.Cells){ Pass.Turns=Stages[0].Turns; }
            Passes.Add(Pass);
            this.Bodies[Pass]=Body;
        }
        this.Passes=Passes.ToImmutable();
    }
    /// <summary>粒を保存しない効果では 0。</summary>
    private int PlaceOf(string Name)=>this.Fields.FirstOrDefault(Field=>Field.Name==Name).Offset;
    internal int WordOf(string Name)=>this.Fields.First(Field=>Field.Name==Name).Offset;
    /// <summary>粒の置き場の上限。描く側の <c>EffectProgram</c> と同じ値。</summary>
    internal const int MaximumCapacity=1<<20;
    /// <summary>奥から並べる粒の上限。</summary>
    internal const int MaximumSorted=1<<16;
    /// <summary>生まれた段の番号は 4 ビットで送る。</summary>
    internal const int MaximumBirthStages=16;
    internal static int CapacityOf(INamedTypeSymbol Effect){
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
    /// <summary>粒が生まれる段がなければ null。</summary>
    public KernelParticles?Particles { get; }
    /// <summary>立体の格子。なければ null。</summary>
    public KernelBoxes?Boxes { get; }
    internal KernelVolume?Volume { get; }
    /// <summary>行の中の、箱の記録の先頭。</summary>
    internal int BoxWord { get; }
    public ImmutableArray<KernelCells>Cells { get; }
    public int CellWords { get; }
    /// <summary>動かす順。計算と計算の間では、前の書き込みが終わるのを待つ。</summary>
    public ImmutableArray<KernelPass>Passes { get; }

    /// <summary>計算 1 回分の文字列。入口の名前は <c>main</c>。</summary>
    public string Write(KernelPass Pass,KernelLanguage Language)=>KernelWriter.Create(Language).Write(this,this.Bodies[Pass]);
}

/// <summary>計算 1 回の中身。</summary>
internal sealed class KernelPassBody(KernelPassKind Kind,IReadOnlyList<KernelStage>Stages,ImmutableArray<KernelMember>Loads,ImmutableArray<KernelMember>Stores) {
    internal KernelPassKind Kind { get; }=Kind;
    internal IReadOnlyList<KernelStage>Stages { get; }=Stages;
    internal ImmutableArray<KernelMember>Loads { get; }=Loads;
    internal ImmutableArray<KernelMember>Stores { get; }=Stores;
    internal VolumeUse Box { get; set; }=new();
    internal ImmutableArray<KernelGrid>ReadGrids { get; }=[..Stages.SelectMany(static Stage=>Stage.ReadGrids).Distinct().OrderBy(static Grid=>Grid.Number)];
    internal ImmutableArray<KernelGrid>AddedGrids { get; }=[..Stages.SelectMany(static Stage=>Stage.AddedGrids).Distinct().OrderBy(static Grid=>Grid.Number)];
}

/// <summary>計算 1 回が、立体の格子のどの置き場を使うか。</summary>
internal sealed class VolumeUse {
    /// <summary>その計算の前に、同じ刻みで入れ替えた回数の、下の 1 ビット。</summary>
    internal Dictionary<KernelMember,int>Sides { get; }=[];
    /// <summary>この計算が、もう一方の置き場へ書く値。</summary>
    internal HashSet<KernelMember>Swapped { get; }=[];
    /// <summary>その刻みの格子の段より先に、粒が読む。値は、箱が動く前の場所で書かれている。</summary>
    internal bool IsBeforeMove { get; set; }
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
