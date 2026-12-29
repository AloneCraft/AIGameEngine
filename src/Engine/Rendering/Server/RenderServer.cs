using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.Rendering.Backend;
using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Rendering;

namespace CSharpGameEngine.Rendering.Server;

/// <summary>送信済みフレーム状態、名簿アーティファクト、デバイス世代の回復処理を所有する。</summary>
public sealed class RenderServer:IDisposable,IScreenSurface {
    private static readonly StableId RecoveryArtifactNamespace=
        StableId.Parse("ef11e972-e4bd-5127-82a4-7f52175f9d48");
    private readonly IStageRenderBackendFactory Factory;
    // デバイス消失後にレンダラーを再構築するための名簿。Create に渡された初期値から始まり、AddMesh、
    // AddMaterial、AddObject で増える。削除済みオブジェクトもスロットを保持し、Removed として印を付けるため、呼び出し側が保持するすべてのインデックスは変わらない（M0105）。
    private readonly List<StageMeshCreateInfo>Meshes;
    private readonly List<StageMaterialCreateInfo>Materials;
    private readonly List<StageObjectCreateInfo>Objects;
    private bool ObjectRosterArtifactStale;
    /// <summary>差し替えた材質のうち、復元用の識別情報をまだ作り直していないもの。</summary>
    private readonly HashSet<int>StaleMaterialArtifacts=[];
    private readonly RenderDeviceLifecycle Lifecycle;
    private RenderFrameState PendingFrame;
    private RenderFrameState CompletedFrame;
    private StagePipelinePlan?CurrentPipelineValue;
    /// <summary>光源の提出、そのフレームごとの持続の規則、計画（M0120 単位 5b）。デバイスを作り直すときは、新しいバックエンドと同じく作り直して記録を再生する。</summary>
    private StageLightSubmissions Lights=new();
    private IStageShaderArtifact AppliedShaderPackage;
    private IStageRenderBackend?Renderer;
    private ulong FenceBase;
    private ulong LastCompletedFence;
    private int Width;
    private int Height;

    private RenderServer(
        IStageRenderBackendFactory Factory,int Width,int Height,StageMeshCreateInfo[]Meshes,
        StageMaterialCreateInfo[]Materials,StageObjectCreateInfo[]Objects,
        IStageRenderBackend Renderer,AssetArtifactReference[]ArtifactClosure){
        this.Factory=Factory;
        this.Width=Width;
        this.Height=Height;
        this.Meshes=[.. Meshes];
        this.Materials=[.. Materials];
        this.Objects=[.. Objects];
        this.Renderer=Renderer;
        this.AppliedShaderPackage=Renderer.LastKnownGoodShaderArtifact;
        this.Lifecycle=new RenderDeviceLifecycle(ArtifactClosure);
        this.PendingFrame=new RenderFrameState(Objects.Length+StageRenderLimits.DynamicObjectHeadroom);
        this.CompletedFrame=new RenderFrameState(Objects.Length+StageRenderLimits.DynamicObjectHeadroom);
    }

    public RenderDeviceSnapshot DeviceSnapshot=>this.Lifecycle.Snapshot;
    public static PixelColor ClearColor=>StageRenderDefaults.ClearColor;
    public static bool ShaderHotReloadEnabled=>StageRuntimeCapabilities.ShaderHotReloadEnabled;
    public string AdapterDescription=>this.Backend.AdapterDescription;
    public bool IsWarp=>this.Backend.IsWarp;
    public bool DebugLayerEnabled=>this.Backend.DebugLayerEnabled;
    public bool GpuBasedValidationEnabled=>this.Backend.GpuBasedValidationEnabled;
    public IReadOnlyList<RenderDeviceMessage>DebugMessages=>this.Backend.DebugMessages;
    public int ErrorOrWorseMessageCount=>this.Backend.ErrorOrWorseMessageCount;
    public bool ShaderArtifactLoaded=>this.Backend.ShaderArtifactLoaded;
    public string ShaderSemanticHash=>this.Backend.ShaderSemanticHash;
    public IReadOnlyList<string>ShaderArtifactDiagnostics=>this.Backend.ShaderArtifactDiagnostics;
    public uint FramesRendered=>this.Backend.FramesRendered;
    public ulong CompletedFence=>this.LastCompletedFence;
    public int ResidentMaterialTextureCount=>this.Backend.ResidentMaterialTextureCount;
    public int ResidentScreenTextureCount=>this.Backend.ResidentScreenTextureCount;
    public PixelReadbackResult?LastCapturedFrame=>this.Backend.LastCapturedFrame;
    /// <summary>直前のフレームで実行した計画（ADR-0087 §1-4）。まだ描いていなければ null。</summary>
    public StagePipelinePlan?CurrentPipeline=>this.CurrentPipelineValue;
    public int SurfaceWidth=>this.Width;
    public int SurfaceHeight=>this.Height;
    /// <summary>作成時または追加時にレンダラーが保持するすべてのメッシュ。メッシュのインデックスはサーバーの存続中有効。</summary>
    public int MeshCount=>this.Meshes.Count;
    /// <summary>作成時または追加時にレンダラーが保持するすべてのマテリアル。</summary>
    public int MaterialCount=>this.Materials.Count;
    /// <summary><see cref="AddMaterial"/> がさらに受け付けられるマテリアル数。</summary>
    public int FreeMaterialSlots=>this.Backend.FreeMaterialSlots;
    /// <summary>現在描画中のオブジェクト数（削除済みのものは含めない）。</summary>
    public int ActiveObjectCount=>this.Backend.ActiveObjectCount;
    /// <summary>距離場を持つメッシュと、前フレームのグローバル距離場に含まれていたオブジェクト（ADR-0078/M0110）。</summary>
    public int DistanceFieldMeshCount=>this.Backend.DistanceFieldMeshCount;
    public int DistanceFieldObjectCount=>this.Backend.DistanceFieldObjectCount;
    /// <summary>
    /// 動的ライティングのアダプター側品質（ADR-0078/M0111）。Lumen GI と反射は High または Epic で動作する。既定値はアダプターの値（
    /// <see cref="RenderScalability.DefaultFor"/>）。ここで設定した値はデバイス回復後も保持する。
    /// </summary>
    public RenderScalability Scalability{
        get=>this.ScalabilityValue??this.Backend.Scalability;
        set{
            this.ScalabilityValue=value;
            this.Backend.Scalability=value;
        }
    }
    private RenderScalability?ScalabilityValue;
    /// <summary>デバッグ表示（Unreal の r.Lumen.Visualize、M0111）。Lumen 実行中に、ライティング済みシーンの代わりに表示する。デバイス回復後も保持する。</summary>
    public LumenVisualization LumenVisualization{
        get=>this.LumenVisualizationValue;
        set{
            this.LumenVisualizationValue=value;
            this.Backend.LumenVisualization=value;
        }
    }
    private LumenVisualization LumenVisualizationValue;
    /// <summary>
    /// true の間は、3D の絵を 1 枚取っておいて敷き、描き直さない。ゲームを止める UI が開いている間に使う。
    /// 画面の大きさが変わった時と、デバイスを作り直した時は取り直す。
    /// </summary>
    public bool HoldsScene{
        get=>this.HoldsSceneValue;
        set{
            this.HoldsSceneValue=value;
            this.Backend.HoldsScene=value;
        }
    }
    private bool HoldsSceneValue;
    /// <summary>設定すると、毎コマの画素を読み戻して渡す（別プロセスの編集画面用）。デバイス回復後も保持する。</summary>
    public FramePixelReader?FrameReader{
        get=>this.FrameReaderValue;
        set{
            this.FrameReaderValue=value;
            this.Backend.FrameReader=value;
        }
    }
    private FramePixelReader?FrameReaderValue;
    /// <summary>前フレームが、プローブボリュームとスカイライトの代わりに Lumen 相当の GI でシーンを照らしたか（M0111）。</summary>
    public bool LumenActive=>this.Backend.LumenActiveLastFrame;


    private IStageRenderBackend Backend{
        get{
            this.Lifecycle.EnsureCanSubmit();
            return this.Renderer
                ??throw new InvalidOperationException("Ready Render Server has no device generation.");
        }
    }

    public static RenderServer Create(IStageRenderBackendFactory Factory,int Width,int Height,
        IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects){
        ArgumentNullException.ThrowIfNull(Factory);
        ArgumentNullException.ThrowIfNull(Materials);
        ArgumentNullException.ThrowIfNull(Objects);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Height);
        var OwnedMeshes=CloneMeshes(Meshes);
        StageMaterialCreateInfo[]OwnedMaterials=[.. Materials];
        StageObjectCreateInfo[]OwnedObjects=[.. Objects];
        var Renderer=Factory.Create(Width,Height,OwnedMeshes,OwnedMaterials,OwnedObjects);
        try {
            var Closure=BuildArtifactClosure(Renderer.LastKnownGoodShaderArtifact,OwnedMeshes,OwnedMaterials,OwnedObjects);
            return new RenderServer(Factory,Width,Height,OwnedMeshes,OwnedMaterials,OwnedObjects,Renderer,Closure);
        } catch {
            Renderer.Dispose();
            throw;
        }
    }

    /// <summary>レンダラーにメッシュを1つ追加し（M0105）、そのインデックスを返す。デバイス消失後に再構築する名簿にも追加する。スキニングメッシュはスキニングパスに追加する（M0107）。容量を増やすため、GPU を一度待機させる。</summary>
    public int AddMesh(StageMeshCreateInfo Mesh){
        var Owned=CloneMeshes([Mesh])[0];
        var Index=this.Backend.AddMesh(Owned);
        if(Index!=this.Meshes.Count){
            throw new InvalidOperationException("The renderer and the Render Server disagree on the mesh count.");
        }
        var Closure=new List<AssetArtifactReference>(this.Lifecycle.RequiredArtifacts);
        Closure.Insert(1+Index,CreateArtifact($"mesh/{Index}",Writer=>WriteMesh(Writer,Owned)));
        this.Meshes.Add(Owned);
        this.Lifecycle.ReplaceRequiredArtifacts(Closure);
        return Index;
    }

    /// <summary>
    /// メッシュの頂点と索引を差し替える（M0134、地形のマスの入れ替え）。GPU を待たない。デバイスを作り直したときの名簿も差し替える。
    /// スキニング・仮想ジオメトリのメッシュは差し替えられない。
    /// </summary>
    public void ReplaceMesh(int MeshIndex,StageMeshCreateInfo Mesh){
        ArgumentOutOfRangeException.ThrowIfNegative(MeshIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MeshIndex,this.Meshes.Count);
        var Owned=CloneMeshes([Mesh])[0];
        this.Backend.ReplaceMesh(MeshIndex,Owned);
        var Closure=new List<AssetArtifactReference>(this.Lifecycle.RequiredArtifacts);
        Closure[1+MeshIndex]=CreateArtifact($"mesh/{MeshIndex}",Writer=>WriteMesh(Writer,Owned));
        this.Meshes[MeshIndex]=Owned;
        this.MeshVertices.Remove(MeshIndex);
        this.Lifecycle.ReplaceRequiredArtifacts(Closure);
    }

    /// <summary>
    /// 書き換えられる画像（<see cref="RenderTextureResource.CreateDynamic"/>）の (X, Y) から幅 × 高さを RGBA8 で書き換える（M0135、仮想テクスチャのページ）。
    /// GPU を待たない（次のフレームの最初に送る）。画像の中身も変わるので、デバイスを作り直しても書き換えた後の画像になる。
    /// </summary>
    public void UpdateTextureRegion(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8){
        ArgumentNullException.ThrowIfNull(Texture);
        Texture.WriteRegion(X,Y,Width,Height,Rgba8);
        this.Backend.UpdateTextureRegion(Texture,X,Y,Width,Height,Rgba8);
    }

    /// <summary>マテリアルを1つ追加し（M0105）、そのインデックスを返す。描画器が受け付けなければ -1（D3D12 の描画器は M0129 単位 4 から上限なし）。テクスチャのアップロード時に GPU を一度待機させる。</summary>
    public int AddMaterial(StageMaterialCreateInfo Material){
        var Index=this.Backend.AddMaterial(Material);
        if(Index<0){ return -1; }
        if(Index!=this.Materials.Count){
            throw new InvalidOperationException("The renderer and the Render Server disagree on the material count.");
        }
        var Closure=new List<AssetArtifactReference>(this.Lifecycle.RequiredArtifacts);
        Closure.Insert(1+this.Meshes.Count+Index,CreateArtifact($"material/{Index}",Writer=>WriteMaterial(Writer,Material)));
        this.Materials.Add(Material);
        this.Lifecycle.ReplaceRequiredArtifacts(Closure);
        return Index;
    }

    /// <summary>材質の値と画像を差し替える。次のフレームから、この材質のすべての物体が変わる。GPU は待たない。</summary>
    public void SetMaterial(int MaterialIndex,StageMaterialCreateInfo Material){
        this.Backend.SetMaterial(MaterialIndex,Material);
        this.Materials[MaterialIndex]=Material;
        this.StaleMaterialArtifacts.Add(MaterialIndex);
    }
    /// <summary>物体が今使っている材質の番号。</summary>
    public int ObjectMaterial(int ObjectIndex)=>this.Objects[ObjectIndex].MaterialIndex;
    /// <summary>物体の材質を取り替える。</summary>
    public void SetObjectMaterial(int ObjectIndex,int MaterialIndex){
        this.Backend.SetObjectMaterial(ObjectIndex,MaterialIndex);
        var Info=this.Objects[ObjectIndex];
        this.Objects[ObjectIndex]=new StageObjectCreateInfo { MeshIndex=Info.MeshIndex,MaterialIndex=MaterialIndex,Removed=Info.Removed };
        this.ObjectRosterArtifactStale=true;
    }

    /// <summary>
    /// 描画するオブジェクトを1つ追加し（M0105）、そのインデックスを返す。受け付けられない描画器では -1 を返す。
    /// 削除済みオブジェクトのインデックスは再利用する。<see cref="SetObjectTransform"/> で配置されるまでは原点に置く。
    /// </summary>
    public int AddObject(int MeshIndex,int MaterialIndex){
        var Index=this.Backend.AddObject(MeshIndex,MaterialIndex);
        if(Index<0){ return -1; }
        var Info=new StageObjectCreateInfo { MeshIndex=MeshIndex,MaterialIndex=MaterialIndex };
        if(Index==this.Objects.Count){ this.Objects.Add(Info); } else { this.Objects[Index]=Info; }
        this.ObjectRosterArtifactStale=true;
        return Index;
    }

    /// <summary>オブジェクト1つの描画を停止する（M0105）。そのインデックスは <see cref="AddObject"/> で再利用する。</summary>
    public void RemoveObject(int ObjectIndex){
        this.Backend.RemoveObject(ObjectIndex);
        var Info=this.Objects[ObjectIndex];
        if(!Info.Removed){
            this.Objects[ObjectIndex]=new StageObjectCreateInfo { MeshIndex=Info.MeshIndex,MaterialIndex=Info.MaterialIndex,Removed=true };
            this.ObjectRosterArtifactStale=true;
        }
    }

    /// <summary>このフレームの検証済みメインビューを送信し、デバイス回復用に値を保持する。</summary>
    public void SetView(in RenderView View)=>this.SetViewSource(RenderViewSource.Fixed(View));
    /// <summary>物理カメラ入力を解決して送信し、サイズ変更や回復に備えて値を保持する。</summary>
    public void SetViewSource(in RenderViewSource Source){
        var View=Source.Resolve(this.Backend.DirectionalShadows.Compare?Math.Max(1,this.Width/2):this.Width,this.Height);
        this.Backend.SetPixelLook(Source.PixelLook);
        this.Backend.SetView(View);
        this.PendingFrame.RecordViewSource(Source);
    }

    /// <summary>単一画面の撮影画像に対応する、直前のフレームのメインビュー。</summary>
    public bool TryGetPresentedMainView(out RenderView View){
        View=default;
        return this.Renderer is { } Backend&&!Backend.DirectionalShadows.Compare
            &&this.CompletedFrame.TryResolveView(this.Width,this.Height,out View);
    }

    public void SetDirectionalLight(in DirectionalLightSubmission Value){
        Value.Validate();
        _=this.Backend; // デバイスが提出を受け付ける状態かを、以前バックエンドへ提出していたときと同じく確かめる。
        this.Lights.SetLight(Value);
        this.PendingFrame.RecordSetDirectional(Value);
    }
    public void AddDirectionalLight(in DirectionalLightSubmission Value){
        Value.Validate();
        _=this.Backend; // デバイスが提出を受け付ける状態かを、以前バックエンドへ提出していたときと同じく確かめる。
        this.Lights.Submit(Value);
        this.PendingFrame.RecordAddDirectional(Value);
    }
    public void SetAmbientLight(Vector3 Color){
        this.Backend.SetAmbientLight(Color);
        this.PendingFrame.RecordAmbient(Color);
    }
    public void SetFog(FogParams Fog){
        this.Backend.SetFog(Fog);
        this.PendingFrame.RecordFog(Fog);
    }
    /// <summary>シーンの環境設定（ADR-0069）。物理ベースの空とスカイライト、物理フォグ、露出、トーンマッパーを含む。</summary>
    public void SetEnvironmentLighting(in EnvironmentLightingSettings Settings){
        this.Backend.SetEnvironmentLighting(Settings);
        this.PendingFrame.RecordEnvironment(Settings);
        if(!this.PendingFrame.TryReplayView(this.Backend,this.Width,this.Height)){ this.CompletedFrame.TryReplayView(this.Backend,this.Width,this.Height); }
    }
    public VirtualShadowStatistics VirtualShadowStatistics=>this.Backend.VirtualShadowStatistics;
    public DirectionalShadowSettings DirectionalShadows=>this.Backend.DirectionalShadows;
    public float CascadedShadowGpuMilliseconds=>this.Backend.CascadedShadowGpuMilliseconds;
    public float VirtualShadowGpuMilliseconds=>this.Backend.VirtualShadowGpuMilliseconds;
    /// <summary>大気と高さフォグで使う、ワールド原点からのカメラの絶対高度（メートル）。</summary>
    public void SetCameraAltitude(float Meters){
        this.Backend.SetCameraAltitude(Meters);
        this.PendingFrame.RecordCameraAltitude(Meters);
    }
    /// <summary>簡易高さフォグで使う、ワールド原点からのレンダリング座標原点の高度。ワールド座標では0。</summary>
    public void SetRenderOriginAltitude(float Meters){
        this.Backend.SetRenderOriginAltitude(Meters);
        this.PendingFrame.RecordRenderOriginAltitude(Meters);
    }
    /// <summary>レンダリング座標原点をグリッドマテリアルの区画サイズで剰余に変換した値。ワールド空間のグリッドをワールド格子に一致させる。</summary>
    /// <summary>仮想シャドウの格子を世界に固定する区画（M0132、ADR-0100 決定 5）。カメラ相対で描く呼び出し側（L5）がフレームごとに渡す。</summary>
    public void SetVirtualShadowAnchor(VirtualShadowAnchor Anchor){
        this.Backend.SetVirtualShadowAnchor(Anchor);
        this.PendingFrame.RecordVirtualShadowAnchor(Anchor);
    }
    /// <summary>材質の計算が読む、始まってからの秒と、前のフレームからの秒。変更するまで値を保持する。</summary>
    public void SetMaterialTime(float Seconds,float DeltaSeconds){
        this.Backend.SetMaterialTime(Seconds,DeltaSeconds);
        this.PendingFrame.RecordMaterialTime(Seconds,DeltaSeconds);
    }
    public void SetWorldGridAnchor(int MaterialIndex,Vector3 Anchor){
        this.Backend.SetWorldGridAnchor(MaterialIndex,Anchor);
        this.PendingFrame.RecordWorldGridAnchor(MaterialIndex,Anchor);
    }

    public void AddPointLight(in PointLightSubmission Value){
        Value.Validate();
        _=this.Backend; // デバイスが提出を受け付ける状態かを、以前バックエンドへ提出していたときと同じく確かめる。
        this.Lights.Submit(Value);
        this.PendingFrame.RecordPoint(Value);
    }
    public void AddSpotLight(in SpotLightSubmission Value){
        Value.Validate();
        _=this.Backend; // デバイスが提出を受け付ける状態かを、以前バックエンドへ提出していたときと同じく確かめる。
        this.Lights.Submit(Value);
        this.PendingFrame.RecordSpot(Value);
    }
    public void AddRectAreaLight(in RectAreaLightSubmission Value){
        Value.Validate();
        _=this.Backend; // デバイスが提出を受け付ける状態かを、以前バックエンドへ提出していたときと同じく確かめる。
        this.Lights.Submit(Value);
        this.PendingFrame.RecordArea(Value);
    }
    public void SubmitDirectLighting(
        IReadOnlyList<EmissivePatch>Patches,float RangeMeters,
        bool CastsShadows,int ShadowPriority,float ShadowBiasMeters){
        _=this.Backend; // デバイスが提出を受け付ける状態かを、以前バックエンドへ提出していたときと同じく確かめる。
        this.Lights.SubmitDirectLighting(
            Patches,RangeMeters,CastsShadows,ShadowPriority,ShadowBiasMeters);
        this.PendingFrame.RecordEmissive(
            Patches,RangeMeters,CastsShadows,ShadowPriority,ShadowBiasMeters);
    }
    /// <summary>発光面のパッチ 1 つを提出する。</summary>
    /// <param name="ObjectIndex">光る面を持つ描画物の番号。間接光で二重に数えないために使う。分からなければ -1。</param>
    public void SubmitEmissivePatch(in EmissivePatch Patch,float RangeMeters,bool CastsShadows,int ShadowPriority,float ShadowBiasMeters,int ObjectIndex=-1){
        _=this.Backend;
        this.Lights.SubmitEmissivePatch(Patch,RangeMeters,CastsShadows,ShadowPriority,ShadowBiasMeters,ObjectIndex);
        this.PendingFrame.RecordEmissivePatch(Patch,RangeMeters,CastsShadows,ShadowPriority,ShadowBiasMeters,ObjectIndex);
    }

    public void SetObjectTransform(int ObjectIndex,Matrix4x4 World){
        this.Backend.SetObjectTransform(ObjectIndex,World);
        this.PendingFrame.RecordObjectTransform(ObjectIndex,World);
    }

    /// <summary>スキニングメッシュのパレットを設定する（ADR-0066）。デバイス回復時に現在の姿勢を再適用できるよう、値を記録する。</summary>
    public void SetSkinPalette(int MeshIndex,ReadOnlySpan<Matrix4x4>Palette){
        this.Backend.SetSkinPalette(MeshIndex,Palette);
        this.PendingFrame.RecordSkinPalette(MeshIndex,Palette);
    }

    /// <summary>メッシュを作ったときの形。</summary>
    public StageMeshCreateInfo MeshSource(int MeshIndex)=>this.Meshes[MeshIndex];

    /// <summary>
    /// 頂点を次のフレームから替える。数は、作ったときの頂点の数と同じ。索引と材質はそのまま。布・髪・モーフのように、毎フレーム形が変わる物に使う。
    /// <paramref name="Extras"/> は頂点の追加の値で、渡すなら頂点と同じ数にする。空なら前のまま。値はデバイス回復用に写しておく。
    /// 頂点の動きもぶれにするには、前のフレームの場所を <paramref name="Earlier"/> で渡す。頂点の順が変わらない形なら、<paramref name="KeepsOrder"/> を真にするだけでよい。
    /// </summary>
    public void SetMeshVertices(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<Pipeline.StageVertexExtra>Extras=default,ReadOnlySpan<Vector3>Earlier=default,bool KeepsOrder=false){
        this.Backend.SetMeshVertices(MeshIndex,Vertices,Extras,Earlier,KeepsOrder);
        if(!this.MeshVertices.TryGetValue(MeshIndex,out var Stored)||Stored.Vertices.Length!=Vertices.Length){
            Stored=(new StageDynamicVertex[Vertices.Length],[]);
        }
        if(!Extras.IsEmpty&&Stored.Extras.Length!=Extras.Length){ Stored.Extras=new Pipeline.StageVertexExtra[Extras.Length]; }
        Vertices.CopyTo(Stored.Vertices);
        Extras.CopyTo(Stored.Extras);
        this.MeshVertices[MeshIndex]=Stored;
    }
    private readonly Dictionary<int,(StageDynamicVertex[]Vertices,Pipeline.StageVertexExtra[]Extras)>MeshVertices=[];

    /// <summary>
    /// まとめて描くメッシュ（<see cref="StageMeshCreateInfo.Instancing"/>）を、次のフレームからどこに何人置くか。次に呼ぶまで同じ置き方で描く。
    /// 動かないものは 1 回だけ渡せばよい。<paramref name="Pieces"/> は 1 つずつの値で、<see cref="StageInstancingCreateInfo.HasPieces"/> のメッシュだけに、置く数と同じだけ渡す。
    /// 値はデバイス回復用に写しておく。
    /// </summary>
    public void SetMeshInstances(int MeshIndex,ReadOnlySpan<StageMeshInstance>Instances,ReadOnlySpan<StageMeshPiece>Pieces=default){
        this.Backend.SetMeshInstances(MeshIndex,Instances,Pieces);
        if(!this.MeshInstances.TryGetValue(MeshIndex,out var Stored)){ Stored=([],[],0); }
        if(Stored.Values.Length<Instances.Length){ Stored.Values=new StageMeshInstance[Instances.Length]; }
        if(Stored.Pieces.Length!=Pieces.Length){ Stored.Pieces=new StageMeshPiece[Pieces.Length]; }
        Instances.CopyTo(Stored.Values);
        Pieces.CopyTo(Stored.Pieces);
        Stored.Count=Instances.Length;
        this.MeshInstances[MeshIndex]=Stored;
    }
    private readonly Dictionary<int,(StageMeshInstance[]Values,StageMeshPiece[]Pieces,int Count)>MeshInstances=[];

    public void SetPresentationMode(RenderPresentationMode Mode){
        if(!Enum.IsDefined(Mode)){ throw new ArgumentOutOfRangeException(nameof(Mode)); }
        this.Backend.SetPresentationMode(Mode);
        this.PendingFrame.RecordPresentationMode(Mode);
    }

    /// <summary>
    /// オブジェクトをどこに描画するかを選択する（M0107）。カメラ視点では描画しない（UE の OwnerNoSee）、シャドウマップには描画しない（CastShadow オフ）、またはその両方を設定でき
    /// る。<paramref name="AffectsIndirectLight"/> が false なら、間接光と距離場に入れない（空の球など、場面を囲む飾り）。設定するゲームがデバイス回復後も保持できるよう、フレームとともに記録する。
    /// </summary>
    public void SetObjectVisibility(int ObjectIndex,bool VisibleInView,bool CastsShadow,bool AffectsIndirectLight=true){
        this.Backend.SetObjectVisibility(ObjectIndex,VisibleInView,CastsShadow,AffectsIndirectLight);
        this.PendingFrame.RecordObjectVisibility(ObjectIndex,VisibleInView,CastsShadow,AffectsIndirectLight);
    }

    /// <summary>
    /// オブジェクトのマテリアル発光に <paramref name="Scale"/> を乗算する（ADR-0078/M0109。車両のブレーキランプなど、ゲーム実行中に変更するマテリアルスカラー）。1なら
    /// マテリアル本来の発光量。デバイス回復後も維持できるよう、フレームとともに記録する。
    /// </summary>
    public void SetObjectEmissiveScale(int ObjectIndex,float Scale){
        this.Backend.SetObjectEmissiveScale(ObjectIndex,Scale);
        this.PendingFrame.RecordObjectEmissiveScale(ObjectIndex,Scale);
    }

    public void SetObjectSelectionWeight(int ObjectIndex,float Weight){
        if(!float.IsFinite(Weight)||Weight<0f||Weight>1f){
            throw new ArgumentOutOfRangeException(
                nameof(Weight),"Selection weight must be finite and between zero and one.");
        }
        this.Backend.SetObjectSelectionWeight(ObjectIndex,Weight);
        this.PendingFrame.RecordObjectSelectionWeight(ObjectIndex,Weight);
    }

    public void SetOverlay(
        ReadOnlySpan<RenderOverlayVertex>Triangles,
        ReadOnlySpan<RenderOverlayVertex>Lines){
        this.Backend.SetOverlay(Triangles,Lines);
        this.PendingFrame.RecordOverlay(Triangles,Lines);
    }

    /// <summary>完成フレームの上に重ねるゲーム UI（ADR-0078/M0104）。毎フレーム設定する。設定のないフレームには何も描画しない。</summary>
    public void SetScreenLayer(ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches){
        this.Backend.SetScreenLayer(Vertices,Batches);
        this.PendingFrame.RecordScreenLayer(Vertices,Batches);
    }

    public void SetCameraPreviews(ReadOnlySpan<RenderCameraPreview>Previews){
        this.Backend.SetCameraPreviews(Previews);
        this.PendingFrame.RecordCameraPreviews(Previews);
    }

    /// <summary>別のカメラの絵を描く画像の一覧（<see cref="RenderSceneCapture"/>）。毎フレーム渡す。渡さないフレームは、前の一覧のまま描く。</summary>
    public void SetSceneCaptures(ReadOnlySpan<RenderSceneCapture>Captures){
        this.Backend.SetSceneCaptures(Captures);
        this.PendingFrame.RecordSceneCaptures(Captures);
    }

    /// <summary>画面 UI の絵を描く画像の一覧（<see cref="RenderScreenPanel"/>）。渡さないフレームは、前の一覧のまま。</summary>
    public void SetScreenPanels(ReadOnlySpan<RenderScreenPanel>Panels){
        this.Backend.SetScreenPanels(Panels);
        this.PendingFrame.RecordScreenPanels(Panels);
    }

    /// <summary>画面全体を置き換える材質を、掛ける順に渡す。渡さないフレームは、前の並びのまま。</summary>
    public void SetScreenMaterials(ReadOnlySpan<StageMaterialProgramInputs>Materials){
        this.Backend.SetScreenMaterials(Materials);
        this.PendingFrame.RecordScreenMaterials(Materials);
    }

    /// <summary>材質の計算で、画像へ描く（<see cref="RenderCanvasDraw"/>）。このフレームに、渡した順で 1 度だけ描く。</summary>
    public void DrawCanvases(ReadOnlySpan<RenderCanvasDraw>Draws){
        this.Backend.DrawCanvases(Draws);
        this.PendingFrame.RecordCanvases(Draws);
    }

    /// <summary>GPU の計算（<see cref="GpuTask"/>）を頼む。次のフレームに、渡した順で 1 度だけ行う。結果は GPU に残るので、同じフレームをやり直しても、もう 1 度は行わない。</summary>
    public void RunCompute(ReadOnlySpan<GpuTask>Tasks)=>this.Backend.RunCompute(Tasks);

    /// <summary>GPU の粒子と煙の箱の一覧。毎フレーム渡す。渡さないフレームは、進めずに同じ物を描く。</summary>
    public void SetGpuEffects(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes){
        this.Backend.SetGpuEffects(Fields,Volumes);
        this.PendingFrame.RecordGpuEffects(Fields,Volumes);
    }

    /// <summary>C# で書いた効果の、このフレームの仕事。毎フレーム渡す。渡さないフレームは、進めずに同じ物を描く。</summary>
    public void SetEffects(EffectBatch?Batch){
        this.Backend.SetEffects(Batch);
        this.PendingFrame.RecordEffects(Batch);
    }

    public RenderCameraPreviewDiagnostics[]GetCameraPreviewDiagnostics()=>
        this.Backend.GetCameraPreviewDiagnostics();

    public void Resize(int Width,int Height){
        ObjectDisposedException.ThrowIf(
            this.DeviceSnapshot.State==RenderDeviceState.Disposed,this);
        if(Width<=0||Height<=0){
            if(this.DeviceSnapshot.State==RenderDeviceState.Ready){
                IStageRenderBackend Renderer=this.Backend;
                Renderer.Resize(Width,Height);
                this.Lifecycle.Suspend(this.ObserveCompletedFence(Renderer));
            }
            return;
        }

        this.Width=Width;
        this.Height=Height;
        if(this.DeviceSnapshot.State==RenderDeviceState.Suspended){
            this.Recover(RenderRecoveryReason.Resume);
            return;
        }

        try {
            this.Backend.Resize(Width,Height);
        } catch(RenderBackendFailureException Exception){
            this.HandleBackendFailure(Exception,CaptureForVerification:false);
        }
    }

    public void RenderFrame(bool CaptureForVerification=false){
        try {
            IStageRenderBackend Renderer=this.Backend;
            if(this.PendingFrame.IsEmpty&&!this.CompletedFrame.IsEmpty){
                this.CompletedFrame.Replay(Renderer,this.Lights,this.Width,this.Height);
            }
            this.ExecuteFrame(Renderer,CaptureForVerification);
            _=this.ObserveCompletedFence(Renderer);
            this.RefreshObjectRosterArtifact();
            this.SynchronizeArtifactClosure(Renderer);
            this.CommitPendingFrame();
        } catch(RenderBackendFailureException Exception){
            this.HandleBackendFailure(Exception,CaptureForVerification);
        }
    }

    /// <summary>バックエンドの今の状態からフレームの計画を作り（同じ状態なら作り直さない）、光源を計画して実行する。表示できたらフレームの光源を閉じる。</summary>
    private void ExecuteFrame(IStageRenderBackend Renderer,bool CaptureForVerification){
        var Plan=StagePipelinePlanner.Build(new StagePipelinePlanKey(Renderer.FrameInputs,CaptureForVerification||this.FrameReaderValue is not null));
        this.Lights.Plan(Renderer.LightPlanInputs);
        if(Renderer.Execute(Plan,this.Lights)){
            this.Lights.EndFrame();
        }
        this.CurrentPipelineValue=Plan;
    }

    public void Dispose(){
        if(this.DeviceSnapshot.State==RenderDeviceState.Disposed){ return; }
        try {
            this.Renderer?.Dispose();
        } finally {
            this.Renderer=null;
            this.Lifecycle.Dispose();
        }
    }

    private void HandleBackendFailure(
        RenderBackendFailureException Exception,bool CaptureForVerification){
        if(Exception.RecoveryReason is { }RecoveryReason){
            this.Recover(RecoveryReason,CaptureForVerification);
            return;
        }

        this.Lifecycle.Fault(new RenderDeviceFailure(
            RenderDeviceFailureKind.NativeFailure,Exception.HResult,Exception.Message));
        this.Lifecycle.EnsureCanSubmit();
    }

    private void Recover(
        RenderRecoveryReason Reason,bool CaptureForVerification=false){
        IStageRenderBackend Prior=this.Renderer
            ??throw new InvalidOperationException("No render-device generation is available.");
        this.SynchronizeArtifactClosure(Prior);
        IStageShaderArtifact ShaderPackage=Prior.LastKnownGoodShaderArtifact;
        ulong CompletedFence=this.ObserveCompletedFence(Prior);
        this.Lifecycle.BeginRecovery(Reason,CompletedFence);
        this.Renderer=null;

        try {
            Prior.Dispose();
            var Replacement=this.Factory.Create(this.Width,this.Height,this.Meshes,this.Materials,this.Objects,ShaderPackage);
            this.Renderer=Replacement;
            if(this.ScalabilityValue is{ }Scalability){
                Replacement.Scalability=Scalability;
            }
            Replacement.LumenVisualization=this.LumenVisualizationValue;
            Replacement.HoldsScene=this.HoldsSceneValue;
            Replacement.FrameReader=this.FrameReaderValue;
            foreach(var (MeshIndex,(Vertices,Extras)) in this.MeshVertices){ Replacement.SetMeshVertices(MeshIndex,Vertices,Extras); }
            foreach(var (MeshIndex,(Values,Pieces,Count)) in this.MeshInstances){
                Replacement.SetMeshInstances(MeshIndex,Values.AsSpan(0,Count),Pieces);
            }
            this.AppliedShaderPackage=ShaderPackage;
            this.FenceBase=CompletedFence;
            RenderFrameState RecoveryFrame=
                !this.PendingFrame.IsEmpty?this.PendingFrame:this.CompletedFrame;
            bool CompletesPendingFrame=!this.PendingFrame.IsEmpty;
            // 新しいバックエンドと同じく、光源も空から始めて記録を再生する（作り直す前と同じ動き）。
            this.Lights=new StageLightSubmissions();
            if(!RecoveryFrame.IsEmpty){
                RecoveryFrame.Replay(Replacement,this.Lights,this.Width,this.Height);
                this.ExecuteFrame(Replacement,CaptureForVerification);
            }
            this.Lifecycle.CompleteRecovery(
                this.Lifecycle.RequiredArtifacts,
                this.ObserveCompletedFence(Replacement));
            if(CompletesPendingFrame){ this.CommitPendingFrame(); }
        } catch(Exception Exception){
            this.Renderer?.Dispose();
            this.Renderer=null;
            this.Lifecycle.Fault(new RenderDeviceFailure(
                RenderDeviceFailureKind.ArtifactRebuildFailed,
                Exception.HResult,Exception.Message));
            this.Lifecycle.EnsureCanSubmit();
            throw;
        }
    }

    private ulong ObserveCompletedFence(IStageRenderBackend Renderer){
        ulong NativeCompletedFence=Renderer.CompletedFence;
        if(NativeCompletedFence==ulong.MaxValue){
            return this.LastCompletedFence;
        }
        ulong CompletedFence=checked(this.FenceBase+NativeCompletedFence);
        if(CompletedFence>this.LastCompletedFence){
            this.LastCompletedFence=CompletedFence;
        }
        return this.LastCompletedFence;
    }

    private void CommitPendingFrame(){
        if(this.PendingFrame.IsEmpty){ return; }
        this.PendingFrame.InheritPersistentSettings(this.CompletedFrame);
        RenderFrameState PreviousCompleted=this.CompletedFrame;
        this.CompletedFrame=this.PendingFrame;
        this.PendingFrame=PreviousCompleted;
        this.PendingFrame.Reset();
    }

    /// <summary>オブジェクト名簿の新しい識別情報を、追加・削除のたびではなく各フレームにつき1回公開する。</summary>
    private void RefreshObjectRosterArtifact(){
        if(!this.ObjectRosterArtifactStale&&this.StaleMaterialArtifacts.Count==0){ return; }
        this.ObjectRosterArtifactStale=false;
        var Closure=new List<AssetArtifactReference>(this.Lifecycle.RequiredArtifacts);
        foreach(var Index in this.StaleMaterialArtifacts){
            var Material=this.Materials[Index];
            Closure[1+this.Meshes.Count+Index]=CreateArtifact($"material/{Index}",Writer=>WriteMaterial(Writer,Material));
        }
        this.StaleMaterialArtifacts.Clear();
        Closure[^1]=CreateObjectRosterArtifact(this.Objects);
        this.Lifecycle.ReplaceRequiredArtifacts(Closure);
    }

    private void SynchronizeArtifactClosure(IStageRenderBackend Renderer){
        IStageShaderArtifact Package=Renderer.LastKnownGoodShaderArtifact;
        if(ReferenceEquals(Package,this.AppliedShaderPackage)){ return; }
        AssetArtifactReference[]Closure=[.. this.Lifecycle.RequiredArtifacts];
        Closure[0]=CreateShaderArtifact(Package);
        this.Lifecycle.ReplaceRequiredArtifacts(Closure);
        this.AppliedShaderPackage=Package;
    }

    private static StageMeshCreateInfo[]CloneMeshes(
        IReadOnlyList<StageMeshCreateInfo>Meshes){
        ArgumentNullException.ThrowIfNull(Meshes);
        StageMeshCreateInfo[]Result=new StageMeshCreateInfo[Meshes.Count];
        for(int Index=0;Index<Meshes.Count;Index++){
            StageMeshCreateInfo Mesh=Meshes[Index];
            StageInstancingCreateInfo?Copied=null;
            if(Mesh.Instancing is{ }Instancing){ Copied=new StageInstancingCreateInfo { MaximumInstances=Instancing.MaximumInstances,Poses=[.. Instancing.Poses],HasPieces=Instancing.HasPieces }; }
            Result[Index]=new StageMeshCreateInfo {
                Positions=[.. Mesh.Positions],
                Normals=[.. Mesh.Normals],
                Tangents=[.. Mesh.Tangents],
                Uvs=[.. Mesh.Uvs],
                Indices=[.. Mesh.Indices],
                Skin=Mesh.Skin is{ }Skin?new StageSkinCreateInfo { JointCount=Skin.JointCount,JointIndices=[.. Skin.JointIndices],Weights=[.. Skin.Weights] }:null,
                // ADR-0078/M0110：距離場は不変なのでコピー後も共有する（デバイス回復時は、この距離場からグローバル距離場を再構築する）。
                DistanceField=Mesh.DistanceField,
                // M0130：仮想ジオメトリも作った後は変えないので、コピー後も共有する。
                VirtualGeometry=Mesh.VirtualGeometry,
                Morphs=Mesh.Morphs,
                Extras=Mesh.Extras is null?null:[.. Mesh.Extras],
                Instancing=Copied,
                HasPieces=Mesh.HasPieces,
            };
        }
        return Result;
    }

    private static AssetArtifactReference[]BuildArtifactClosure(
        IStageShaderArtifact ShaderPackage,
        IReadOnlyList<StageMeshCreateInfo>Meshes,
        IReadOnlyList<StageMaterialCreateInfo>Materials,
        IReadOnlyList<StageObjectCreateInfo>Objects){
        List<AssetArtifactReference>Result=[
            CreateShaderArtifact(ShaderPackage),
        ];
        for(int Index=0;Index<Meshes.Count;Index++){
            StageMeshCreateInfo Mesh=Meshes[Index];
            Result.Add(CreateArtifact($"mesh/{Index}",Writer=>WriteMesh(Writer,Mesh)));
        }
        for(int Index=0;Index<Materials.Count;Index++){
            StageMaterialCreateInfo Material=Materials[Index];
            Result.Add(CreateArtifact(
                $"material/{Index}",Writer=>WriteMaterial(Writer,Material)));
        }
        Result.Add(CreateObjectRosterArtifact(Objects));
        return[.. Result];
    }

    private static AssetArtifactReference CreateObjectRosterArtifact(IReadOnlyList<StageObjectCreateInfo>Objects)=>
        CreateArtifact("object-roster",Writer=>{
            Writer.Write(Objects.Count);
            foreach(StageObjectCreateInfo Object in Objects){
                Writer.Write(Object.MeshIndex);
                Writer.Write(Object.MaterialIndex);
                Writer.Write(Object.Removed);
            }
        });

    private static AssetArtifactReference CreateShaderArtifact(IStageShaderArtifact ShaderPackage)=>
        CreateArtifact("shader/stage",Writer=>Writer.Write(ShaderPackage.Serialized.Span));

    private static AssetArtifactReference CreateArtifact(
        string Name,Action<BinaryWriter>Write){
        using MemoryStream Bytes=new();
        using(BinaryWriter Writer=new(Bytes,System.Text.Encoding.UTF8,leaveOpen:true)){
            Write(Writer);
        }
        AssetId AssetId=new(StableId.FromName(RecoveryArtifactNamespace,Name));
        return new AssetArtifactReference(
            new AssetKey(AssetId,null),Hash256.Compute(Bytes.ToArray()));
    }

    private static void WriteMesh(BinaryWriter Writer,in StageMeshCreateInfo Mesh){
        Writer.Write(Mesh.Positions.Count);
        foreach(Vector3 Value in Mesh.Positions){
            Writer.Write(Value.X); Writer.Write(Value.Y); Writer.Write(Value.Z);
        }
        foreach(Vector3 Value in Mesh.Normals){
            Writer.Write(Value.X); Writer.Write(Value.Y); Writer.Write(Value.Z);
        }
        foreach(Vector4 Value in Mesh.Tangents){
            Writer.Write(Value.X); Writer.Write(Value.Y);
            Writer.Write(Value.Z); Writer.Write(Value.W);
        }
        foreach(Vector2 Value in Mesh.Uvs){
            Writer.Write(Value.X); Writer.Write(Value.Y);
        }
        Writer.Write(Mesh.Indices.Count);
        foreach(uint Value in Mesh.Indices){ Writer.Write(Value); }
        Writer.Write(Mesh.Skin?.JointCount??0);
        if(Mesh.Skin is{ }Skin){
            foreach(ushort Value in Skin.JointIndices){ Writer.Write(Value); }
            foreach(float Value in Skin.Weights){ Writer.Write(Value); }
        }
        // M0110：距離場もレンダラーに渡されたデータの一部。距離場のないメッシュは以前の識別情報を維持する。
        if(Mesh.DistanceField is{ }Field){
            Writer.Write(Field.MeshHash.ToByteArray());
            Writer.Write(Field.ResolutionX); Writer.Write(Field.ResolutionY); Writer.Write(Field.ResolutionZ);
            Writer.Write(Field.BoundsMin.X); Writer.Write(Field.BoundsMin.Y); Writer.Write(Field.BoundsMin.Z);
            Writer.Write(Field.VoxelSize);
            foreach(Half Value in Field.Distances){ Writer.Write(Value); }
        }
        // まとめて描く設定も描画器に渡すデータの一部。無いメッシュは以前の識別情報を保つ。
        if(Mesh.Instancing is{ }Instancing){
            Writer.Write(Instancing.MaximumInstances);
            Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes<Matrix4x4>([.. Instancing.Poses]));
            if(Instancing.HasPieces){ Writer.Write(true); }
        }
        // 頂点の追加の値も描画器に渡すデータの一部。無いメッシュは以前の識別情報を保つ。
        if(Mesh.Extras is{ }Extras){ Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes<Pipeline.StageVertexExtra>([.. Extras])); }
        if(Mesh.HasPieces){ Writer.Write(true); }
        // M0130：仮想ジオメトリも描画器に渡すデータの一部。無いメッシュは以前の識別情報を保つ。
        if(Mesh.VirtualGeometry is{ }Geometry){
            Writer.Write(Geometry.Vertices.Length);
            Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Geometry.Vertices.AsSpan()));
            Writer.Write(Geometry.Indices.Length);
            Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Geometry.Indices.AsSpan()));
            Writer.Write(Geometry.Clusters.Length);
            Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Geometry.Clusters.AsSpan()));
            Writer.Write(Geometry.Groups.Length);
            Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Geometry.Groups.AsSpan()));
        }
    }

    private static void WriteMaterial(
        BinaryWriter Writer,in StageMaterialCreateInfo Material){
        Writer.Write(Material.BaseColorFactor.X);
        Writer.Write(Material.BaseColorFactor.Y);
        Writer.Write(Material.BaseColorFactor.Z);
        Writer.Write(Material.BaseColorFactor.W);
        Writer.Write(Material.RoughnessFactor);
        Writer.Write(Material.MetallicFactor);
        Writer.Write(Material.EmissiveFactor.X);
        Writer.Write(Material.EmissiveFactor.Y);
        Writer.Write(Material.EmissiveFactor.Z);
        Writer.Write(Material.EmissiveNits.X);
        Writer.Write(Material.EmissiveNits.Y);
        Writer.Write(Material.EmissiveNits.Z);
        Writer.Write(Material.EmissiveTextureLuminanceScale);
        WriteTexture(Writer,Material.BaseColorTexture);
        WriteTexture(Writer,Material.NormalTexture);
        WriteTexture(Writer,Material.EmissiveTexture);
        WriteTexture(Writer,Material.MetallicRoughnessTexture);
        Writer.Write(Material.Surface is not null);
        if(Material.Surface is{ }Surface){
            Writer.Write(Surface.ToString());
            WriteTexture(Writer,Surface.HeightTexture);
            WriteTexture(Writer,Surface.LayerTexture);
            if(Surface.Program is{ }Program){
                Writer.Write(Program.Program.Hash);
                Writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes<Vector4>(Program.Values));
                foreach(var Texture in Program.Textures){ WriteTexture(Writer,Texture); }
            }
        }
        Writer.Write(Material.WorldGrid is not null);
        if(Material.WorldGrid is{ }Grid){
            Writer.Write(Grid.GridSizeMeters);
            Writer.Write(Grid.SubGridDivisions);
            Writer.Write(Grid.WireHalfWidth);
            Writer.Write(Grid.GridColor.X); Writer.Write(Grid.GridColor.Y); Writer.Write(Grid.GridColor.Z);
            Writer.Write(Grid.SubGridColor.X); Writer.Write(Grid.SubGridColor.Y); Writer.Write(Grid.SubGridColor.Z);
        }
    }

    private static void WriteTexture(
        BinaryWriter Writer,RenderTextureResource?Texture){
        Writer.Write(Texture is not null);
        if(Texture is null){ return; }
        Writer.Write(Texture.Width);
        Writer.Write(Texture.Height);
        Writer.Write(Texture.ContentHash.ToString());
    }

    /// <summary>
    /// インポートまたはプロシージャル生成されたメッシュの正準かつ不変な名簿項目を作る。呼び出し側でレンダラー固有のオブジェクトを作らない。ジオメトリ、マテリアル、描画 ID は、作成済みワールドと独立
    /// プレビューが使うものと同じ Render Server 境界に登録する。
    /// </summary>
    public static (StageMeshCreateInfo[]Meshes,StageMaterialCreateInfo[]Materials,StageObjectCreateInfo[]Objects)BuildSingleMeshRoster(
        IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,
        IReadOnlyList<Vector2>Uvs,IReadOnlyList<uint>Indices,
        in StageMaterialCreateInfo Material){
        ArgumentNullException.ThrowIfNull(Positions);
        ArgumentNullException.ThrowIfNull(Normals);
        ArgumentNullException.ThrowIfNull(Uvs);
        ArgumentNullException.ThrowIfNull(Indices);
        if(Positions.Count==0||Positions.Count!=Normals.Count
            ||Positions.Count!=Uvs.Count||Indices.Count==0){
            throw new ArgumentException(
                "Mesh must have positions, normals, and UVs for every vertex and at least one index.",
                nameof(Positions));
        }

        var Tangents=new Vector4[Positions.Count];
        for(int Index=0;Index<Tangents.Length;Index++){
            Tangents[Index]=StageMeshGeometry.ArbitraryTangentFor(Normals[Index]);
        }
        return(
            [new StageMeshCreateInfo {
                Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,
                Indices=Indices,
            }],
            [Material],
            [new StageObjectCreateInfo { MeshIndex=0,MaterialIndex=0 }]);
    }


}
