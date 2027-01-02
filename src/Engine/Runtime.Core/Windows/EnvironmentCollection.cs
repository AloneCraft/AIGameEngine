using AIGameEngine.Rendering;
using AIGameEngine.Numerics;
using System.Numerics;
using AIGameEngine.Runtime.Lighting;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// シーンの環境コンポーネントをフレームごとに収集する（ADR-0069）。プレゼンテーションシステムは存在する値を記録し、
/// EngineHostが描画直前に一度だけレンダラー設定へ変換する。コンポーネントがない場合、レンダラーは従来の経路を維持する。
/// </summary>
internal sealed class EnvironmentCollection{
    internal SkyAtmosphere?Atmosphere;
    internal DirectionalShadowRendering?DirectionalShadows;
    internal SkyLight?SkyLight;
    private readonly List<(PostProcessVolume Value,float Weight)>PostProcessVolumes=[];
    /// <summary>後処理の範囲を足す。<see cref="PostProcessVolume.Priority"/> の小さい順、同じなら足した順に効かせる。</summary>
    internal void AddPostProcess(in PostProcessVolume Value,float Weight){
        if(!(Weight>0f)){return;}
        var Index=this.PostProcessVolumes.Count;
        while(Index>0&&this.PostProcessVolumes[Index-1].Value.Priority>Value.Priority){Index--;}
        this.PostProcessVolumes.Insert(Index,(Value,Weight));
    }
    /// <summary>画面全体に掛ける材質と、効きの強さ。掛ける順。</summary>
    internal IEnumerable<(string Material,float Weight)>ScreenMaterials{
        get{
            foreach(var (Value,Weight) in this.PostProcessVolumes){
                if(string.IsNullOrEmpty(Value.Materials)){continue;}
                foreach(var Path in Value.Materials.Split('|',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){yield return (Path,Math.Min(Weight,1f));}
            }
        }
    }
    /// <summary>カメラの場所で効いている後処理。1 つも無ければ null。いちばん下の範囲は、既定値の上に効かせる。</summary>
    internal PostProcessVolume?PostProcess{
        get{
            if(this.PostProcessVolumes.Count==0){return null;}
            var Result=new PostProcessVolume();
            foreach(var (Value,Weight) in this.PostProcessVolumes){Result=PostProcessVolume.Mix(in Result,in Value,Weight);}
            return Result;
        }
    }
    internal ExponentialHeightFog?Fog;
    internal GlobalIlluminationVolume?GlobalIllumination;
    /// <summary>このフレームの<see cref="GlobalIllumination"/>のカメラ相対中心。</summary>
    internal Vector3 GlobalIlluminationCenter;
    internal VolumetricCloud?Clouds;
    internal SkySphere?SkySphere;
    /// <summary>このフレームの<see cref="SkySphere"/>のカメラ相対中心。</summary>
    internal Vector3 SkySphereCenter;
    internal GlobalDistanceField?DistanceField;
    /// <summary>カメラが位置する最小クリップマップのワールドボクセルと、その角からの距離。EngineHostが<see cref="Build"/>前に設定する。</summary>
    internal LongVector3 DistanceFieldOriginVoxel;
    internal Vector3 DistanceFieldOriginRemainder;
    /// <summary>ワールド上でのカメラ位置（RとF、メートル単位）。EngineHostが<see cref="Build"/>前に設定する。カメラから見える雲はこの位置に依存する。</summary>
    internal Vector2 CameraHorizontalMeters;
    /// <summary>雲が動いたゲーム時間（秒）。EngineHostが<see cref="Build"/>前に設定する。</summary>
    internal float CloudSeconds;
    /// <summary>描画空間の原点（カメラ）が、前のフレームから動いた量[m]。EngineHost が Build の前に設定する。続けて写していなければ NaN。</summary>
    internal Vector3 OriginMovedMeters;
    internal bool AmbientSubmitted;
    private string BloomText="";
    private BloomLayers BloomLayers=BloomLayers.Unreal;
    /// <summary>重ねるにじみの設定。文字の読み取りは、書き換わったときだけ行う。</summary>
    private BloomGlow?Glow(in PostProcessVolume Post){
        if(Post.BloomMethod!=BloomMethod.Layers){return null;}
        var Text=Post.BloomLayers??"";
        if(Text!=this.BloomText){(this.BloomText,this.BloomLayers)=(Text,global::AIGameEngine.Rendering.BloomLayers.Parse(Text));}
        return new BloomGlow(Post.BloomThreshold,Post.BloomSizeScale,this.BloomLayers);
    }
    private BloomKernel?Kernel(in PostProcessVolume Post){
        if(Post.BloomMethod!=BloomMethod.Convolution||this.Pictures?.Load(Post.BloomKernel) is not{}Image){return null;}
        return new BloomKernel(Image,Post.BloomKernelSize,Post.BloomKernelScatter,Post.BloomKernelBoostFrom,Post.BloomKernelBoostLimit,Post.BloomKernelBoost);
    }
    /// <summary>レンズの光・レンズの汚れ・にじみの形・色の表・周りの景色の画像を読む所。無ければ、どれも働かない。</summary>
    internal SurfaceTextures?Pictures;
    private LensFlares?Flares(in PostProcessVolume Post){
        if(!(Post.LensFlareIntensity>0f)||this.Pictures is null){return null;}
        return new LensFlares(Post.LensFlareIntensity,new(Post.LensFlareTintR,Post.LensFlareTintG,Post.LensFlareTintB),Post.LensFlareSize,Post.LensFlareThreshold,this.Pictures.Load(Post.LensFlareShape));
    }
    private AmbientImage?Ambient(){
        if(this.PostProcess is not{AmbientImageIntensity:>0f}Post||this.Pictures?.Load(Post.AmbientImage) is not{}Image){return null;}
        return new AmbientImage(Image,new Vector3(Post.AmbientImageTintR,Post.AmbientImageTintG,Post.AmbientImageTintB)*Post.AmbientImageIntensity,Post.AmbientImageAfterExposure);
    }
    private LensDirt?Dirt(in PostProcessVolume Post){
        if(!(Post.BloomDirtIntensity>0f)||this.Pictures?.Load(Post.BloomDirtMask) is not{}Image){return null;}
        return new LensDirt(Image,new Vector3(Post.BloomDirtTintR,Post.BloomDirtTintG,Post.BloomDirtTintB)*Post.BloomDirtIntensity);
    }
    /// <summary>効いている範囲の色の表。後の範囲は、前の範囲の表をその効きの分だけ弱める。残すのは強い 2 つまで。</summary>
    private readonly Dictionary<string,ColorGrading>Gradings=new(StringComparer.Ordinal);
    /// <summary>効いている範囲の色の補正を、優先度の低い順に混ぜた値。どの範囲も書いていなければ null。</summary>
    private ColorGrading?Grading(){
        var Result=ColorGrading.Unchanged;
        var Any=false;
        foreach(var (Value,Weight) in this.PostProcessVolumes){
            var Text=Value.ColorGrading??"";
            if(!this.Gradings.TryGetValue(Text,out var Own)){
                try{
                    Own=ColorGrading.Parse(Text);
                }catch(FormatException Error){
                    Own=ColorGrading.Unchanged;
                    this.Pictures?.Report(Error.Message);
                }
                this.Gradings.Add(Text,Own);
            }
            Result=ColorGrading.Mix(Result,Own,Math.Min(Weight,1f));
            Any|=Text.Length>0;
        }
        if(!Any||Result==ColorGrading.Unchanged){return null;}
        return Result;
    }
    private ColorTables?Tables(){
        (string Path,float Weight) First=("",0f);
        (string Path,float Weight) Second=("",0f);
        foreach(var (Value,Weight) in this.PostProcessVolumes){
            var Share=Math.Min(Weight,1f);
            First.Weight*=1f-Share;
            Second.Weight*=1f-Share;
            var Added=Share*Math.Clamp(Value.ColorTableIntensity,0f,1f);
            if(string.IsNullOrEmpty(Value.ColorTable)||!(Added>0f)){continue;}
            if(Value.ColorTable==First.Path){
                First.Weight+=Added;
            }else if(Value.ColorTable==Second.Path){
                Second.Weight+=Added;
            }else if(First.Weight<=Second.Weight){
                First=(Value.ColorTable,Added);
            }else{
                Second=(Value.ColorTable,Added);
            }
        }
        var (One,Two)=(this.Table(First),this.Table(Second));
        if(One is not null&&Two is not null){return new ColorTables(One,First.Weight,Two,Second.Weight);}
        if(One is not null){return new ColorTables(One,First.Weight);}
        if(Two is not null){return new ColorTables(Two,Second.Weight);}
        return null;
    }
    private RenderTextureResource?Table((string Path,float Weight) Entry){
        if(!(Entry.Weight>0f)||this.Pictures?.Load(Entry.Path) is not{}Image){return null;}
        if(ColorTables.IsTable(Image)){return Image;}
        this.Pictures.Report($"The colour table '{Entry.Path}' must be N*N pixels wide and N pixels high.");
        return null;
    }
    private ScreenEffectSettings?ScreenEffects(){
        var Post=this.PostProcess??new PostProcessVolume();
        var Fog=this.Fog is{Volumetric:true} Volume?Volume:new ExponentialHeightFog{VolumetricDistanceMeters=0f};
        var Settings=new ScreenEffectSettings(Post.FocusDistanceMeters,Post.ApertureFStop,Post.SensorWidthMillimeters*0.001f,Post.MotionBlurAmount,Post.MotionBlurMaximumPercent,Post.BloomSpread,
            Post.VignetteIntensity,Post.ChromaticAberration,Post.FilmGrain,Post.Saturation,Post.Contrast,new Vector3(Post.TintR,Post.TintG,Post.TintB),
            Fog.VolumetricDistanceMeters,Fog.VolumetricScatteringDistribution,Fog.VolumetricExtinctionScale,this.OriginMovedMeters,this.Glow(Post),this.Flares(Post),this.Dirt(Post),this.Tables(),this.Grading(),Post.MotionBlurTargetFrameRate,this.Kernel(Post),this.PostProcess?.AntiAliasing==AntiAliasingMethod.Temporal);
        if(!Settings.IsValid){
            this.InvalidReason=nameof(ScreenEffectSettings);
            return null;
        }
        if(!Settings.IsActive){return null;}
        return Settings;
    }
    internal string?InvalidReason;
    internal void Reset(){
        this.Atmosphere=null;
        this.DirectionalShadows=null;
        this.SkyLight=null;
        this.PostProcessVolumes.Clear();
        this.Fog=null;
        this.GlobalIllumination=null;
        this.GlobalIlluminationCenter=Vector3.Zero;
        this.Clouds=null;
        this.SkySphere=null;
        this.SkySphereCenter=Vector3.Zero;
        this.DistanceField=null;
        this.AmbientSubmitted=false;
    }
    internal ExposureSettings Exposure()=>this.PostProcess switch{
        PostProcessVolume{ExposureMethod:ExposureMethod.Manual} P=>new(ExposureMode.PhysicalCamera,P.MinEv100,P.ExposureCompensation),
        PostProcessVolume{ExposureMethod:ExposureMethod.AutoHistogram} P=>new(ExposureMode.AutoHistogram,P.MinEv100,P.ExposureCompensation,P.MaxEv100,P.AutoExposureSpeedUp,P.AutoExposureSpeedDown,P.AutoExposureMiddleGrey,P.AutoExposureIgnoreBelow,P.AutoExposureClampAbove,P.AutoExposureEqualChannels,
            Math.Clamp(Math.Min(P.AutoExposureLowPercent,P.AutoExposureHighPercent),1f,99f)*0.01f,Math.Clamp(P.AutoExposureHighPercent,1f,99f)*0.01f),
        _=>ExposureSettings.Legacy,
    };

    internal EnvironmentLightingSettings Build(){
        SkyAtmosphereSettings?Atmosphere=this.Atmosphere is SkyAtmosphere A
            ?new SkyAtmosphereSettings(
                new Vector3(A.RayleighScatteringR,A.RayleighScatteringG,A.RayleighScatteringB)*A.RayleighScatteringScale,
                A.RayleighExponentialDistributionKm,
                new Vector3(A.MieScatteringR,A.MieScatteringG,A.MieScatteringB)*A.MieScatteringScale,
                new Vector3(A.MieAbsorptionR,A.MieAbsorptionG,A.MieAbsorptionB)*A.MieAbsorptionScale,
                A.MieExponentialDistributionKm,A.MieAnisotropy,
                new Vector3(A.OtherAbsorptionR,A.OtherAbsorptionG,A.OtherAbsorptionB)*A.OtherAbsorptionScale,
                A.OtherTentTipAltitudeKm,A.OtherTentWidthKm,A.BottomRadiusKm,A.AtmosphereHeightKm,
                new Vector3(A.GroundAlbedoR,A.GroundAlbedoG,A.GroundAlbedoB),A.MultiScatteringFactor,
                A.AerialPerspectiveDistanceScale,A.AerialPerspectiveStartKm)
            :null;
        SkyLightSettings?Sky=this.SkyLight is SkyLight S&&(Atmosphere is not null||S.CaptureDistanceMeters>0f)
            ?new SkyLightSettings(S.Intensity,new Vector3(S.LowerHemisphereR,S.LowerHemisphereG,S.LowerHemisphereB),S.CaptureDistanceMeters)
            :null;
        PhysicalHeightFogSettings?Fog=this.Fog is ExponentialHeightFog F
            ?new PhysicalHeightFogSettings(F.FogDensity*0.1f,F.FogHeightFalloff*0.1f,F.FogHeight,
                new Vector3(F.InscatteringLuminanceR,F.InscatteringLuminanceG,F.InscatteringLuminanceB),
                F.SkyAtmosphereAmbientContributionScale,F.FogMaxOpacity,
                new Vector3(F.VolumetricAlbedoR,F.VolumetricAlbedoG,F.VolumetricAlbedoB),F.Volumetric?F.VolumetricDistanceMeters:0f)
            :null;
        var Post=this.PostProcess;
        var ToneMapperValue=Post?.ToneMapper==ToneMapperKind.UnrealFilmic?ToneMapper.UnrealFilmicSrgb:ToneMapper.LegacyAces;
        var Bloom=Post?.BloomIntensity??EnvironmentLightingSettings.Legacy.BloomIntensity;
        var SunRadius=(this.Atmosphere?.SunDiskAngleDegrees??0.5357f)*MathF.PI/360f;
        GlobalIlluminationSettings?GlobalIllumination=this.GlobalIllumination is GlobalIlluminationVolume G
            ?new GlobalIlluminationSettings(this.GlobalIlluminationCenter,new Vector3(G.HalfExtentX,G.HalfExtentY,G.HalfExtentZ),
                G.ProbeSpacingMeters,G.ProbesPerFrame,G.Hysteresis,G.Intensity)
            :null;
        AmbientOcclusionSettings?AmbientOcclusion=Post is PostProcessVolume Occlusion&&Occlusion.AmbientOcclusionIntensity>0f
            ?new AmbientOcclusionSettings(Occlusion.AmbientOcclusionIntensity,Occlusion.AmbientOcclusionRadiusMeters)
            :null;
        if(GlobalIllumination is {IsValid:false}){
            // プローブボリュームが大きすぎる、または不正な場合はGIだけを無効にする。空と露出は維持する。
            this.InvalidReason="GlobalIlluminationVolume";
            GlobalIllumination=null;
        }
        var Clouds=this.Clouds is VolumetricCloud C?ToCloudSettings(C,this.CameraHorizontalMeters,this.CloudSeconds):(VolumetricCloudSettings?)null;
        if(Clouds is {IsValid:false}){
            // プローブボリュームと同様、雲の値が使用不能でも雲だけを無効にする。
            this.InvalidReason=nameof(VolumetricCloud);
            Clouds=null;
        }
        SkySphereSettings?Sphere=this.SkySphere is SkySphere Dome?new SkySphereSettings(this.SkySphereCenter,Dome.RadiusMeters):null;
        if(Sphere is {IsValid:false}){
            this.InvalidReason=nameof(SkySphere);
            Sphere=null;
        }
        GlobalDistanceFieldSettings?DistanceField=this.DistanceField is GlobalDistanceField Field
            ?new GlobalDistanceFieldSettings(Field.VoxelSizeMeters,Field.ClipmapCount,Field.Resolution,this.DistanceFieldOriginVoxel,this.DistanceFieldOriginRemainder)
            :null;
        if(DistanceField is {IsValid:false}){
            this.InvalidReason=nameof(GlobalDistanceField);
            DistanceField=null;
        }
        var Lumen=Post is PostProcessVolume Volume?ToLumenSettings(Volume):(LumenSettings?)null;
        if(Lumen is {IsValid:false}){
            // Lumenの値が使用不能な場合はLumenだけを無効にする。プローブボリュームとスカイライトは維持する。
            this.InvalidReason=nameof(LumenSettings);
            Lumen=null;
        }
        var Shadows=this.DirectionalShadows is DirectionalShadowRendering Policy?new AIGameEngine.Rendering.DirectionalShadowSettings(Policy.Mode,Policy.PageBudget,Policy.Compare,Policy.SoftShadows,Policy.SourceAngularDiameterDegrees,Policy.MaximumSoftShadowRadiusMeters,Policy.CascadeDistanceMeters,Policy.CascadeResolution):(AIGameEngine.Rendering.DirectionalShadowSettings?)null;
        if(Shadows is {IsValid:false}){
            this.InvalidReason=nameof(DirectionalShadowRendering);
            Shadows=null;
        }
        return new EnvironmentLightingSettings(Atmosphere,Sky,Fog,this.Exposure(),ToneMapperValue,Bloom,SunRadius,GlobalIllumination,AmbientOcclusion,Clouds,Sphere,DistanceField,Lumen,Shadows,Effects:this.ScreenEffects(),AmbientImage:this.Ambient(),Fxaa:Post?.AntiAliasing==AntiAliasingMethod.Fxaa);
    }
    /// <summary>編集画面で切っている効果を外す。</summary>
    internal static EnvironmentLightingSettings Limit(in EnvironmentLightingSettings Settings,AIGameEngine.Contracts.RenderPreviewEffects Shown){
        var Result=Settings;
        if((Shown&AIGameEngine.Contracts.RenderPreviewEffects.GlobalIllumination)==0){Result=Result with{GlobalIllumination=null,Lumen=null};}
        if((Shown&AIGameEngine.Contracts.RenderPreviewEffects.Fog)==0){Result=Result with{Fog=null};if(Result.Effects is{}Effects){Result=Result with{Effects=Effects with{FogDistanceMeters=0f}};}}
        if((Shown&AIGameEngine.Contracts.RenderPreviewEffects.Clouds)==0){Result=Result with{Clouds=null};}
        if((Shown&AIGameEngine.Contracts.RenderPreviewEffects.Bloom)==0){Result=Result with{BloomIntensity=0f};}
        return Result;
    }
    /// <summary>
    /// PostProcessVolumeから取得するレンダラーのLumen設定（ADR-0078/M0111）。GIも反射もLumenを使わなければnull。
    /// 反射にはLumenのGIが必要なので、Lumen反射だけを使うボリュームの場合、どちらも有効にしない。
    /// </summary>
    internal static LumenSettings?ToLumenSettings(in PostProcessVolume Volume){
        if(Volume.GlobalIlluminationMethod!=GlobalIlluminationMethod.Lumen){
            return null;
        }
        return new LumenSettings(true,Volume.ReflectionMethod==ReflectionMethod.Lumen,Volume.LumenSceneLightingQuality,Volume.LumenSceneDetail,
            Volume.LumenSceneViewDistanceMeters,Volume.LumenSceneLightingUpdateSpeed,Volume.LumenFinalGatherQuality,Volume.LumenFinalGatherLightingUpdateSpeed,
            Volume.LumenFinalGatherScreenTraces,Volume.LumenMaxTraceDistanceMeters,Volume.LumenDiffuseColorBoost,Volume.LumenSkylightLeaking,Volume.LumenReflectionQuality,
            Volume.LumenMaxRoughnessToTraceReflections,Volume.LumenReflectionsScreenTraces,Volume.LumenSurfaceCacheResolution,Volume.LumenAmbientOcclusionIntensity);
    }
    /// <summary>
    /// コンポーネントから取得するレンダラー用の雲。カメラのワールド上の位置と、ゲーム開始後の風の移動距離を、いずれもキロメートルで表す。
    /// 風は<see cref="VolumetricCloud.WindDirectionDegrees"/>の方向、+Fを基準に時計回りに吹く。
    /// </summary>
    internal static VolumetricCloudSettings ToCloudSettings(in VolumetricCloud Cloud,Vector2 CameraHorizontalMeters,float Seconds){
        var Radians=Cloud.WindDirectionDegrees*MathF.PI/180f;
        var Travel=Cloud.WindSpeedMetersPerSecond*Seconds*0.001f;
        return new VolumetricCloudSettings(Cloud.LayerBottomAltitudeKm,Cloud.LayerHeightKm,Cloud.TracingStartMaxDistanceKm,Cloud.TracingMaxDistanceKm,
            Cloud.Density,Cloud.Coverage,Cloud.LayoutScaleKm,new Vector3(Cloud.AlbedoR,Cloud.AlbedoG,Cloud.AlbedoB),Cloud.PhaseG,Cloud.PhaseG2,Cloud.PhaseBlend,
            Cloud.MultiScatteringContribution,Cloud.MultiScatteringOcclusion,Cloud.MultiScatteringEccentricity,Cloud.SkyLightCloudBottomOcclusion,
            Cloud.StopTracingTransmittanceThreshold,CameraHorizontalMeters*0.001f,new Vector2(MathF.Sin(Radians),MathF.Cos(Radians))*Travel);
    }
}
/// <summary>
/// 固定小数点のワールド位置がボクセル格子のどこにあるか（ADR-0078/M0110）。ボクセル位置（位置／ボクセルサイズのfloor）と、
/// その角からどれだけ進んでいるかを選択した数値型で計算する。整数インデックスは、除算の丸めで隣のセルへ移らないように求める。
/// ボクセルサイズが正でない場合、またはボクセルインデックスが64ビットに収まらない場合はfalse。
/// </summary>
internal static class WorldVoxelGrid{
    internal static bool TryLocate(LogicalScalar Position,float VoxelSizeMeters,out long Voxel,out float Remainder){
        Voxel=0;
        Remainder=0f;
        if(!(VoxelSizeMeters>0f)||!LogicalScalar.TryFromSingle(VoxelSizeMeters,out var Size)||Size<=LogicalScalar.Zero){
            return false;
        }
        if(!LogicalNumeric.TryDivRemFloor(Position,Size,out Voxel,out var Rest)){return false;}
        Rest.TryToSingle(out Remainder);
        Remainder=Math.Clamp(Remainder,0f,VoxelSizeMeters);
        return true;
    }
}
/// <summary>
/// 環境の動き（ADR-0078/M0110では雲の風）に使うゲーム時間。各フレームの経過カウンターを合計する。
/// 整数で秒と余りを保持するため、時間が長くなっても精度を失わない。
/// </summary>
internal struct EnvironmentClock{
    private long WholeSeconds;
    private long RemainderCounter;
    private long Frequency;
    internal void Advance(long ElapsedCounter,long CounterFrequency){
        if(ElapsedCounter<=0||CounterFrequency<=0){return;}
        if(CounterFrequency!=this.Frequency){
            this.RemainderCounter=this.Frequency>0?this.RemainderCounter*CounterFrequency/this.Frequency:0;
            this.Frequency=CounterFrequency;
        }
        this.RemainderCounter+=ElapsedCounter;
        this.WholeSeconds+=this.RemainderCounter/CounterFrequency;
        this.RemainderCounter%=CounterFrequency;
    }
    internal readonly float Seconds=>this.Frequency>0?this.WholeSeconds+(float)this.RemainderCounter/this.Frequency:this.WholeSeconds;
}
