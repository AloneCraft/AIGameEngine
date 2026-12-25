namespace CSharpGameEngine.Kernels.Tests;

/// <summary>段をまとめることと、使わない値を外すことが、答えを変えないか。火花を実際に動かして比べる。</summary>
public sealed class KernelMergeSpec {
    private const int Rows=4096;
    private const int Steps=60;
    private static Comparison Sparks(KernelLanguage Language,KernelOptions?Options=null,int Count=Steps)=>
        Comparison.Run(EffectSource.Sample("Sparks"),static (Type,Index)=>{
            var Row=Activator.CreateInstance(Type)!;
            Comparison.Set(Row,"Age",1f+Index*0.0001f);
            return Comparison.Set(Row,"Life",1f+Index*0.0003f);
        },Rows,Language,Options,Count,static Effect=>{
            var Frame=Activator.CreateInstance(Effect.Assembly.GetType("Sample.Frame")!)!;
            Comparison.Set(Frame,"Step",1f/60f);
            Comparison.Set(Frame,"Seed",12345u);
            Comparison.Set(Frame,"Gravity",9.8f);
            Comparison.Set(Frame,"Drag",0.6f);
            return [Comparison.Set(Frame,"Turbulence",2f)];
        });

    /// <summary>まとめた版と分けた版は、同じ GPU の上で 1 ビットも違わない。</summary>
    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Merge(KernelLanguage Language){
        var (Merged,Split)=(Sparks(Language),Sparks(Language,new(){ MergeStages=false }));
        Assert.Equal(["Renew+Forces+Move+Deposit","Crowd","Draw"],Merged.Program.Passes.Select(static Pass=>string.Join("+",Pass.Stages)));
        Assert.Equal(6,Split.Program.Passes.Length);
        Assert.Equal(Split.Gpu.Data,Merged.Gpu.Data);
        Assert.Equal(Split.Gpu.Cells,Merged.Gpu.Cells);
        Assert.Equal(Split.Gpu.Drawn,Merged.Gpu.Drawn);
    }

    /// <summary>使わない値を外した版と外さない版は、描く物が 1 ビットも違わない。</summary>
    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void RemoveUnused(KernelLanguage Language){
        var (Small,Whole)=(Sparks(Language),Sparks(Language,new(){ RemoveUnused=false }));
        Assert.Equal<string>(["Trail"],Small.Program.DroppedFields);
        Assert.Equal((10,14),(Small.Program.Stride,Whole.Program.Stride));
        Assert.Equal(Whole.Gpu.Drawn,Small.Gpu.Drawn);
        Assert.Equal(Whole.Gpu.Cells,Small.Gpu.Cells);
    }

    /// <summary>まとめを切る所を間違えると、足し終わる前の値を読んでしまう。</summary>
    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void ReadAfterAdd(KernelLanguage Language){
        const string Text="""
            [EffectCells(16)] public struct Heat { public int Value; public uint Count; }
            [Effect] public struct Fx {
                public struct Row { public int Seen; public uint Many; }
                public static void Put(in Row Row,ref EffectGrid<Heat>Grid,uint Index)=>Grid.Add((int)Index&15,new Heat{ Value=(int)Index-900,Count=1u });
                public static void Get(ref Row Row,in EffectGrid<Heat>Grid,uint Index){ var Here=Grid[(int)Index&15]; Row.Seen+=Here.Value; Row.Many+=Here.Count; }
            }
            """;
        var Actual=Comparison.Run(new(Text),static (Type,_)=>Activator.CreateInstance(Type)!,1600,Language);
        Actual.AssertSame();
        Assert.Equal(100u,Actual.GpuWords(7,"Many")[0]);
    }

    /// <summary>CPU の答えとの差。はね返りの前後で差が開くので、小数は 99 % の値で判定する。</summary>
    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Answer(KernelLanguage Language){
        const int Few=30;
        var Actual=Sparks(Language,Count:Few);
        var Gaps=Enumerable.Range(0,Rows).Select(Row=>Enumerable.Range(0,3).Max(Word=>Math.Abs(Actual.CpuFloat(Row,"Position",Word)-Actual.GpuFloat(Row,"Position",Word)))).Order().ToArray();
        Assert.True(Gaps[Rows*99/100]<0.001f,$"場所の差: 中央 {Gaps[Rows/2]} m、99 % {Gaps[Rows*99/100]} m、最大 {Gaps[^1]} m");
        // 通し番号は乱数の元になる。寿命が 1 刻みずれた粒だけが違ってよい。
        Assert.InRange(Enumerable.Range(0,Rows).Count(Row=>Actual.CpuWords(Row,"Id")[0]!=Actual.GpuWords(Row,"Id")[0]),0,4);
        {
            //格子に足した重さの合計は、粒の数と刻みの数だけで決まる。1 つの目が 32 ビットを超えて回るので、合計も 32 ビットで比べる
            Assert.Equal(unchecked((uint)((long)Rows*Few*65536)),unchecked((uint)Actual.Gpu.Cells.Where(static (_,Index)=>Index%2==0).Sum(static Word=>(long)Word)));
            Assert.Equal((long)Rows*Few*8,Actual.Gpu.Cells.Where(static (_,Index)=>Index%2==1).Sum(static Word=>(long)Word));
        }
        {
            //描く段が返す物も、CPU と合う
            var Drawn=Actual.Program.Passes[^1];
            Assert.Equal(("Sample.Sparks.Sprite",7),(Drawn.DrawnTypeName,Drawn.DrawnWords));
            var Colors=Enumerable.Range(0,Rows).Select(Row=>{
                var Words=new List<uint>();
                CpuEffect.Pack(Actual.Cpu.Drawn[0][Row],Words);
                return Enumerable.Range(0,7).Max(Word=>Math.Abs(BitConverter.UInt32BitsToSingle(Words[Word])-BitConverter.UInt32BitsToSingle(Actual.Gpu.Drawn[Row*7+Word])));
            }).Order().ToArray();
            Assert.True(Colors[Rows*99/100]<0.002f,$"描く物の差: 99 % {Colors[Rows*99/100]}");
        }
    }
}
