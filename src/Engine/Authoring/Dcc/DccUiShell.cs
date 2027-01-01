namespace AIGameEngine.Authoring.Dcc;

public enum DccMainTab{
    Scene,
    Timeline,
    GraphCode
}

public enum DccSelectionKind{
    SceneObject,
    Geometry3D,
    Material,
    Pixel2D,
    RigMotion,
    Audio,
    Sequencer,
    VfxPhysics
}

public sealed record DccToolCommand(string Id,string Label,DccSelectionKind Scope);

public sealed record DccExternalGenerationRequest(
    string ProviderName,
    string ModelName,
    string Prompt,
    string LicenseTerms,
    decimal EstimatedCostUsd,
    bool AuthorApproved);

public sealed record DccAssetProvenance(
    string ProviderName,
    string ModelName,
    string Prompt,
    string LicenseTerms,
    DateTimeOffset GeneratedAtUtc);

public sealed record DccExternalGenerationResult(byte[] Payload,DccAssetProvenance Provenance);

public interface IExternalGenerator{
    string ProviderName{get;}
    byte[] Generate(DccExternalGenerationRequest Request);
    /// <summary>画面を止めずに待つための呼び方。</summary>
    Task<byte[]> GenerateAsync(DccExternalGenerationRequest Request,CancellationToken Token)=>Task.Run(()=>this.Generate(Request),Token);
}

public sealed class DccUiShellState{
    private static readonly DccToolCommand[] Catalog=[
        new("scene.move","移動",DccSelectionKind.SceneObject),
        new("scene.rotate","回転",DccSelectionKind.SceneObject),
        new("scene.scale","拡縮",DccSelectionKind.SceneObject),
        new("geo.sculpt","粘土スカルプト",DccSelectionKind.Geometry3D),
        new("geo.curve","カーブ描画",DccSelectionKind.Geometry3D),
        new("geo.csg","パーツ合体・くり抜き",DccSelectionKind.Geometry3D),
        new("mat.layer-add","材質レイヤーを追加",DccSelectionKind.Material),
        new("mat.open-graph","材質グラフを開く",DccSelectionKind.Material),
        new("pixel.brush","ドット筆",DccSelectionKind.Pixel2D),
        new("pixel.fill","塗りつぶし",DccSelectionKind.Pixel2D),
        new("pixel.palette","パレット切替",DccSelectionKind.Pixel2D),
        new("rig.autorig","自動リグ",DccSelectionKind.RigMotion),
        new("rig.preview-physics","物理プレビュー",DccSelectionKind.RigMotion),
        new("audio.piano-roll","ピアノロール",DccSelectionKind.Audio),
        new("audio.hum-to-music","鼻歌から作曲",DccSelectionKind.Audio),
        new("seq.add-key","キー登録",DccSelectionKind.Sequencer),
        new("seq.export-video","高画質動画書き出し",DccSelectionKind.Sequencer),
        new("vfx.particles","パーティクル",DccSelectionKind.VfxPhysics),
        new("vfx.destruction","破壊物理",DccSelectionKind.VfxPhysics),
        new("vfx.fluid","流体・水しぶき",DccSelectionKind.VfxPhysics)
    ];

    private DccMainTab CurrentTab=DccMainTab.Scene;
    private DccSelectionKind CurrentSelection=DccSelectionKind.SceneObject;
    private string? CurrentToolId="scene.move";

    public DccMainTab ActiveTab=>this.CurrentTab;
    public DccSelectionKind SelectionKind=>this.CurrentSelection;
    public string? ActiveToolId=>this.CurrentToolId;

    public void SwitchTab(DccMainTab Tab){
        this.CurrentTab=Tab;
    }

    public void Select(DccSelectionKind Kind){
        this.CurrentSelection=Kind;
        var Visible=this.GetVisibleTools();
        if(Visible.Count>0){
            this.CurrentToolId=Visible[0].Id;
        }else{
            this.CurrentToolId=null;
        }
    }

    public IReadOnlyList<DccToolCommand> GetVisibleTools(){
        var Result=new List<DccToolCommand>();
        foreach(var Tool in Catalog){
            if(Tool.Scope==this.CurrentSelection){
                Result.Add(Tool);
            }
        }
        return Result;
    }

    public bool TryExecuteCommand(string CommandId,out string Error){
        foreach(var Tool in this.GetVisibleTools()){
            if(string.Equals(Tool.Id,CommandId,StringComparison.Ordinal)){
                this.CurrentToolId=Tool.Id;
                Error="";
                return true;
            }
        }
        Error=$"Command '{CommandId}' is not available for selection '{this.CurrentSelection}'.";
        return false;
    }

    public IReadOnlyList<DccToolCommand> SearchPalette(string Query){
        if(string.IsNullOrWhiteSpace(Query)){
            return Catalog;
        }
        var Result=new List<DccToolCommand>();
        foreach(var Tool in Catalog){
            if(Tool.Id.Contains(Query,StringComparison.OrdinalIgnoreCase)||Tool.Label.Contains(Query,StringComparison.OrdinalIgnoreCase)){
                Result.Add(Tool);
            }
        }
        return Result;
    }
}

public static class DccExternalGeneratorGateway{
    public static DccExternalGenerationResult Run(IExternalGenerator Generator,DccExternalGenerationRequest Request,DateTimeOffset NowUtc){
        Check(Generator,Request);
        return new(Generator.Generate(Request),RecordOf(Request,NowUtc));
    }
    public static async Task<DccExternalGenerationResult> RunAsync(IExternalGenerator Generator,DccExternalGenerationRequest Request,DateTimeOffset NowUtc,CancellationToken Token){
        Check(Generator,Request);
        return new(await Generator.GenerateAsync(Request,Token).ConfigureAwait(false),RecordOf(Request,NowUtc));
    }
    private static void Check(IExternalGenerator Generator,DccExternalGenerationRequest Request){
        ArgumentNullException.ThrowIfNull(Generator);
        ArgumentNullException.ThrowIfNull(Request);
        if(!Request.AuthorApproved){
            throw new UnauthorizedAccessException("送る内容と金額を確かめて、承認してから実行してください。");
        }
        if(!string.Equals(Generator.ProviderName,Request.ProviderName,StringComparison.Ordinal)){
            throw new InvalidOperationException($"承認した送り先「{Request.ProviderName}」と、実際の送り先「{Generator.ProviderName}」が違います。");
        }
    }
    private static DccAssetProvenance RecordOf(DccExternalGenerationRequest Request,DateTimeOffset NowUtc)=>new(Request.ProviderName,Request.ModelName,Request.Prompt,Request.LicenseTerms,NowUtc);
}
