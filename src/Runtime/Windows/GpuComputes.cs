using System.Runtime.InteropServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.ShaderArtifacts;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// GPU の計算（<c>.cgecompute</c>）を動かす入口。大きな格子の計算など、CPU では間に合わない見た目の計算に使う。
/// 頼んだ順に、次に表示するフレームで行う。書いた値は <see cref="GpuStorage"/> に残り、次の計算から読める。
/// 結果は <see cref="Picture"/> で材質の読める画像へ写すか、<see cref="Read"/> で数フレーム後に CPU へ戻す。
/// GPU の計算は、同じ値を渡しても機種によって細かい桁が変わる。遊びの結果を決める計算には使わない。
/// </summary>
public sealed class GpuComputes {
    private readonly record struct Asked(GpuTask?Task,GpuStorage?Storage=null,int From=0,string Name="",int Width=0,int Height=0);
    private readonly EngineHost Host;
    private readonly List<Asked>Queue=[];
    private readonly List<GpuTask>Tasks=[];
    private readonly Dictionary<string,GpuComputeProgram?>Programs=new(StringComparer.Ordinal);
    /// <summary>まだ知らせていない、読めなかった理由。</summary>
    private readonly List<string>Problems=[];
    internal GpuComputes(EngineHost Host){ this.Host=Host; }
    /// <summary>計算の素材を読む。読めなければ null を返し、理由を 1 度だけ知らせる。</summary>
    public GpuComputeProgram?Program(string Path){
        ArgumentException.ThrowIfNullOrEmpty(Path);
        if(this.Programs.TryGetValue(Path,out var Known)){ return Known; }
        GpuComputeProgram?Read=null;
        var Problem="The file or its compiled artifact is missing. Rebuild the game.";
        if(ScreenUi.ReadBesideTheGame(Path) is{ }Text&&ScreenUi.ReadBesideTheGame(Path+MaterialProgramDocument.ArtifactSuffix) is{ }Bytes){
            using MemoryStream Stream=new(Bytes);
            if(ShaderArtifactSerializer.TryRead(Stream,ShaderArtifactTargetKind.ComputeProgram,ShaderArtifactAbi.GetHash(ShaderArtifactTargetKind.ComputeProgram),out var Artifact,out var Error)&&Artifact is not null){
                Read=new(ComputeProgramDocument.Parse(System.Text.Encoding.UTF8.GetString(Text)),Artifact);
            }else{ Problem=Error; }
        }
        if(Read is null){ this.Problems.Add($"The compute program '{Path}' cannot be used: {Problem}"); }
        this.Programs.Add(Path,Read);
        return Read;
    }
    /// <summary>計算の入口 1 つを動かす。</summary>
    /// <param name="Constants">この計算だけに渡す値。</param>
    /// <param name="Given">読むだけの長い値。渡した後に中身を変えない。続けて同じ配列を渡すと、1 度だけ写す。</param>
    public void Run(GpuComputeProgram Program,string Kernel,GpuStorage Storage,int[]Constants,int[]?Given,int GroupsX,int GroupsY=1,int GroupsZ=1){
        ArgumentNullException.ThrowIfNull(Program);
        ArgumentNullException.ThrowIfNull(Storage);
        if(Constants.Length>ComputeProgramDocument.ConstantLimit){ throw new ArgumentException($"A compute kernel takes at most {ComputeProgramDocument.ConstantLimit} constants.",nameof(Constants)); }
        // 1 度に動かせる組の数の、D3D12 の上限。
        if(GroupsX is <0 or >65535||GroupsY is <0 or >65535||GroupsZ is <0 or >65535){ throw new ArgumentOutOfRangeException(nameof(GroupsX),"A compute kernel runs at most 65535 groups in each direction."); }
        if(GroupsX==0||GroupsY==0||GroupsZ==0){ return; }
        this.Queue.Add(new(new GpuRun(Storage,Program,Kernel,Constants,Given,GroupsX,GroupsY,GroupsZ)));
    }
    /// <summary>並びの一部を、別の並びへ写す。</summary>
    public void Copy(GpuStorage From,int At,GpuStorage To,int ToAt,int Words){
        if(From==To||Words<=0||At<0||ToAt<0||At>From.Words-Words||ToAt>To.Words-Words){ throw new ArgumentException("The copied range must lie inside two different storages.",nameof(Words)); }
        this.Queue.Add(new(new GpuCopy(From,At,To,ToAt,Words)));
    }
    /// <summary>並びの中の絵を、名前の付いた画像の全体へ写す。材質からは <c>capture:名前</c> で読める。並べ方は <see cref="GpuPicture"/>。</summary>
    public void Picture(GpuStorage Storage,int From,string Name,int Width,int Height){
        ArgumentException.ThrowIfNullOrEmpty(Name);
        if(Width is <1 or >4096||Height is <1 or >4096){ throw new ArgumentOutOfRangeException(nameof(Width),"A canvas has 1 to 4096 pixels in each direction."); }
        if(From<0||From%GpuPicture.Alignment!=0||From>Storage.Words-GpuPicture.RowWords(Width)*Height){ throw new ArgumentException($"The picture must start at a multiple of {GpuPicture.Alignment} and lie inside the storage.",nameof(From)); }
        this.Queue.Add(new(null,Storage,From,Name,Width,Height));
    }
    /// <summary>今のカメラから見える面の、材質の値を並びへ書く。並べ方は <see cref="GpuSurfaces"/>。</summary>
    public void Surfaces(GpuStorage Storage,int From,int Width,int Height){
        if(Width is <1 or >4096||Height is <1 or >4096||Width%GpuSurfaces.WidthStep!=0){ throw new ArgumentOutOfRangeException(nameof(Width),$"The surface values need 1 to 4096 pixels in each direction, and a width that is a multiple of {GpuSurfaces.WidthStep}."); }
        if(From<0||From%GpuPicture.Alignment!=0||From>Storage.Words-GpuSurfaces.Words(Width,Height)){ throw new ArgumentException($"The surface values must start at a multiple of {GpuPicture.Alignment} and lie inside the storage.",nameof(From)); }
        this.Queue.Add(new(new GpuSurfaces(Storage,From,Width,Height)));
    }
    /// <summary>並びの一部を CPU へ戻す。GPU を待たせないので、<paramref name="Arrived"/> は数フレーム後に呼ばれる。</summary>
    public void Read(GpuStorage Storage,int From,int Words,GpuStorageReader Arrived){
        ArgumentNullException.ThrowIfNull(Arrived);
        if(Words<=0||From<0||From>Storage.Words-Words){ throw new ArgumentException("The read range must lie inside the storage.",nameof(Words)); }
        this.Queue.Add(new(new GpuRead(Storage,From,Words,Arrived)));
    }
    /// <summary>頼まれた分を、レンダラーへ渡す。</summary>
    internal void Submit(SurfaceTextures Textures){
        foreach(var Problem in this.Problems){ Textures.Report(Problem); }
        this.Problems.Clear();
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        // 計算する先が無いので、ためずに捨てる。
        this.Queue.Clear();
#else
        if(this.Queue.Count==0||this.Host.Renderer is not{ }Renderer){ return; }
        foreach(var Asked in this.Queue){ this.Tasks.Add(Asked.Task??new GpuPicture(Asked.Storage!,Asked.From,Textures.CanvasTarget(Asked.Name,Asked.Width,Asked.Height))); }
        this.Queue.Clear();
        Renderer.RunCompute(CollectionsMarshal.AsSpan(this.Tasks));
        this.Tasks.Clear();
#endif
    }
}
