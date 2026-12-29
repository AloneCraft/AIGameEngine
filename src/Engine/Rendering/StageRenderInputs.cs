using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// レンダラーに依存しないメッシュ形状データ（ADR-0018）。位置、法線、接線、UV を GPU バッファとして個別に持つ。メッシュインデックスを参照する各
/// <see cref="StageObjectCreateInfo"/> で共有する。
/// </summary>
public readonly struct StageMeshCreateInfo {
    public required IReadOnlyList<Vector3>Positions { get; init;}
    public required IReadOnlyList<Vector3>Normals { get; init;}
    /// <summary>xyz は接線方向、w は従法線の符号を表す。全メッシュで法線マップを使えるよう必須項目とする（省略不可）。glTF インポーターは TANGENT を読み取るか生成して必ず用意する。</summary>
    public required IReadOnlyList<Vector4>Tangents { get; init;}
    public required IReadOnlyList<Vector2>Uvs { get; init;}
    public required IReadOnlyList<uint>Indices { get; init;}
    /// <summary>スキニングメッシュのスキン影響（ADR-0066）。剛体ジオメトリでは null。各スキニングメッシュを個別にスキニングするため、インスタンスごとに独自のメッシュを用意する。</summary>
    public StageSkinCreateInfo?Skin { get; init;}
    /// <summary>事前生成したメッシュの符号付き距離場（ADR-0078/M0110）。距離場のあるメッシュを使うオブジェクトは、グローバル距離場に含まれる。</summary>
    public MeshDistanceField?DistanceField { get; init;}
    /// <summary>
    /// 仮想ジオメトリ(ADR-0100 決定 3、M0130)。あれば、主パス・影・Lumen・カメラプレビューはこの塊の階層から主ビューに要る細かさの塊を選んで描く。
    /// 上の通常の頂点と三角形は、観察者の表示、距離場、仮想ジオメトリの版の無い描画で使う。
    /// </summary>
    public Pipeline.StageVirtualGeometryCreateInfo?VirtualGeometry { get; init;}
    /// <summary>同じメッシュを大勢まとめて描く設定。あれば、<c>SetMeshInstances</c> で渡した数だけ描く。距離場と仮想ジオメトリは使わない。</summary>
    public StageInstancingCreateInfo?Instancing { get; init;}
    /// <summary>形の差分（モーフ）。描画器は使わず、頂点を作り直す側が <c>RenderServer.MeshSource</c> から読む。</summary>
    public IReadOnlyList<StageMorphTarget>?Morphs { get; init;}
    /// <summary>
    /// 頂点ごとの色と、2〜4 枚目の貼り位置。材質の計算だけが読む。無ければ、色は白、貼り位置は 1 枚目と同じ。
    /// 数は頂点と同じ。<see cref="HasPieces"/> の形では、後ろにもう 1 回分、値の 2～4 組目（<see cref="Pipeline.StageVertexExtra.More"/>）を並べてもよい。
    /// </summary>
    public IReadOnlyList<Pipeline.StageVertexExtra>?Extras { get; init;}
    /// <summary><see cref="Extras"/> の色・乱数・4 つの値を、1 個ごとの値としても材質の計算へ渡すか。粒のように、1 つの形に何個分もの頂点を入れるときに使う。</summary>
    public bool HasPieces { get; init;}
}
/// <summary>翻訳を終えた材質の計算 1 つ。描画器は、同じ物（参照）を使う材質の PSO を共有する。</summary>
public sealed class StageMaterialProgram(ShaderArtifacts.MaterialProgramDocument Document,ShaderArtifacts.ShaderArtifactDocument Artifact) {
    private readonly Dictionary<string,byte[]>Bytecodes=Artifact.Entries.ToDictionary(static Entry=>Entry.LogicalName,static Entry=>Entry.Dxil,StringComparer.Ordinal);
    public ShaderArtifacts.MaterialProgramDocument Document { get; }=Document;
    /// <summary>計算の中身の印。</summary>
    public string Hash { get; }=Artifact.SemanticHash;
    public byte[]Bytecode(string Entry)=>this.Bytecodes.TryGetValue(Entry,out var Found)?Found:throw new InvalidDataException($"The material program has no entry '{Entry}'.");
}
/// <summary>材質の計算へ渡す値。<paramref name="Values"/> と <paramref name="Textures"/> は、計算のファイルに書いた順に並べる。</summary>
public sealed record StageMaterialProgramInputs(StageMaterialProgram Program,Vector4[]Values,RenderTextureResource?[]Textures);
/// <summary>形の差分 1 つ。<paramref name="Vertices"/> の頂点だけが動く。</summary>
public sealed record StageMorphTarget(string Name,int[]Vertices,Vector3[]Positions,Vector3[]Normals);
/// <summary><see cref="JointCount"/> 個の行列パレットを参照する、頂点ごとの関節インデックスと重み（8組）。</summary>
public sealed class StageSkinCreateInfo {
    public required int JointCount { get; init;}
    public required IReadOnlyList<ushort>JointIndices { get; init;}
    public required IReadOnlyList<float>Weights { get; init;}
}
/// <summary>検証済みの glTF metallic-roughness 形式マテリアルを、レンダラーに依存せず表す。テクスチャスロットには不変の正準 RGBA8 リソースを格納し、符号化された PNG/JPEG バイト列はこの境界を越えない。</summary>
public readonly struct StageMaterialCreateInfo() {
    public required Vector4 BaseColorFactor { get; init;}
    public required float RoughnessFactor { get; init;}
    public required float MetallicFactor { get; init;}
    /// <summary>トーンマッピングとブルームの前に加算する HDR 発光 RGB 係数。</summary>
    public Vector3 EmissiveFactor { get; init;}
    /// <summary>物理的に設定された発光輝度（cd/m²、nit）。</summary>
    public Vector3 EmissiveNits { get; init;}
    /// <summary>直接光の発光パッチのスケーリングに使う、発光テクスチャの平均リニア輝度。1なら係数と強度だけを使うマテリアルの結果を維持する。</summary>
    public float EmissiveTextureLuminanceScale { get; init;}=1f;
    public RenderTextureResource?BaseColorTexture { get; init;}
    public RenderTextureResource?NormalTexture { get; init;}
    /// <summary>任意の glTF 生発光テクスチャ。可視の自己発光と発光パッチの両方に反映する。</summary>
    public RenderTextureResource?EmissiveTexture { get; init;}
    /// <summary>glTF 標準のパック済みテクスチャ。G はラフネス、B はメタリック。</summary>
    public RenderTextureResource?MetallicRoughnessTexture { get; init;}
    /// <summary>通常のマテリアルでは null、そうでなければベースカラーの上にワールド空間で描画するプロシージャルグリッド（M0098）。</summary>
    public StageWorldGrid?WorldGrid { get; init;}
    /// <summary>抜き・視差・皮膚・クリアコート・層・半透明・デカールの設定。null なら普通の不透明な表面で、今までの描き方のまま。</summary>
    public StageSurface?Surface { get; init;}
}
/// <summary>表面を、下の絵とどう重ねるか。値はシェーダーの <c>SurfaceExtraData.Blend</c> と同じ。</summary>
public enum StageSurfaceBlend:uint {
    /// <summary>不透明。</summary>
    Opaque,
    /// <summary>基本色の画像の透明度がしきい値より小さい所を抜く。影も抜ける。</summary>
    Masked,
    /// <summary>奥が透ける。奥から順に重ねる。影は落とさない。</summary>
    Translucent,
    /// <summary>箱の中にある表面へ、箱の上の面から下へ向けて貼る。物体の形は描かない。</summary>
    Decal,
}
/// <summary>普通の不透明な表面に無い性質（<see cref="StageMaterialCreateInfo.Surface"/>）。どの値も 0 なら、その性質は使わない。</summary>
public sealed record StageSurface {
    public StageSurfaceBlend Blend { get; init;}
    /// <summary>裏からも見えるか。裏では法線を裏返して光を当てる。false なら裏の面を描かない。</summary>
    public bool TwoSided { get; init;}
    /// <summary>濃さ（0〜1）。半透明とデカールで使う。</summary>
    public float Opacity { get; init;}=1f;
    /// <summary>抜くかどうかを決める透明度のしきい値。</summary>
    public float MaskThreshold { get; init;}=0.5f;
    /// <summary>奥の絵のずれの強さ[m]。面の傾きに応じて、この距離だけ奥の点がずれて見える。</summary>
    public float Refraction { get; init;}
    /// <summary>高さの画像で彫り込む深さ[m]。</summary>
    public float ParallaxDepth { get; init;}
    public RenderTextureResource?HeightTexture { get; init;}
    /// <summary>上に塗った透明な膜の強さ（0〜1）と粗さ。</summary>
    public float ClearCoat { get; init;}
    public float ClearCoatRoughness { get; init;}
    /// <summary>光が中へ入って回り込む幅（0〜1）と、回り込む光の色。</summary>
    public float SubsurfaceWrap { get; init;}
    public Vector3 SubsurfaceColor { get; init;}
    /// <summary>2 つ目の層の量（0〜1）、上を向いた面だけにのせる度合い（0 なら向きを見ない）、境のぼかし。</summary>
    public float LayerAmount { get; init;}
    public float LayerSlope { get; init;}
    public float LayerSoftness { get; init;}
    public Vector3 LayerColor { get; init;}
    public float LayerRoughness { get; init;}
    public float LayerMetallic { get; init;}
    /// <summary>層がのりやすい所ほど明るい画像（赤）。</summary>
    public RenderTextureResource?LayerTexture { get; init;}
    public Vector2 UvScale { get; init;}=Vector2.One;
    public Vector2 UvOffset { get; init;}
    /// <summary>影を段で塗り分ける設定。null なら使わない。使うと、金属、粗さ、クリアコート、回り込む光は効かない。</summary>
    public StageToon?Toon { get; init;}
    /// <summary>輪郭線の設定。null なら線を引かない。</summary>
    public StageOutline?Outline { get; init;}
    /// <summary>表面の色や形を求める計算。あれば、重ね方と裏の見え方としきい値とトゥーンのほかの値は使わない。</summary>
    public StageMaterialProgramInputs?Program { get; init;}
    /// <summary>主な描画の後で、下の絵に混ぜる表面か。</summary>
    public bool BlendsWithScene=>this.Blend is StageSurfaceBlend.Translucent or StageSurfaceBlend.Decal;
    /// <summary>輪郭線を引くか。混ぜる表面と、頂点を動かすか画素を抜く計算の材質では、形が合わないので引かない。</summary>
    public bool DrawsOutline=>this.Outline is{ WidthMeters:>0f,MaximumPixels:>0f }&&!this.BlendsWithScene
        &&(this.Program is null||this.Program.Program.Document is{ HasOffset:false,Blend:ShaderArtifacts.MaterialProgramBlend.Opaque });
}
/// <summary>影を段で塗り分ける設定（<see cref="StageSurface.Toon"/>）。境目は、面の向きと光の来る向きの内積（1 は光の正面、0 は真横、-1 は真裏）で決める。</summary>
public sealed record StageToon {
    /// <summary>明るい所と影の境目（0〜1）。面が光の真横より裏を向くと、いつも影になる。</summary>
    public float ShadowEdge { get; init;}=0.1f;
    /// <summary>境目のぼかしの半分の幅。0 に近いほど、くっきり分かれる。</summary>
    public float Blur { get; init;}=0.02f;
    /// <summary>影の色。光の当たった色に掛ける割合（リニア RGB）。</summary>
    public Vector3 ShadowColor { get; init;}=new(0.6f,0.55f,0.65f);
    /// <summary>2 つ目の濃い影の境目（-1〜<see cref="ShadowEdge"/>）。-1 なら使わない。</summary>
    public float DeepEdge { get; init;}=-1f;
    public Vector3 DeepColor { get; init;}
    /// <summary>縁の光の幅（0〜1）。0 なら使わない。</summary>
    public float RimWidth { get; init;}
    /// <summary>縁の光の色。その場所へ届く光に掛けて足す（リニア RGB）。</summary>
    public Vector3 RimColor { get; init;}=Vector3.One;
    /// <summary>光の側へこの距離[m]進んだ辺りにも光が届かなければ、影の色ではなく、環境の光だけの明るさになる。屋内で影が光って見えるのを防ぐ。体の厚みより大きくする。</summary>
    public float ShadowReach { get; init;}=2f;
}
/// <summary>輪郭線の設定（<see cref="StageSurface.Outline"/>）。形を法線の向きに膨らませ、裏の面だけを描く。</summary>
public sealed record StageOutline {
    /// <summary>線の太さ[m]。離れるほど、画面では細くなる。</summary>
    public float WidthMeters { get; init;}
    /// <summary>画面での太さの上限[画素]。</summary>
    public float MaximumPixels { get; init;}=4f;
    /// <summary>線の色（リニア RGB）。その場所へ届く光に掛ける。</summary>
    public Vector3 Color { get; init;}
}
/// <summary>ワールド位置から各ピクセルのグリッドを生成するため、メッシュの大きさや UV にかかわらず床や壁で同じ大きさを保つ（シェーダーが支配的なワールド軸に沿って投影する）。マテリアルのベースカラーは線の間の表面色。</summary>
/// <param name="GridSizeMeters">主グリッド線の間隔。</param>
/// <param name="SubGridDivisions">主グリッドの1区画に含める補助グリッド区画の数。</param>
/// <param name="WireHalfWidth">各区画の幅に対する線幅の半分の割合（主グリッドと補助グリッドで共通）。</param>
/// <param name="GridColor">主グリッド線のリニア RGB 色。</param>
/// <param name="SubGridColor">補助グリッド線のリニア RGB 色。</param>
public readonly record struct StageWorldGrid(float GridSizeMeters,int SubGridDivisions,float WireHalfWidth,Vector3 GridColor,Vector3 SubGridColor,bool AnchorToObject=false);
/// <summary>描画要素1つ。メッシュとマテリアルの組み合わせ。複数のオブジェクトで同じメッシュやマテリアルのインデックスを参照できる（1つの焼き付け済みメッシュを共有する20個の立方体、または単色マテリアルを共有する形状の異なる2つの小道具など）。</summary>
public readonly struct StageObjectCreateInfo {
    public required int MeshIndex { get; init;}
    public required int MaterialIndex { get; init;}
    /// <summary>空きスロット。作成後にオブジェクトが削除された状態（M0105）。デバイス消失後にレンダラーを再構築するとき、Render Server だけが設定する。</summary>
    public bool Removed { get; init;}
}
/// <summary>簡易指数高さフォグ（ADR-0018）。UE の独立した第2フォグ層や散乱キューブマップ機能はモデル化せず、地面（Y=0）より高いほど密度を下げる。</summary>
public readonly record struct FogParams(float Density,float HeightFalloff,Vector3 Color){
    public static FogParams None=>new(0f,0f,Vector3.Zero);
}
