using System.Numerics;

namespace AIGameEngine.Rendering.Pipeline;

/// <summary>Lumen ティアのサイズとフレームごとの予算（ADR-0078/M0111）。</summary>
public readonly record struct LumenTier(
    int AtlasTexels,
    int MaximumCardTexels,
    float TexelsPerMeter,
    int CardTexelsPerFrame,
    int CapturesPerFrame,
    int CacheLevels,
    int CacheResolution,
    float CacheSpacingMeters,
    int CacheProbesPerFrame,
    int ProbeTexels,
    bool Reflections,
    int ReflectionDownsample){

    /// <summary>スケーラビリティとポストプロセス品質設定から Lumen のフレーム予算と解像度ティアを算出する。</summary>
    public static LumenTier Resolve(in LumenSettings Settings,RenderScalability Scalability){
        var Epic=Scalability.GlobalIllumination>=ScalabilityLevel.Epic;
        var BaseProbeTexels=32f;
        if(Epic){ BaseProbeTexels=16f; }
        var ProbeTexels=(int)Math.Clamp(BitOperations.RoundUpToPowerOf2((uint)MathF.Round(BaseProbeTexels/Settings.FinalGatherQuality)),8u,64u);
        var Reflections=Settings.Reflections&&Scalability.AllowsLumenReflections;
        var ReflectionDownsample=2;
        if(Scalability.Reflections>=ScalabilityLevel.Epic&&Settings.ReflectionQuality>=0.75f){
            ReflectionDownsample=1;
        }
        var MaximumCardTexels=64;
        var BaseCardTexels=65536;
        var CapturesPerFrame=256;
        var CacheLevels=3;
        var CacheResolution=12;
        var BaseCacheProbes=256;
        if(Epic){
            MaximumCardTexels=128;
            BaseCardTexels=262144;
            CapturesPerFrame=512;
            CacheLevels=4;
            CacheResolution=16;
            BaseCacheProbes=1024;
        }
        return new LumenTier(
            AtlasTexels:2048,
            MaximumCardTexels:MaximumCardTexels,
            TexelsPerMeter:4f*Settings.SceneDetail*Settings.SurfaceCacheResolution,
            CardTexelsPerFrame:(int)(BaseCardTexels*Settings.SceneLightingQuality*Settings.SceneLightingUpdateSpeed),
            CapturesPerFrame:CapturesPerFrame,
            CacheLevels:CacheLevels,
            CacheResolution:CacheResolution,
            CacheSpacingMeters:2f,
            CacheProbesPerFrame:(int)(BaseCacheProbes*Settings.FinalGatherLightingUpdateSpeed),
            ProbeTexels:ProbeTexels,
            Reflections:Reflections,
            ReflectionDownsample:ReflectionDownsample);
    }
}

/// <summary>放射輝度キャッシュの 1 プローブ分のトレース作業項目。</summary>
public readonly record struct LumenCacheProbeWork(uint Level,uint Probe,uint HadData,uint Local);

/// <summary>
/// Lumen 放射輝度キャッシュのクリップマップ座標・スロット・プローブ更新予算を決定する純粋 CPU スケジューラ。
/// 新たにクリップ範囲へ入ったプローブを優先的にトレースし、残余予算を細かいレベル優先（各レベル 2/3 配分）でラウンドロビン更新する。
/// </summary>
public sealed class LumenRadianceCacheScheduler {
    private bool[]SlotKnown=[];
    private LongVector3[]SlotCoordinate=[];
    private uint[]Valid=[];
    private uint[]Stamp=[];
    private uint StampValue;
    private readonly LongVector3?[]LevelMinimum=new LongVector3?[GlobalDistanceFieldSettings.MaximumClipmapCount];
    private readonly int[]LevelCursor=new int[GlobalDistanceFieldSettings.MaximumClipmapCount];
    private readonly List<LumenCacheProbeWork>WorkItems=[];
    private readonly List<(uint Level,uint Probe,uint Local,float Order)>FreshBuffer=[];

    public int ProbeCount { get; private set; }
    public IReadOnlyList<LumenCacheProbeWork>Work=>this.WorkItems;
    public ReadOnlySpan<uint>ValidFlags=>this.Valid;

    public void Reset(int Levels,int Resolution){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Levels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Resolution);
        this.ProbeCount=Levels*Resolution*Resolution*Resolution;
        this.SlotKnown=new bool[this.ProbeCount];
        this.SlotCoordinate=new LongVector3[this.ProbeCount];
        this.Valid=new uint[this.ProbeCount];
        this.Stamp=new uint[this.ProbeCount];
        this.StampValue=0;
        Array.Clear(this.LevelMinimum);
        Array.Clear(this.LevelCursor);
        this.WorkItems.Clear();
    }

    /// <summary>
    /// 今フレームのクリップマップ原点・スロットと更新プローブ一覧を計画する。
    /// 返却時点の <see cref="ValidFlags"/> はトレース前の有効性（カード照明が参照する値）であり、
    /// GPU へ転送した後に <see cref="MarkScheduledProbesValid"/> を呼ぶことで次フレームから有効化する。
    /// </summary>
    public int Schedule(
        in GlobalDistanceFieldSettings Field,
        in LumenTier Tier,
        Vector4[]CacheOrigins,
        uint[]CacheSlots,
        Vector4[]CacheScales){
        this.WorkItems.Clear();
        this.FreshBuffer.Clear();
        var Levels=Tier.CacheLevels;
        var Resolution=Tier.CacheResolution;
        var VoxelsPerProbe=Math.Max(1L,(long)MathF.Round(Tier.CacheSpacingMeters/Field.VoxelSizeMeters));
        for(var Level=0;Level<Levels;Level++){
            var Step=VoxelsPerProbe<<Level;
            var Spacing=Step*Field.VoxelSizeMeters;
            var Minimum=new LongVector3(
                FloorDivide(Field.OriginVoxel.X,Step)-Resolution/2,
                FloorDivide(Field.OriginVoxel.Y,Step)-Resolution/2,
                FloorDivide(Field.OriginVoxel.Z,Step)-Resolution/2);
            CacheOrigins[Level]=new Vector4(
                new Vector3(
                    Minimum.X*Step-Field.OriginVoxel.X,
                    Minimum.Y*Step-Field.OriginVoxel.Y,
                    Minimum.Z*Step-Field.OriginVoxel.Z)*Field.VoxelSizeMeters-Field.OriginRemainder,
                0f);
            CacheScales[Level]=new Vector4(Spacing,Resolution,1f/Resolution,1f);
            var SlotX=(int)PositiveModulo(Minimum.X,Resolution);
            var SlotY=(int)PositiveModulo(Minimum.Y,Resolution);
            var SlotZ=(int)PositiveModulo(Minimum.Z,Resolution);
            var First=Level*Resolution*Resolution*Resolution;
            CacheSlots[Level*4]=(uint)SlotX;
            CacheSlots[Level*4+1]=(uint)SlotY;
            CacheSlots[Level*4+2]=(uint)SlotZ;
            CacheSlots[Level*4+3]=(uint)First;
            if(this.LevelMinimum[Level]==Minimum){
                continue;
            }
            this.LevelMinimum[Level]=Minimum;
            for(var Z=0;Z<Resolution;Z++){
                for(var Y=0;Y<Resolution;Y++){
                    for(var X=0;X<Resolution;X++){
                        var Probe=First+(((Z+SlotZ)%Resolution)*Resolution+(Y+SlotY)%Resolution)*Resolution+(X+SlotX)%Resolution;
                        var Coordinate=new LongVector3(Minimum.X+X,Minimum.Y+Y,Minimum.Z+Z);
                        if(!this.SlotKnown[Probe]||this.SlotCoordinate[Probe]!=Coordinate){
                            this.SlotKnown[Probe]=true;
                            this.SlotCoordinate[Probe]=Coordinate;
                            this.Valid[Probe]=0;
                            var Offset=new Vector3(X,Y,Z)-new Vector3(Resolution*0.5f);
                            this.FreshBuffer.Add(((uint)Level,(uint)Probe,(uint)(X|(Y<<8)|(Z<<16)),Level*1e6f+Offset.LengthSquared()));
                        }
                    }
                }
            }
        }
        var Budget=Tier.CacheProbesPerFrame;
        this.FreshBuffer.Sort(static (A,B)=>A.Order.CompareTo(B.Order));
        this.StampValue++;
        foreach(var Item in this.FreshBuffer){
            if(this.WorkItems.Count>=Budget){
                break;
            }
            this.WorkItems.Add(new LumenCacheProbeWork(Item.Level,Item.Probe,0u,Item.Local));
            this.Stamp[Item.Probe]=this.StampValue;
        }
        var Remaining=Budget-this.WorkItems.Count;
        var PerLevel=Resolution*Resolution*Resolution;
        for(var Level=0;Level<Levels&&Remaining>0;Level++){
            int Share;
            if(Level==Levels-1){
                Share=Remaining;
            } else {
                Share=Math.Max(1,Remaining*2/3);
            }
            var First=Level*PerLevel;
            for(var Count=0;Count<Math.Min(Share,PerLevel);Count++){
                var Local=this.LevelCursor[Level]%PerLevel;
                this.LevelCursor[Level]=Local+1;
                var X=Local%Resolution;
                var Y=Local/Resolution%Resolution;
                var Z=Local/(Resolution*Resolution);
                var Probe=First+(((Z+(int)CacheSlots[Level*4+2])%Resolution)*Resolution+(Y+(int)CacheSlots[Level*4+1])%Resolution)*Resolution+(X+(int)CacheSlots[Level*4])%Resolution;
                if(this.Stamp[Probe]==this.StampValue){
                    continue;
                }
                this.Stamp[Probe]=this.StampValue;
                this.WorkItems.Add(new LumenCacheProbeWork((uint)Level,(uint)Probe,this.Valid[Probe],(uint)(X|(Y<<8)|(Z<<16))));
                Remaining--;
            }
        }
        return this.FreshBuffer.Count;
    }

    /// <summary>今フレームでトレース対象となったプローブを次フレーム向けに有効化する。</summary>
    public void MarkScheduledProbesValid(){
        foreach(var Item in this.WorkItems){
            this.Valid[Item.Probe]=1;
        }
    }

    public static long FloorDivide(long Value,long Divisor){
        var Quotient=Value/Divisor;
        var Remainder=Value%Divisor;
        if(Remainder<0){
            Quotient--;
        }
        return Quotient;
    }

    public static long PositiveModulo(long Value,long Divisor){
        var Remainder=Value%Divisor;
        if(Remainder<0){
            Remainder+=Divisor;
        }
        return Remainder;
    }
}
