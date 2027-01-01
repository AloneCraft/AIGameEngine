namespace AIGameEngine.Rendering.Pipeline;
/// <summary>Stage の描画パスが使うルート署名。L0 が D3D12 のルート署名へ対応付ける。</summary>
public enum StageRootSignature{
    /// <summary>物体の描画とオーバーレイ（フレーム・物体の定数、材質、光源、影、GI）。</summary>
    Main,
    /// <summary>影のアトラス（フレーム・物体の定数だけ）。</summary>
    Shadow,
    /// <summary>ポストプロセス（シーン色のテクスチャ 1 つと定数 4 つ）。</summary>
    PostProcess,
    /// <summary>画面レイヤー（ポストプロセスと同じ形で、頂点入力あり）。</summary>
    Screen,
}
/// <summary>頂点の入力の形式。</summary>
public enum StageInputLayout{
    /// <summary>頂点バッファを使わない（全画面の三角形）。</summary>
    None,
    /// <summary>位置・法線・接線・UV（Stage のメッシュの頂点）。</summary>
    Mesh,
    /// <summary>位置と色（オーバーレイ）。</summary>
    OverlayColor,
    /// <summary>画面上の位置・UV・色（画面レイヤー）。</summary>
    Screen,
    /// <summary>位置と、2 本目の頂点の列にある前のフレームの位置（動きのぶれ）。</summary>
    MeshMotion,
    /// <summary><see cref="Mesh"/> と、2 本目の頂点の列にある前のフレームの位置（材質の計算が頂点を動かす物の動き）。</summary>
    MeshWithEarlier,
}
/// <summary>三角形を塗るか、辺だけを描くか。</summary>
public enum StageFillMode{
    Solid,
    Wireframe,
}
/// <summary>図形の種類。</summary>
public enum StagePrimitiveTopology{
    Triangle,
    Line,
}
/// <summary>描き込む先の組。</summary>
public enum StageRenderTargets{
    /// <summary>色を書かない（深度だけ）。</summary>
    None,
    /// <summary>HDR のシーン色と、カメラからの距離。</summary>
    SceneColorAndDistance,
    /// <summary>Lumen の表面の前処理（法線と距離）。</summary>
    LumenSurface,
    /// <summary>Lumen のカード撮影（アルベド・法線・発光）。</summary>
    LumenCard,
    /// <summary>見える面の材質の値（色と金属らしさ、向きと粗さ、奥行き）。</summary>
    SurfaceValues,
    /// <summary>表示するバックバッファ。</summary>
    BackBuffer,
    /// <summary>画面の効果の途中の画像（霧の光、物の動き）。</summary>
    ScreenEffect,
    /// <summary>材質の計算で描く画像（<see cref="RenderCanvasDraw"/>）。16 ビット小数。</summary>
    Canvas,
}
/// <summary>深度バッファ。</summary>
public enum StageDepthTarget{
    None,
    /// <summary>主パスの深度。</summary>
    Scene,
    /// <summary>影のアトラスの深度。</summary>
    ShadowAtlas,
}
/// <summary>色の混ぜ方。</summary>
public enum StageBlend{
    /// <summary>上書き。</summary>
    Opaque,
    /// <summary>ストレートアルファで重ね、アルファは「1 と 1−元のアルファ」で合成する（オーバーレイ）。</summary>
    AlphaOver,
    /// <summary>ストレートアルファで重ね、バックバッファのアルファはそのまま残す（画面レイヤー）。</summary>
    AlphaOverKeepingFrameAlpha,
    /// <summary>元の色を足す。アルファはそのまま残す。</summary>
    Add,
    /// <summary>元の色を掛ける。アルファはそのまま残す。</summary>
    Multiply,
    /// <summary>濃さを掛け終えた色を重ねる。</summary>
    PremultipliedOver,
}
/// <summary>
/// Stage の PSO（GPU へ渡す描き方の設定の束）を値で表す（ADR-0087 §1-4）。値が等しければ同じ PSO で、L0 の PSO のキャッシュのキーになる。
/// 入口名は Stage のシェーダー成果物のエントリー名（<c>ShaderArtifactAbi</c>）。
/// </summary>
/// <param name="VertexEntry">頂点シェーダーのエントリー名。</param>
/// <param name="PixelEntry">ピクセルシェーダーのエントリー名。深度だけのパスでは null。</param>
/// <param name="RootSignature">ルート署名。</param>
/// <param name="InputLayout">頂点の入力の形式。</param>
/// <param name="Fill">塗りか線か。</param>
/// <param name="Topology">図形の種類。</param>
/// <param name="Targets">描き込む先の組。</param>
/// <param name="WriteSceneDistance">シーン色と距離へ描くとき、距離も書くか。カメラプレビューと観察ビューは書かない。</param>
/// <param name="DepthClip">深度のクリップをするか。物体の描画は対数深度のため行わない。</param>
/// <param name="Depth">深度バッファ。</param>
/// <param name="DepthTest">深度の比較と書き込みをするか。</param>
/// <param name="Blend">色の混ぜ方。</param>
/// <param name="Program">材質の計算の番号（描画器が付ける、1 から）。0 なら Stage のシェーダー。</param>
public readonly record struct StagePipelineDesc(
    string VertexEntry,
    string?PixelEntry,
    StageRootSignature RootSignature,
    StageInputLayout InputLayout,
    StageFillMode Fill,
    StagePrimitiveTopology Topology,
    StageRenderTargets Targets,
    bool WriteSceneDistance,
    bool DepthClip,
    StageDepthTarget Depth,
    bool DepthTest,
    StageBlend Blend,
    int Program=0);
/// <summary>Stage が使う PSO の一覧。L0 は起動時とシェーダー成果物の再読み込み時に、ここにあるものをすべて作る。</summary>
public static class StagePipelines{
    private static StagePipelineDesc Mesh(string PixelEntry,StageFillMode Fill=StageFillMode.Solid,string VertexEntry="VSMain",StageRenderTargets Targets=StageRenderTargets.SceneColorAndDistance,bool WriteSceneDistance=true)=>
        new(VertexEntry,PixelEntry,StageRootSignature.Main,StageInputLayout.Mesh,Fill,StagePrimitiveTopology.Triangle,Targets,WriteSceneDistance,DepthClip:false,StageDepthTarget.Scene,DepthTest:true,StageBlend.Opaque);
    private static StagePipelineDesc Overlay(StagePrimitiveTopology Topology)=>
        new("OverlayVSMain","OverlayPSMain",StageRootSignature.Main,StageInputLayout.OverlayColor,StageFillMode.Solid,Topology,StageRenderTargets.BackBuffer,WriteSceneDistance:true,DepthClip:true,StageDepthTarget.Scene,DepthTest:false,StageBlend.AlphaOver);
    /// <summary>照明済みの通常の描画。</summary>
    public static StagePipelineDesc Lit{get;}=Mesh("PSMain");
    /// <summary>表示モード（アルベド・法線など）と選択の強調。</summary>
    public static StagePipelineDesc Presentation{get;}=Mesh("PreviewPSMain");
    /// <summary>ワイヤーフレーム表示。</summary>
    public static StagePipelineDesc Wireframe{get;}=Mesh("PreviewPSMain",StageFillMode.Wireframe);
    /// <summary>カメラプレビュー（距離を書かない）。</summary>
    public static StagePipelineDesc CameraPreview{get;}=Mesh("PreviewCleanPSMain",WriteSceneDistance:false);
    /// <summary>カメラプレビューのワイヤーフレーム。</summary>
    public static StagePipelineDesc CameraPreviewWireframe{get;}=Mesh("PreviewCleanPSMain",StageFillMode.Wireframe,WriteSceneDistance:false);
    /// <summary>観察ビュー（距離を書かない）。</summary>
    public static StagePipelineDesc Observer{get;}=Mesh("PreviewCleanPSMain",VertexEntry:"ObserverVSMain",WriteSceneDistance:false);
    /// <summary>観察ビューのワイヤーフレーム。</summary>
    public static StagePipelineDesc ObserverWireframe{get;}=Mesh("PreviewCleanPSMain",StageFillMode.Wireframe,VertexEntry:"ObserverVSMain",WriteSceneDistance:false);
    /// <summary>Lumen の表面の前処理。</summary>
    public static StagePipelineDesc LumenSurface{get;}=Mesh("SurfacePrepassPSMain",Targets:StageRenderTargets.LumenSurface);
    /// <summary>Lumen のカード撮影。</summary>
    public static StagePipelineDesc LumenCard{get;}=Mesh("LumenCardPSMain",Targets:StageRenderTargets.LumenCard);
    /// <summary>見える面の材質の値（<see cref="GpuSurfaces"/>）。</summary>
    public static StagePipelineDesc Values{get;}=Mesh("ValuesPSMain",Targets:StageRenderTargets.SurfaceValues);
    /// <summary>オーバーレイの三角形。</summary>
    public static StagePipelineDesc OverlayTriangles{get;}=Overlay(StagePrimitiveTopology.Triangle);
    /// <summary>オーバーレイの線。</summary>
    public static StagePipelineDesc OverlayLines{get;}=Overlay(StagePrimitiveTopology.Line);
    /// <summary>影のアトラス（深度だけ）。</summary>
    public static StagePipelineDesc Shadow{get;}=new("VSShadowMain","ShadowPSMain",StageRootSignature.Shadow,StageInputLayout.Mesh,StageFillMode.Solid,StagePrimitiveTopology.Triangle,StageRenderTargets.None,WriteSceneDistance:true,DepthClip:true,StageDepthTarget.ShadowAtlas,DepthTest:true,StageBlend.Opaque);
    /// <summary>トーンマップとブルーム。</summary>
    public static StagePipelineDesc PostProcess{get;}=new("FullscreenVS","PostProcessPS",StageRootSignature.PostProcess,StageInputLayout.None,StageFillMode.Solid,StagePrimitiveTopology.Triangle,StageRenderTargets.BackBuffer,WriteSceneDistance:true,DepthClip:true,StageDepthTarget.None,DepthTest:false,StageBlend.Opaque);
    /// <summary>画面レイヤー（文字と画像）。</summary>
    public static StagePipelineDesc Screen{get;}=new("ScreenVSMain","ScreenPSMain",StageRootSignature.Screen,StageInputLayout.Screen,StageFillMode.Solid,StagePrimitiveTopology.Triangle,StageRenderTargets.BackBuffer,WriteSceneDistance:true,DepthClip:true,StageDepthTarget.None,DepthTest:false,StageBlend.AlphaOverKeepingFrameAlpha);
    /// <summary>仮想ジオメトリの頂点シェーダーのエントリー名(ADR-0100 決定 3、M0130)。</summary>
    public const string VirtualGeometryVertexEntry="VirtualGeometryVSMain";
    /// <summary>仮想ジオメトリの、影の深さだけを描く頂点シェーダーのエントリー名(M0130 単位 5)。</summary>
    public const string VirtualGeometryShadowVertexEntry="VirtualGeometryShadowVSMain";
    /// <summary>
    /// 仮想ジオメトリで描く変種。頂点シェーダーだけを差し替え(<c>VSMain</c> → <see cref="VirtualGeometryVertexEntry"/>、<c>VSShadowMain</c> →
    /// <see cref="VirtualGeometryShadowVertexEntry"/>)、頂点の入力を使わない(頂点は塊の番号と頂点の番号から構造化バッファで引く)。
    /// 画素シェーダーと描き込む先は元の設定のまま。ほかの頂点シェーダー(観察者の表示など)には変種が無いので null。
    /// </summary>
    public static StagePipelineDesc?VirtualGeometry(in StagePipelineDesc Desc)=>Desc.VertexEntry switch{
        "VSMain"=>Desc with{VertexEntry=VirtualGeometryVertexEntry,InputLayout=StageInputLayout.None},
        "VSShadowMain"=>Desc with{VertexEntry=VirtualGeometryShadowVertexEntry,InputLayout=StageInputLayout.None},
        _=>null,
    };
    private static StagePipelineDesc VirtualGeometryOf(in StagePipelineDesc Desc)=>VirtualGeometry(Desc)??throw new InvalidOperationException("The pipeline has no virtual geometry variant.");
    /// <summary>照明済みの通常の描画の、仮想ジオメトリの変種。</summary>
    public static StagePipelineDesc VirtualGeometryLit{get;}=VirtualGeometryOf(Lit);
    /// <summary>表示モードの、仮想ジオメトリの変種。</summary>
    public static StagePipelineDesc VirtualGeometryPresentation{get;}=VirtualGeometryOf(Presentation);
    /// <summary>ワイヤーフレームの、仮想ジオメトリの変種。</summary>
    public static StagePipelineDesc VirtualGeometryWireframe{get;}=VirtualGeometryOf(Wireframe);
    /// <summary>カメラプレビューの、仮想ジオメトリの変種(主ビューで選んだ塊を描く)。</summary>
    public static StagePipelineDesc VirtualGeometryCameraPreview{get;}=VirtualGeometryOf(CameraPreview);
    /// <summary>カメラプレビューのワイヤーフレームの、仮想ジオメトリの変種。</summary>
    public static StagePipelineDesc VirtualGeometryCameraPreviewWireframe{get;}=VirtualGeometryOf(CameraPreviewWireframe);
    /// <summary>Lumen の画面の下書きの、仮想ジオメトリの変種。</summary>
    public static StagePipelineDesc VirtualGeometryLumenSurface{get;}=VirtualGeometryOf(LumenSurface);
    /// <summary>Lumen のカード撮影の、仮想ジオメトリの変種(代理メッシュ = 根の段の塊を描く)。</summary>
    public static StagePipelineDesc VirtualGeometryLumenCard{get;}=VirtualGeometryOf(LumenCard);
    /// <summary>影の、仮想ジオメトリの変種(主ビューで選んだ塊を描く)。</summary>
    public static StagePipelineDesc VirtualGeometryShadow{get;}=VirtualGeometryOf(Shadow);
    /// <summary>
    /// 特別な表面（<see cref="StageSurface"/>）の不透明な物体を描く変種。描き込む先は元の設定のまま、画素シェーダー（影では頂点シェーダーも）を差し替える。
    /// 線だけの表示や観察ビューには変種が無いので null（普通の表面として描く）。
    /// </summary>
    public static StagePipelineDesc?Surface(in StagePipelineDesc Desc)=>(Desc.VertexEntry,Desc.PixelEntry,Desc.Fill) switch{
        ("VSMain","PSMain" or "PreviewPSMain" or "PreviewCleanPSMain",StageFillMode.Solid)=>Desc with{PixelEntry="SurfacePSMain"},
        ("VSMain","SurfacePrepassPSMain",StageFillMode.Solid)=>Desc with{PixelEntry="SurfaceNormalPSMain"},
        ("VSMain","ValuesPSMain",StageFillMode.Solid)=>Desc with{PixelEntry="SurfaceValuesPSMain"},
        ("VSShadowMain","ShadowPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="SurfaceShadowVSMain",PixelEntry="SurfaceShadowPSMain"},
        _=>null,
    };
    /// <summary>
    /// 材質の計算 <paramref name="Program"/> で描く変種。描き込む先は元の設定のまま、頂点と画素の両方のシェーダーを、その材質の物に差し替える。
    /// 線だけの表示や観察ビューには変種が無いので null。初めて使うときに作る。
    /// </summary>
    public static StagePipelineDesc?MaterialProgram(in StagePipelineDesc Desc,int Program)=>(Desc.VertexEntry,Desc.PixelEntry,Desc.Fill) switch{
        ("VSMain","PSMain" or "PreviewPSMain" or "PreviewCleanPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramVSMain",PixelEntry="ProgramPSMain",Program=Program},
        ("VSMain","SurfacePrepassPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramVSMain",PixelEntry="ProgramNormalPSMain",Program=Program},
        ("VSMain","LumenCardPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramVSMain",PixelEntry="ProgramCardPSMain",Program=Program},
        ("VSMain","ValuesPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramVSMain",PixelEntry="ProgramValuesPSMain",Program=Program},
        ("VSMain","BlendPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramVSMain",PixelEntry="ProgramBlendPSMain",Program=Program},
        ("VSShadowMain","ShadowPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramShadowVSMain",PixelEntry="ProgramShadowPSMain",Program=Program},
        ("ObjectMotionVSMain","ObjectMotionPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="ProgramMotionVSMain",PixelEntry="ProgramMotionPSMain",InputLayout=StageInputLayout.MeshWithEarlier,Program=Program},
        _=>null,
    };
    /// <summary>材質の計算 <paramref name="Program"/> で、画像へ四角形を描く（<see cref="RenderCanvasDraw"/>）。初めて使うときに作る。</summary>
    public static StagePipelineDesc Canvas(int Program,ShaderArtifacts.MaterialProgramBlend Blend)=>new("ProgramCanvasVSMain","ProgramCanvasPSMain",StageRootSignature.Main,StageInputLayout.None,StageFillMode.Solid,
        StagePrimitiveTopology.Triangle,StageRenderTargets.Canvas,WriteSceneDistance:false,DepthClip:true,StageDepthTarget.None,DepthTest:false,Blend switch{
            ShaderArtifacts.MaterialProgramBlend.Opaque or ShaderArtifacts.MaterialProgramBlend.Masked=>StageBlend.Opaque,
            ShaderArtifacts.MaterialProgramBlend.Additive=>StageBlend.Add,
            ShaderArtifacts.MaterialProgramBlend.Modulate=>StageBlend.Multiply,
            ShaderArtifacts.MaterialProgramBlend.Premultiplied=>StageBlend.PremultipliedOver,
            _=>StageBlend.AlphaOver,
        },Program);
    /// <summary>
    /// 輪郭線を描く変種。形を膨らませる頂点シェーダーに替え、裏の面だけを描く。描き込む先は元の設定のまま。
    /// 線を描かない描画（影、深度の下書き、カードの撮影、観察ビューなど）では null。
    /// </summary>
    public static StagePipelineDesc?Outline(in StagePipelineDesc Desc)=>(Desc.VertexEntry,Desc.PixelEntry,Desc.Fill) switch{
        ("VSMain","PSMain" or "PreviewPSMain" or "PreviewCleanPSMain",StageFillMode.Solid)=>Desc with{VertexEntry="OutlineVSMain",PixelEntry="OutlinePSMain"},
        _=>null,
    };
    private static StagePipelineDesc OutlineOf(in StagePipelineDesc Desc)=>Outline(Desc)??throw new InvalidOperationException("The pipeline has no outline variant.");
    private static StagePipelineDesc SurfaceOf(in StagePipelineDesc Desc)=>Surface(Desc)??throw new InvalidOperationException("The pipeline has no surface variant.");
    /// <summary>照明済みの描画の、特別な表面の変種。</summary>
    public static StagePipelineDesc SurfaceLit{get;}=SurfaceOf(Lit);
    /// <summary>照明済みの描画の、輪郭線。</summary>
    public static StagePipelineDesc OutlineLit{get;}=OutlineOf(Lit);
    /// <summary>カメラプレビューの、輪郭線。</summary>
    public static StagePipelineDesc OutlineCameraPreview{get;}=OutlineOf(CameraPreview);
    /// <summary>カメラプレビューの、特別な表面の変種。</summary>
    public static StagePipelineDesc SurfaceCameraPreview{get;}=SurfaceOf(CameraPreview);
    /// <summary>Lumen の画面の下書きの、特別な表面の変種。</summary>
    public static StagePipelineDesc SurfaceLumenSurface{get;}=SurfaceOf(LumenSurface);
    /// <summary>見える面の材質の値の、特別な表面の変種。</summary>
    public static StagePipelineDesc SurfaceValues{get;}=SurfaceOf(Values);
    /// <summary>見える面の材質の値の、仮想ジオメトリの変種（代理メッシュを描く）。</summary>
    public static StagePipelineDesc VirtualGeometryValues{get;}=VirtualGeometryOf(Values);
    /// <summary>抜いた所を通す影。</summary>
    public static StagePipelineDesc SurfaceShadow{get;}=SurfaceOf(Shadow);
    /// <summary>半透明とデカール。描画先も深度も使わず、画素シェーダーが対数の色を読んで混ぜて書く。</summary>
    public static StagePipelineDesc Blend{get;}=Lit with{PixelEntry="BlendPSMain",Targets=StageRenderTargets.None,Depth=StageDepthTarget.None,DepthTest=false};
    /// <summary>GPU の粒子。頂点は値の置き場から作る。</summary>
    public static StagePipelineDesc Particles{get;}=Blend with{VertexEntry="ParticleVSMain",PixelEntry="ParticlePSMain",InputLayout=StageInputLayout.None};
    /// <summary>粒ごとに置く不透明な形。頂点は値の置き場から作り、色、距離、深度を書く。</summary>
    public static StagePipelineDesc ParticleMeshes{get;}=Lit with{VertexEntry="ParticleMeshVSMain",PixelEntry="ParticleMeshPSMain",InputLayout=StageInputLayout.None};
    /// <summary>煙と炎の箱。値の置き場と、混ぜ方は粒子と同じ。</summary>
    public static StagePipelineDesc Gas{get;}=Particles with{VertexEntry="GasVSMain",PixelEntry="GasPSMain"};
    /// <summary>水の箱。箱の形と値の置き場は、煙と同じ。</summary>
    public static StagePipelineDesc Liquid{get;}=Gas with{PixelEntry="LiquidPSMain"};
    /// <summary>体積の霧の光を、半分の大きさの画像へ描く。</summary>
    public static StagePipelineDesc VolumetricFog{get;}=Blend with{VertexEntry="FullscreenVS",PixelEntry="VolumetricFogPSMain",InputLayout=StageInputLayout.None,Targets=StageRenderTargets.ScreenEffect};
    /// <summary>動いた物の、画面の上の動きを描く。</summary>
    public static StagePipelineDesc ObjectMotion{get;}=Blend with{VertexEntry="ObjectMotionVSMain",PixelEntry="ObjectMotionPSMain",InputLayout=StageInputLayout.MeshMotion,Targets=StageRenderTargets.ScreenEffect};
    /// <summary>別のカメラの絵を、材質の画像へ写す。</summary>
    public static StagePipelineDesc SceneCaptureCopy{get;}=PostProcess with{PixelEntry="SceneCaptureCopyPS"};
    /// <summary>画面 UI の絵を、材質の画像へ描く。画像のアルファに、重ねた濃さを残す。</summary>
    public static StagePipelineDesc ScreenPanel{get;}=Screen with{Blend=StageBlend.AlphaOver};
    /// <summary>作る PSO のすべて。重複は無い。</summary>
    public static IReadOnlyList<StagePipelineDesc>All{get;}=[Lit,Presentation,Wireframe,CameraPreview,CameraPreviewWireframe,Observer,ObserverWireframe,LumenSurface,LumenCard,OverlayTriangles,OverlayLines,Shadow,PostProcess,Screen,VirtualGeometryLit,VirtualGeometryPresentation,VirtualGeometryWireframe,
        VirtualGeometryCameraPreview,VirtualGeometryCameraPreviewWireframe,VirtualGeometryLumenSurface,VirtualGeometryLumenCard,VirtualGeometryShadow,
        SurfaceLit,OutlineLit,OutlineCameraPreview,SurfaceCameraPreview,SurfaceLumenSurface,SurfaceShadow,Blend,Particles,ParticleMeshes,Gas,Liquid,VolumetricFog,ObjectMotion,SceneCaptureCopy,ScreenPanel,Values,SurfaceValues,VirtualGeometryValues];
}
