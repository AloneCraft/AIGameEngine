namespace CSharpGameEngine.Kernels.Tests;

/// <summary>GPU の置き場 3 本の中身。計算の前後で同じ形を使う。</summary>
internal sealed record GpuMemory(uint[]Data,uint[]Cells,uint[]Drawn);

/// <summary>書き出した計算を実際に動かす物。</summary>
internal abstract class Gpu {
    private static readonly Lazy<VulkanGpu>Vulkan=new(static ()=>new());
    private static readonly Lazy<DawnGpu>Dawn=new(static ()=>new());
    private static readonly Lock Gate=new();

    protected abstract GpuMemory Run(string[]Sources,KernelLanguage Language,uint[]Parameters,GpuMemory Memory,int Groups,int Steps);

    /// <summary>計算を順に動かすことを <paramref name="Steps"/> 回くり返し、最後の中身を返す。</summary>
    internal static GpuMemory Run(KernelProgram Program,KernelLanguage Language,uint[]Parameters,uint[]Data,int Rows,int Steps=1){
        var Sources=Program.Passes.Select(Pass=>Program.Write(Pass,Language)).ToArray();
        var DrawnWords=Program.Passes.Max(static Pass=>Pass.DrawnWords)*Rows;
        // 空の置き場は作れないので、使わないときも 4 語だけ用意する。
        var Memory=new GpuMemory([..Data],new uint[Math.Max(Program.CellWords,4)],new uint[Math.Max(DrawnWords,4)]);
        if(Memory.Data.Length==0){ Memory=Memory with{ Data=new uint[4] }; }
        lock(Gate){
            Gpu Device=Vulkan.Value;
            if(Language==KernelLanguage.Wgsl){ Device=Dawn.Value; }
            return Device.Run(Sources,Language,Parameters,Memory,(Rows+KernelProgram.GroupSize-1)/KernelProgram.GroupSize,Steps);
        }
    }
}
