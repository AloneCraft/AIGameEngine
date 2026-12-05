using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Portable;
/// <summary>カメラ相対の三角形から、一度反射した平行光をワールド軸に沿う格子へ取り込む。</summary>
internal sealed class PortableIndirectLighting{
    internal const int VectorsPerProbe=4;
    internal const int HeaderVectors=8;
    private const float RayNear=.002f;
    private const int SurfaceVisitsPerFrame=16_384;
    private const float Diagonal=.577350269f;
    private static readonly Vector3[]Directions=[Vector3.UnitX,-Vector3.UnitX,Vector3.UnitY,-Vector3.UnitY,Vector3.UnitZ,-Vector3.UnitZ,
        new(Diagonal,Diagonal,Diagonal),new(Diagonal,Diagonal,-Diagonal),new(Diagonal,-Diagonal,Diagonal),new(Diagonal,-Diagonal,-Diagonal),
        new(-Diagonal,Diagonal,Diagonal),new(-Diagonal,Diagonal,-Diagonal),new(-Diagonal,-Diagonal,Diagonal),new(-Diagonal,-Diagonal,-Diagonal)];
    internal readonly record struct Surface(PortableReceiverMesh Mesh,Matrix4x4 Pose,Vector3 Albedo,bool CastsShadow);
    private readonly record struct Instance(Surface Surface,Matrix4x4 Inverse,bool Invertible);
    private Instance[]Instances=[];
    private readonly PortableProbeInstanceTree InstanceTree=new();
    private Vector3[]LocalProbeOrigins=[];
    private Vector3[]LocalProbeDirections=[];
    private Vector3[]LocalShadowDirections=[];
    private int SurfaceCount;
    private(int X,int Y,int Z)Counts;
    private Vector3 Extent;
    private int Next;
    private int SampledProbes;
    private int SettledProbes;
    private(Vector3 Toward,Vector3 Sun,bool Shadows)LastIllumination;
    private Vector4[]Data=[];
    internal ReadOnlySpan<Vector4>Packet=>this.Data;
    internal int PacketRevision{get;private set;}
    private int ProbeCount=>(this.Data.Length-HeaderVectors)/VectorsPerProbe;
    internal bool GridReady=>this.ProbeCount>0&&this.SampledProbes==this.ProbeCount;
    internal bool RefreshPending=>this.SettledProbes<this.ProbeCount;
    internal void InvalidateConvergence()=>this.SettledProbes=0;
    internal void Begin(in GlobalIlluminationSettings Volume,Matrix4x4 EyeToWorld,float Exposure,int SurfaceCount){
        var Counts=Volume.ProbeCounts;
        if(this.Counts!=Counts||this.Extent!=Volume.HalfExtent){
            this.Counts=Counts;
            this.Extent=Volume.HalfExtent;
            this.Data=new Vector4[HeaderVectors+Volume.ProbeCount*VectorsPerProbe];
            this.Next=0;
            this.SampledProbes=0;
            this.InvalidateConvergence();
            this.PacketRevision++;
        }
        var Scale=Vector3.One/Volume.GridSpacing;
        var Grid=EyeToWorld*Matrix4x4.CreateTranslation(-Volume.GridOrigin)*Matrix4x4.CreateScale(Scale);
        var Far=2*Volume.HalfExtent.Length();
        float Strength;
        if(float.IsFinite(Far)&&Far>RayNear){
            Strength=Exposure*Volume.Intensity;
        }else{
            Strength=0;
        }
        Span<Vector4>Header=stackalloc Vector4[HeaderVectors]{
            new(Grid.M11,Grid.M12,Grid.M13,Grid.M14),new(Grid.M21,Grid.M22,Grid.M23,Grid.M24),
            new(Grid.M31,Grid.M32,Grid.M33,Grid.M34),new(Grid.M41,Grid.M42,Grid.M43,Grid.M44),
            new(Counts.X,Counts.Y,Counts.Z,Strength),new(EyeToWorld.M11,EyeToWorld.M12,EyeToWorld.M13,0),
            // 採取位置を床の上に保ちつつ、その床から最下層を参照できるようにする。
            new(EyeToWorld.M21,EyeToWorld.M22,EyeToWorld.M23,GlobalIlluminationSettings.FloorProbeClearanceMeters*Scale.Y),
            new(EyeToWorld.M31,EyeToWorld.M32,EyeToWorld.M33,0)
        };
        var PreviousHeader=this.Data.AsSpan(0,HeaderVectors);
        if(!Header.SequenceEqual(PreviousHeader)){
            Header.CopyTo(PreviousHeader);
            this.PacketRevision++;
        }
        if(this.SurfaceCount!=SurfaceCount){this.InvalidateConvergence();}
        if(this.Instances.Length<SurfaceCount){
            Array.Resize(ref this.Instances,SurfaceCount);
            Array.Resize(ref this.LocalProbeOrigins,SurfaceCount);
            Array.Resize(ref this.LocalProbeDirections,checked(SurfaceCount*Directions.Length));
            Array.Resize(ref this.LocalShadowDirections,SurfaceCount);
        }else if(this.SurfaceCount>SurfaceCount){Array.Clear(this.Instances,SurfaceCount,this.SurfaceCount-SurfaceCount);}
        this.InstanceTree.Resize(SurfaceCount);
        this.SurfaceCount=SurfaceCount;
    }
    internal void SetSurface(int Index,in Surface Value){
        ref var Instance=ref this.Instances[Index];
        if(Instance.Surface==Value){return;}
        bool Invertible=Instance.Invertible;
        var Inverse=Instance.Inverse;
        if(Instance.Surface.Mesh==null||Instance.Surface.Pose!=Value.Pose){
            Invertible=Matrix4x4.Invert(Value.Pose,out Inverse);
            for(int Ray=0;Ray<Directions.Length;Ray++){
                var Direction=Directions[Ray];
                if(Invertible){
                    this.LocalProbeDirections[Index*Directions.Length+Ray]=Vector3.TransformNormal(Direction,Inverse);
                }else{
                    this.LocalProbeDirections[Index*Directions.Length+Ray]=Direction;
                }
            }
        }
        if(Instance.Surface.Mesh!=Value.Mesh||Instance.Surface.Pose!=Value.Pose){
            this.InstanceTree.Set(Index,Value.Mesh,Inverse,Invertible);
        }
        Instance=new(Value,Inverse,Invertible);
        this.InvalidateConvergence();
    }
    internal void Update(in GlobalIlluminationSettings Volume,Vector3 TowardLight,Vector3 Sun,bool Shadows){
        var Illumination=(TowardLight,Sun,Shadows);
        if(this.LastIllumination!=Illumination){
            this.LastIllumination=Illumination;
            this.InvalidateConvergence();
        }
        if(!this.RefreshPending){return;}
        int Count=Volume.ProbeCount;
        float Far=2*Volume.HalfExtent.Length();
        if(!float.IsFinite(Far)||Far<=RayNear){
            this.SettledProbes=Count;
            return;
        }
        int Budget=Math.Max(1,SurfaceVisitsPerFrame/(Math.Max(this.SurfaceCount,1)*Directions.Length*2));
        int Refresh=Math.Min(Count,Math.Min(Volume.ProbesPerFrame,Budget));
        this.PacketRevision++;
        this.SampledProbes=Math.Min(this.SampledProbes+Refresh,Count);
        this.InstanceTree.Prepare();
        if(Shadows){
            for(int Surface=0;Surface<this.SurfaceCount;Surface++){
                ref readonly var Entry=ref this.Instances[Surface];
                if(Entry.Invertible){
                    this.LocalShadowDirections[Surface]=Vector3.TransformNormal(TowardLight,Entry.Inverse);
                }else{
                    this.LocalShadowDirections[Surface]=TowardLight;
                }
            }
        }
        for(int Step=0;Step<Refresh;Step++){
            int Index=this.Next++;
            if(this.Next==Count){this.Next=0;}
            var Position=Volume.ProbePosition(Index);
            // 同じプローブの全方向でレイの原点を共有する。
            for(int Surface=0;Surface<this.SurfaceCount;Surface++){
                ref readonly var Entry=ref this.Instances[Surface];
                if(Entry.Invertible){
                    this.LocalProbeOrigins[Surface]=Vector3.Transform(Position,Entry.Inverse);
                }else{
                    this.LocalProbeOrigins[Surface]=Position;
                }
            }
            Vector3 Sum=default,AlongX=default,AlongY=default,AlongZ=default;
            float Occluded=0;
            Vector3 OcclusionDirection=default;
            for(int RayIndex=0;RayIndex<Directions.Length;RayIndex++){
                var Ray=Directions[RayIndex];
                if(!this.Trace(Position,Ray,RayIndex,Far,out var Hit,out var Normal,out var Albedo)){continue;}
                Occluded++;
                OcclusionDirection+=Ray;
                float Cosine=Vector3.Dot(Normal,TowardLight);
                if(Cosine<=0||Shadows&&this.Blocked(Hit+Normal*RayNear,TowardLight,Far)){continue;}
                var Radiance=Vector3.Clamp(Albedo,Vector3.Zero,Vector3.One)*Sun*Cosine;
                Sum+=Radiance;
                AlongX+=Radiance*Ray.X;
                AlongY+=Radiance*Ray.Y;
                AlongZ+=Radiance*Ray.Z;
            }
            // 直交する一次成分をランバート反射のカーネルで積分する。
            const float Mean=1f/14,FirstMoment=2f/14;
            var Probe=this.Data.AsSpan(HeaderVectors+Index*VectorsPerProbe,VectorsPerProbe);
            float History;
            if(Probe[0].W>=1){
                History=Volume.Hysteresis;
            }else{
                History=0;
            }
            var Settled=Blend(ref Probe[0],new(Sum*Mean,1+Occluded*Mean),History)
                &Blend(ref Probe[1],new(AlongX*FirstMoment,OcclusionDirection.X*FirstMoment),History)
                &Blend(ref Probe[2],new(AlongY*FirstMoment,OcclusionDirection.Y*FirstMoment),History)
                &Blend(ref Probe[3],new(AlongZ*FirstMoment,OcclusionDirection.Z*FirstMoment),History);
            if(Settled){
                this.SettledProbes=Math.Min(this.SettledProbes+1,Count);
            }else{
                this.SettledProbes=0;
            }
        }
    }
    private static bool Blend(ref Vector4 Value,Vector4 Target,float History){
        Value=Vector4.Lerp(Target,Value,History);
        if(Vector4.DistanceSquared(Value,Target)>1e-8f*MathF.Max(1,Target.LengthSquared())){return false;}
        Value=Target;
        return true;
    }
    private bool Trace(Vector3 Origin,Vector3 Direction,int RayIndex,float Far,out Vector3 Hit,out Vector3 Normal,out Vector3 Albedo){
        Normal=default;Albedo=default;Hit=default;
        foreach(int Index in this.InstanceTree.Candidates(Origin,Direction,RayNear,Far)){
            ref readonly var Entry=ref this.Instances[Index];
            var O=this.LocalProbeOrigins[Index];
            var D=this.LocalProbeDirections[Index*Directions.Length+RayIndex];
            Matrix4x4?選んだ値;
            if(Entry.Invertible){
                選んだ値=null;
            }else{
                選んだ値=Entry.Surface.Pose;
            }
            if(!Entry.Surface.Mesh.TrySurface(O,D,RayNear,Far,選んだ値,out var Distance,out var LocalNormal)){continue;}
            Vector3 WorldNormal;
            if(Entry.Invertible){
                WorldNormal=Vector3.TransformNormal(LocalNormal,Matrix4x4.Transpose(Entry.Inverse));
            }else{
                WorldNormal=LocalNormal;
            }
            if(WorldNormal==default){continue;}
            Far=Distance;
            Normal=Vector3.Normalize(WorldNormal);
            if(Vector3.Dot(Normal,Direction)>0){Normal=-Normal;}
            Albedo=Entry.Surface.Albedo;
        }
        if(Normal==default){return false;}
        Hit=Origin+Direction*Far;
        return true;
    }
    private bool Blocked(Vector3 Origin,Vector3 Direction,float Far){
        foreach(int Index in this.InstanceTree.Candidates(Origin,Direction,RayNear,Far)){
            ref readonly var Entry=ref this.Instances[Index];
            if(!Entry.Surface.CastsShadow){continue;}
            Vector3 O;
            if(Entry.Invertible){
                O=Vector3.Transform(Origin,Entry.Inverse);
            }else{
                O=Origin;
            }
            var D=this.LocalShadowDirections[Index];
            Matrix4x4?選んだ値2;
            if(Entry.Invertible){
                選んだ値2=null;
            }else{
                選んだ値2=Entry.Surface.Pose;
            }
            if(Entry.Surface.Mesh.IntersectsAny(O,D,RayNear,Far,選んだ値2)){return true;}
        }
        return false;
    }
}
