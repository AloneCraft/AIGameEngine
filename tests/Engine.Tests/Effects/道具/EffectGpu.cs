using System.Collections.Concurrent;
using AIGameEngine.Kernels;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AIGameEngine.Effects.Tests;

/// <summary>効果 1 種類の、GPU の置き場と実行。計算の順番は、製品と同じ <see cref="EffectSchedule"/> が決める。</summary>
internal abstract class EffectGpu:IEffectCommands,IDisposable{
    /// <summary>製品の実行役と同じく、置き場は番号で選ぶ。</summary>
    protected const int Parameters=0,Data=1,Cells=2,Drawn=3,Given=4,Args=5,Count=6;
    private readonly EffectProgram Program;
    private readonly EffectSchedule Schedule;
    private int Rows;
    private int Drawing;
    private EffectWork?LastWork;
    private protected abstract void Create(int Slot,uint Words,bool Keep=false);
    private protected abstract void Write(int Slot,ReadOnlySpan<uint>Words);
    private protected abstract uint[]Read(int Slot);
    private protected abstract void Dispatch(EffectKernel Kernel,uint Groups);
    private protected abstract void DispatchIndirect(EffectKernel Kernel,uint ArgsWord);
    public abstract void Dispose();

    /// <summary>呼んだ計算の数と、間接で呼んだ計算の数。</summary>
    internal int Runs{get;private set;}

    protected EffectGpu(EffectProgram Program){
        this.Program=Program;
        this.Schedule=new(Program);
    }
    internal static EffectGpu Start(EffectProgram Program,KernelLanguage Language){
        EffectGpu Gpu=Language switch{KernelLanguage.Wgsl=>new DawnEffect(Program),_=>new VulkanEffect(Program,Language)};
        Gpu.Create(Data,new EffectSizes(Program,0).DataWords);
        Gpu.Create(Parameters,(uint)System.Runtime.CompilerServices.Unsafe.SizeOf<EffectPlan>()/4);
        Gpu.Resize(1);
        return Gpu;
    }
    private void Resize(int Rows){
        if(Rows<=this.Rows){return;}
        this.Rows=Math.Max(Rows,this.Rows*2);
        var Sizes=new EffectSizes(this.Program,this.Rows);
        this.Create(Cells,Sizes.CellWords);
        this.Create(Drawn,Sizes.DrawnWords);
        this.Create(Args,Sizes.ArgWords);
    }

    public void UseGiven(ReadOnlySpan<uint>Words){
        this.Create(Given,(uint)Words.Length);
        this.Write(Given,Words);
    }
    public void UseDrawn(int Drawing)=>this.Drawing=Drawing;
    public void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups){
        this.WritePlan(Plan);
        this.Runs++;
        this.Dispatch(Kernel,Groups);
    }
    public void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord){
        this.WritePlan(Plan);
        this.Runs++;
        this.DispatchIndirect(Kernel,ArgsWord);
    }
    private readonly Dictionary<int,uint[]>Kept=[];
    /// <summary>残っている写しの数。</summary>
    internal int KeptCount=>this.Kept.Count;
    public void Keep(int Slot)=>this.Kept[Slot]=this.Read(Data);
    public void Return(int Slot)=>this.Write(Data,this.Kept[Slot]);
    private void WritePlan(EffectPlan Plan)=>this.Write(Parameters,System.Runtime.InteropServices.MemoryMarshal.Cast<EffectPlan,uint>(new Span<EffectPlan>(ref Plan)));

    internal void Advance(EffectWork Work){
        Assert.Same(this.Program,Work.Program);
        // 描く側と同じく、同じ仕事を 2 度は進めない。番号では決めない。世界を作り直すと、番号は 1 に戻る。
        if(ReferenceEquals(Work,this.LastWork)){return;}
        this.LastWork=Work;
        foreach(var Tick in Work.Ticks){
            this.Resize(Tick.Rows);
            this.Schedule.Advance(this,Tick);
        }
    }
    /// <summary>生きている粒を、置いた物の番号と通し番号の順に並べて返す。</summary>
    internal Particle[]Particles(){
        var Words=this.Read(Data);
        var Sizes=new EffectSizes(this.Program,0);
        var Plan=this.Schedule.Latest;
        var Alive=(int)Words[Plan.ToAliveAt];
        var Result=new Particle[Alive];
        for(var Index=0;Index<Alive;Index++){
            var Row=Words[Plan.ToListAt+Index];
            var Values=new uint[this.Program.Stride];
            for(var Word=0;Word<Values.Length;Word++){Values[Word]=Words[Plan.ToAt+Word*Sizes.Capacity+Row];}
            Result[Index]=new((int)Values[this.Program.OwnerWord],Values[this.Program.OwnerWord+1],Values);
        }
        Array.Sort(Result,static (Left,Right)=>(Left.Owner,Left.Serial).CompareTo((Right.Owner,Right.Serial)));
        return Result;
    }
    /// <summary>最後の刻みに、粒を動かす計算を呼んだ組の数。</summary>
    internal uint UpdateGroups()=>this.Read(Args)[EffectKernels.UpdateArgs];
    /// <summary>空きがなくて生まれなかった数。</summary>
    internal uint Dropped()=>this.Read(Data)[this.Schedule.Latest.DroppedAt];
    /// <summary>描く物を、描く順に返す。置いた物ごとに分けて描く効果では、置いた物の番号の順になる。</summary>
    internal Sprite[]Draw(EffectWork Work,System.Numerics.Vector3 Camera=default){
        this.Schedule.Draw(this,Work.Rows,Work.RowCount,Work.Alpha,Camera);
        Assert.Equal(this.Program.Drawings.Length-1,this.Drawing);
        var Words=this.Read(Drawn);
        var Calls=this.Read(Args);
        Sprite[]Take(int Start,int Vertices)=>[..Enumerable.Range(Start,Vertices/6).Select(Index=>new Sprite(Words.AsSpan(Index*(int)EffectSizes.SpriteWords,(int)EffectSizes.SpriteWords)))];
        if(!new EffectSizes(this.Program,0).IsSorted){
            Assert.Equal(1u,Calls[EffectSizes.AllArgs+1]);
            return Take(0,(int)Calls[EffectSizes.AllArgs]);
        }
        var Result=new List<Sprite>();
        for(var Row=0;Row<Work.RowCount;Row++){
            var Header=(int)((this.Program.Capacity+Row)*EffectSizes.SpriteWords+3);
            Result.AddRange(Take((int)Words[Header],(int)Calls[EffectSizes.RowArgs(Row)]));
        }
        return [..Result];
    }

    /// <summary>帯の点か、置く形を、描く順に、書いてあるまま返す。</summary>
    internal float[][]DrawAll(EffectWork Work,System.Numerics.Vector3 Camera=default){
        this.Schedule.Draw(this,Work,Camera);
        var Words=System.Runtime.InteropServices.MemoryMarshal.Cast<uint,float>(this.Read(Drawn)).ToArray();
        var Calls=this.Read(Args);
        this.QuadCount=Calls[EffectSizes.QuadArgs+1];
        this.MeshCall=Calls[(int)EffectKernels.MeshArgs..(int)(EffectKernels.MeshArgs+4u)];
        return [..Enumerable.Range(0,(int)(Calls[EffectSizes.AllArgs]/6u)).Select(Index=>Words.AsSpan(Index*(int)EffectSizes.SpriteWords,(int)EffectSizes.SpriteWords).ToArray())];
    }
    /// <summary>最後に <see cref="DrawAll"/> で描いた、板を 1 枚ずつ描く回数と、形を描く引数。</summary>
    internal uint QuadCount{get;private set;}
    internal uint[]MeshCall{get;private set;}=[];

    private static readonly ConcurrentDictionary<(string Key,KernelLanguage Language),string>Sources=[];
    private static readonly Lazy<bool>Translated=new(Translate);
    private protected static string SourceOf(EffectKernel Kernel,KernelLanguage Language){
        Assert.True(Translated.Value);
        Assert.True(Sources.TryGetValue((Kernel.Key,Language),out var Source),Kernel.Name+" の計算が見つかりません。生成器と試験で、違う答えになっています。");
        return Source!;
    }
    /// <summary>生成器がゲームに入れるのは、環境に合う 1 つの言語だけ。試験では、同じ C# を 3 つの言語に翻訳する。</summary>
    private static bool Translate(){
        var Options=new CSharpParseOptions(LanguageVersion.Preview);
        const string Usings="global using System;global using Logical=Logical128;";
        var Trees=typeof(EffectGpu).Assembly.GetManifestResourceNames().Where(static Name=>Name.EndsWith(".cs",StringComparison.Ordinal)&&!Name.StartsWith("EffectGroup",StringComparison.Ordinal)&&!Name.StartsWith("EffectServer",StringComparison.Ordinal))
            .Select(static Name=>{using var Reader=new StreamReader(typeof(EffectGpu).Assembly.GetManifestResourceStream(Name)!);return Reader.ReadToEnd();})
            .Append(Usings).Select(Text=>CSharpSyntaxTree.ParseText(Text,Options)).ToArray();
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(EffectGpu).Assembly.Location).Distinct().Select(static File=>(MetadataReference)MetadataReference.CreateFromFile(File)).ToArray();
        var Compilation=CSharpCompilation.Create("Effects",Trees,References,new(OutputKind.DynamicallyLinkedLibrary));
        void Add(string Hlsl,string Wgsl,string Glsl){
            var Key=KernelKey.Of(Hlsl);
            Sources[(Key,KernelLanguage.Hlsl)]=Hlsl;
            Sources[(Key,KernelLanguage.Wgsl)]=Wgsl;
            Sources[(Key,KernelLanguage.Glsl)]=Glsl;
        }
        //煙、液体、UE の光の粒はエンジンの側にある。見本の C# を渡していない型は、ここでは翻訳しない
        foreach(var Effect in new[]{typeof(EffectGpu).Assembly,typeof(EffectAttribute).Assembly}.SelectMany(static Assembly=>Assembly.GetTypes()).Where(static Type=>Type.IsDefined(typeof(EffectAttribute),false))
            .Select(Type=>Compilation.Assembly.GetTypeByMetadataName(Type.FullName!)).OfType<INamedTypeSymbol>()){
            var Result=KernelTranslator.Translate(Compilation,Effect);
            Assert.True(Result.Program!=null,string.Join("\n",Result.Diagnostics));
            foreach(var Pass in Result.Program!.Passes){Add(Result.Program.Write(Pass,KernelLanguage.Hlsl),Result.Program.Write(Pass,KernelLanguage.Wgsl),Result.Program.Write(Pass,KernelLanguage.Glsl));}
        }
        foreach(var Kernel in SharedKernels.Translate(References)){Add(Kernel.Hlsl,Kernel.Wgsl,Kernel.Glsl);}
        return true;
    }
}

/// <summary>GPU の置き場から読んだ粒 1 つ。</summary>
internal sealed record Particle(int Owner,uint Serial,uint[]Words){
    internal float Float(int Word)=>BitConverter.UInt32BitsToSingle(this.Words[Word]);
}
/// <summary>描く板 1 枚。</summary>
internal readonly struct Sprite(ReadOnlySpan<uint>Words){
    internal readonly EffectSprite Value=System.Runtime.InteropServices.MemoryMarshal.Cast<uint,EffectSprite>(Words)[0];
}
