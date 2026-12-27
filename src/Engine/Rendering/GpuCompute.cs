using CSharpGameEngine.ShaderArtifacts;
namespace CSharpGameEngine.Rendering;
/// <summary>GPU の計算（<see cref="ComputeProgramDocument"/>）が読み書きする、32 ビットの数の長い並び。始めは全部 0。中身は <see cref="Release"/> するまで残る。</summary>
public sealed class GpuStorage {
    /// <summary>1 本に入れられる数の上限（1 GiB）。</summary>
    public const int WordLimit=1<<28;
    public GpuStorage(int Words){
        if(Words is <1 or >WordLimit){ throw new ArgumentOutOfRangeException(nameof(Words),Words,$"A GPU storage holds 1 to {WordLimit} words."); }
        this.Words=Words;
    }
    public int Words { get; }
    /// <summary>もう使わないか。描画器は、次のフレームに GPU の置き場を放す。</summary>
    public bool IsReleased { get;private set; }
    public void Release()=>this.IsReleased=true;
}
/// <summary>翻訳済みの GPU の計算。</summary>
public sealed class GpuComputeProgram(ComputeProgramDocument Document,ShaderArtifactDocument Artifact) {
    private readonly Dictionary<string,byte[]>Bytecodes=Artifact.Entries.ToDictionary(static Entry=>Entry.LogicalName,static Entry=>Entry.Dxil,StringComparer.Ordinal);
    public ComputeProgramDocument Document { get; }=Document;
    public bool Has(string Kernel)=>this.Bytecodes.ContainsKey(Kernel);
    public byte[]Bytecode(string Kernel){
        if(this.Bytecodes.TryGetValue(Kernel,out var Found)){ return Found; }
        throw new InvalidDataException($"The compute program has no kernel '{Kernel}'.");
    }
}
/// <summary>GPU に頼む仕事 1 つ。渡した順に行い、前の仕事が書いた値は、後の仕事から必ず見える。</summary>
public abstract record GpuTask(GpuStorage Storage);
/// <summary>計算の入口 1 つを、<paramref name="GroupsX"/>×<paramref name="GroupsY"/>×<paramref name="GroupsZ"/> 組だけ動かす。</summary>
/// <param name="Constants">1 回の計算だけに渡す値。長さは <see cref="ComputeProgramDocument.ConstantLimit"/> まで。</param>
/// <param name="Given">読むだけの長い値。続けて同じ配列を渡すと、1 度だけ写す。null なら空。</param>
public sealed record GpuRun(GpuStorage Storage,GpuComputeProgram Program,string Kernel,int[]Constants,int[]?Given,int GroupsX,int GroupsY,int GroupsZ):GpuTask(Storage);
/// <summary>別の並びへ写す。</summary>
public sealed record GpuCopy(GpuStorage Storage,int From,GpuStorage Target,int To,int Words):GpuTask(Storage);
/// <summary>並びの中の絵を、画像（<see cref="RenderTextureResource.CreateCanvas"/>）の全体へ写す。1 画素は 16 ビット小数 4 個（数 2 つ分）で、1 行の長さは <see cref="RowWords(int)"/>。</summary>
/// <param name="From">絵の始まり。<see cref="Alignment"/> の倍数。</param>
public sealed record GpuPicture(GpuStorage Storage,int From,RenderTextureResource Target):GpuTask(Storage){
    /// <summary>絵の始まりの揃え。</summary>
    public const int Alignment=128;
    /// <summary>1 行の長さ。後ろに余りの入ることがある。</summary>
    public static int RowWords(int Width)=>(Width*2+63)/64*64;
}
/// <summary>
/// 今のカメラから見える面の、材質の値を並びへ書く。<see cref="Width"/>×<see cref="Height"/> 画素の絵が 3 枚、<see cref="PlaneWords"/> ごとに並ぶ。
/// <list type="bullet">
/// <item>1 枚目：色の平方根（赤、緑、青）と金属らしさ。8 ビットずつ、赤が下の桁。</item>
/// <item>2 枚目：面の向き（0～1 に直した x、y、z）と粗さ。8 ビットずつ。</item>
/// <item>3 枚目：見る向きに沿った奥行き（メートル、32 ビット小数）。何も無い画素は 0。</item>
/// </list>
/// 光を透かす物、重ねる物、粒子は入らない。
/// </summary>
/// <param name="From">始まり。<see cref="GpuPicture.Alignment"/> の倍数。</param>
/// <param name="Width">横の画素の数。<see cref="WidthStep"/> の倍数。</param>
public sealed record GpuSurfaces(GpuStorage Storage,int From,int Width,int Height):GpuTask(Storage){
    public const int Planes=3,DistancePlane=2,WidthStep=64;
    public static int PlaneWords(int Width,int Height)=>(Width*Height+GpuPicture.Alignment-1)/GpuPicture.Alignment*GpuPicture.Alignment;
    /// <summary>全部で要る数。</summary>
    public static int Words(int Width,int Height)=>PlaneWords(Width,Height)*Planes;
    public int PlaneAt(int Plane)=>this.From+PlaneWords(this.Width,this.Height)*Plane;
}
/// <summary>並びの一部を CPU へ戻す。GPU の仕事を待たせないので、数フレーム後に届く。</summary>
public sealed record GpuRead(GpuStorage Storage,int From,int Words,GpuStorageReader Arrived):GpuTask(Storage);
/// <summary>GPU から戻った値を受け取る。値は、呼ばれている間だけ読める。</summary>
public delegate void GpuStorageReader(ReadOnlySpan<int>Values);
