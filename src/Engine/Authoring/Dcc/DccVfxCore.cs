using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccVfxKind{
    ParticleBurst,
    Destruction,
    FluidSplash
}

public enum DccVfxPreset{
    FireExplosion,
    BlueMagicFlame,
    SwordSlash,
    StoneShatter,
    MetalCrash,
    WaterSplash
}

/// <summary>
/// VFX（パーティクル）・破壊（ボンド破断＋破片飛散）・流体（Q32.32 固定小数点浅水）の
/// 「見た目＋物理＋音」を一体管理する非破壊レシピ。
/// </summary>
public sealed class DccVfxRecipe{
    public required string Name{get;set;}
    public DccVfxKind Kind{get;set;}=DccVfxKind.ParticleBurst;
    public DccVfxPreset Preset{get;set;}=DccVfxPreset.FireExplosion;
    public int Count{get;set;}=48;
    public float InitialSpeed{get;set;}=4.5f;
    public float Gravity{get;set;}=9.8f;
    public float LifetimeSeconds{get;set;}=1.2f;
    /// <summary>線形 HDR 発光色（R, G, B）。表示境界でのみトーンマップ＋sRGB 変換する。</summary>
    public float LinearColorR{get;set;}=1.8f;
    public float LinearColorG{get;set;}=0.65f;
    public float LinearColorB{get;set;}=0.18f;
    public float EmissiveIntensity{get;set;}=2.0f;
    /// <summary>破壊用：ボンド破断閾値（0..1）。低いほど砕けやすい。</summary>
    public float BondStrength{get;set;}=0.45f;
    /// <summary>流体用：セル幅 (m) と底面摩擦。</summary>
    public float FluidCellSizeMeters{get;set;}=0.25f;
    public float FluidFriction{get;set;}=0.08f;
    public float FluidInflowDepthMeters{get;set;}=0.85f;
    /// <summary>連動音響タグ（Magic / Stone / Metal / Water）。</summary>
    public string AudioMaterialTag{get;set;}="Magic";
    public float ImpactSpeedMetersPerSec{get;set;}=8.0f;
    public uint Seed{get;set;}=1u;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccVfxRecipe);

    public static DccVfxRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccVfxRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException(T("効果の設定ではありません。","This is not effect settings data.","No son ajustes de efectos.","这不是效果设置。","효과 설정이 아닙니다."));
        }
        if(KindOf(Recipe.Preset)!=Recipe.Kind){throw new InvalidDataException(T($"種類 {Recipe.Kind} と元の見本 {Recipe.Preset} が合いません。",$"Kind {Recipe.Kind} does not match the original sample {Recipe.Preset}.",$"El tipo {Recipe.Kind} no coincide con la muestra original {Recipe.Preset}.",$"种类 {Recipe.Kind} 与原样本 {Recipe.Preset} 不匹配。",$"종류 {Recipe.Kind}과(와) 원래 견본 {Recipe.Preset}이(가) 맞지 않습니다."));}
        return Recipe;
    }

    public static DccVfxKind KindOf(DccVfxPreset Preset)=>Preset switch{
        DccVfxPreset.StoneShatter or DccVfxPreset.MetalCrash=>DccVfxKind.Destruction,
        DccVfxPreset.WaterSplash=>DccVfxKind.FluidSplash,
        _=>DccVfxKind.ParticleBurst
    };
    public static DccVfxRecipe CreatePreset(DccVfxPreset Preset,string? CustomName=null)=>Preset switch{
        DccVfxPreset.BlueMagicFlame=>new DccVfxRecipe{
            Name=CustomName??"BlueMagicFlame",
            Kind=DccVfxKind.ParticleBurst,
            Preset=Preset,
            Count=64,
            InitialSpeed=3.4f,
            Gravity=-2.2f,
            LifetimeSeconds=1.35f,
            LinearColorR=0.28f,
            LinearColorG=0.85f,
            LinearColorB=2.40f,
            EmissiveIntensity=2.6f,
            AudioMaterialTag="Magic",
            ImpactSpeedMetersPerSec=6.5f,
            Seed=11u
        },
        DccVfxPreset.SwordSlash=>new DccVfxRecipe{
            Name=CustomName??"SwordSlash",
            Kind=DccVfxKind.ParticleBurst,
            Preset=Preset,
            Count=40,
            InitialSpeed=7.2f,
            Gravity=1.5f,
            LifetimeSeconds=0.55f,
            LinearColorR=1.60f,
            LinearColorG=1.40f,
            LinearColorB=2.20f,
            EmissiveIntensity=2.8f,
            AudioMaterialTag="Metal",
            ImpactSpeedMetersPerSec=11.0f,
            Seed=23u
        },
        DccVfxPreset.StoneShatter=>new DccVfxRecipe{
            Name=CustomName??"StoneShatter",
            Kind=DccVfxKind.Destruction,
            Preset=Preset,
            Count=24,
            InitialSpeed=4.8f,
            Gravity=9.8f,
            LifetimeSeconds=1.6f,
            LinearColorR=0.55f,
            LinearColorG=0.52f,
            LinearColorB=0.48f,
            EmissiveIntensity=1.0f,
            BondStrength=0.38f,
            AudioMaterialTag="Stone",
            ImpactSpeedMetersPerSec=9.5f,
            Seed=37u
        },
        DccVfxPreset.MetalCrash=>new DccVfxRecipe{
            Name=CustomName??"MetalCrash",
            Kind=DccVfxKind.Destruction,
            Preset=Preset,
            Count=28,
            InitialSpeed=6.2f,
            Gravity=9.8f,
            LifetimeSeconds=1.5f,
            LinearColorR=0.85f,
            LinearColorG=0.72f,
            LinearColorB=0.45f,
            EmissiveIntensity=1.4f,
            BondStrength=0.55f,
            AudioMaterialTag="Metal",
            ImpactSpeedMetersPerSec=12.0f,
            Seed=41u
        },
        DccVfxPreset.WaterSplash=>new DccVfxRecipe{
            Name=CustomName??"WaterSplash",
            Kind=DccVfxKind.FluidSplash,
            Preset=Preset,
            Count=32,
            InitialSpeed=3.2f,
            Gravity=9.8f,
            LifetimeSeconds=1.8f,
            LinearColorR=0.22f,
            LinearColorG=0.72f,
            LinearColorB=1.55f,
            EmissiveIntensity=1.2f,
            FluidCellSizeMeters=0.25f,
            FluidFriction=0.06f,
            FluidInflowDepthMeters=0.95f,
            AudioMaterialTag="Water",
            ImpactSpeedMetersPerSec=7.0f,
            Seed=53u
        },
        _=>new DccVfxRecipe{
            Name=CustomName??"FireExplosion",
            Kind=DccVfxKind.ParticleBurst,
            Preset=DccVfxPreset.FireExplosion,
            Count=56,
            InitialSpeed=5.6f,
            Gravity=4.2f,
            LifetimeSeconds=1.1f,
            LinearColorR=2.20f,
            LinearColorG=0.72f,
            LinearColorB=0.18f,
            EmissiveIntensity=2.5f,
            AudioMaterialTag="Stone",
            ImpactSpeedMetersPerSec=10.5f,
            Seed=7u
        }
    };
}

public readonly record struct DccVfxParticleSample(Vector3 Position,float Radius,float NormalizedAge,float Luminance);

public sealed record DccVfxParticleFrame(int Tick,IReadOnlyList<DccVfxParticleSample> Particles);

public readonly record struct DccVfxShardSample(int ShardIndex,Vector3 Position,float RotationRadians,float Size,bool Broken);

public sealed record DccVfxDestructionFrame(int Tick,int BrokenBondCount,IReadOnlyList<DccVfxShardSample> Shards);

/// <summary>
/// 64 ビット固定小数点（Q32.32：小数 32 ビット）で深さと速さを保持する浅水フレーム。
/// エンジンの流体不変条件に準拠し、ワールド配置には論理座標（固定小数点ミリメートル）を用いる。
/// </summary>
public sealed record DccVfxFluidFrame(
    int Tick,
    DccFixedMillimeters3 GridOriginMm,
    int CellSizeMm,
    long[] DepthQ32,
    long[] VelocityQ32,
    double MaxDepthMeters);

public sealed record DccVfxAudioSynthesisResult(float[] MonoPcm,int SampleRate,DccAiEarReport AiEarReport);

public static class DccVfxSimulation{
    public const int FixedTickRate=60;
    private const float WorldGravity=9.8f;
    public const long FixedOneQ32=1L<<32;

    public static long ToQ32(double Value)=>(long)Math.Round(Value*FixedOneQ32);
    public static double FromQ32(long Raw)=>(double)Raw/FixedOneQ32;
    private static long MulQ32(long A,long B)=>(long)(((Int128)A*B)>>32);

    /// <summary>光る粒の動き。水の効果では、上へ跳ねるしぶきになる。</summary>
    /// <summary>光る粒の動き。水の効果では、上へ跳ねるしぶきになる。</summary>
    public static IReadOnlyList<DccVfxParticleFrame> SimulateParticles(DccVfxRecipe Recipe,int FrameCount=60){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Frames=new List<DccVfxParticleFrame>(Math.Max(1,FrameCount));
        var Count=Math.Clamp(Recipe.Count,4,256);
        var Life=Math.Clamp(Recipe.LifetimeSeconds,0.15f,10f);
        var Dt=1f/FixedTickRate;

        var InitVel=new Vector3[Count];
        var InitDelay=new float[Count];
        var BaseSize=new float[Count];
        var Rng=new DccRandom(Recipe.Seed,101u);
        for(var I=0;I<Count;I++){
            var Angle=(float)(Rng.NextUnit()*Math.PI*2.0);
            var Elev=(float)(0.25+Rng.NextUnit()*0.75);
            if(Recipe.Kind==DccVfxKind.FluidSplash){Elev=0.8f+(Elev-0.25f)*(0.7f/0.75f);}
            var Speed=Recipe.InitialSpeed*(0.55f+(float)Rng.NextUnit()*0.75f);
            InitVel[I]=new Vector3(MathF.Cos(Angle)*MathF.Cos(Elev)*Speed,MathF.Sin(Elev)*Speed,MathF.Sin(Angle)*MathF.Cos(Elev)*Speed);
            InitDelay[I]=(float)(Rng.NextUnit()*0.18);
            BaseSize[I]=0.08f+(float)Rng.NextUnit()*0.12f;
            if(Recipe.Kind==DccVfxKind.FluidSplash){BaseSize[I]*=0.5f;}
        }

        for(var Tick=0;Tick<Math.Max(1,FrameCount);Tick++){
            var Time=Tick*Dt;
            var Active=new List<DccVfxParticleSample>(Count);
            for(var I=0;I<Count;I++){
                var LocalT=Time-InitDelay[I];
                if(LocalT<0f||LocalT>Life){continue;}
                var NormAge=Math.Clamp(LocalT/Life,0f,1f);
                var Pos=InitVel[I]*LocalT+new Vector3(0f,-0.5f*Recipe.Gravity*LocalT*LocalT,0f);
                if(Pos.Y<0f){Pos=Pos with{Y=0f};}
                var Radius=BaseSize[I]*(1f-NormAge*0.65f);
                var Luma=Recipe.EmissiveIntensity*(1f-NormAge);
                Active.Add(new DccVfxParticleSample(Pos,Radius,NormAge,Luma));
            }
            Frames.Add(new DccVfxParticleFrame(Tick,Active));
        }
        return Frames;
    }

    public static IReadOnlyList<DccVfxDestructionFrame> SimulateDestruction(DccVfxRecipe Recipe,int FrameCount=60){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Frames=new List<DccVfxDestructionFrame>(Math.Max(1,FrameCount));
        var Count=Math.Clamp(Recipe.Count,4,128);
        var Dt=1f/FixedTickRate;
        var ImpactEnergy=Math.Clamp(Recipe.ImpactSpeedMetersPerSec/12f,0.1f,2.0f);
        var BreakThreshold=Math.Clamp(Recipe.BondStrength,0.05f,1.0f);

        var BasePos=new Vector3[Count];
        var InitVel=new Vector3[Count];
        var Spin=new float[Count];
        var Size=new float[Count];
        var BreakTick=new int[Count];
        var Rng=new DccRandom(Recipe.Seed,211u);

        for(var I=0;I<Count;I++){
            var Col=I%4;
            var Row=(I/4)%4;
            var Depth=I/16;
            BasePos[I]=new Vector3((Col-1.5f)*0.22f,0.22f+Row*0.22f,(Depth-0.5f)*0.22f);
            var LocalBond=BreakThreshold*(0.65f+(float)Rng.NextUnit()*0.7f);
            var Breaks=ImpactEnergy>=LocalBond;
            BreakTick[I]=Breaks?(int)Math.Clamp(Math.Round((LocalBond/Math.Max(0.1f,ImpactEnergy))*8f),1,12):int.MaxValue;
            var Dir=Vector3.Normalize(BasePos[I]+new Vector3((float)(Rng.NextUnit()-0.5)*0.4f,0.35f,(float)(Rng.NextUnit()-0.5)*0.4f));
            InitVel[I]=Dir*(Recipe.InitialSpeed*(0.5f+(float)Rng.NextUnit()*0.7f));
            Spin[I]=(float)((Rng.NextUnit()*2.0-1.0)*8.0);
            Size[I]=0.10f+(float)Rng.NextUnit()*0.08f;
        }

        for(var Tick=0;Tick<Math.Max(1,FrameCount);Tick++){
            var Shards=new List<DccVfxShardSample>(Count);
            var BrokenCount=0;
            for(var I=0;I<Count;I++){
                if(Tick<BreakTick[I]){
                    Shards.Add(new DccVfxShardSample(I,BasePos[I],0f,Size[I],Broken:false));
                }else{
                    BrokenCount++;
                    var Elapsed=(Tick-BreakTick[I])*Dt;
                    var Pos=BasePos[I]+InitVel[I]*Elapsed+new Vector3(0f,-0.5f*WorldGravity*Elapsed*Elapsed,0f);
                    if(Pos.Y<Size[I]*0.5f){
                        // 地面バウンド減衰
                        var Over=Size[I]*0.5f-Pos.Y;
                        Pos=Pos with{Y=Size[I]*0.5f+MathF.Min(0.12f,Over*0.18f)};
                    }
                    Shards.Add(new DccVfxShardSample(I,Pos,Spin[I]*Elapsed,Size[I],Broken:true));
                }
            }
            Frames.Add(new DccVfxDestructionFrame(Tick,BrokenCount,Shards));
        }
        return Frames;
    }

    /// <summary>
    /// Q32.32（64 ビット固定小数点・小数 32 ビット）による 1D 浅水波シミュレーション。
    /// すべての格子深さと速度を整数固定小数点で決定論的に更新する。
    /// </summary>
    public static IReadOnlyList<DccVfxFluidFrame> SimulateFluid(DccVfxRecipe Recipe,int Columns=24,int FrameCount=60){
        ArgumentNullException.ThrowIfNull(Recipe);
        var N=Math.Clamp(Columns,8,128);
        var CellMm=Math.Clamp((int)Math.Round(Recipe.FluidCellSizeMeters*1000f),50,2000);
        var OriginMm=DccFixedMillimeters3.FromMeters(new Vector3(-N*CellMm*0.0005f,0f,0f));

        var Depth=new long[N];
        var Velocity=new long[N];
        var BaseDepthQ32=ToQ32(0.18);
        var InflowQ32=ToQ32(Math.Clamp(Recipe.FluidInflowDepthMeters,0.1f,3.0f));
        var Center=N/2;
        for(var I=0;I<N;I++){
            var Dist=Math.Abs(I-Center);
            Depth[I]=BaseDepthQ32+(Dist<=2?InflowQ32/(Dist+1):0L);
        }

        var DtQ32=ToQ32(1.0/FixedTickRate);
        // 水の重力は、ゲームと同じく物理の値を使う。レシピの重力は、しぶきに使う。
        var GravQ32=ToQ32(WorldGravity);
        var InvDxQ32=ToQ32(1.0/Math.Max(0.05,Recipe.FluidCellSizeMeters));
        var DampingQ32=ToQ32(1.0-Math.Clamp(Recipe.FluidFriction,0.005f,0.45f));
        var MaxDepthCapQ32=ToQ32(8.0);

        var Frames=new List<DccVfxFluidFrame>(Math.Max(1,FrameCount));
        for(var Tick=0;Tick<Math.Max(1,FrameCount);Tick++){
            var MaxQ32=0L;
            for(var I=0;I<N;I++){
                if(Depth[I]>MaxQ32){MaxQ32=Depth[I];}
            }
            Frames.Add(new DccVfxFluidFrame(Tick,OriginMm,CellMm,[..Depth],[..Velocity],FromQ32(MaxQ32)));

            // 1. 圧力勾配による速度更新（Q32.32 固定小数点）
            var NextVel=new long[N];
            for(var I=0;I<N;I++){
                var LeftH=I>0?Depth[I-1]:Depth[I];
                var RightH=I<N-1?Depth[I+1]:Depth[I];
                var SlopeQ32=MulQ32((RightH-LeftH)>>1,InvDxQ32);
                var AccelQ32=-MulQ32(GravQ32,SlopeQ32);
                var Updated=Velocity[I]+MulQ32(AccelQ32,DtQ32);
                NextVel[I]=MulQ32(Updated,DampingQ32);
            }
            NextVel[0]=0L;
            NextVel[N-1]=0L;

            // 2. 連続の式による深さ更新（非負クランプ）
            var NextDepth=new long[N];
            for(var I=0;I<N;I++){
                var FluxL=I>0?MulQ32((Depth[I-1]+Depth[I])>>1,NextVel[I-1]):0L;
                var FluxR=I<N-1?MulQ32((Depth[I]+Depth[I+1])>>1,NextVel[I]):0L;
                var DivQ32=MulQ32(FluxR-FluxL,InvDxQ32);
                var H=Depth[I]-MulQ32(DivQ32,DtQ32);
                NextDepth[I]=Math.Clamp(H,0L,MaxDepthCapQ32);
            }
            Depth=NextDepth;
            Velocity=NextVel;
        }
        return Frames;
    }

    public static DccVfxAudioSynthesisResult SynthesizeImpactAudio(DccVfxRecipe Recipe,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Recipe);
        float[] Pcm;
        var Speed=Math.Clamp(Recipe.ImpactSpeedMetersPerSec,0.1f,20f);
        if(string.Equals(Recipe.AudioMaterialTag,"Magic",StringComparison.OrdinalIgnoreCase)){
            // 速いほど高く、大きい音にする。
            var Patch=new DccAudioPatch(DccWaveKind.Triangle,420f+15.4f*Speed,0.005f,0.16f,0.35f,0.22f,4800f,Loop:false,Seed:Recipe.Seed);
            Pcm=Louder(DccAudioSynthEngine.Render(Patch,0.45f,SampleRate),Speed);
        }else if(string.Equals(Recipe.AudioMaterialTag,"Water",StringComparison.OrdinalIgnoreCase)){
            var Patch=new DccAudioPatch(DccWaveKind.Noise,420f,0.004f,0.14f,0.22f,0.24f,1000f+200f*Speed,Loop:false,Seed:Recipe.Seed);
            Pcm=Louder(DccAudioSynthEngine.Render(Patch,0.50f,SampleRate),Speed);
        }else{
            Pcm=DccAudioSynthEngine.RenderImpact(Recipe.AudioMaterialTag,Speed,Recipe.Seed,SampleRate);
        }
        var Report=DccAiEarInspector.Inspect(Pcm,SampleRate,ExpectLoop:false);
        return new DccVfxAudioSynthesisResult(Pcm,SampleRate,Report);
    }

    private static float[] Louder(float[] Pcm,float Speed){
        var Gain=Math.Clamp(0.4f+Speed/12f,0.4f,1f);
        for(var Index=0;Index<Pcm.Length;Index++){Pcm[Index]*=Gain;}
        return Pcm;
    }
}
