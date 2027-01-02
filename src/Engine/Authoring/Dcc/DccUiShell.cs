using static AIGameEngine.Contracts.UiText;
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
    private static DccToolCommand[] Catalog=>[
        new("scene.move",T("移動","Move","Mover","移动","이동"),DccSelectionKind.SceneObject),
        new("scene.rotate",T("回転","Rotate","Rotar","旋转","회전"),DccSelectionKind.SceneObject),
        new("scene.scale",T("拡縮","Scale","Escalar","缩放","크기"),DccSelectionKind.SceneObject),
        new("geo.sculpt",T("粘土スカルプト","Clay sculpt","Escultura de arcilla","黏土雕刻","점토 스컬프트"),DccSelectionKind.Geometry3D),
        new("geo.curve",T("カーブ描画","Draw curve","Dibujar curva","曲线绘制","곡선 그리기"),DccSelectionKind.Geometry3D),
        new("geo.csg",T("パーツ合体・くり抜き","Merge and cut parts","Unir y recortar piezas","零件合并与挖空","파츠 합치기·파내기"),DccSelectionKind.Geometry3D),
        new("mat.layer-add",T("材質レイヤーを追加","Add material layer","Añadir capa de material","添加材质层","재질 레이어 추가"),DccSelectionKind.Material),
        new("mat.open-graph",T("材質グラフを開く","Open material graph","Abrir grafo de material","打开材质图","재질 그래프 열기"),DccSelectionKind.Material),
        new("pixel.brush",T("ドット筆","Pixel brush","Pincel de píxel","像素画笔","도트 붓"),DccSelectionKind.Pixel2D),
        new("pixel.fill",T("塗りつぶし","Fill","Relleno","填充","채우기"),DccSelectionKind.Pixel2D),
        new("pixel.palette",T("パレット切替","Switch palette","Cambiar paleta","切换调色板","팔레트 전환"),DccSelectionKind.Pixel2D),
        new("rig.autorig",T("自動リグ","Auto rig","Rig automático","自动绑定","자동 리그"),DccSelectionKind.RigMotion),
        new("rig.preview-physics",T("物理プレビュー","Physics preview","Vista previa de física","物理预览","물리 미리보기"),DccSelectionKind.RigMotion),
        new("audio.piano-roll",T("ピアノロール","Piano roll","Piano roll","钢琴卷帘","피아노 롤"),DccSelectionKind.Audio),
        new("audio.hum-to-music",T("鼻歌から作曲","Compose from humming","Componer tarareando","哼唱作曲","콧노래로 작곡"),DccSelectionKind.Audio),
        new("seq.add-key",T("キー登録","Add key","Añadir clave","添加关键帧","키 등록"),DccSelectionKind.Sequencer),
        new("seq.export-video",T("高画質動画書き出し","Export high-quality video","Exportar vídeo de alta calidad","导出高画质视频","고화질 동영상 내보내기"),DccSelectionKind.Sequencer),
        new("vfx.particles",T("パーティクル","Particles","Partículas","粒子","파티클"),DccSelectionKind.VfxPhysics),
        new("vfx.destruction",T("破壊物理","Destruction physics","Física de destrucción","破坏物理","파괴 물리"),DccSelectionKind.VfxPhysics),
        new("vfx.fluid",T("流体・水しぶき","Fluids and splashes","Fluidos y salpicaduras","流体与水花","유체·물보라"),DccSelectionKind.VfxPhysics)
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
            throw new UnauthorizedAccessException(T("送る内容と金額を確かめて、承認してから実行してください。","Check what is sent and the cost, and approve before running.","Revise el contenido y el coste, y apruebe antes de ejecutar.","请确认发送内容和金额，批准后再执行。","보낼 내용과 금액을 확인하고 승인한 뒤 실행하세요."));
        }
        if(!string.Equals(Generator.ProviderName,Request.ProviderName,StringComparison.Ordinal)){
            throw new InvalidOperationException(T($"承認した送り先「{Request.ProviderName}」と、実際の送り先「{Generator.ProviderName}」が違います。",$"The approved destination “{Request.ProviderName}” differs from the actual destination “{Generator.ProviderName}”.",$"El destino aprobado «{Request.ProviderName}» difiere del destino real «{Generator.ProviderName}».",$"已批准的发送目标“{Request.ProviderName}”与实际目标“{Generator.ProviderName}”不一致。",$"승인한 보낼 곳 ‘{Request.ProviderName}’과(와) 실제 보낼 곳 ‘{Generator.ProviderName}’이(가) 다릅니다."));
        }
    }
    private static DccAssetProvenance RecordOf(DccExternalGenerationRequest Request,DateTimeOffset NowUtc)=>new(Request.ProviderName,Request.ModelName,Request.Prompt,Request.LicenseTerms,NowUtc);
}
