using CSharpGameEngine.Rendering.Pipeline;
using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 物理ベースの大気係数（ADR-0069）。距離はキロメートル、散乱係数はキロメートルあたりで表し、Unreal Engine の SkyAtmosphere コンポーネントに合わせる。インポートした値
/// の単位変換は不要。既定値は Unreal の地球プリセット。<see cref="AerialPerspectiveDistanceScale"/> が 0 より大きいと、
/// <see cref="AerialPerspectiveStartKm"/> より遠い物が空気でかすむ（距離にこの倍率を掛けて計算する）。
/// </summary>
public readonly record struct SkyAtmosphereSettings(
    Vector3 RayleighScatteringPerKm,
    float RayleighScaleHeightKm,
    Vector3 MieScatteringPerKm,
    Vector3 MieAbsorptionPerKm,
    float MieScaleHeightKm,
    float MieAnisotropy,
    Vector3 OzoneAbsorptionPerKm,
    float OzoneTipAltitudeKm,
    float OzoneWidthKm,
    float BottomRadiusKm,
    float AtmosphereHeightKm,
    Vector3 GroundAlbedo,
    float MultiScatteringFactor,
    float AerialPerspectiveDistanceScale=0f,
    float AerialPerspectiveStartKm=0.1f,
    bool HighPrecision=true){
    public static SkyAtmosphereSettings Earth=>new(
        new Vector3(0.175287f,0.409607f,1f)*0.0331f,8f,
        new Vector3(1f,1f,1f)*0.003996f,new Vector3(1f,1f,1f)*0.000444f,1.2f,0.8f,
        new Vector3(0.345561f,1f,0.045189f)*0.001881f,25f,30f,
        6360f,60f,new Vector3(0.401978f,0.401978f,0.401978f),1f);
    public float TopRadiusKm=>this.BottomRadiusKm+this.AtmosphereHeightKm;
    public bool IsValid=>
        IsFiniteNonNegative(this.RayleighScatteringPerKm)&&this.RayleighScaleHeightKm>0f
        &&IsFiniteNonNegative(this.MieScatteringPerKm)&&IsFiniteNonNegative(this.MieAbsorptionPerKm)
        &&this.MieScaleHeightKm>0f&&this.MieAnisotropy>-1f&&this.MieAnisotropy<1f
        &&IsFiniteNonNegative(this.OzoneAbsorptionPerKm)&&this.OzoneWidthKm>0f
        &&this.BottomRadiusKm>0f&&this.AtmosphereHeightKm>0f&&float.IsFinite(this.BottomRadiusKm+this.AtmosphereHeightKm)
        &&IsFiniteNonNegative(this.GroundAlbedo)&&float.IsFinite(this.MultiScatteringFactor)&&this.MultiScatteringFactor>=0f
        &&float.IsFinite(this.AerialPerspectiveDistanceScale)&&this.AerialPerspectiveDistanceScale>=0f&&float.IsFinite(this.AerialPerspectiveStartKm)&&this.AerialPerspectiveStartKm>=0f;
    internal static bool IsFiniteNonNegative(Vector3 Value)=>
        float.IsFinite(Value.X)&&float.IsFinite(Value.Y)&&float.IsFinite(Value.Z)&&Value.X>=0f&&Value.Y>=0f&&Value.Z>=0f;
}
/// <summary>大気から取り込んだスカイライト。<see cref="Intensity"/> を取り込んだ放射輝度に乗算する。</summary>
/// <param name="CaptureDistanceMeters">カメラからこの距離より遠い物（空の球など）の色も、空の光に入れる。0 なら入れない。大気が無くても働く。</param>
public readonly record struct SkyLightSettings(float Intensity,Vector3 LowerHemisphereRadiance,float CaptureDistanceMeters=0f){
    public bool IsValid=>float.IsFinite(this.Intensity)&&this.Intensity>=0f&&SkyAtmosphereSettings.IsFiniteNonNegative(this.LowerHemisphereRadiance)
        &&float.IsFinite(this.CaptureDistanceMeters)&&this.CaptureDistanceMeters>=0f;
}
public enum ExposureMode {
    /// <summary>Scale = 2^-EV100（レンダラーの従来の動作）。</summary>
    Legacy,
    /// <summary>Scale = 2^Compensation / (1.2 * 2^EV100)。Unreal Engine が使う物理カメラモデル。</summary>
    PhysicalCamera,
    /// <summary>
    /// Unreal のヒストグラム自動露出。シーンから測定した EV100 における物理カメラの露出を使う（GPU 上で測定する <c>LuminanceHistogram.hlsl</c>）。値は [
    /// <see cref="ExposureSettings.Ev100"/>、<see cref="ExposureSettings.MaxEv100"/>] に制限する。
    /// </summary>
    AutoHistogram,
}
public enum ToneMapper {
    /// <summary>リニア UNORM ターゲット向けの Narkowicz ACES 近似（レンダラーの従来の動作）。</summary>
    LegacyAces,
    /// <summary>AP1 で適用する Unreal Engine のフィルム調カーブと、その後の sRGB 変換関数。</summary>
    UnrealFilmicSrgb,
}
/// <summary>
/// 露出モデル。<see cref="Ev100"/> は <see cref="ExposureMode.PhysicalCamera"/> の固定 EV100 であり、
/// <see cref="ExposureMode.AutoHistogram"/> の最小値でもある。<see cref="MaxEv100"/>、<see cref="SpeedUp"/>、
/// <see cref="SpeedDown"/>（明るい／暗いシーンへ適応する毎秒の速度）は、ヒストグラム方式でのみ使う。Unreal の既定値はそれぞれ3と1。
/// <see cref="MiddleGrey"/> は、測った平均の輝度を露出の後でどの明るさに合わせるか。Unreal は 0.18。
/// <see cref="MeterFloor"/> より暗い画素は数えず、<see cref="MeterCeiling"/> より明るい画素はその輝度として数える（どちらも 0 なら制限なし）。
/// <see cref="MeterEqualChannels"/> なら、色の 3 成分の平均を輝度とみなす。
/// 平均するのは、暗い順に並べた画素のうち <see cref="MeterLow"/> から <see cref="MeterHigh"/> までの割合。同じ値なら測らず、平均の輝度を 1 とみなす。
/// </summary>
public readonly record struct ExposureSettings(ExposureMode Mode,float Ev100,float Compensation,float MaxEv100=0f,float SpeedUp=3f,float SpeedDown=1f,float MiddleGrey=ExposureSettings.ReflectedLightMeterGrey,float MeterFloor=0f,float MeterCeiling=0f,bool MeterEqualChannels=false,float MeterLow=0.1f,float MeterHigh=0.9f){
    /// <summary>反射光の露出計（K=12.5）が、測った平均の輝度を合わせる明るさ。100／12.5 で EV100 にし、1.2 倍した値の逆数。</summary>
    public const float ReflectedLightMeterGrey=12.5f/(100f*1.2f);
    /// <summary>測った輝度の log2 に足して、EV100 にする数。</summary>
    public float MeterStops=>-MathF.Log2(1.2f*this.MiddleGrey);
    public static ExposureSettings Legacy=>new(ExposureMode.Legacy,0f,0f);
    public bool IsValid=>float.IsFinite(this.Ev100)&&float.IsFinite(this.Compensation)
        &&(this.Mode!=ExposureMode.AutoHistogram
            ||(float.IsFinite(this.MaxEv100)&&this.MaxEv100>=this.Ev100
                &&float.IsFinite(this.SpeedUp)&&this.SpeedUp>0f&&float.IsFinite(this.SpeedDown)&&this.SpeedDown>0f
                &&float.IsFinite(this.MiddleGrey)&&this.MiddleGrey>0f&&this.MeterLow>=0f&&this.MeterHigh>=this.MeterLow&&this.MeterHigh<=1f
                &&float.IsFinite(this.MeterFloor)&&this.MeterFloor>=0f&&float.IsFinite(this.MeterCeiling)&&(this.MeterCeiling==0f||this.MeterCeiling>=this.MeterFloor)));
    /// <summary>トーンマッピング前にシーン輝度へ適用する線形乗数。ヒストグラム方式は最小 EV100 から開始する。</summary>
    public float Scale(float CameraEv100)=>this.Mode==ExposureMode.Legacy
        ?PhysicalLightUnits.Ev100ToExposureScale(CameraEv100)
        :this.PhysicalScale(this.Ev100);
    /// <summary>露出補正の係数：2^Compensation / (1.2 * 2^EV100)。</summary>
    public float PhysicalScale(float MeteredEv100)=>MathF.Pow(2f,this.Compensation)/(1.2f*MathF.Pow(2f,MeteredEv100));
    /// <summary>測光を行わない軽量描画の露出。手動露出では補正量から固定 EV100 を引く。</summary>
    public static float PreviewScale(float Compensation,float? ManualEv100){
        float Stops=Compensation-(ManualEv100??0f);
        return float.IsFinite(Stops)?MathF.Pow(2f,Math.Clamp(Stops,-8f,8f)):1f;
    }
}
/// <summary>Unreal Engine 方式の指数高さフォグ。レイに沿ったフォグ量 Density * 2^(-Falloff * (height - FogHeight)) を解析式で積分する。各値はメートル単位で表す。</summary>
/// <param name="VolumetricAlbedo">カメラから <paramref name="VolumetricDistanceMeters"/> までの霧が、受けた光をはね返す割合。その先の霧は白とみなす。</param>
/// <param name="VolumetricDistanceMeters">光の筋をたどる距離。0 なら体積の霧は無し。</param>
public readonly record struct PhysicalHeightFogSettings(
    float DensityPerMeter,float HeightFalloffPerMeter,float FogHeightMeters,
    Vector3 InscatteringLuminance,float SkyAtmosphereContributionScale,float MaxOpacity,
    Vector3 VolumetricAlbedo,float VolumetricDistanceMeters){
    public bool IsValid=>float.IsFinite(this.DensityPerMeter)&&this.DensityPerMeter>=0f
        &&float.IsFinite(this.HeightFalloffPerMeter)&&this.HeightFalloffPerMeter>=0f
        &&float.IsFinite(this.FogHeightMeters)&&SkyAtmosphereSettings.IsFiniteNonNegative(this.InscatteringLuminance)
        &&float.IsFinite(this.SkyAtmosphereContributionScale)&&this.SkyAtmosphereContributionScale>=0f
        &&float.IsFinite(this.MaxOpacity)&&this.MaxOpacity>=0f&&this.MaxOpacity<=1f
        &&SkyAtmosphereSettings.IsFiniteNonNegative(this.VolumetricAlbedo)&&this.VolumetricAlbedo is{ X:<=1f,Y:<=1f,Z:<=1f }
        &&float.IsFinite(this.VolumetricDistanceMeters)&&this.VolumetricDistanceMeters>=0f;
    /// <summary>カメラ位置での密度。解析式による線積分の定数項。</summary>
    public float RayOriginTerms(float CameraAltitudeMeters)=>
        this.DensityPerMeter*MathF.Pow(2f,-this.HeightFalloffPerMeter*(CameraAltitudeMeters-this.FogHeightMeters));
}
/// <summary>
/// シーン全体の環境ライティング（ADR-0069）。メンバーが null の場合は、レンダラーの従来経路を使う。大気がなければクリア色を背景にし、指向性ライトを減衰させない。スカイライトがなければ一様な
/// 環境光だけを使う。スカイライトは、大気か、遠くの物の取り込み（<see cref="SkyLightSettings.CaptureDistanceMeters"/>）があるときに働く。物理フォグがなければ従来のフォグを使う。
/// </summary>
public readonly record struct EnvironmentLightingSettings(
    SkyAtmosphereSettings?Atmosphere,
    SkyLightSettings?SkyLight,
    PhysicalHeightFogSettings?Fog,
    ExposureSettings Exposure,
    ToneMapper ToneMapper,
    float BloomIntensity,
    float SunAngularRadiusRadians,
    GlobalIlluminationSettings?GlobalIllumination=null,
    AmbientOcclusionSettings?AmbientOcclusion=null,
    VolumetricCloudSettings?Clouds=null,
    SkySphereSettings?SkySphere=null,
    GlobalDistanceFieldSettings?DistanceField=null,
    LumenSettings?Lumen=null,
    CSharpGameEngine.Rendering.DirectionalShadowSettings?DirectionalShadows=null,
    PixelColor?Background=null,
    ScreenEffectSettings?Effects=null,
    AmbientImage?AmbientImage=null,
    bool Fxaa=false){
    /// <summary>空の光の計算に使う大気。遠くの物だけを取り込むときは、太陽の無い（光らない）大気を代わりに使う。</summary>
    public SkyAtmosphereSettings?SkyLightSource{
        get{
            if(this.Atmosphere is null&&this.SkyLight is { CaptureDistanceMeters:>0f }){ return SkyAtmosphereSettings.Earth; }
            return this.Atmosphere;
        }
    }
    public static EnvironmentLightingSettings Legacy=>new(null,null,null,ExposureSettings.Legacy,ToneMapper.LegacyAces,1.8f,0.00465f);
    public bool IsValid=>(this.Atmosphere is null||this.Atmosphere.Value.IsValid)
        &&(this.SkyLight is null||this.SkyLight.Value.IsValid)
        &&(this.Fog is null||this.Fog.Value.IsValid)
        &&(this.GlobalIllumination is null||this.GlobalIllumination.Value.IsValid)
        &&(this.AmbientOcclusion is null||this.AmbientOcclusion.Value.IsValid)
        &&(this.Clouds is null||this.Clouds.Value.IsValid)
        &&(this.SkySphere is null||this.SkySphere.Value.IsValid)
        &&(this.DistanceField is null||this.DistanceField.Value.IsValid)
        &&(this.Lumen is null||this.Lumen.Value.IsValid)
        &&(this.DirectionalShadows is null||this.DirectionalShadows.Value.IsValid)
        &&(this.Effects is null||this.Effects.Value.IsValid)
        &&(this.AmbientImage is null||this.AmbientImage.Value.IsValid)
        &&this.Exposure.IsValid&&float.IsFinite(this.BloomIntensity)&&this.BloomIntensity>=0f
        &&float.IsFinite(this.SunAngularRadiusRadians)&&this.SunAngularRadiusRadians>0f&&this.SunAngularRadiusRadians<0.5f;
}
/// <summary>
/// Unreal の単位系によるボリューム雲（ADR-0078/M0110）。雲層とレイ追跡距離はキロメートル、消散係数はメートルあたり。マテリアルの被覆率、アルベド、位相関数、複数回散乱の設定を保持する
/// 。<see cref="CameraPositionKm"/> は惑星上のカメラ位置（ワールド R と F 軸、キロメートル）、<see cref="WindOffsetKm"/> は風が雲を移動させ
/// た距離を表す。どちらもカメラから見える雲を動かし、毎フレーム更新する。大気が必要であり、<see cref="EnvironmentLightingSettings.Atmosphere"/> がなけ
/// れば描画しない。
/// </summary>
public readonly record struct VolumetricCloudSettings(
    float LayerBottomAltitudeKm,
    float LayerHeightKm,
    float TracingStartMaxDistanceKm,
    float TracingMaxDistanceKm,
    float DensityPerMeter,
    float Coverage,
    float LayoutScaleKm,
    Vector3 Albedo,
    float PhaseG,
    float PhaseG2,
    float PhaseBlend,
    float MultiScatteringContribution,
    float MultiScatteringOcclusion,
    float MultiScatteringEccentricity,
    float SkyLightBottomOcclusion,
    float StopTracingTransmittanceThreshold,
    Vector2 CameraPositionKm,
    Vector2 WindOffsetKm){
    /// <summary>Unreal 5.8 の既定マテリアルを使った VolumetricCloud の値。UE 5.8 テンプレートの設定に合わせる。</summary>
    public static VolumetricCloudSettings Unreal=>new(5f,10f,350f,50f,0.008f,-0.2f,256f,new Vector3(0.98f),0.8f,0.166667f,0.575f,0.666667f,0.25f,0.18f,0.5f,0.005f,Vector2.Zero,Vector2.Zero);
    public bool IsValid=>
        float.IsFinite(this.LayerBottomAltitudeKm)&&this.LayerBottomAltitudeKm>=0f&&this.LayerBottomAltitudeKm<=1000f
        &&float.IsFinite(this.LayerHeightKm)&&this.LayerHeightKm>0f&&this.LayerHeightKm<=1000f
        &&float.IsFinite(this.TracingStartMaxDistanceKm)&&this.TracingStartMaxDistanceKm>0f
        &&float.IsFinite(this.TracingMaxDistanceKm)&&this.TracingMaxDistanceKm>0f
        &&float.IsFinite(this.DensityPerMeter)&&this.DensityPerMeter>=0f&&this.DensityPerMeter<=10f
        &&float.IsFinite(this.Coverage)&&this.Coverage>=-1f&&this.Coverage<=1f
        &&float.IsFinite(this.LayoutScaleKm)&&this.LayoutScaleKm>0f
        &&SkyAtmosphereSettings.IsFiniteNonNegative(this.Albedo)&&this.Albedo.X<=1f&&this.Albedo.Y<=1f&&this.Albedo.Z<=1f
        &&this.PhaseG>-1f&&this.PhaseG<1f&&this.PhaseG2>-1f&&this.PhaseG2<1f
        &&float.IsFinite(this.PhaseBlend)&&this.PhaseBlend>=0f&&this.PhaseBlend<=1f
        &&float.IsFinite(this.MultiScatteringContribution)&&this.MultiScatteringContribution>=0f&&this.MultiScatteringContribution<=1f
        &&float.IsFinite(this.MultiScatteringOcclusion)&&this.MultiScatteringOcclusion>=0f&&this.MultiScatteringOcclusion<=1f
        &&float.IsFinite(this.MultiScatteringEccentricity)&&this.MultiScatteringEccentricity>=0f&&this.MultiScatteringEccentricity<=1f
        &&float.IsFinite(this.SkyLightBottomOcclusion)&&this.SkyLightBottomOcclusion>=0f&&this.SkyLightBottomOcclusion<=1f
        &&float.IsFinite(this.StopTracingTransmittanceThreshold)&&this.StopTracingTransmittanceThreshold>=0f&&this.StopTracingTransmittanceThreshold<1f
        &&float.IsFinite(this.CameraPositionKm.X)&&float.IsFinite(this.CameraPositionKm.Y)
        &&float.IsFinite(this.WindOffsetKm.X)&&float.IsFinite(this.WindOffsetKm.Y);
}
/// <summary>
/// スカイスフィア（ADR-0078/M0110、Unreal の SM_SkySphere と M_SimpleSkyDome）。<see cref="RadiusMeters"/> よりも
/// <see cref="Center"/> から遠い面を持つ各ピクセル（カメラ原点とともに移動するレンダリング座標系）と、形状で覆われないピクセルに空を描画する。
/// </summary>
public readonly record struct SkySphereSettings(Vector3 Center,float RadiusMeters){
    public bool IsValid=>float.IsFinite(this.Center.X)&&float.IsFinite(this.Center.Y)&&float.IsFinite(this.Center.Z)
        &&float.IsFinite(this.RadiusMeters)&&this.RadiusMeters>0f;
}
/// <summary>
/// グローバル距離場（ADR-0078/M0110）。カメラの周囲に <see cref="Resolution"/>^3 ボクセルのクリップマップを <see cref="ClipmapCount"/>
///  個配置する。最も細かい段のボクセルサイズは <see cref="VoxelSizeMeters"/> で、次の段以降は順に2倍粗くなる。オブジェクトのメッシュ距離場から作成し、ブリック単位で更新す
/// る。ボクセルはワールドに固定する。<see cref="OriginVoxel"/> はレンダリング座標原点が属する最細段のワールドボクセル、<see cref="OriginRemainder"/>
///  はボクセルの角から原点までの距離を表し、カメラ移動時に距離場がずれて見えるのを防ぐ。ワールド座標で描画する呼び出し側は、どちらもゼロにする。
/// </summary>
public readonly record struct GlobalDistanceFieldSettings(float VoxelSizeMeters,int ClipmapCount,int Resolution,LongVector3 OriginVoxel,Vector3 OriginRemainder){
    public const int MaximumClipmapCount=4;
    public static GlobalDistanceFieldSettings Default=>new(0.5f,4,64,default,Vector3.Zero);
    public bool IsValid=>
        float.IsFinite(this.VoxelSizeMeters)&&this.VoxelSizeMeters>=0.01f&&this.VoxelSizeMeters<=100f
        &&this.ClipmapCount is>=1 and<=MaximumClipmapCount
        &&this.Resolution is>=16 and<=128&&this.Resolution%8==0
        &&float.IsFinite(this.OriginRemainder.X)&&float.IsFinite(this.OriginRemainder.Y)&&float.IsFinite(this.OriginRemainder.Z)
        &&this.OriginRemainder.X>=0f&&this.OriginRemainder.Y>=0f&&this.OriginRemainder.Z>=0f
        &&this.OriginRemainder.X<=this.VoxelSizeMeters&&this.OriginRemainder.Y<=this.VoxelSizeMeters&&this.OriginRemainder.Z<=this.VoxelSizeMeters
        &&Math.Abs(this.OriginVoxel.X)<(1L<<52)&&Math.Abs(this.OriginVoxel.Y)<(1L<<52)&&Math.Abs(this.OriginVoxel.Z)<(1L<<52);
}
/// <summary>64ビット整数3つで表す、ワールドボクセル格子上のボクセル座標。</summary>
public readonly record struct LongVector3(long X,long Y,long Z);
/// <summary>
/// Unreal の PostProcessVolume 用語で表した、Lumen 相当のシーン動的グローバルイルミネーションと反射（ADR-0078/M0111）。距離はメートル（Unreal の
/// センチメートルを100で割った値）、品質と速度のスケールは Unreal に合わせる（1が既定値）。<see cref="GlobalIllumination"/> と
/// <see cref="Reflections"/> は Unreal の Global Illumination Method と Reflection Method を Lumen に設定した状態に
/// 相当する。レンダラーのスケーラビリティ（<see cref="RenderScalability"/>）が Lumen を許可し、環境にレイ追跡用グローバル距離場がある場合のみ使用する。それ以外では、
/// 従来どおりプローブボリューム（DDGI）とスカイライトでシーンを照らす。事前焼き付けは行わず、サーフェスキャッシュ、放射輝度キャッシュ、画面プローブを毎フレーム再計算する。
/// </summary>
public readonly record struct LumenSettings(
    bool GlobalIllumination,
    bool Reflections,
    float SceneLightingQuality,
    float SceneDetail,
    float SceneViewDistanceMeters,
    float SceneLightingUpdateSpeed,
    float FinalGatherQuality,
    float FinalGatherLightingUpdateSpeed,
    bool FinalGatherScreenTraces,
    float MaxTraceDistanceMeters,
    float DiffuseColorBoost,
    float SkylightLeaking,
    float ReflectionQuality,
    float MaxRoughnessToTraceReflections,
    bool ReflectionScreenTraces,
    float SurfaceCacheResolution,
    float AmbientOcclusionIntensity=1f){
    /// <summary>Unreal 5.8 の PostProcessVolume 既定値。4つすべてのテンプレートで使う（tools/UnrealExport/probe_lumen.py）。</summary>
    public static LumenSettings Unreal=>new(true,true,1f,1f,200f,1f,1f,1f,true,200f,1f,0f,1f,0.4f,true,1f);
    public bool IsValid=>
        InRange(this.SceneLightingQuality,0.25f,4f)&&InRange(this.SceneDetail,0.25f,4f)
        &&InRange(this.SceneViewDistanceMeters,1f,100000f)&&InRange(this.SceneLightingUpdateSpeed,0.5f,4f)
        &&InRange(this.FinalGatherQuality,0.25f,4f)&&InRange(this.FinalGatherLightingUpdateSpeed,0.5f,4f)
        &&InRange(this.MaxTraceDistanceMeters,1f,100000f)&&InRange(this.DiffuseColorBoost,1f,4f)&&InRange(this.SkylightLeaking,0f,1f)
        &&InRange(this.ReflectionQuality,0.25f,4f)&&InRange(this.MaxRoughnessToTraceReflections,0f,1f)&&InRange(this.SurfaceCacheResolution,0.5f,1f)
        &&InRange(this.AmbientOcclusionIntensity,0f,1f);
    private static bool InRange(float Value,float Minimum,float Maximum)=>float.IsFinite(Value)&&Value>=Minimum&&Value<=Maximum;
}
/// <summary>Unreal のスケーラビリティレベル（sg.GlobalIlluminationQuality / sg.ReflectionQuality、0～3）。</summary>
public enum ScalabilityLevel {
    Low,
    Medium,
    High,
    Epic,
}
/// <summary>
/// 動的ライティングのアダプター側品質設定（ADR-0078/M0111）。Unreal の sg.GlobalIlluminationQuality と sg.ReflectionQuality に対応
/// する。Unreal の BaseScalability.ini と同様、Lumen GI には High または Epic が必要（High は32ピクセルごと、Epic は16ピクセルごとに画面
/// プローブを追跡）。Lumen 反射には High（半解像度）または Epic（全解像度）が必要。それ未満では、M0110 以前のフレームと同じくプローブボリューム（DDGI）とスカイライトの鏡面反射を
/// 使う（Unreal の Medium は、プローブボリュームに相当する Irradiance Field の Final Gather を使う）。ハードウェアアダプターの既定値は High、CPU で
/// 描画する WARP の既定値は Medium。Epic（Unreal のテンプレート設定）は明示的に選択する。WARP では断続的にデバイスを失い、ビット単位の再現性もなかったため（M0111）、
/// ハードウェア GPU ではまだ実行していない。
/// </summary>
public readonly record struct RenderScalability(ScalabilityLevel GlobalIllumination,ScalabilityLevel Reflections){
    public static RenderScalability Epic=>new(ScalabilityLevel.Epic,ScalabilityLevel.Epic);
    public static RenderScalability High=>new(ScalabilityLevel.High,ScalabilityLevel.High);
    public static RenderScalability Medium=>new(ScalabilityLevel.Medium,ScalabilityLevel.Medium);
    public static RenderScalability DefaultFor(bool IsWarp)=>IsWarp?Medium:High;
    public bool AllowsLumenGlobalIllumination=>this.GlobalIllumination>=ScalabilityLevel.High;
    /// <summary>Lumen の反射には Lumen GI も必要（粗い反射ローブとレイの失敗時に GI のプローブを参照する）。</summary>
    public bool AllowsLumenReflections=>this.AllowsLumenGlobalIllumination&&this.Reflections>=ScalabilityLevel.High;
}
/// <summary>デバッグ用の Unreal の r.Lumen.Visualize（ADR-0078/M0111）。Lumen 実行中に、ライティング済みシーンの代わりに表示する内容。</summary>
public enum LumenVisualization {
    None,
    /// <summary>白い面に対する Final Gather の拡散照度。</summary>
    Diffuse,
    /// <summary>反射された放射輝度。</summary>
    Reflections,
    /// <summary>サーフェスキャッシュに記録された各ピクセル位置の面の放射輝度。カードに捉えられていない場所は黒。</summary>
    SurfaceCache,
    /// <summary>近くの物に遮られていない割合。白は遮り無し。</summary>
    Occlusion,
}
/// <summary>
/// CGE_SCALABILITY_GI と CGE_SCALABILITY_REFLECTIONS（low、medium、high、epic）から
/// <see cref="RenderScalability"/> の上書きを読み込む。また、CGE_LUMEN_VISUALIZE（none、diffuse、reflections、
/// surfacecache、occlusion）からデバッグ表示を読み込む。
/// </summary>
public static class RenderScalabilityResolver {
    public const string GlobalIlluminationVariable="CGE_SCALABILITY_GI";
    public const string ReflectionsVariable="CGE_SCALABILITY_REFLECTIONS";
    public const string VisualizeVariable="CGE_LUMEN_VISUALIZE";
    public static LumenVisualization VisualizationFromEnvironment()=>(Environment.GetEnvironmentVariable(VisualizeVariable)??string.Empty).Trim().ToLowerInvariant() switch {
        ""or"none"=>LumenVisualization.None,
        "diffuse"=>LumenVisualization.Diffuse,
        "reflections"=>LumenVisualization.Reflections,
        "surfacecache"=>LumenVisualization.SurfaceCache,
        "occlusion"=>LumenVisualization.Occlusion,
        _=>throw new InvalidOperationException($"{VisualizeVariable} must be none, diffuse, reflections, surfacecache or occlusion."),
    };
    /// <summary>アダプターの既定値。それぞれのレベルには対応する変数名で上書きでき、反射の値だけが指定された場合は GI のレベルに合わせる。</summary>
    public static RenderScalability FromEnvironment(bool IsWarp)=>Resolve(IsWarp,Environment.GetEnvironmentVariable(GlobalIlluminationVariable),Environment.GetEnvironmentVariable(ReflectionsVariable));
    public static RenderScalability Resolve(bool IsWarp,string?GlobalIllumination,string?Reflections){
        var Default=RenderScalability.DefaultFor(IsWarp);
        var Gi=Parse(GlobalIllumination,GlobalIlluminationVariable)??Default.GlobalIllumination;
        var Reflection=Parse(Reflections,ReflectionsVariable)??(string.IsNullOrWhiteSpace(GlobalIllumination)?Default.Reflections:Gi);
        return new RenderScalability(Gi,Reflection);
    }
    private static ScalabilityLevel?Parse(string?Text,string Variable){
        if(string.IsNullOrWhiteSpace(Text)){
            return null;
        }
        return Text.Trim().ToLowerInvariant() switch {
            "low" or "0"=>ScalabilityLevel.Low,
            "medium" or "1"=>ScalabilityLevel.Medium,
            "high" or "2"=>ScalabilityLevel.High,
            "epic" or "3"=>ScalabilityLevel.Epic,
            _=>throw new InvalidOperationException($"{Variable} must be low, medium, high or epic."),
        };
    }
}
/// <summary>
/// シーンを描き終えた絵に掛ける効果。どの値も「無し」なら、その効果の計算はしない。
/// <see cref="OriginMovedMeters"/> は、描画空間の原点（カメラ）が前のフレームから動いた量。動きのぶれに使う。
/// </summary>
/// <param name="FocusDistanceMeters">焦点の合う距離。0 なら被写界深度は無し。</param>
/// <param name="ApertureFStop">絞り（F 値）。小さいほど大きくぼける。</param>
/// <param name="SensorWidthMeters">撮像素子の幅。画角と合わせて焦点距離が決まる。</param>
/// <param name="MotionBlurAmount">シャッターが開いている割合（0～1）。0 ならぶれは無し。割合の元は <paramref name="MotionBlurTargetFrameRate"/> の 1 コマ。</param>
/// <param name="MotionBlurMaximumPercent">ぶれの長さの上限（画面の幅に対する％）。</param>
/// <param name="BloomSpread">にじみの広がり（0～1）。0 なら、数画素だけのにじみ。</param>
/// <param name="BloomGlow">明るさの違うぼけを何枚も重ねるにじみ。無しなら <paramref name="BloomSpread"/> を使う。</param>
/// <param name="Flares">レンズの中で跳ね返った光。にじみがあるときだけ働く。</param>
/// <param name="Dirt">レンズの汚れ。にじみがあるときだけ働く。</param>
/// <param name="Tables">完成した絵の色を置き換える表。</param>
/// <param name="Grading">場所の明るさごとの色の補正。<paramref name="Saturation"/>・<paramref name="Contrast"/> の後に掛かる。</param>
/// <param name="MotionBlurTargetFrameRate">ぶれの長さの元にするコマ数（1 秒あたり）。描く速さが変わっても、ぶれの長さが変わらない。0 なら、実際の 1 コマを元にする。</param>
/// <param name="Kernel">画像の形で広げるにじみ。あれば、<paramref name="BloomGlow"/> と <paramref name="BloomSpread"/> の代わりに使う。</param>
/// <param name="FogDistanceMeters">光の筋をたどる距離。0 なら体積の霧は無し。</param>
/// <param name="FogAnisotropy">光が前へ散る度合い（-0.9～0.9）。</param>
/// <param name="FogExtinctionScale">高さの霧の濃さに対する倍率。</param>
public readonly record struct ScreenEffectSettings(
    float FocusDistanceMeters,float ApertureFStop,float SensorWidthMeters,
    float MotionBlurAmount,float MotionBlurMaximumPercent,float BloomSpread,
    float Vignette,float ChromaticAberration,float Grain,float Saturation,float Contrast,Vector3 Tint,
    float FogDistanceMeters,float FogAnisotropy,float FogExtinctionScale,Vector3 OriginMovedMeters,BloomGlow?BloomGlow=null,
    LensFlares?Flares=null,LensDirt?Dirt=null,ColorTables?Tables=null,ColorGrading?Grading=null,
    float MotionBlurTargetFrameRate=30f,BloomKernel?Kernel=null){
    /// <summary>1 コマで動いた量に掛ける、ぶれの長さの割合。<paramref name="FrameSeconds"/> は実際の 1 コマの時間（止まっていれば 0）。</summary>
    public float MotionBlurScale(float FrameSeconds){
        if(this.MotionBlurTargetFrameRate<=0f||!(FrameSeconds>0f)){ return this.MotionBlurAmount; }
        return this.MotionBlurAmount/(this.MotionBlurTargetFrameRate*FrameSeconds);
    }
    public bool HasDepthOfField=>this.FocusDistanceMeters>0f;
    /// <summary>体積の霧だけ。</summary>
    public ScreenEffectSettings OnlyFog=>(this with{ FocusDistanceMeters=0f }).WithoutLate;
    /// <summary>焦点のぼけだけ。</summary>
    public ScreenEffectSettings OnlyFocus=>(this with{ FogDistanceMeters=0f }).WithoutLate;
    /// <summary>体積の霧と焦点のぼけを除いた残り。</summary>
    public ScreenEffectSettings Late=>this with{ FogDistanceMeters=0f,FocusDistanceMeters=0f };
    private ScreenEffectSettings WithoutLate=>this with{ MotionBlurAmount=0f,BloomSpread=0f,BloomGlow=null,Kernel=null,Flares=null,Dirt=null,Vignette=0f,ChromaticAberration=0f,Grain=0f,Saturation=1f,Contrast=1f,Tint=Vector3.One,Grading=null };
    public bool HasMotionBlur=>this.MotionBlurAmount>0f;
    public bool HasWideBloom=>this.BloomSpread>0f||this.BloomGlow is not null||this.Kernel is not null||this.Flares is not null||this.Dirt is not null;
    public bool HasVolumetricFog=>this.FogDistanceMeters>0f&&this.FogExtinctionScale>0f;
    /// <summary>最後の仕上げ（にじみを足す、色を直す）が要るか。</summary>
    public bool HasFinish=>this.HasWideBloom||this.Vignette>0f||this.ChromaticAberration>0f||this.Grain>0f||this.Saturation!=1f||this.Contrast!=1f||this.Tint!=Vector3.One||this.Grading is not null;
    public bool IsActive=>this.HasDepthOfField||this.HasMotionBlur||this.HasVolumetricFog||this.HasFinish||this.Tables is not null;
    public bool IsValid=>Within(this.FocusDistanceMeters,0f,1e6f)&&Within(this.ApertureFStop,0.5f,64f)&&Within(this.SensorWidthMeters,1e-3f,1f)
        &&Within(this.MotionBlurAmount,0f,1f)&&Within(this.MotionBlurMaximumPercent,0f,20f)&&Within(this.MotionBlurTargetFrameRate,0f,1000f)&&Within(this.BloomSpread,0f,1f)
        &&Within(this.Vignette,0f,4f)&&Within(this.ChromaticAberration,0f,10f)&&Within(this.Grain,0f,4f)&&Within(this.Saturation,0f,4f)&&Within(this.Contrast,0.1f,4f)
        &&Within(this.Tint.X,0f,16f)&&Within(this.Tint.Y,0f,16f)&&Within(this.Tint.Z,0f,16f)
        &&Within(this.FogDistanceMeters,0f,1e5f)&&Within(this.FogAnisotropy,-0.9f,0.9f)&&Within(this.FogExtinctionScale,0f,100f)
        &&this.BloomGlow is null or{ IsValid:true }&&this.Kernel is null or{ IsValid:true }&&this.Flares is null or{ IsValid:true }&&this.Dirt is null or{ IsValid:true }&&this.Tables is null or{ IsValid:true }&&this.Grading is null or{ IsValid:true };
    private static bool Within(float Value,float Minimum,float Maximum)=>Value>=Minimum&&Value<=Maximum;
}
/// <summary>
/// スクリーンスペースで評価する間接光のアンビエントオクルージョン（ADR-0069、Unreal Engine の用語）。<see cref="Intensity"/> は遮蔽なし（0）から完全な遮蔽（
/// 1）までを補間する。<see cref="RadiusMeters"/> はワールド空間でのサンプリング半径。
/// </summary>
public readonly record struct AmbientOcclusionSettings(float Intensity,float RadiusMeters){
    public bool IsValid=>float.IsFinite(this.Intensity)&&this.Intensity>=0f&&this.Intensity<=1f
        &&float.IsFinite(this.RadiusMeters)&&this.RadiusMeters>0f;
}
/// <summary>
/// 動的拡散グローバルイルミネーションのプローブボリューム（ADR-0069）。<see cref="Center"/> は当該フレームのレンダラーのカメラ相対座標で表すため、オブジェクトの変換と同じよう
/// にカメラ原点とともに移動する。他のメンバーはグリッド配置を表す。ボックス内に規則的なグリッドを設け、各軸に最低2個のプローブを配置する。毎フレーム、
/// <see cref="ProbesPerFrame"/> 個をラウンドロビン方式で再取得する。
/// </summary>
public readonly record struct GlobalIlluminationSettings(
    Vector3 Center,
    Vector3 HalfExtent,
    float ProbeSpacingMeters,
    int ProbesPerFrame,
    float Hysteresis,
    float Intensity){
    /// <summary>固定サイズの照度アトラスと距離アトラスのプローブ容量。</summary>
    public const int MaxProbeCount=4096;
    public const int MaxProbesPerFrame=64;
    public bool IsValid=>
        SkyAtmosphereSettings.IsFiniteNonNegative(this.HalfExtent)&&this.HalfExtent.X>0f&&this.HalfExtent.Y>0f&&this.HalfExtent.Z>0f
        &&float.IsFinite(this.Center.X)&&float.IsFinite(this.Center.Y)&&float.IsFinite(this.Center.Z)
        &&float.IsFinite(this.ProbeSpacingMeters)&&this.ProbeSpacingMeters>0f
        &&this.ProbesPerFrame is>0 and<=MaxProbesPerFrame
        &&float.IsFinite(this.Hysteresis)&&this.Hysteresis>=0f&&this.Hysteresis<1f
        &&float.IsFinite(this.Intensity)&&this.Intensity>=0f
        &&ProbeCountFor(this.HalfExtent,this.ProbeSpacingMeters)<=MaxProbeCount;
    /// <summary>各軸上のプローブ数。ボックスの辺を間隔で割って1を加えた値とし、最低2個。</summary>
    public (int X,int Y,int Z) ProbeCounts=>(AxisCount(this.HalfExtent.X,this.ProbeSpacingMeters),AxisCount(this.HalfExtent.Y,this.ProbeSpacingMeters),AxisCount(this.HalfExtent.Z,this.ProbeSpacingMeters));
    public int ProbeCount=>(int)Math.Min(ProbeCountFor(this.HalfExtent,this.ProbeSpacingMeters),int.MaxValue);
    /// <summary>各軸で隣接するプローブ間の実際の距離。グリッドがボックス全体に正確に広がるようにする。</summary>
    public Vector3 GridSpacing{
        get {
            var Counts=this.ProbeCounts;
            return this.HalfExtent*2f/new Vector3(Counts.X-1,Counts.Y-1,Counts.Z-1);
        }
    }
    public Vector3 GridOrigin=>this.Center-this.HalfExtent;
    public Vector3 ProbePosition(int Index){
        var Counts=this.ProbeCounts;
        var X=Index%Counts.X;
        var Y=Index/Counts.X%Counts.Y;
        var Z=Index/(Counts.X*Counts.Y);
        return this.GridOrigin+new Vector3(X,Y,Z)*this.GridSpacing;
    }
    private static int AxisCount(float HalfExtent,float Spacing){
        var Count=MathF.Floor(2f*HalfExtent/Spacing)+1f;
        return float.IsFinite(Count)?(int)Math.Clamp(Count,2f,MaxProbeCount):MaxProbeCount+1;
    }
    private static long ProbeCountFor(Vector3 HalfExtent,float Spacing)=>
        (long)AxisCount(HalfExtent.X,Spacing)*AxisCount(HalfExtent.Y,Spacing)*AxisCount(HalfExtent.Z,Spacing);
}
/// <summary>大気の透過率を計算する CPU 参照実装。レンダラーはこれを使って指向性ライトを減衰させ、テストでは GPU の透過率 LUT の正解値として使う。</summary>
public static class AtmosphereTransmittance {
    private const int SampleCount=64;
    private const int CoarseSampleCount=15;
    private const float CoarseAltitudeMeters=500f;
    /// <summary>地表から <paramref name="AltitudeMeters"/> の高度にある点から、<paramref name="DirectionTowardLight"/> 方向への透過率（+Y が上向き）。</summary>
    public static Vector3 Evaluate(in SkyAtmosphereSettings Atmosphere,float AltitudeMeters,Vector3 DirectionTowardLight){
        if(!Atmosphere.IsValid){
            throw new ArgumentException("Atmosphere settings must be finite and physically valid.",nameof(Atmosphere));
        }
        var Direction=Vector3.Normalize(DirectionTowardLight);
        if(!float.IsFinite(Direction.X)||!float.IsFinite(AltitudeMeters)){
            throw new ArgumentException("The direction and altitude must be finite.");
        }
        var Count=SampleCount;
        var Offset=0.5f;
        if(!Atmosphere.HighPrecision){
            // 粗い計算は、高さを 500 m に決め、区間の始まりの濃さで積分する（Unreal の太陽の弱まり方と同じ粗さ）。
            Count=CoarseSampleCount;
            Offset=0f;
            AltitudeMeters=CoarseAltitudeMeters;
        }else{
        }
        var Origin=new Vector3(0f,Atmosphere.BottomRadiusKm+MathF.Max(AltitudeMeters,0f)*0.001f,0f);
        // 惑星に遮られるのは、ローカル地平線より下へ向かうレイだけ。原点が地面上にあると、ちょうど
        // 上向きのすべての方向でも距離ゼロの交差が報告されてしまう。
        if(Vector3.Dot(Origin,Direction)<0f&&IntersectNearest(Origin,Direction,Atmosphere.BottomRadiusKm)>0f){
            return Vector3.Zero;
        }
        var Distance=IntersectNearest(Origin,Direction,Atmosphere.TopRadiusKm);
        if(Distance<=0f){
            return Vector3.One;
        }
        var Step=Distance/Count;
        var OpticalDepth=Vector3.Zero;
        for(var Index=0;Index<Count;Index++){
            var Point=Origin+Direction*((Index+Offset)*Step);
            OpticalDepth+=Extinction(Atmosphere,Point)*Step;
        }
        return new Vector3(MathF.Exp(-OpticalDepth.X),MathF.Exp(-OpticalDepth.Y),MathF.Exp(-OpticalDepth.Z));
    }
    internal static Vector3 Extinction(in SkyAtmosphereSettings Atmosphere,Vector3 Point){
        var Height=MathF.Max(Point.Length()-Atmosphere.BottomRadiusKm,0f);
        var Rayleigh=MathF.Exp(-Height/Atmosphere.RayleighScaleHeightKm);
        var Mie=MathF.Exp(-Height/Atmosphere.MieScaleHeightKm);
        var Ozone=MathF.Max(0f,1f-MathF.Abs(Height-Atmosphere.OzoneTipAltitudeKm)/(Atmosphere.OzoneWidthKm*0.5f));
        return Atmosphere.RayleighScatteringPerKm*Rayleigh+(Atmosphere.MieScatteringPerKm+Atmosphere.MieAbsorptionPerKm)*Mie+Atmosphere.OzoneAbsorptionPerKm*Ozone;
    }
    private static float IntersectNearest(Vector3 Origin,Vector3 Direction,float Radius){
        var B=Vector3.Dot(Origin,Direction);
        var C=Vector3.Dot(Origin,Origin)-Radius*Radius;
        var Discriminant=B*B-C;
        if(Discriminant<0f){
            return -1f;
        }
        var Root=MathF.Sqrt(Discriminant);
        var T0=-B-Root;
        var T1=-B+Root;
        if(T0<0f&&T1<0f){
            return -1f;
        }
        return T0<0f?MathF.Max(0f,T1):MathF.Max(0f,T0);
    }
}
