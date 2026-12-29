using CSharpGameEngine.Rendering.Pipeline;
using System.Numerics;
using CSharpGameEngine.Effects;
namespace CSharpGameEngine.Rendering.Backend;
/// <summary>Stage の描画のポート（ADR-0087 §1-3）。L4 が作ったフレーム計画（<see cref="StagePipelinePlan"/>）を実行する。</summary>
public interface IStageRenderBackend:IDisposable {
    string AdapterDescription { get; }
    bool IsWarp { get; }
    bool DebugLayerEnabled { get; }
    bool GpuBasedValidationEnabled { get; }
    IReadOnlyList<RenderDeviceMessage>DebugMessages { get; }
    int ErrorOrWorseMessageCount { get; }
    bool ShaderArtifactLoaded { get; }
    string ShaderSemanticHash { get; }
    IReadOnlyList<string>ShaderArtifactDiagnostics { get; }
    uint FramesRendered { get; }
    ulong CompletedFence { get; }
    int ResidentMaterialTextureCount { get; }
    int ResidentScreenTextureCount { get; }
    PixelReadbackResult?LastCapturedFrame { get; }
    int FreeMaterialSlots { get; }
    int ActiveObjectCount { get; }
    int DistanceFieldMeshCount { get; }
    int DistanceFieldObjectCount { get; }
    VirtualShadowStatistics VirtualShadowStatistics { get; }
    DirectionalShadowSettings DirectionalShadows { get; }
    float CascadedShadowGpuMilliseconds { get; }
    float VirtualShadowGpuMilliseconds { get; }
    RenderScalability Scalability { get; set; }
    LumenVisualization LumenVisualization { get; set; }
    /// <summary>true の間は、3D の絵を 1 枚取っておいて敷き、描き直さない。画面の大きさが変われば取り直す。</summary>
    bool HoldsScene { get; set; }
    /// <summary>
    /// 設定すると、毎コマの画素を 1 コマ遅れで渡す。GPU が今のコマを描く間に、CPU は前のコマの画素を渡して次の準備へ進む。
    /// 窓には見せないので、画面の更新を待たない。大きさを変えると、まだ渡していないコマは捨てる。
    /// </summary>
    FramePixelReader?FrameReader { get; set; }
    bool LumenActiveLastFrame { get; }
    IStageShaderArtifact LastKnownGoodShaderArtifact { get; }
    int AddMesh(StageMeshCreateInfo Mesh);
    /// <summary>メッシュの頂点と索引を差し替える（M0134、地形のマス）。GPU を待たない。</summary>
    void ReplaceMesh(int MeshIndex,StageMeshCreateInfo Mesh);
    /// <summary>書き換えられる画像の一部を、次のフレームの最初に送る（M0135）。画像がまだ描画器に無ければ何もしない（作るときに今の中身を使う）。</summary>
    void UpdateTextureRegion(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8);
    int AddMaterial(StageMaterialCreateInfo Material);
    /// <summary>材質の値と画像を差し替える。次のフレームから、この材質のすべての物体が変わる。</summary>
    void SetMaterial(int MaterialIndex,StageMaterialCreateInfo Material);
    /// <summary>物体の材質を取り替える。</summary>
    void SetObjectMaterial(int ObjectIndex,int MaterialIndex);
    int AddObject(int MeshIndex,int MaterialIndex);
    void RemoveObject(int ObjectIndex);
    /// <summary>粗く描く指定。<see cref="SetView"/> より前に渡す。</summary>
    void SetPixelLook(PixelLookSettings Settings);
    void SetView(in RenderView View);
    void SetAmbientLight(Vector3 Color);
    void SetFog(FogParams Fog);
    void SetEnvironmentLighting(in EnvironmentLightingSettings Settings);
    void SetCameraAltitude(float Meters);
    void SetRenderOriginAltitude(float Meters);
    void SetWorldGridAnchor(int MaterialIndex,Vector3 Anchor);
    /// <summary>仮想シャドウの格子を世界に固定する区画と、描画空間の原点の区画の中の位置（M0132）。変更するまで値を保持する。</summary>
    void SetVirtualShadowAnchor(VirtualShadowAnchor Anchor);
    /// <summary>材質の計算が読む、始まってからの秒と、前のフレームからの秒。変更するまで値を保持する。</summary>
    void SetMaterialTime(float Seconds,float DeltaSeconds);
    void SetObjectTransform(int ObjectIndex,Matrix4x4 World);
    void SetSkinPalette(int MeshIndex,ReadOnlySpan<Matrix4x4>Palette);
    /// <summary>メッシュの頂点と、その追加の値。追加の値は、空なら変えない。変更するまで値を保持する。</summary>
    void SetMeshVertices(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<Pipeline.StageVertexExtra>Extras=default,ReadOnlySpan<Vector3>Earlier=default,bool KeepsOrder=false);
    /// <summary>まとめて描くメッシュの置き方。変更するまで値を保持する。</summary>
    void SetMeshInstances(int MeshIndex,ReadOnlySpan<StageMeshInstance>Instances,ReadOnlySpan<StageMeshPiece>Pieces);
    void SetPresentationMode(RenderPresentationMode Mode);
    void SetObjectVisibility(int ObjectIndex,bool VisibleInView,bool CastsShadow,bool AffectsIndirectLight);
    void SetObjectEmissiveScale(int ObjectIndex,float Scale);
    void SetObjectSelectionWeight(int ObjectIndex,float Weight);
    void SetOverlay(ReadOnlySpan<RenderOverlayVertex>Triangles,ReadOnlySpan<RenderOverlayVertex>Lines);
    void SetScreenLayer(ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches);
    void SetCameraPreviews(ReadOnlySpan<RenderCameraPreview>Previews);
    /// <summary>別のカメラの絵を描く画像の一覧。次に渡すまで、描き続ける。</summary>
    void SetSceneCaptures(ReadOnlySpan<RenderSceneCapture>Captures);
    /// <summary>画面 UI の絵を描く画像の一覧。次に渡すまで、値を保持する。</summary>
    void SetScreenPanels(ReadOnlySpan<RenderScreenPanel>Panels);
    /// <summary>画面全体を置き換える材質を、掛ける順に渡す。次に渡すまで、値を保持する。</summary>
    void SetScreenMaterials(ReadOnlySpan<StageMaterialProgramInputs>Materials);
    /// <summary>次のフレームに、渡した順で 1 度だけ画像へ描く。続けて呼ぶと、後ろに足す。</summary>
    void DrawCanvases(ReadOnlySpan<RenderCanvasDraw>Draws);
    /// <summary>次のフレームに、渡した順で 1 度だけ GPU の仕事をする。画像へ描く仕事より先に行う。続けて呼ぶと、後ろに足す。</summary>
    void RunCompute(ReadOnlySpan<GpuTask>Tasks);
    /// <summary>GPU の粒子と煙の箱の一覧。次に渡すまで、描き続ける。</summary>
    void SetGpuEffects(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes);
    /// <summary>C# で書いた効果の仕事。次に渡すまで、進めずに同じ物を描き続ける。</summary>
    void SetEffects(EffectBatch?Batch);
    RenderCameraPreviewDiagnostics[]GetCameraPreviewDiagnostics();
    void Resize(int Width,int Height);
    /// <summary>計画を決める、この描画面の今の状態。</summary>
    StageFrameInputs FrameInputs { get; }
    /// <summary>光源の計画に要る、描画面の今のビュー。</summary>
    StageLightPlanInputs LightPlanInputs { get; }
    /// <summary>
    /// 計画のパスを順に記録して表示する。<paramref name="Lights"/> は計画済みの光源で、実行器は結果を書くだけ。
    /// 検証用の読み戻しは計画のキーで決まる。描画面の大きさが 0 で表示しなかったら false（呼び出し側はフレームを閉じない）。
    /// </summary>
    bool Execute(StagePipelinePlan Plan,StageLightSubmissions Lights);
}
