namespace AIGameEngine.Rendering.Pipeline;
/// <summary>
/// Stage の 1 フレームのパス（ADR-0087 §1-4）。L0 の実行器は <see cref="StagePipelinePlan.Passes"/> の順に記録する。
/// 各パスの中の「準備ができていなければ何もしない」判定（Lumen が使えるか、スキニングするメッシュがあるかなど）は実行器が持つ。
/// </summary>
public enum StagePass{
    /// <summary>スキニングの compute。</summary>
    Skinning,
    /// <summary>物体の表と材質の表を、このフレームの値で書く（ADR-0100 決定 2）。物体を描くどのパスよりも前。</summary>
    SceneUpload,
    /// <summary>Lumen を使うかの確定、影の時間の読み取り、光源と局所光の影の準備。</summary>
    FramePreparation,
    /// <summary>局所光の影のアトラス。</summary>
    ShadowAtlas,
    /// <summary>仮想影の準備と、影の時間の記録。</summary>
    VirtualShadows,
    /// <summary>フレームの定数（環境光、霧、深度、カメラプレビュー、露出、環境）。</summary>
    FrameConstants,
    /// <summary>自動露出の初期化（自動露出でなければ初期化済みの印を消す）。</summary>
    AutoExposureInitialize,
    /// <summary>グローバル距離場の更新。</summary>
    GlobalDistanceField,
    /// <summary>GI のプローブの撮影。</summary>
    GlobalIllumination,
    /// <summary>Lumen の GI と反射。</summary>
    Lumen,
    /// <summary>アンビエントオクルージョン。</summary>
    AmbientOcclusion,
    /// <summary>仮想ジオメトリの塊を、主ビューから見て物体ごとに計算シェーダーで選ぶ(ADR-0100 決定 3、M0130)。影・Lumen・主パス・カメラプレビューがこの選択で描くので、影より前。</summary>
    VirtualGeometrySelection,
    /// <summary>主パス（HDR の色と距離と深度を消して、物体を描く）。</summary>
    MainPass,
    /// <summary>影の比較表示の主パス（左右で影の方式を変えて描く）。</summary>
    ShadowComparison,
    /// <summary>空の合成。</summary>
    SkyComposite,
    /// <summary>デカールと半透明の表面を、対数の色へ混ぜる。</summary>
    BlendedSurfaces,
    /// <summary>自動露出の測光。</summary>
    ExposureMetering,
    /// <summary>Lumen の次フレーム用のシーン色の写しと、Lumen の可視化。</summary>
    LumenSceneCopy,
    /// <summary>別のカメラの絵を材質の画像へ描く。主な描画の描画先を、その前に借りる。</summary>
    SceneCaptures,
    /// <summary>画面の効果（体積の霧、被写界深度、動きのぶれ、広いにじみ、色の仕上げ）。</summary>
    ScreenEffects,
    /// <summary>主パスの後に compute が走ったら、主パスの束縛を戻す。</summary>
    RestoreMainBindings,
    /// <summary>カメラプレビュー。</summary>
    CameraPreviews,
    /// <summary>トーンマップとブルームでバックバッファへ描く。</summary>
    PostProcess,
    /// <summary>オーバーレイ。</summary>
    Overlay,
    /// <summary>描き終えた 3D の絵を取っておく（<see cref="StageSceneHold.Keep"/>）。</summary>
    KeepScene,
    /// <summary>取っておいた 3D の絵を敷く（<see cref="StageSceneHold.Show"/>）。3D を描くパスの代わり。</summary>
    HeldScene,
    /// <summary>画面レイヤー。</summary>
    ScreenLayer,
    /// <summary>検証用にバックバッファを読み戻しへ写し、表示できる状態にする。</summary>
    Capture,
    /// <summary>バックバッファを表示できる状態にする。</summary>
    PresentTransition,
}
/// <summary>ゲームを止める UI が開いている間の、3D の絵の扱い。</summary>
public enum StageSceneHold:byte{
    /// <summary>毎フレーム描く。</summary>
    None,
    /// <summary>描いて、その絵を取っておく。</summary>
    Keep,
    /// <summary>描かずに、取っておいた絵を敷く。</summary>
    Show,
}
/// <summary>計画を決める、描画面の今の状態。</summary>
/// <param name="PresentationMode">表示モード。</param>
/// <param name="HasSelection">選択の強調をする物体があるか。</param>
/// <param name="ShadowComparison">影の比較表示か。</param>
/// <param name="Atmosphere">物理空を合成するか。</param>
/// <param name="AutoExposure">自動露出か。</param>
/// <param name="Hold">3D の絵を描くか、取っておいた絵を使うか。</param>
/// <param name="RenderWidth">3D 内部描画バッファの幅（ピクセル）。</param>
/// <param name="RenderHeight">3D 内部描画バッファの高さ（ピクセル）。</param>
/// <param name="OutputWidth">出力バックバッファの幅（ピクセル）。</param>
/// <param name="OutputHeight">出力バックバッファの高さ（ピクセル）。</param>
/// <param name="ShadowAtlasSize">シャドウアトラスの幅（ピクセル）。</param>
/// <param name="ShadowAtlasHeight">シャドウアトラスの高さ（ピクセル）。段付きの影を細かくすると、幅より大きくなる。</param>
public readonly record struct StageFrameInputs(
    RenderPresentationMode PresentationMode,
    bool HasSelection,
    bool ShadowComparison,
    bool Atmosphere,
    bool AutoExposure,
    StageSceneHold Hold=StageSceneHold.None,
    uint RenderWidth=1,
    uint RenderHeight=1,
    uint OutputWidth=1,
    uint OutputHeight=1,
    uint ShadowAtlasSize=PhysicalShadowAtlasPlan.AtlasSizePixels,
    uint ShadowAtlasHeight=PhysicalShadowAtlasPlan.AtlasSizePixels);
/// <summary>計画のキャッシュのキー。</summary>
/// <param name="Inputs">描画面の今の状態。</param>
/// <param name="Capture">検証用にフレームを読み戻すか。</param>
public readonly record struct StagePipelinePlanKey(StageFrameInputs Inputs,bool Capture);
/// <summary>1 フレームで実行するパスの列と、主パスの PSO。</summary>
public sealed class StagePipelinePlan{
    internal StagePipelinePlan(StagePipelinePlanKey Key,StagePass[]Passes,StagePipelineDesc MainPipeline,RenderGraph Graph){
        this.Key=Key;
        this.Passes=Passes;
        this.MainPipeline=MainPipeline;
        this.Graph=Graph;
    }
    public StagePipelinePlanKey Key{get;}
    /// <summary>実行する順のパス。</summary>
    public IReadOnlyList<StagePass>Passes{get;}
    /// <summary>主パスと、主パスの後に戻す束縛の PSO。</summary>
    public StagePipelineDesc MainPipeline{get;}
    /// <summary>パスが読み書きする資源を実解像度で宣言して検証したグラフ。</summary>
    public RenderGraph Graph{get;}
}
/// <summary>
/// Stage のフレーム計画を作る（ADR-0087 §1-4 の StagePipelinePlanner）。M0120 の移行で、L0 の <c>StageRenderer.RenderFrame</c> が持っていた
/// パスの順と、主パスの PSO の選び方を移した。計画はキーごとに作り直さずに使い回す。
/// </summary>
public static class StagePipelinePlanner{
    private const int MaximumCachedPlans=256;
    private static readonly Lock Gate=new();
    private static readonly Dictionary<StagePipelinePlanKey,StagePipelinePlan>Cache=[];
    /// <summary>キーの計画を返す。同じキーなら同じインスタンス。</summary>
    public static StagePipelinePlan Build(in StagePipelinePlanKey Key){
        lock(Gate){
            if(Cache.TryGetValue(Key,out var Cached)){return Cached;}
            if(Cache.Count>=MaximumCachedPlans){
                Cache.Clear();
            }
            var Created=Create(Key);
            Cache.Add(Key,Created);
            return Created;
        }
    }
    /// <summary>主パスの PSO。ワイヤーフレームならワイヤーフレーム、照明以外の表示か選択があれば表示用、それ以外は照明済み。</summary>
    public static StagePipelineDesc SelectMainPipeline(in StageFrameInputs Inputs){
        if(Inputs.PresentationMode==RenderPresentationMode.Wireframe){
            return StagePipelines.Wireframe;
        }
        if(Inputs.PresentationMode!=RenderPresentationMode.Lit||Inputs.HasSelection){
            return StagePipelines.Presentation;
        }
        return StagePipelines.Lit;
    }
    private static StagePipelinePlan Create(in StagePipelinePlanKey Key){
        var Inputs=Key.Inputs;
        var Present=StagePass.PresentTransition;
        if(Key.Capture){Present=StagePass.Capture;}
        if(Inputs.Hold==StageSceneHold.Show){
            // 頂点と画像の送り込みは、描かないフレームでも要る。止めると、動き出した時に古い値で描く。
            StagePass[]Held=[StagePass.Skinning,StagePass.SceneUpload,StagePass.HeldScene,StagePass.ScreenLayer,Present];
            return new StagePipelinePlan(Key,Held,SelectMainPipeline(Inputs),Declare(Held,Inputs));
        }
        var MainPass=StagePass.MainPass;
        if(Inputs.ShadowComparison){MainPass=StagePass.ShadowComparison;}
        List<StagePass>Passes=[
            StagePass.Skinning,
            StagePass.SceneUpload,
            StagePass.VirtualGeometrySelection,
            StagePass.FramePreparation,
            StagePass.ShadowAtlas,
            StagePass.VirtualShadows,
            StagePass.FrameConstants,
            StagePass.AutoExposureInitialize,
            StagePass.GlobalDistanceField,
            StagePass.GlobalIllumination,
            StagePass.Lumen,
            StagePass.AmbientOcclusion,
            StagePass.SceneCaptures,
            MainPass,
        ];
        if(Inputs.Atmosphere){Passes.Add(StagePass.SkyComposite);}
        Passes.Add(StagePass.BlendedSurfaces);
        if(Inputs.AutoExposure){Passes.Add(StagePass.ExposureMetering);}
        Passes.AddRange([
            StagePass.LumenSceneCopy,
            StagePass.ScreenEffects,
            StagePass.RestoreMainBindings,
            StagePass.CameraPreviews,
            StagePass.PostProcess,
            StagePass.Overlay,
        ]);
        if(Inputs.Hold==StageSceneHold.Keep){Passes.Add(StagePass.KeepScene);}
        Passes.AddRange([StagePass.ScreenLayer,Present]);
        var Array=Passes.ToArray();
        return new StagePipelinePlan(Key,Array,SelectMainPipeline(Inputs),Declare(Array,Inputs));
    }
    /// <summary>パスが読み書きする資源を実解像度と実フォーマットで宣言し、依存と遷移計画を検証する。</summary>
    private static RenderGraph Declare(StagePass[]Passes,in StageFrameInputs Inputs){
        RenderGraphBuilder Builder=new();
        var RenderWidth=Math.Max(1u,Inputs.RenderWidth);
        var RenderHeight=Math.Max(1u,Inputs.RenderHeight);
        var OutputWidth=Math.Max(1u,Inputs.OutputWidth);
        var OutputHeight=Math.Max(1u,Inputs.OutputHeight);
        var ShadowSize=Math.Max(1u,Inputs.ShadowAtlasSize);
        var ShadowHeight=Math.Max(1u,Inputs.ShadowAtlasHeight);
        // 使わない資源を登録すると検証で誤りになる。使うパスが来た時に登録する。
        var HdrDesc=RenderResourceDescriptor.Texture(RenderWidth,RenderHeight,"rgba16f");
        var BackBufferDesc=RenderResourceDescriptor.Texture(OutputWidth,OutputHeight,"rgba8");
        var ShadowAtlas=new Lazy<RenderResourceHandle<StageShadowAtlasResource>>(()=>Builder.Import<StageShadowAtlasResource>("ShadowAtlas",RenderResourceDescriptor.Texture(ShadowSize,ShadowHeight,"d32")));
        var LumenHistory=new Lazy<RenderResourceHandle<StageLumenHistoryResource>>(()=>Builder.Import<StageLumenHistoryResource>("LumenHistory",HdrDesc));
        var Exposure=new Lazy<RenderResourceHandle<StageExposureResource>>(()=>Builder.Import<StageExposureResource>("Exposure",RenderResourceDescriptor.Buffer(16)));
        var HdrColor=new Lazy<RenderResourceHandle<StageHdrColorResource>>(()=>Builder.Import<StageHdrColorResource>("HdrColor",HdrDesc));
        var SceneDistance=new Lazy<RenderResourceHandle<StageSceneDistanceResource>>(()=>Builder.Import<StageSceneDistanceResource>("SceneDistance",RenderResourceDescriptor.Texture(RenderWidth,RenderHeight,"r32f")));
        var Depth=new Lazy<RenderResourceHandle<StageDepthResource>>(()=>Builder.Import<StageDepthResource>("Depth",RenderResourceDescriptor.Texture(RenderWidth,RenderHeight,"d32")));
        var BackBuffer=new Lazy<RenderResourceHandle<StageBackBufferResource>>(()=>Builder.Import<StageBackBufferResource>("BackBuffer",BackBufferDesc));
        var HeldScene=new Lazy<RenderResourceHandle<StageHeldSceneResource>>(()=>Builder.Import<StageHeldSceneResource>("HeldScene",BackBufferDesc));
        RenderPassHandle?Previous=null;
        foreach(var Pass in Passes){
            var Handle=Builder.AddPass(Pass.ToString(),Setup=>{
                switch(Pass){
                    case StagePass.ShadowAtlas:
                    case StagePass.VirtualShadows:
                        Setup.ReadWrite(ShadowAtlas.Value);
                        break;
                    case StagePass.AutoExposureInitialize:
                    case StagePass.ExposureMetering:
                        Setup.ReadWrite(Exposure.Value);
                        if(Pass==StagePass.ExposureMetering){Setup.Read(HdrColor.Value);}
                        break;
                    case StagePass.Lumen:
                        Setup.ReadWrite(LumenHistory.Value);
                        break;
                    case StagePass.SceneCaptures:
                    case StagePass.MainPass:
                    case StagePass.ShadowComparison:
                        Setup.Read(ShadowAtlas.Value);
                        Setup.Read(LumenHistory.Value);
                        Setup.Write(HdrColor.Value);
                        Setup.Write(SceneDistance.Value);
                        Setup.Write(Depth.Value);
                        break;
                    case StagePass.SkyComposite:
                    case StagePass.BlendedSurfaces:
                    case StagePass.ScreenEffects:
                        Setup.Read(SceneDistance.Value);
                        Setup.ReadWrite(HdrColor.Value);
                        break;
                    case StagePass.LumenSceneCopy:
                        Setup.Read(HdrColor.Value);
                        Setup.ReadWrite(LumenHistory.Value);
                        break;
                    case StagePass.CameraPreviews:
                        Setup.ReadWrite(HdrColor.Value);
                        Setup.ReadWrite(Depth.Value);
                        break;
                    case StagePass.PostProcess:
                        Setup.Read(HdrColor.Value);
                        Setup.Write(BackBuffer.Value);
                        break;
                    case StagePass.KeepScene:
                        Setup.Read(BackBuffer.Value);
                        Setup.Write(HeldScene.Value);
                        break;
                    case StagePass.HeldScene:
                        Setup.Read(HeldScene.Value);
                        Setup.Write(BackBuffer.Value);
                        break;
                    case StagePass.Overlay:
                    case StagePass.ScreenLayer:
                    case StagePass.Capture:
                    case StagePass.PresentTransition:
                        Setup.ReadWrite(BackBuffer.Value);
                        break;
                }
                if(Previous is{}Before){Setup.DependsOn(Before);}
            });
            Previous=Handle;
        }
        return Builder.Compile();
    }
    private readonly struct StageShadowAtlasResource;
    private readonly struct StageLumenHistoryResource;
    private readonly struct StageExposureResource;
    private readonly struct StageHdrColorResource;
    private readonly struct StageSceneDistanceResource;
    private readonly struct StageDepthResource;
    private readonly struct StageBackBufferResource;
    private readonly struct StageHeldSceneResource;
}
