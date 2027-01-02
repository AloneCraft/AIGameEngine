using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.Windows.Windows;
namespace AIGameEngine.Graphics.D3D12;
/// <summary>
/// Lumen風の動的グローバルイルミネーションと反射（ADR-0078/M0111）。毎フレーム再計算し、ベイクしない。
/// <list type="bullet">
/// <item>サーフェスキャッシュ：距離場を持つ各メッシュに6枚のカードを作成する（メッシュ自身の空間にあるボックスの各面）。Stageプログラムの
/// LumenCardPSMainで一度撮影し、数フレームおきに太陽光（シャドウマップ、またはカスケード外ではグローバル距離場）、局所ライト、放射輝度キャッシュで照らすことで、
/// 光を間接反射させる。</item>
/// <item>放射輝度キャッシュ：カメラ周囲に、ワールドのボクセル格子に固定したクリップマップを配置する。プローブがグローバル距離場をトレースする。
/// ヒット時はメッシュ距離場上の数ステップ後にヒットオブジェクトのカードを読み、ミス時は空の放射輝度マップを読む。</item>
/// <item>Final Gather：サーフェスプリパス（LumenSurfacePSMain）で表面上の16または32ピクセルごとにプローブを置き、まずスクリーン、次に距離場を最後まで
/// トレースする。ヒットした面にカードがないときだけ、放射輝度キャッシュを読む。隣接プローブを使ってフィルタリングし、各ピクセルで補間して前フレームの値とブレンドする。</item>
/// <item>反射：各ピクセル（Highでは2x2ピクセルごと）にGGXサンプリングしたレイを1本ずつ使い、スクリーン、距離場、空の順にトレースする。
/// 粗いローブではプローブを読み取る。トレース結果はフィルタリングし、前フレームの値とブレンドする。</item>
/// </list>
/// Stageプログラムはt16から拡散照度を、t17から反射放射輝度を読む。ComputeパスはLumen.hlslにあり、ルートシグネチャはそのヘッダーを参照。
/// </summary>
internal sealed unsafe partial class StageLumen:IDisposable{
    internal const string ArtifactFileName="Lumen.cgeshaderartifact";
    internal const int OctahedronTexels=8;
    internal const int CacheTile=OctahedronTexels+2;
    internal const D3D12_RESOURCE_STATES ShaderResourceState=D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE|D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    internal const DXGI_FORMAT CardAlbedoFormat=DXGI_FORMAT_R8G8B8A8_UNORM;
    internal const DXGI_FORMAT CardNormalFormat=DXGI_FORMAT_R8G8B8A8_UNORM;
    internal const DXGI_FORMAT CardEmissiveFormat=DXGI_FORMAT_R16G16B16A16_FLOAT;
    internal const DXGI_FORMAT SurfaceNormalFormat=DXGI_FORMAT_R16G16B16A16_FLOAT;
    internal const DXGI_FORMAT SurfaceDistanceFormat=DXGI_FORMAT_R32_FLOAT;
    private const DXGI_FORMAT RadianceFormat=DXGI_FORMAT_R16G16B16A16_FLOAT;
    /// <summary>拡散照度とその履歴。太陽に照らされた白い床は、隣接画素へ半精度の上限値（65504）を超える光を与える。</summary>
    private const DXGI_FORMAT IrradianceFormat=DXGI_FORMAT_R32G32B32A32_FLOAT;
    private const DXGI_FORMAT OcclusionTraceFormat=DXGI_FORMAT_R8G8B8A8_SNORM;
    private const DXGI_FORMAT OcclusionFormat=DXGI_FORMAT_R16G16B16A16_SNORM;
    private const uint PassCardLighting=0;
    private const uint PassRadianceCache=1;
    private const uint PassScreenProbeTrace=2;
    private const uint PassScreenProbeFilter=3;
    private const uint PassIntegrate=4;
    private const uint PassReflectionTrace=5;
    private const uint PassReflectionResolve=6;
    private const uint PassVisualize=7;
    private const uint PassCardGather=8;
    private const uint PassReflectionFilter=9;
    private const uint PassOcclusionTrace=10;
    private const uint PassOcclusionResolve=11;
    private const uint PassCount=12;
    /// <summary>段の番号の順の名前。数が <see cref="PassCount"/> と違えば、ビルドが止まる。</summary>
    private static readonly string[]PassNames=new string[(int)PassCount]{"Lumen カードの照明","Lumen 放射輝度キャッシュ","Lumen プローブの追跡","Lumen プローブのならし","Lumen まとめ","Lumen 反射の追跡","Lumen 反射のならし","Lumen 可視化","Lumen カードの照り返し","Lumen 反射の仕上げ","Lumen 近くの遮り","Lumen 近くの遮りのならし"};
    /// <summary>段の番号の順の、Lumen.hlsl の入口の名前。</summary>
    private static readonly string[]PassEntries=new string[(int)PassCount]{"PassCardLightingCS","PassRadianceCacheCS","PassScreenProbeTraceCS","PassScreenProbeFilterCS","PassIntegrateCS","PassReflectionTraceCS","PassReflectionResolveCS","PassVisualizeCS","PassCardGatherCS","PassReflectionFilterCS","PassOcclusionTraceCS","PassOcclusionResolveCS"};
    private const uint ConstantsStride=1024;
    /// <summary>作業項目の面の番号に足す印。Lumen.hlsl の FreshCard と同じ値。</summary>
    private const uint FreshCard=0x100;
    private const uint FlagHistory=1;
    private const uint FlagSkyMap=2;
    /// <summary>直接光で数えた光る物がある。拡散の光線は、画面の色からその発光を拾わない。</summary>
    private const uint FlagDirectEmission=64;
    private const uint FlagGatherScreenTraces=4;
    private const uint FlagReflectionScreenTraces=8;
    private const uint FlagAutoExposure=16;
    private const uint FlagAmbientAfterExposure=128;
    private const uint FlagSceneColorHistory=32;
    private const uint FlagOcclusion=256;
    private const int ObjectRecordSize=144;
    /// <summary>マスの一覧の 1 件（物の距離場の箱と、物の番号）。Lumen.hlsl の CellObject と同じ並び。</summary>
    private const int CellObjectSize=32;
    private const int GridSide=256;
    private const float GridCellMeters=2f;
    private const int SrvClipmap=0;
    private const int SrvCardAlbedo=4;
    private const int SrvCardNormal=5;
    private const int SrvCardEmissive=6;
    private const int SrvCardDepth=7;
    private const int SrvCardRadiance=8;
    private const int SrvShadowAtlas=9;
    private const int SrvSkyRadiance=10;
    private const int SrvCacheRadiance=11;
    private const int SrvCacheIrradiance=12;
    private const int SrvSurfaceNormal=13;
    private const int SrvSurfaceDistance=14;
    private const int SrvPreviousSurfaceNormal=15;
    private const int SrvPreviousSurfaceDistance=16;
    private const int SrvSceneColorHistory=17;
    private const int SrvProbeRadiance=18;
    private const int SrvProbeInfo=19;
    private const int SrvProbeSh=20;
    private const int SrvDiffuseHistory=21;
    private const int SrvReflectionHistory=22;
    private const int SrvReflectionTrace=23;
    private const int SrvHistoryExposure=24;
    private const int SrvAmbientImage=25;
    private const int SrvOcclusionTrace=26;
    private const int SrvOcclusionHistory=27;
    private const int SrvDiffuseFramesHistory=28;
    private const int SrvCount=29;
    private const int UavCardRadiance=29;
    private const int UavCacheRadiance=30;
    private const int UavCacheIrradiance=31;
    private const int UavProbeRadiance=32;
    private const int UavProbeInfo=33;
    private const int UavProbeSh=34;
    private const int UavDiffuse=35;
    private const int UavReflectionTrace=36;
    private const int UavReflection=37;
    private const int UavVisualize=38;
    private const int UavCardIndirect=39;
    private const int UavOcclusionTrace=40;
    private const int UavOcclusion=41;
    private const int UavDiffuseFrames=42;
    private const int DescriptorCount=43;
    private const int RtvCardAlbedo=0;
    private const int RtvSurfaceNormal=3;
    private const int DsvCard=0;
    private const int DsvSurface=1;
    private readonly GraphicsDevice Device;
    private readonly string ArtifactPath;
    private readonly uint FrameCount;
    private readonly uint FrameConstantsStride;
    private ID3D12RootSignature*RootSignature;
    /// <summary>段ごとのパイプライン（段の番号の順）。空なら、まだ作っていない。</summary>
    private ID3D12PipelineState*[]Pipelines=[];
    private ID3D12DescriptorHeap*DescriptorHeap;
    private ID3D12DescriptorHeap*RtvHeap;
    private ID3D12DescriptorHeap*DsvHeap;
    private uint DescriptorSize;
    private uint RtvSize;
    private uint DsvSize;
    private ID3D12Resource*ConstantsBuffer;
    private byte*ConstantsMapped;
    private ID3D12Resource*CaptureConstants;
    private byte*CaptureConstantsMapped;
    private ID3D12Resource*DummyBuffer;
    /// <summary>シーン色の履歴を描画したときの自動露出状態（フレームの測光前にコピーする）。</summary>
    private ID3D12Resource*HistoryExposure;
    private UploadRing ObjectRing;
    private UploadRing CardRing;
    private UploadRing CellRing;
    private UploadRing CellObjectRing;
    private UploadRing WorkRing;
    private UploadRing ValidRing;
    // サーフェスキャッシュ。
    private LumenCardAtlas?Atlas;
    /// <summary>カードの細かさを見積もり直す間隔と、場所を全部取り直すまでに空ける間隔（フレーム）。</summary>
    private const int PlanIntervalFrames=16;
    private const int RepackIntervalFrames=120;
    private LumenCardPlan CardPlan=LumenCardPlan.Full;
    private int PlannedObjects;
    private int FramesSinceRepack;
    /// <summary>直前のフレームで、場所を取れないカードがあったか。</summary>
    private bool AllocationFailed;
    private readonly List<(float Distance,Vector3 Size)>PlanObjects=[];
    private readonly List<(float Distance,int Object,int Face,int Width,int Height)>CardRequests=[];
    private ID3D12Resource*CardAlbedo;
    private ID3D12Resource*CardNormal;
    private ID3D12Resource*CardEmissive;
    private ID3D12Resource*CardDepth;
    private ID3D12Resource*CardRadiance;
    /// <summary>カードの各テクセルが、まわりの面と空から受ける照度（rgb）と、重ねた回数（a）。いつも書き込める状態に置く。</summary>
    private ID3D12Resource*CardIndirect;
    private ObjectState[]Objects=[];
    // 放射輝度キャッシュ。
    private ID3D12Resource*CacheRadiance;
    private ID3D12Resource*CacheIrradiance;
    private int CacheProbeCount;
    private int CacheProbesPerRow;
    private readonly LumenRadianceCacheScheduler CacheScheduler=new();
    private TierKey?Tier;
    // 画面。
    private ID3D12Resource*SurfaceNormal;
    private ID3D12Resource*SurfaceDistance;
    private ID3D12Resource*PreviousSurfaceNormal;
    private ID3D12Resource*PreviousSurfaceDistance;
    private ID3D12Resource*SurfaceDepth;
    private ID3D12Resource*SceneColorHistory;
    private ID3D12Resource*ProbeRadiance;
    private ID3D12Resource*ProbeInfo;
    private ID3D12Resource*ProbeSh;
    private ID3D12Resource*Diffuse;
    private ID3D12Resource*DiffuseHistory;
    /// <summary>画素ごとの、間接光を重ねたコマの数。新しく見えた画素は 1 から数え直す。</summary>
    private ID3D12Resource*DiffuseFrames;
    private ID3D12Resource*DiffuseFramesHistory;
    private ID3D12Resource*ReflectionTrace;
    private ID3D12Resource*Reflection;
    private ID3D12Resource*ReflectionHistory;
    // 近くの遮り。r = 開いている割合、gba = 開いている向き。
    private ID3D12Resource*OcclusionTrace;
    private ID3D12Resource*Occlusion;
    private ID3D12Resource*OcclusionHistory;
    internal StagePassTimings?Timings{get;init;}
    private (int Width,int Height,int ProbeTexels,int ReflectionDownsample)?ScreenKey;
    private int ProbeCountX;
    private int ProbeCountY;
    private int TraceWidth;
    private int TraceHeight;
    // レンダラーが所有するリソース用に書き込むディスクリプター。
    private nint DescribedShadowAtlas;
    private nint DescribedSkyMap;
    private nint DescribedAmbientImage;
    private nint DescribedSceneColor;
    private LumenComputeBindings LastBindings;
    private readonly nint[]DescribedLevels=new nint[GlobalDistanceFieldSettings.MaximumClipmapCount];
    // フレーム。
    private readonly List<int>Records=[];
    private readonly List<Capture>Captures=[];
    private readonly List<(int Card,int Object,int Face,int Width,int Height)>LightCards=[];
    /// <summary>撮影済みのカード（このフレームの記録の順）。順番に照らすとき、何番目かで引く。</summary>
    private readonly List<(int Object,int Face)>CapturedCards=[];
    private int LightCursor;
    private int[]CellCounts=new int[GridSide*GridSide];
    private int[]CellStarts=new int[GridSide*GridSide];
    /// <summary>物ごとの <see cref="LumenObjectGrid.BoxReach"/>（Records の順）。</summary>
    private float[]BoxReaches=[];
    private readonly List<int>CellEntries=[];
    private FramePlan Plan;
    private bool HistoryValid;
    /// <summary>最後にリセットされてから履歴を蓄積したフレーム数。履歴が新しい間は新規サンプルの重みを1 / (frames + 1)とする。</summary>
    private bool SceneColorValid;
    private bool SurfaceValid;
    private Matrix4x4 PreviousViewProjection;
    private Vector3 PreviousCameraPosition;
    private LongVector3 PreviousOriginVoxel;
    private Vector3 PreviousOriginRemainder;
    private float PreviousExposure;
    private bool Disposed;
    internal StageLumen(GraphicsDevice Device,string StageArtifactPath,uint FrameCount,uint FrameConstantsStride){
        this.Device=Device;
        this.FrameCount=FrameCount;
        this.FrameConstantsStride=FrameConstantsStride;
        this.ArtifactPath=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(StageArtifactPath))??string.Empty,ArtifactFileName);
        D3D12_FEATURE_DATA_D3D12_OPTIONS Options=default;
        this.IsSupported=Device.Device->CheckFeatureSupport(D3D12_FEATURE.D3D12_FEATURE_D3D12_OPTIONS,&Options,(uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS)).SUCCEEDED
            &&Options.TypedUAVLoadAdditionalFormats!=0;
    }
    /// <summary>放射輝度キャッシュは、型付きRGBA16F UAV読み込みで各更新結果をプローブの前回放射輝度とブレンドする。</summary>
    internal bool IsSupported{get;}
    /// <summary>拡散または反射の出力を作成／再作成するたびに加算する。Stageのt16／t17ビューを更新するために使う。</summary>
    internal int Generation{get;private set;}
    internal bool HasOutputs=>this.Diffuse!=null;
    internal int CaptureCount=>this.Captures.Count;
    internal LumenStatistics Statistics{get;private set;}
    /// <summary>ティアごとの予算とサイズ（ADR-0078/M0111）。UnrealのHigh／Epicスケーラビリティに、PostProcessVolumeの品質設定を適用する。</summary>
    internal static LumenTier ResolveTier(in LumenSettings Settings,RenderScalability Scalability)=>LumenTier.Resolve(Settings,Scalability);
    // ---------------------------------------------------------------------------------------------------------------------------------------
    // フレームのCPU側計画：オブジェクトとそのカード、撮影、照明対象のカード、オブジェクト格子、放射輝度キャッシュのプローブ。
    /// <summary>
    /// このフレームの計画を立て、レコードをアップロードする。<paramref name="MeshRecord"/>はグローバル距離場におけるレンダラーメッシュのレコード
    ///（なければ-1）、<paramref name="MeshBounds"/>はその頂点境界を表す。距離場がまだなくLumenを実行できない場合はfalse。
    /// </summary>
    internal bool Prepare(uint FrameIndex,in LumenFrameInput Input,ReadOnlySpan<bool>Active,ReadOnlySpan<int>MeshIndices,ReadOnlySpan<int>MaterialIndices,ReadOnlySpan<int>MaterialVersions,
        ReadOnlySpan<Matrix4x4>Transforms,ReadOnlySpan<float>EmissiveScales,IReadOnlyDictionary<int,StageDirectEmission>DirectEmission,int ObjectCount,Func<int,int>MeshRecord,Func<int,(Vector3 Minimum,Vector3 Maximum)>RecordBox,Func<int,(Vector3 Minimum,Vector3 Maximum)>MeshBounds,
        Action WaitForGpuIdle){
        this.EnsurePipeline();
        var Tier=ResolveTier(Input.Settings,Input.Scalability);
        this.EnsureTier(Tier,WaitForGpuIdle);
        this.EnsureScreen(Input.Width,Input.Height,Tier,WaitForGpuIdle);
        var Field=Input.Field;
        // 前フレームからワールド上で動いた描画原点（カメラ）の距離。この値を足すと、前フレームの行列を今フレームの描画
        // 空間へ適用できる。
        var OriginDelta=new Vector3(Field.OriginVoxel.X-this.PreviousOriginVoxel.X,Field.OriginVoxel.Y-this.PreviousOriginVoxel.Y,Field.OriginVoxel.Z-this.PreviousOriginVoxel.Z)*Field.VoxelSizeMeters
            +(Field.OriginRemainder-this.PreviousOriginRemainder);
        var PreviousViewProjection=Matrix4x4.CreateTranslation(OriginDelta)*this.PreviousViewProjection;
        var PreviousCamera=this.PreviousCameraPosition-OriginDelta;
        var HistoryUsable=this.HistoryValid&&float.IsFinite(OriginDelta.X)&&float.IsFinite(OriginDelta.Y)&&float.IsFinite(OriginDelta.Z);
        // オブジェクト。
        if(this.Objects.Length<ObjectCount){
            Array.Resize(ref this.Objects,Math.Max(ObjectCount,this.Objects.Length*2));
        }
        this.HasDirectEmission=DirectEmission.Count>0;
        this.Records.Clear();
        this.Captures.Clear();
        this.LightCards.Clear();
        var Statistics=new LumenStatistics();
        List<(float Distance,int Object,int Face)>Pending=[];
        this.PlanObjects.Clear();
        for(var Index=0;Index<this.Objects.Length;Index++){
            ref var State=ref this.Objects[Index];
            var Record=Index<ObjectCount&&Active[Index]?MeshRecord(MeshIndices[Index]):-1;
            var Eligible=Record>=0&&IsFinite(Transforms[Index])&&Matrix4x4.Invert(Transforms[Index],out _);
            Vector3 BoxMinimum=default;
            Vector3 BoxMaximum=default;
            var Distance=0f;
            if(Eligible){
                var Bounds=MeshBounds(MeshIndices[Index]);
                (BoxMinimum,BoxMaximum)=LumenCards.CardBox(Bounds.Minimum,Bounds.Maximum);
                var Centre=Vector3.Transform((BoxMinimum+BoxMaximum)*0.5f,Transforms[Index]);
                var Radius=((BoxMaximum-BoxMinimum)*AxisScales(Transforms[Index])).Length()*0.5f;
                Distance=MathF.Max((Centre-Input.CameraPosition).Length()-Radius,0f);
                Eligible=Distance<=Input.Settings.SceneViewDistanceMeters;
            }
            if(State.Tracked&&(!Eligible||State.Mesh!=MeshIndices[Index]||State.Material!=MaterialIndices[Index])){
                this.Release(ref State);
            }
            if(!Eligible){
                continue;
            }
            if(!State.Tracked){
                State=new ObjectState{Tracked=true,Mesh=MeshIndices[Index],Material=MaterialIndices[Index],MaterialVersion=MaterialVersions[MaterialIndices[Index]],Faces=new CardAllocation[LumenCards.FaceCount],EmissiveScale=EmissiveScales[Index]};
            }
            if(State.MaterialVersion!=MaterialVersions[State.Material]){
                // 材質の中身が変わったので、カードの場所はそのままで撮り直す。
                State.MaterialVersion=MaterialVersions[State.Material];
                State.Captured=0;
            }
            State.BoxMinimum=BoxMinimum;
            State.BoxMaximum=BoxMaximum;
            State.Distance=Distance;
            State.Size=(BoxMaximum-BoxMinimum)*AxisScales(Transforms[Index]);
            this.PlanObjects.Add((Distance,State.Size));
            State.EmissiveScale=EmissiveScales[Index];
            State.LitThisFrame=0;
            State.RecordIndex=this.Records.Count;
            State.MeshRecord=Record;
            this.Records.Add(Index);
        }
        this.AllocateCards(Tier,Pending);
        // 撮影対象：フレーム予算内で、未撮影カードのうち近いものから処理する。
        Pending.Sort(static (A,B)=>A.Distance.CompareTo(B.Distance));
        for(var Index=0;Index<Pending.Count&&this.Captures.Count<Tier.CapturesPerFrame;Index++){
            var (_,ObjectIndex,Face)=Pending[Index];
            ref var State=ref this.Objects[ObjectIndex];
            ref var Card=ref State.Faces[Face];
            this.Captures.Add(new Capture(ObjectIndex,Face,LumenCards.CaptureProjection(Face,State.BoxMinimum,State.BoxMaximum),Card.X,Card.Y,Card.Width,Card.Height));
            State.Captured|=(byte)(1<<Face);
            this.LightCard(ObjectIndex,ref State,Face);
        }
        Statistics.Captures=this.Captures.Count;
        Statistics.PendingCaptures=Pending.Count-this.Captures.Count;
        // 照明対象カード：今フレームに撮影したカード、予算内で撮影済みの全カードをラウンドロビン処理する。
        var Texels=0;
        foreach(var Light in this.LightCards){
            Texels+=Light.Width*Light.Height;
        }
        this.CapturedCards.Clear();
        foreach(var ObjectIndex in this.Records){
            ref var State=ref this.Objects[ObjectIndex];
            for(var Face=0;Face<LumenCards.FaceCount;Face++){
                if((State.Captured&(1<<Face))!=0){
                    this.CapturedCards.Add((ObjectIndex,Face));
                }
            }
        }
        for(var Visited=0;Texels<Tier.CardTexelsPerFrame&&Visited<this.CapturedCards.Count;Visited++){
            this.LightCursor%=this.CapturedCards.Count;
            var (ObjectIndex,Face)=this.CapturedCards[this.LightCursor];
            Texels+=this.LightCard(ObjectIndex,ref this.Objects[ObjectIndex],Face);
            this.LightCursor++;
        }
        Statistics.LitCards=this.LightCards.Count;
        Statistics.LitTexels=Texels;
        // レコードとカード。
        this.ObjectRing.Ensure(this,Math.Max(this.Records.Count,1)*ObjectRecordSize,WaitForGpuIdle);
        this.CardRing.Ensure(this,Math.Max(this.Records.Count,1)*LumenCards.FaceCount*16,WaitForGpuIdle);
        var ObjectSlot=this.ObjectRing.Slot(FrameIndex);
        if(this.BoxReaches.Length<this.Records.Count){
            this.BoxReaches=new float[(int)BitOperations.RoundUpToPowerOf2((uint)this.Records.Count)];
        }
        var CardSlot=(uint*)this.CardRing.Slot(FrameIndex);
        for(var RecordIndex=0;RecordIndex<this.Records.Count;RecordIndex++){
            var ObjectIndex=this.Records[RecordIndex];
            ref var State=ref this.Objects[ObjectIndex];
            var Matrix=Transforms[ObjectIndex];
            Matrix4x4.Invert(Matrix,out var Inverse);
            var Target=(float*)(ObjectSlot+RecordIndex*ObjectRecordSize);
            WriteRows(Target,Inverse);
            WriteRows(Target+12,Matrix);
            this.BoxReaches[RecordIndex]=LumenObjectGrid.BoxReach(Matrix,Inverse);
            Target[24]=State.BoxMinimum.X;
            Target[25]=State.BoxMinimum.Y;
            Target[26]=State.BoxMinimum.Z;
            ((uint*)Target)[27]=(uint)State.MeshRecord;
            Target[28]=State.BoxMaximum.X;
            Target[29]=State.BoxMaximum.Y;
            Target[30]=State.BoxMaximum.Z;
            var Scale=AxisScales(Matrix);
            Target[31]=MathF.Min(Scale.X,MathF.Min(Scale.Y,Scale.Z));
            var Ready=0u;
            for(var Face=0;Face<LumenCards.FaceCount;Face++){
                var Card=State.Faces[Face];
                var CardTarget=CardSlot+(RecordIndex*LumenCards.FaceCount+Face)*4;
                CardTarget[0]=(uint)Card.X;
                CardTarget[1]=(uint)Card.Y;
                CardTarget[2]=(uint)Card.Width;
                CardTarget[3]=(uint)Card.Height;
                if(Card.Allocated&&(State.Captured&(1<<Face))!=0){
                    Ready|=1u<<Face;
                }
            }
            var CardsTarget=(uint*)(Target+32);
            CardsTarget[0]=(uint)(RecordIndex*LumenCards.FaceCount);
            CardsTarget[1]=Ready;
            // 直接光で数えた割合と、その範囲（半精度 2 つ）。0 なら、発光をすべて間接光で数える。
            CardsTarget[2]=0;
            if(this.HasDirectEmission&&DirectEmission.TryGetValue(ObjectIndex,out var Direct)){
                CardsTarget[2]=BitConverter.HalfToUInt16Bits((Half)Direct.Share)|(uint)BitConverter.HalfToUInt16Bits((Half)Direct.RangeMeters)<<16;
            }
            ((float*)CardsTarget)[3]=State.EmissiveScale;
            Statistics.Cards+=BitOperations.PopCount(Ready);
        }
        Statistics.Objects=this.Records.Count;
        Statistics.FreeAtlasPages=this.Atlas!.FreePageCount;
        Statistics.CardFit=this.CardPlan.Fit;
        // オブジェクト格子：カメラ周囲のセル列。各セルにはボックスが届くオブジェクトを記録する。
        var GridOrigin=new Vector2(MathF.Floor(Input.CameraPosition.X/GridCellMeters)*GridCellMeters-GridSide*GridCellMeters*0.5f,
            MathF.Floor(Input.CameraPosition.Z/GridCellMeters)*GridCellMeters-GridSide*GridCellMeters*0.5f);
        Array.Clear(this.CellCounts);
        Span<(int X0,int Z0,int X1,int Z1,Vector3 Low,Vector3 High)>Ranges=this.Records.Count<=1024?stackalloc (int,int,int,int,Vector3,Vector3)[this.Records.Count]:new(int,int,int,int,Vector3,Vector3)[this.Records.Count];
        for(var RecordIndex=0;RecordIndex<this.Records.Count;RecordIndex++){
            var ObjectIndex=this.Records[RecordIndex];
            ref var State=ref this.Objects[ObjectIndex];
            var (Low,High)=TransformBounds(State.BoxMinimum,State.BoxMaximum,Transforms[ObjectIndex]);
            var Margin=LumenObjectGrid.Margin(Field,Vector3.Max(Vector3.Abs(Low-Input.CameraPosition),Vector3.Abs(High-Input.CameraPosition)));
            var X0=Math.Clamp((int)MathF.Floor((Low.X-Margin-GridOrigin.X)/GridCellMeters),0,GridSide);
            var Z0=Math.Clamp((int)MathF.Floor((Low.Z-Margin-GridOrigin.Y)/GridCellMeters),0,GridSide);
            var X1=Math.Clamp((int)MathF.Floor((High.X+Margin-GridOrigin.X)/GridCellMeters),-1,GridSide-1);
            var Z1=Math.Clamp((int)MathF.Floor((High.Z+Margin-GridOrigin.Y)/GridCellMeters),-1,GridSide-1);
            var (FieldMinimum,FieldMaximum)=RecordBox(State.MeshRecord);
            (Low,High)=TransformBounds(FieldMinimum,FieldMaximum,Transforms[ObjectIndex]);
            Ranges[RecordIndex]=(X0,Z0,X1,Z1,Low,High);
            for(var Z=Z0;Z<=Z1;Z++){
                for(var X=X0;X<=X1;X++){
                    this.CellCounts[Z*GridSide+X]++;
                }
            }
        }
        var Running=0;
        for(var Cell=0;Cell<GridSide*GridSide;Cell++){
            this.CellStarts[Cell]=Running;
            Running+=this.CellCounts[Cell];
            Statistics.MaximumCellObjects=Math.Max(Statistics.MaximumCellObjects,this.CellCounts[Cell]);
        }
        this.CellRing.Ensure(this,GridSide*GridSide*8,WaitForGpuIdle);
        this.CellObjectRing.Ensure(this,Math.Max(Running,1)*CellObjectSize,WaitForGpuIdle);
        var CellSlot=(uint*)this.CellRing.Slot(FrameIndex);
        var CellObjectSlot=this.CellObjectRing.Slot(FrameIndex);
        // 送り先は CPU から読むととても遅いメモリなので、書くだけにする。次に書く場所は CellStarts を進めて数える。
        for(var Cell=0;Cell<GridSide*GridSide;Cell++){
            CellSlot[Cell*2]=(uint)this.CellStarts[Cell];
            CellSlot[Cell*2+1]=(uint)this.CellCounts[Cell];
        }
        for(var RecordIndex=0;RecordIndex<this.Records.Count;RecordIndex++){
            var (X0,Z0,X1,Z1,Low,High)=Ranges[RecordIndex];
            for(var Z=Z0;Z<=Z1;Z++){
                for(var X=X0;X<=X1;X++){
                    var Entry=(float*)(CellObjectSlot+(long)this.CellStarts[Z*GridSide+X]++*CellObjectSize);
                    Entry[0]=Low.X;
                    Entry[1]=Low.Y;
                    Entry[2]=Low.Z;
                    ((uint*)Entry)[3]=(uint)RecordIndex;
                    Entry[4]=High.X;
                    Entry[5]=High.Y;
                    Entry[6]=High.Z;
                    Entry[7]=this.BoxReaches[RecordIndex];
                }
            }
        }
        // 放射輝度キャッシュ：ワールドのボクセル格子に並ぶプローブのクリップマップ。新たにクリップで覆われたプローブを先にトレースする。
        var Levels=Tier.CacheLevels;
        var CacheOrigins=new Vector4[GlobalDistanceFieldSettings.MaximumClipmapCount];
        var CacheSlots=new uint[GlobalDistanceFieldSettings.MaximumClipmapCount*4];
        var CacheScales=new Vector4[GlobalDistanceFieldSettings.MaximumClipmapCount];
        Statistics.FreshProbes=this.CacheScheduler.Schedule(Field,Tier,CacheOrigins,CacheSlots,CacheScales);
        var CacheWork=this.CacheScheduler.Work;
        Statistics.TracedProbes=CacheWork.Count;
        // パスが参照する有効性は、今フレームのトレースを始める前の値（カードの照明が先）。新しいプローブは次のフレームから使う。
        this.ValidRing.Ensure(this,this.CacheProbeCount*4,WaitForGpuIdle);
        fixed(uint*Source=this.CacheScheduler.ValidFlags){
            Buffer.MemoryCopy(Source,this.ValidRing.Slot(FrameIndex),this.CacheProbeCount*4,this.CacheProbeCount*4);
        }
        this.CacheScheduler.MarkScheduledProbesValid();
        // 作業項目：カードタイル（8 x 8テクセル）、続いてプローブ。
        var TileCount=0;
        foreach(var Light in this.LightCards){
            TileCount+=((Light.Width+7)/8)*((Light.Height+7)/8);
        }
        this.WorkRing.Ensure(this,Math.Max(TileCount+CacheWork.Count,1)*16,WaitForGpuIdle);
        var Work=(uint*)this.WorkRing.Slot(FrameIndex);
        var WorkIndex=0;
        foreach(var Light in this.LightCards){
            ref var State=ref this.Objects[Light.Object];
            // 場所を取ってから初めて照らすカードは、前にその場所を使っていたカードの照り返しを引き継がない。
            var Kind=(uint)Light.Face;
            if((State.Gathered&(1<<Light.Face))==0){Kind|=FreshCard;}
            State.Gathered|=(byte)(1<<Light.Face);
            for(var TileY=0;TileY<(Light.Height+7)/8;TileY++){
                for(var TileX=0;TileX<(Light.Width+7)/8;TileX++){
                    Work[WorkIndex*4]=(uint)Light.Card;
                    Work[WorkIndex*4+1]=(uint)(TileX|(TileY<<16));
                    Work[WorkIndex*4+2]=(uint)State.RecordIndex;
                    Work[WorkIndex*4+3]=Kind;
                    WorkIndex++;
                }
            }
        }
        foreach(var Item in CacheWork){
            Work[WorkIndex*4]=Item.Level;
            Work[WorkIndex*4+1]=Item.Probe;
            Work[WorkIndex*4+2]=Item.HadData;
            Work[WorkIndex*4+3]=Item.Local;
            WorkIndex++;
        }
        this.Plan=new FramePlan(Tier,Input,TileCount,CacheWork.Count,GridOrigin,PreviousViewProjection,PreviousCamera,HistoryUsable,
            HistoryUsable&&this.SceneColorValid,CacheOrigins,CacheSlots,CacheScales,Levels);
        this.Statistics=Statistics;
        // 次のフレームで再投影する対象。
        this.PreviousViewProjection=Input.ViewProjection;
        this.PreviousCameraPosition=Input.CameraPosition;
        this.PreviousOriginVoxel=Field.OriginVoxel;
        this.PreviousOriginRemainder=Field.OriginRemainder;
        this.PlanPreviousExposure=this.PreviousExposure;
        this.PreviousExposure=Input.ManualExposure;
        return true;
    }
    /// <summary>カードをこのフレームの照明対象に加え、そのテクセル数を返す。もう入っていれば何もせず 0 を返す。</summary>
    private int LightCard(int ObjectIndex,ref ObjectState State,int Face){
        if((State.LitThisFrame&(1<<Face))!=0){return 0;}
        State.LitThisFrame|=(byte)(1<<Face);
        var Card=State.Faces[Face];
        this.LightCards.Add((State.RecordIndex*LumenCards.FaceCount+Face,ObjectIndex,Face,Card.Width,Card.Height));
        return Card.Width*Card.Height;
    }
    /// <summary>
    /// 物の数と目の位置に合う細かさで、カードの場所を取る。まだ撮っていない面を <paramref name="Pending"/> へ入れる。
    /// 細かさが変わったときと、入るはずなのに隙間が足りないときは、全部の場所を取り直す。
    /// </summary>
    private void AllocateCards(in LumenTier Tier,List<(float Distance,int Object,int Face)>Pending){
        this.FramesSinceRepack++;
        var Due=this.PlannedObjects!=this.PlanObjects.Count||this.FramesSinceRepack%PlanIntervalFrames==0;
        if(Due||this.AllocationFailed){
            var Plan=LumenCardBudget.Plan(CollectionsMarshal.AsSpan(this.PlanObjects),Tier.TexelsPerMeter,Tier.MaximumCardTexels,this.Atlas!.PageCount,this.CardPlan);
            this.PlannedObjects=this.PlanObjects.Count;
            if(Plan.Fit!=this.CardPlan.Fit||this.AllocationFailed&&this.FramesSinceRepack>=RepackIntervalFrames){
                foreach(var Index in this.Records){
                    for(var Face=0;Face<LumenCards.FaceCount;Face++){
                        this.FreeCard(ref this.Objects[Index],Face);
                    }
                }
                this.FramesSinceRepack=0;
            }
            this.CardPlan=Plan;
        }
        this.AllocationFailed=false;
        this.CardRequests.Clear();
        foreach(var Index in this.Records){
            ref var State=ref this.Objects[Index];
            var Wanted=State.Distance<=this.CardPlan.MaximumDistance;
            var Density=LumenCardBudget.Density(Tier.TexelsPerMeter,State.Distance)*this.CardPlan.Fit;
            for(var Face=0;Face<LumenCards.FaceCount;Face++){
                var (Width,Height)=LumenCards.Resolution(Face,State.Size,Density,Tier.MaximumCardTexels);
                var Card=State.Faces[Face];
                // カードは、サイズが2のべき乗を超えてずれたときだけ再割り当てする。ゆっくりスケールするオブジェクトのカードは維持する。
                if(Card.Allocated&&(!Wanted||Card.Width*4<=Width||Card.Width>=Width*4||Card.Height*4<=Height||Card.Height>=Height*4)){
                    this.FreeCard(ref State,Face);
                    Card=default;
                }
                if(!Wanted){
                    continue;
                }
                if(!Card.Allocated){
                    this.CardRequests.Add((State.Distance,Index,Face,Width,Height));
                }else if((State.Captured&(1<<Face))==0){
                    Pending.Add((State.Distance,Index,Face));
                }
            }
        }
        this.CardRequests.Sort(static (A,B)=>A.Distance.CompareTo(B.Distance));
        foreach(var (Distance,Index,Face,Width,Height) in this.CardRequests){
            if(this.Atlas!.TryAllocate(Width,Height,out var X,out var Y)){
                this.Objects[Index].Faces[Face]=new CardAllocation{Allocated=true,X=X,Y=Y,Width=Width,Height=Height};
                Pending.Add((Distance,Index,Face));
            }else{
                this.AllocationFailed=true;
            }
        }
    }
    private void FreeCard(ref ObjectState State,int Face){
        ref var Card=ref State.Faces[Face];
        if(Card.Allocated){
            this.Atlas!.Free(Card.X,Card.Y,Card.Width,Card.Height);
        }
        Card=default;
        State.Captured&=(byte)~(1<<Face);
        State.Gathered&=(byte)~(1<<Face);
    }
    private void Release(ref ObjectState State){
        for(var Face=0;Face<LumenCards.FaceCount;Face++){
            var Card=State.Faces[Face];
            if(Card.Allocated){
                this.Atlas!.Free(Card.X,Card.Y,Card.Width,Card.Height);
            }
        }
        State=default;
    }
    private static Vector3 AxisScales(in Matrix4x4 Matrix)=>new(
        new Vector3(Matrix.M11,Matrix.M12,Matrix.M13).Length(),new Vector3(Matrix.M21,Matrix.M22,Matrix.M23).Length(),new Vector3(Matrix.M31,Matrix.M32,Matrix.M33).Length());
    /// <summary>点を行ベクトル行列で変換する3x4行を出力する。出力軸ごとに(dot(row.xyz, p) + row.w)を計算する。</summary>
    private static void WriteRows(float*Target,in Matrix4x4 Matrix){
        Target[0]=Matrix.M11;
        Target[1]=Matrix.M21;
        Target[2]=Matrix.M31;
        Target[3]=Matrix.M41;
        Target[4]=Matrix.M12;
        Target[5]=Matrix.M22;
        Target[6]=Matrix.M32;
        Target[7]=Matrix.M42;
        Target[8]=Matrix.M13;
        Target[9]=Matrix.M23;
        Target[10]=Matrix.M33;
        Target[11]=Matrix.M43;
    }
    private static (Vector3 Low,Vector3 High)TransformBounds(Vector3 Minimum,Vector3 Maximum,in Matrix4x4 Matrix){
        var Low=new Vector3(float.MaxValue);
        var High=new Vector3(float.MinValue);
        for(var Corner=0;Corner<8;Corner++){
            var Point=Vector3.Transform(new Vector3((Corner&1)==0?Minimum.X:Maximum.X,(Corner&2)==0?Minimum.Y:Maximum.Y,(Corner&4)==0?Minimum.Z:Maximum.Z),Matrix);
            Low=Vector3.Min(Low,Point);
            High=Vector3.Max(High,Point);
        }
        return (Low,High);
    }
    private static bool IsFinite(in Matrix4x4 Matrix)=>
        float.IsFinite(Matrix.M11)&&float.IsFinite(Matrix.M12)&&float.IsFinite(Matrix.M13)&&float.IsFinite(Matrix.M14)
        &&float.IsFinite(Matrix.M21)&&float.IsFinite(Matrix.M22)&&float.IsFinite(Matrix.M23)&&float.IsFinite(Matrix.M24)
        &&float.IsFinite(Matrix.M31)&&float.IsFinite(Matrix.M32)&&float.IsFinite(Matrix.M33)&&float.IsFinite(Matrix.M34)
        &&float.IsFinite(Matrix.M41)&&float.IsFinite(Matrix.M42)&&float.IsFinite(Matrix.M43)&&float.IsFinite(Matrix.M44);
    // ---------------------------------------------------------------------------------------------------------------------------------------
    // ラスタライズ：レンダラーがStageルートシグネチャを使って、これらのターゲットへサーフェスプリパスとカード撮影を描画する。
    internal Capture CaptureAt(int Index)=>this.Captures[Index];
    internal byte*CaptureFrameSlot(uint FrameIndex,int Index)=>this.CaptureConstantsMapped+this.CaptureOffset(FrameIndex,Index);
    internal ulong CaptureFrameAddress(uint FrameIndex,int Index)=>this.CaptureConstants->GetGPUVirtualAddress()+this.CaptureOffset(FrameIndex,Index);
    private ulong CaptureOffset(uint FrameIndex,int Index)=>((ulong)FrameIndex*MaximumCaptures+(ulong)Index)*this.FrameConstantsStride;
    private const int MaximumCaptures=512;
    internal D3D12_CPU_DESCRIPTOR_HANDLE CardRtv(int Target)=>new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),RtvCardAlbedo+Target,this.RtvSize);
    internal D3D12_CPU_DESCRIPTOR_HANDLE CardDsv=>new(this.DsvHeap->GetCPUDescriptorHandleForHeapStart(),DsvCard,this.DsvSize);
    internal D3D12_CPU_DESCRIPTOR_HANDLE SurfaceRtv(int Target)=>new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),RtvSurfaceNormal+Target,this.RtvSize);
    internal D3D12_CPU_DESCRIPTOR_HANDLE SurfaceDsv=>new(this.DsvHeap->GetCPUDescriptorHandleForHeapStart(),DsvSurface,this.DsvSize);
    /// <summary>再投影用に前フレームのサーフェスを保持した後、サーフェスターゲットを書き込み可能にしてクリアする（距離0は何もないことを示す）。</summary>
    internal void BeginSurface(ID3D12GraphicsCommandList*CommandList){
        if(this.SurfaceValid){
            D3D12_RESOURCE_BARRIER*ToCopy=stackalloc D3D12_RESOURCE_BARRIER[4];
            ToCopy[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceNormal,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_SOURCE);
            ToCopy[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceDistance,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_SOURCE);
            ToCopy[2]=D3D12_RESOURCE_BARRIER.InitTransition(this.PreviousSurfaceNormal,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_DEST);
            ToCopy[3]=D3D12_RESOURCE_BARRIER.InitTransition(this.PreviousSurfaceDistance,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_DEST);
            CommandList->ResourceBarrier(4,ToCopy);
            CommandList->CopyResource(this.PreviousSurfaceNormal,this.SurfaceNormal);
            CommandList->CopyResource(this.PreviousSurfaceDistance,this.SurfaceDistance);
            D3D12_RESOURCE_BARRIER*Back=stackalloc D3D12_RESOURCE_BARRIER[4];
            Back[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceNormal,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
            Back[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceDistance,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
            Back[2]=D3D12_RESOURCE_BARRIER.InitTransition(this.PreviousSurfaceNormal,D3D12_RESOURCE_STATE_COPY_DEST,ShaderResourceState);
            Back[3]=D3D12_RESOURCE_BARRIER.InitTransition(this.PreviousSurfaceDistance,D3D12_RESOURCE_STATE_COPY_DEST,ShaderResourceState);
            CommandList->ResourceBarrier(4,Back);
        }else{
            D3D12_RESOURCE_BARRIER*ToTarget=stackalloc D3D12_RESOURCE_BARRIER[2];
            ToTarget[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceNormal,ShaderResourceState,D3D12_RESOURCE_STATE_RENDER_TARGET);
            ToTarget[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceDistance,ShaderResourceState,D3D12_RESOURCE_STATE_RENDER_TARGET);
            CommandList->ResourceBarrier(2,ToTarget);
        }
        var Zero=Vector4.Zero;
        CommandList->ClearRenderTargetView(this.SurfaceRtv(0),(float*)&Zero,0,null);
        CommandList->ClearRenderTargetView(this.SurfaceRtv(1),(float*)&Zero,0,null);
        CommandList->ClearDepthStencilView(this.SurfaceDsv,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,0,null);
    }
    internal void EndSurface(ID3D12GraphicsCommandList*CommandList){
        D3D12_RESOURCE_BARRIER*Back=stackalloc D3D12_RESOURCE_BARRIER[2];
        Back[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceNormal,D3D12_RESOURCE_STATE_RENDER_TARGET,ShaderResourceState);
        Back[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SurfaceDistance,D3D12_RESOURCE_STATE_RENDER_TARGET,ShaderResourceState);
        CommandList->ResourceBarrier(2,Back);
        this.SurfaceValid=true;
    }
    internal void BeginCaptures(ID3D12GraphicsCommandList*CommandList){
        D3D12_RESOURCE_BARRIER*ToTarget=stackalloc D3D12_RESOURCE_BARRIER[4];
        ToTarget[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardAlbedo,ShaderResourceState,D3D12_RESOURCE_STATE_RENDER_TARGET);
        ToTarget[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardNormal,ShaderResourceState,D3D12_RESOURCE_STATE_RENDER_TARGET);
        ToTarget[2]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardEmissive,ShaderResourceState,D3D12_RESOURCE_STATE_RENDER_TARGET);
        ToTarget[3]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardDepth,ShaderResourceState,D3D12_RESOURCE_STATE_DEPTH_WRITE);
        CommandList->ResourceBarrier(4,ToTarget);
    }
    /// <summary>カードをメッシュへ描画する前に、すべてのターゲットにあるカードタイル1つ分をクリアする。</summary>
    internal void ClearCard(ID3D12GraphicsCommandList*CommandList,in Capture Card){
        RECT Rect=new(){left=Card.X,top=Card.Y,right=Card.X+Card.Width,bottom=Card.Y+Card.Height};
        var Zero=Vector4.Zero;
        for(var Target=0;Target<3;Target++){
            CommandList->ClearRenderTargetView(this.CardRtv(Target),(float*)&Zero,1,&Rect);
        }
        CommandList->ClearDepthStencilView(this.CardDsv,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,1,&Rect);
    }
    internal void EndCaptures(ID3D12GraphicsCommandList*CommandList){
        D3D12_RESOURCE_BARRIER*Back=stackalloc D3D12_RESOURCE_BARRIER[4];
        Back[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardAlbedo,D3D12_RESOURCE_STATE_RENDER_TARGET,ShaderResourceState);
        Back[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardNormal,D3D12_RESOURCE_STATE_RENDER_TARGET,ShaderResourceState);
        Back[2]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardEmissive,D3D12_RESOURCE_STATE_RENDER_TARGET,ShaderResourceState);
        Back[3]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardDepth,D3D12_RESOURCE_STATE_DEPTH_WRITE,ShaderResourceState);
        CommandList->ResourceBarrier(4,Back);
    }
    // ---------------------------------------------------------------------------------------------------------------------------------------
    // コンピュート処理。
    /// <summary>
    /// <see cref="Prepare"/>とラスタライズ処理の後で、このフレームの各パスを記録する。Computeルートシグネチャ、パイプライン、
    /// ディスクリプタヒープを置き換える。Stageプログラムから拡散と反射の出力を読み取り可能な状態にする。
    /// </summary>
    internal void RecordCompute(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,in LumenComputeBindings Bindings){
        this.DescribeExternal(Bindings);
        this.LastBindings=Bindings;
        var Flags=this.Bind(CommandList,FrameIndex,Bindings);
        this.RecordPasses(CommandList,FrameIndex,Bindings,Flags,this.WorkRing.Address(FrameIndex,this.DummyBuffer));
    }
    /// <summary>
    /// デバッグ用（Unrealのr.Lumen.Visualize）：このフレームの照明済み映像を、白い面上の拡散照度、反射、またはサーフェスキャッシュで上書きする。
    /// このフレームの露出を適用する。HDRターゲットは引き続きレンダーターゲットである。
    /// </summary>
    internal void RecordVisualize(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,LumenVisualization Mode,ID3D12Resource*HdrColor){
        if(this.DescribedSceneColor!=(nint)HdrColor){
            this.DescribedSceneColor=(nint)HdrColor;
            this.WriteTextureUav(HdrColor,RadianceFormat,UavVisualize);
        }
        var Flags=this.Bind(CommandList,FrameIndex,this.LastBindings);
        D3D12_RESOURCE_BARRIER ToUav=D3D12_RESOURCE_BARRIER.InitTransition(HdrColor,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        CommandList->ResourceBarrier(1,&ToUav);
        this.VisualizeMode=(uint)Mode;
        this.Dispatch(CommandList,FrameIndex,PassVisualize,Flags,((uint)this.Plan.Input.Width+7u)/8u,((uint)this.Plan.Input.Height+7u)/8u,1);
        D3D12_RESOURCE_BARRIER ToTarget=D3D12_RESOURCE_BARRIER.InitTransition(HdrColor,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,D3D12_RESOURCE_STATE_RENDER_TARGET);
        CommandList->ResourceBarrier(1,&ToTarget);
    }
    private uint VisualizeMode;
    private bool HasDirectEmission;
    private uint Bind(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,in LumenComputeBindings Bindings){
        var Plan=this.Plan;
        var Input=Plan.Input;
        CommandList->SetComputeRootSignature(this.RootSignature);
        ID3D12DescriptorHeap*Heap=this.DescriptorHeap;
        CommandList->SetDescriptorHeaps(1,&Heap);
        var Start=this.DescriptorHeap->GetGPUDescriptorHandleForHeapStart();
        CommandList->SetComputeRootConstantBufferView(1,Bindings.FrameConstants);
        CommandList->SetComputeRootShaderResourceView(2,this.ObjectRing.Address(FrameIndex,this.DummyBuffer));
        CommandList->SetComputeRootShaderResourceView(3,this.CardRing.Address(FrameIndex,this.DummyBuffer));
        CommandList->SetComputeRootShaderResourceView(4,this.CellRing.Address(FrameIndex,this.DummyBuffer));
        CommandList->SetComputeRootShaderResourceView(5,this.CellObjectRing.Address(FrameIndex,this.DummyBuffer));
        CommandList->SetComputeRootShaderResourceView(6,Bindings.Field.MeshRecordAddress!=0?Bindings.Field.MeshRecordAddress:this.DummyBuffer->GetGPUVirtualAddress());
        CommandList->SetComputeRootShaderResourceView(7,Bindings.Field.MeshDistanceAddress!=0?Bindings.Field.MeshDistanceAddress:this.DummyBuffer->GetGPUVirtualAddress());
        CommandList->SetComputeRootShaderResourceView(8,Bindings.LocalLights);
        CommandList->SetComputeRootShaderResourceView(9,Bindings.SpotShadowProjections);
        CommandList->SetComputeRootShaderResourceView(10,Bindings.PointShadowProjections);
        CommandList->SetComputeRootShaderResourceView(11,Bindings.SkyIrradianceSh);
        CommandList->SetComputeRootShaderResourceView(12,this.WorkRing.Address(FrameIndex,this.DummyBuffer));
        CommandList->SetComputeRootShaderResourceView(13,Bindings.ExposureState);
        CommandList->SetComputeRootShaderResourceView(14,this.ValidRing.Address(FrameIndex,this.DummyBuffer));
        CommandList->SetComputeRootDescriptorTable(15,Start);
        CommandList->SetComputeRootDescriptorTable(16,new D3D12_GPU_DESCRIPTOR_HANDLE(Start,UavCardRadiance,this.DescriptorSize));
        var Flags=0u;
        if(Plan.HistoryValid){Flags|=FlagHistory;}
        if(Plan.SceneColorValid){Flags|=FlagSceneColorHistory;}
        if(Bindings.SkyMap!=null){Flags|=FlagSkyMap;}
        if(Input.Settings.FinalGatherScreenTraces){Flags|=FlagGatherScreenTraces;}
        if(Input.Settings.ReflectionScreenTraces){Flags|=FlagReflectionScreenTraces;}
        if(Input.AutoExposure){Flags|=FlagAutoExposure;}
        if(this.HasDirectEmission){Flags|=FlagDirectEmission;}
        if(Input.AmbientImage.AfterExposure){Flags|=FlagAmbientAfterExposure;}
        if(Input.Settings.AmbientOcclusionIntensity>0f){Flags|=FlagOcclusion;}
        return Flags;
    }
    private void RecordPasses(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,in LumenComputeBindings Bindings,uint Flags,ulong WorkAddress){
        var Plan=this.Plan;
        var Tier=Plan.Tier;
        var Input=Plan.Input;
        // 8：カードから光線を飛ばし、前のフレームまでのカードの明るさを照り返しとして集める。
        // 0：カードの照明（Computeからもシャドウアトラスを読む）。
        if(Plan.CardTiles>0){
            CommandList->SetComputeRootShaderResourceView(12,WorkAddress);
            this.Dispatch(CommandList,FrameIndex,PassCardGather,Flags,(uint)Plan.CardTiles,1,1);
            var Written=D3D12_RESOURCE_BARRIER.InitUAV(this.CardIndirect);
            CommandList->ResourceBarrier(1,&Written);
            D3D12_RESOURCE_BARRIER*Before=stackalloc D3D12_RESOURCE_BARRIER[2];
            Before[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardRadiance,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            Before[1]=D3D12_RESOURCE_BARRIER.InitTransition(Bindings.ShadowAtlas,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,ShaderResourceState);
            CommandList->ResourceBarrier(2,Before);
            this.Dispatch(CommandList,FrameIndex,PassCardLighting,Flags,(uint)Plan.CardTiles,1,1);
            D3D12_RESOURCE_BARRIER*After=stackalloc D3D12_RESOURCE_BARRIER[2];
            After[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.CardRadiance,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState);
            After[1]=D3D12_RESOURCE_BARRIER.InitTransition(Bindings.ShadowAtlas,ShaderResourceState,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
            CommandList->ResourceBarrier(2,After);
        }
        // 1：放射輝度キャッシュ。
        if(Plan.CacheProbes>0){
            D3D12_RESOURCE_BARRIER*Before=stackalloc D3D12_RESOURCE_BARRIER[2];
            Before[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.CacheRadiance,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            Before[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.CacheIrradiance,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            CommandList->ResourceBarrier(2,Before);
            CommandList->SetComputeRootShaderResourceView(12,WorkAddress+(ulong)Plan.CardTiles*16);
            this.Dispatch(CommandList,FrameIndex,PassRadianceCache,Flags,(uint)Plan.CacheProbes,1,1);
            D3D12_RESOURCE_BARRIER*After=stackalloc D3D12_RESOURCE_BARRIER[2];
            After[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.CacheRadiance,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState);
            After[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.CacheIrradiance,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState);
            CommandList->ResourceBarrier(2,After);
        }
        CommandList->SetComputeRootShaderResourceView(12,WorkAddress);
        // 2～3：スクリーンプローブ。
        this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.ProbeRadiance,this.ProbeInfo);
        this.Dispatch(CommandList,FrameIndex,PassScreenProbeTrace,Flags,(uint)this.ProbeCountX,(uint)this.ProbeCountY,1);
        this.Transition(CommandList,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState,this.ProbeRadiance,this.ProbeInfo);
        this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.ProbeSh,null);
        this.Dispatch(CommandList,FrameIndex,PassScreenProbeFilter,Flags,(uint)this.ProbeCountX,(uint)this.ProbeCountY,1);
        this.Transition(CommandList,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState,this.ProbeSh,null);
        // 4：統合し、結果を次のフレームの履歴として保持する。
        this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.Diffuse,this.DiffuseFrames);
        this.Dispatch(CommandList,FrameIndex,PassIntegrate,Flags,((uint)Input.Width+7u)/8u,((uint)Input.Height+7u)/8u,1);
        this.CopyToHistory(CommandList,this.Diffuse,this.DiffuseHistory,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        this.CopyToHistory(CommandList,this.DiffuseFrames,this.DiffuseFramesHistory,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        // 10-11：近くの遮り。粗い反射が読むので、反射より先に行う。
        if((Flags&FlagOcclusion)!=0){
            this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.OcclusionTrace,null);
            this.Dispatch(CommandList,FrameIndex,PassOcclusionTrace,Flags,((uint)Input.Width+7u)/8u,((uint)Input.Height+7u)/8u,1);
            this.Transition(CommandList,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState,this.OcclusionTrace,null);
            this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.Occlusion,null);
            this.Dispatch(CommandList,FrameIndex,PassOcclusionResolve,Flags,((uint)Input.Width+7u)/8u,((uint)Input.Height+7u)/8u,1);
            this.CopyToHistory(CommandList,this.Occlusion,this.OcclusionHistory,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        }
        // 5-6：反射。
        if(Tier.Reflections&&Input.Settings.Reflections){
            this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.ReflectionTrace,null);
            this.Dispatch(CommandList,FrameIndex,PassReflectionTrace,Flags,((uint)this.TraceWidth+7u)/8u,((uint)this.TraceHeight+7u)/8u,1);
            this.Transition(CommandList,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState,this.ReflectionTrace,null);
            this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.Reflection,null);
            this.Dispatch(CommandList,FrameIndex,PassReflectionResolve,Flags,((uint)Input.Width+7u)/8u,((uint)Input.Height+7u)/8u,1);
            this.CopyToHistory(CommandList,this.Reflection,this.ReflectionHistory,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            // ためた値は履歴に残し、描画が読む値だけを、周りともう一度ならす。
            this.Transition(CommandList,ShaderResourceState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,this.Reflection,null);
            this.Dispatch(CommandList,FrameIndex,PassReflectionFilter,Flags,((uint)Input.Width+7u)/8u,((uint)Input.Height+7u)/8u,1);
            this.Transition(CommandList,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ShaderResourceState,this.Reflection,null);
        }
        // 今フレームの露出（測光はメインパスの後）は、次フレームのシーンカラー履歴に使う。
        D3D12_RESOURCE_BARRIER*ToCopy=stackalloc D3D12_RESOURCE_BARRIER[2];
        ToCopy[0]=D3D12_RESOURCE_BARRIER.InitTransition(Bindings.ExposureStateResource,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_SOURCE);
        ToCopy[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.HistoryExposure,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_DEST);
        CommandList->ResourceBarrier(2,ToCopy);
        CommandList->CopyBufferRegion(this.HistoryExposure,0,Bindings.ExposureStateResource,0,16);
        D3D12_RESOURCE_BARRIER*Back=stackalloc D3D12_RESOURCE_BARRIER[2];
        Back[0]=D3D12_RESOURCE_BARRIER.InitTransition(Bindings.ExposureStateResource,D3D12_RESOURCE_STATE_COPY_SOURCE,ShaderResourceState);
        Back[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.HistoryExposure,D3D12_RESOURCE_STATE_COPY_DEST,ShaderResourceState);
        CommandList->ResourceBarrier(2,Back);
        this.HistoryValid=true;
    }
    /// <summary>照明済みフレーム（カメラプレビュー前、空を含む）をコピーし、次フレームのシーンカラー履歴にする。HDRターゲットはレンダーターゲットである。</summary>
    internal void CopySceneColor(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*HdrColor){
        D3D12_RESOURCE_BARRIER*Before=stackalloc D3D12_RESOURCE_BARRIER[2];
        Before[0]=D3D12_RESOURCE_BARRIER.InitTransition(HdrColor,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Before[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneColorHistory,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_DEST);
        CommandList->ResourceBarrier(2,Before);
        CommandList->CopyResource(this.SceneColorHistory,HdrColor);
        D3D12_RESOURCE_BARRIER*After=stackalloc D3D12_RESOURCE_BARRIER[2];
        After[0]=D3D12_RESOURCE_BARRIER.InitTransition(HdrColor,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        After[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneColorHistory,D3D12_RESOURCE_STATE_COPY_DEST,ShaderResourceState);
        CommandList->ResourceBarrier(2,After);
        this.SceneColorValid=true;
    }
    /// <summary>履歴を破棄する（Lumenを使わないフレーム、カメラカット、リサイズ時）。次のフレームは自身のサンプルから開始する。</summary>
    internal void InvalidateHistory(){
        this.HistoryValid=false;
        this.SceneColorValid=false;
        this.SurfaceValid=false;
    }
    private void CopyToHistory(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*Current,ID3D12Resource*History,D3D12_RESOURCE_STATES CurrentState){
        D3D12_RESOURCE_BARRIER*Before=stackalloc D3D12_RESOURCE_BARRIER[2];
        Before[0]=D3D12_RESOURCE_BARRIER.InitTransition(Current,CurrentState,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Before[1]=D3D12_RESOURCE_BARRIER.InitTransition(History,ShaderResourceState,D3D12_RESOURCE_STATE_COPY_DEST);
        CommandList->ResourceBarrier(2,Before);
        CommandList->CopyResource(History,Current);
        D3D12_RESOURCE_BARRIER*After=stackalloc D3D12_RESOURCE_BARRIER[2];
        After[0]=D3D12_RESOURCE_BARRIER.InitTransition(Current,D3D12_RESOURCE_STATE_COPY_SOURCE,ShaderResourceState);
        After[1]=D3D12_RESOURCE_BARRIER.InitTransition(History,D3D12_RESOURCE_STATE_COPY_DEST,ShaderResourceState);
        CommandList->ResourceBarrier(2,After);
    }
    private void Transition(ID3D12GraphicsCommandList*CommandList,D3D12_RESOURCE_STATES From,D3D12_RESOURCE_STATES To,ID3D12Resource*First,ID3D12Resource*Second){
        D3D12_RESOURCE_BARRIER*Barriers=stackalloc D3D12_RESOURCE_BARRIER[2];
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(First,From,To);
        var Count=1u;
        if(Second!=null){
            Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(Second,From,To);
            Count=2;
        }
        CommandList->ResourceBarrier(Count,Barriers);
    }
    private void Dispatch(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,uint Pass,uint Flags,uint GroupsX,uint GroupsY,uint GroupsZ){
        var Slot=FrameIndex*PassCount+Pass;
        this.WriteConstants((float*)(this.ConstantsMapped+Slot*ConstantsStride),Pass,Flags);
        CommandList->SetComputeRootConstantBufferView(0,this.ConstantsBuffer->GetGPUVirtualAddress()+Slot*ConstantsStride);
        CommandList->SetPipelineState(this.Pipelines[Pass]);
        CommandList->Dispatch(GroupsX,GroupsY,GroupsZ);
        this.Timings?.Mark(CommandList,PassNames[Pass]);
    }
    private void WriteConstants(float*Target,uint Pass,uint Flags){
        var Plan=this.Plan;
        var Input=Plan.Input;
        var Tier=Plan.Tier;
        var Integers=(uint*)Target;
        Integers[0]=Pass;
        Integers[1]=Pass==PassVisualize?this.VisualizeMode:Pass is PassCardLighting or PassCardGather?(uint)Plan.CardTiles:(uint)Plan.CacheProbes;
        Integers[2]=Input.FrameNumber;
        Integers[3]=Flags;
        Integers[4]=(uint)Input.Width;
        Integers[5]=(uint)Input.Height;
        Integers[6]=(uint)this.TraceWidth;
        Integers[7]=(uint)this.TraceHeight;
        Integers[8]=(uint)this.ProbeCountX;
        Integers[9]=(uint)this.ProbeCountY;
        Integers[10]=(uint)Tier.ProbeTexels;
        Integers[11]=(uint)Tier.ReflectionDownsample;
        // プローブはフレームごとにタイル内を移動する（Halton 2、3）。レイの向きは、プローブごとに Lumen.hlsl の ProbeRayPlace が決める。
        var Frame=Input.FrameNumber;
        Target[12]=MathF.Floor(Halton(Frame%16+1,2)*Tier.ProbeTexels);
        Target[13]=MathF.Floor(Halton(Frame%16+1,3)*Tier.ProbeTexels);
        Target[14]=0f;
        Target[15]=0f;
        var ViewProjection=Input.ViewProjection;
        var Inverse=Input.InverseViewProjection;
        var Previous=Plan.PreviousViewProjection;
        Buffer.MemoryCopy(&ViewProjection,Target+16,64,64);
        Buffer.MemoryCopy(&Inverse,Target+32,64,64);
        Buffer.MemoryCopy(&Previous,Target+48,64,64);
        Store(Target,64,Input.CameraPosition,this.PreviousExposureForHistory);
        Store(Target,68,Plan.PreviousCamera,0f);
        Target[72]=Input.Settings.MaxTraceDistanceMeters;
        Target[73]=0f;
        Target[74]=2f;
        Target[75]=Input.Settings.MaxRoughnessToTraceReflections;
        Target[76]=Tier.AtlasTexels;
        Target[77]=1f/Tier.AtlasTexels;
        Target[78]=Input.Settings.DiffuseColorBoost;
        Target[79]=Input.Settings.SkylightLeaking;
        Target[80]=Plan.GridOrigin.X;
        Target[81]=0f;
        Target[82]=Plan.GridOrigin.Y;
        Target[83]=GridCellMeters;
        Integers[84]=GridSide;
        Integers[85]=(uint)this.Records.Count;
        Integers[86]=0;
        Integers[87]=0;
        for(var Level=0;Level<4;Level++){
            *(Vector4*)(Target+88+Level*4)=Plan.CacheScales[Level];
            *(Vector4*)(Target+104+Level*4)=Plan.CacheOrigins[Level];
            Integers[120+Level*4]=Plan.CacheSlots[Level*4];
            Integers[121+Level*4]=Plan.CacheSlots[Level*4+1];
            Integers[122+Level*4]=Plan.CacheSlots[Level*4+2];
            Integers[123+Level*4]=Plan.CacheSlots[Level*4+3];
        }
        Integers[136]=(uint)Plan.CacheLevels;
        Integers[137]=(uint)Tier.CacheResolution;
        Integers[138]=(uint)this.CacheProbesPerRow;
        Integers[139]=0;
        for(var Level=0;Level<4;Level++){
            var (Scale,Origin,Texel)=Input.Clipmaps[Level];
            *(Vector4*)(Target+140+Level*4)=Scale;
            *(Vector4*)(Target+156+Level*4)=Origin;
            *(Vector4*)(Target+172+Level*4)=Texel;
        }
        Integers[188]=(uint)Input.ClipmapLevels;
        Integers[189]=0;
        Integers[190]=0;
        Integers[191]=0;
        // UE5 のスクリーンプローブ時間フィルターに近い滑らかさ（約 16 フレーム蓄積）で、斑点のちらつきを抑える。
        // 履歴がそれより短い画素は、シェーダーが、その画素に重ねた数で平均する。
        Target[192]=MathF.Min(1f,0.06f*Input.Settings.FinalGatherLightingUpdateSpeed);
        Target[193]=0f;
        Target[194]=0.75f;
        Target[195]=Input.ManualExposure;
        var Ambient=Input.AmbientImage;
        Store(Target,196,Ambient.Color,Ambient.Levels);
        for(var Index=0;Index<AmbientImage.CoefficientCount;Index++){
            var Coefficient=Vector3.Zero;
            if(Ambient.Irradiance is{}Known){Coefficient=Known[Index];}
            Store(Target,200+Index*4,Coefficient,0f);
        }
        static void Store(float*Target,int Index,Vector3 Value,float W){
            Target[Index]=Value.X;
            Target[Index+1]=Value.Y;
            Target[Index+2]=Value.Z;
            Target[Index+3]=W;
        }
    }
    /// <summary>この画像を読むために、見え方を書き直す必要があるか。書き直す前に、GPU が使い終わるのを待つ。</summary>
    internal bool NeedsDescribing(ID3D12Resource*AmbientImage)=>this.DescribedAmbientImage!=(nint)AmbientImage;
    /// <summary>前フレームの手動露出。シーンカラー履歴はこの値で描画されている。</summary>
    private float PreviousExposureForHistory=>this.Plan.SceneColorValid?this.PlanPreviousExposure:0f;
    private float PlanPreviousExposure;
    private static float Halton(uint Index,uint Base){
        var Fraction=1f;
        var Result=0f;
        while(Index>0){
            Fraction/=Base;
            Result+=Fraction*(Index%Base);
            Index/=Base;
        }
        return Result;
    }
    /// <summary>影のアトラスを作り直したときに呼ぶ。新しいアトラスが前と同じ番地に置かれても、記述子を書き直す。</summary>
    internal void ForgetShadowAtlas()=>this.DescribedShadowAtlas=0;
    /// <summary>変化したレンダラー所有リソースのディスクリプターを書き込む（GPUがアイドル、またはまだ読み込まれていないとき）。</summary>
    private void DescribeExternal(in LumenComputeBindings Bindings){
        for(var Level=0;Level<GlobalDistanceFieldSettings.MaximumClipmapCount;Level++){
            var Resource=Bindings.Field.Level(Level<Bindings.Field.LevelCount?Level:0);
            if(this.DescribedLevels[Level]==(nint)Resource){
                continue;
            }
            this.DescribedLevels[Level]=(nint)Resource;
            D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=DXGI_FORMAT_R16_FLOAT,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE3D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
            Srv.Texture3D.MipLevels=1;
            this.Device.Device->CreateShaderResourceView(Resource,&Srv,this.CpuHandle(SrvClipmap+Level));
        }
        if(this.DescribedShadowAtlas!=(nint)Bindings.ShadowAtlas){
            this.DescribedShadowAtlas=(nint)Bindings.ShadowAtlas;
            this.WriteTextureSrv(Bindings.ShadowAtlas,DXGI_FORMAT_R32_FLOAT,SrvShadowAtlas);
        }
        if(this.DescribedSkyMap!=(nint)Bindings.SkyMap){
            this.DescribedSkyMap=(nint)Bindings.SkyMap;
            this.WriteTextureSrv(Bindings.SkyMap,RadianceFormat,SrvSkyRadiance);
        }
        if(this.DescribedAmbientImage!=(nint)Bindings.AmbientImage){
            this.DescribedAmbientImage=(nint)Bindings.AmbientImage;
            this.WriteTextureSrv(Bindings.AmbientImage,StageScreenEffects.PictureFormat(Bindings.AmbientImage,true),SrvAmbientImage);
        }
    }
    /// <summary>Stageのt16（拡散照度）とt17（反射放射輝度）ビューを書き込む。出力が作成されるまではnullビュー。</summary>
    internal void WriteShadingDescriptors(D3D12_CPU_DESCRIPTOR_HANDLE DiffuseHandle,D3D12_CPU_DESCRIPTOR_HANDLE ReflectionHandle){
        D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=IrradianceFormat,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
        Srv.Texture2D.MipLevels=1;
        this.Device.Device->CreateShaderResourceView(this.Diffuse,&Srv,DiffuseHandle);
        Srv.Format=RadianceFormat;
        this.Device.Device->CreateShaderResourceView(this.Reflection,&Srv,ReflectionHandle);
    }
    /// <summary>近くの遮り（r = 開いている割合）を、Stage の t14 へ見せる。画面と同じ大きさ。</summary>
    internal void WriteOcclusionDescriptor(D3D12_CPU_DESCRIPTOR_HANDLE Handle){
        D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=OcclusionFormat,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
        Srv.Texture2D.MipLevels=1;
        this.Device.Device->CreateShaderResourceView(this.Occlusion,&Srv,Handle);
    }
}
/// <summary>Lumen風照明における、フレーム1つ分の入力（ADR-0078/M0111）。</summary>
internal readonly record struct LumenFrameInput(
    LumenSettings Settings,
    RenderScalability Scalability,
    GlobalDistanceFieldSettings Field,
    (Vector4 Scale,Vector4 Origin,Vector4 Texel)[]Clipmaps,
    int ClipmapLevels,
    Matrix4x4 ViewProjection,
    Matrix4x4 InverseViewProjection,
    Vector3 CameraPosition,
    int Width,
    int Height,
    uint FrameNumber,
    bool AutoExposure,
    float ManualExposure,
    LumenAmbientImage AmbientImage);
/// <summary>一様に足す、周りの景色の光（<see cref="AmbientImage"/>）。<paramref name="Levels"/> は画像の縮めた段の数で、0 なら光は無し。</summary>
internal readonly record struct LumenAmbientImage(Vector3 Color,int Levels,Vector3[]?Irradiance,bool AfterExposure);
/// <summary>Computeパスが読み込むレンダラーのバッファとテクスチャ。</summary>
internal readonly unsafe struct LumenComputeBindings{
    internal ulong FrameConstants{get;init;}
    internal ulong LocalLights{get;init;}
    internal ulong SpotShadowProjections{get;init;}
    internal ulong PointShadowProjections{get;init;}
    internal ulong SkyIrradianceSh{get;init;}
    internal ulong ExposureState{get;init;}
    internal ID3D12Resource*ExposureStateResource{get;init;}
    internal ID3D12Resource*ShadowAtlas{get;init;}
    internal ID3D12Resource*SkyMap{get;init;}
    internal ID3D12Resource*AmbientImage{get;init;}
    internal StageGlobalDistanceField Field{get;init;}
}
/// <summary>Lumen風照明が直近フレームに行った処理（診断とテスト用）。</summary>
internal record struct LumenStatistics{
    public int Objects;
    public int Cards;
    public int Captures;
    public int PendingCaptures;
    public int LitCards;
    public int LitTexels;
    public int FreshProbes;
    public int TracedProbes;
    public int FreeAtlasPages;
    /// <summary>場所を取れたカードの細かさに掛けた割合（<see cref="LumenCardPlan.Fit"/>）。</summary>
    public float CardFit;
    /// <summary>オブジェクト格子の 1 マスに入った物の、いちばん多い数。シェーダーの MaximumCellObjects を超えた分は、光線が当たっても見つからない。</summary>
    public int MaximumCellObjects;
}
