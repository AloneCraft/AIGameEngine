using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 体に付いた布（服、マント、体の骨で動く旗）。<see cref="SkeletalMesh"/> を持つ Entity の子に、ずれの無い場所で置く。
/// 留めた点は体の動きに付いて動き、残りは重力と <see cref="WindSource"/> の風で揺れて、素材の決めた体の形と <see cref="SoftCollider"/> に当たる。
/// 色と質感は <see cref="MeshMaterials"/>・<see cref="PrimitiveMaterial"/>・<see cref="SurfaceMaterial"/> で決める。見た目だけで、ゲームの状態には影響しない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,14)]
public struct SkinnedCloth() {
    /// <summary>布の素材（.cgecloth）の道。</summary>
    public string Asset="";
    /// <summary>揺らすか。false の間は、今の形のまま体と一緒に動く。</summary>
    public bool Simulated=true;
    /// <summary>重力と風の倍率。</summary>
    public float Gravity=1f;
    public float Wind=1f;
}
public struct SkinnedClothRuntime:IRuntimeComponent<SkinnedCloth> {
    internal GarmentSimulation?Simulation;
    internal ClothGarment?Garment;
    internal string?Built;
    /// <summary>素材の関節が、体の骨組みの何番か。体が替わったら引き直す。</summary>
    internal Skeleton?Skeleton;
    internal int[]?Joints;
    internal Matrix4x4[]?Palette;
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
}
/// <summary>布の素材の控え。</summary>
[EngineService]
public sealed class ClothAssets {
    private readonly Dictionary<string,ClothGarment?>Loaded=new(StringComparer.Ordinal);
    private readonly List<string>DiagnosticList=[];
    /// <summary>素材を読めなかった理由。1 つの素材につき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    internal void Report(string Message){
        if(!this.DiagnosticList.Contains(Message)){ this.DiagnosticList.Add(Message); }
    }
    internal ClothGarment?Load(string Name){
        if(this.Loaded.TryGetValue(Name,out var Known)){ return Known; }
        ClothGarment?Garment=null;
        try {
            if(ScreenUi.ReadBesideTheGame(Name) is { }Bytes){ Garment=ClothGarment.Parse(Bytes); } else { this.Report($"The cloth '{Name}' was not found."); }
        } catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            this.Report($"The cloth '{Name}' could not be read: {Error.Message}");
        }
        this.Loaded.Add(Name,Garment);
        return Garment;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SoftBodiesCollect))]
[RunsBefore(typeof(TransformSync))]
internal struct SkinnedClothUpdate:ISystem {
    public void Update(Entity Entity,in Transform Transform,in SkinnedCloth Cloth,ref SkinnedClothRuntime Runtime,in Parent<SkeletalMeshRuntime>Owner,ClothAssets Assets,SoftBodies Bodies,EffectServer Effects,EngineHost Host,ref State State){
        if(Host.Roster is not { }Roster||Host.Renderer is not { }Renderer||string.IsNullOrEmpty(Cloth.Asset)||Owner.Value.Skeleton is not { }Skeleton||Owner.Value.Palette is not { }Pose
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){ return; }
        if(Runtime.Simulation is null||!string.Equals(Runtime.Built,Cloth.Asset,StringComparison.Ordinal)){
            if(Assets.Load(Cloth.Asset) is not { }Loaded){ return; }
            var Made=new GarmentSimulation(Loaded);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Made.Mesh,Host,ref State)){ return; }
            (Runtime.Simulation,Runtime.Garment,Runtime.Built,Runtime.Skeleton,Runtime.HasPrevious)=(Made,Loaded,Cloth.Asset,null,false);
        }
        var (Simulation,Garment)=(Runtime.Simulation,Runtime.Garment!);
        if(!ReferenceEquals(Runtime.Skeleton,Skeleton)||Runtime.Joints is null||Runtime.Palette is null){
            Runtime.Skeleton=Skeleton;
            Runtime.Joints=Array.ConvertAll(Garment.Joints,Skeleton.IndexOf);
            Runtime.Palette=new Matrix4x4[Garment.Joints.Length];
            Simulation.Reset();
            var Missing=Array.IndexOf(Runtime.Joints,-1);
            if(Missing>=0){ Assets.Report($"The cloth '{Cloth.Asset}' needs the joint '{Garment.Joints[Missing]}', which the body does not have."); }
        }
        for(var Index=0;Index<Runtime.Joints.Length;Index++){
            Runtime.Palette[Index]=Matrix4x4.Identity;
            if(Runtime.Joints[Index]>=0&&Pose[Runtime.Joints[Index]].M44!=0f){ Runtime.Palette[Index]=Pose[Runtime.Joints[Index]]; }
        }
        var Moved=Matrix4x4.Identity;
        if(Runtime.HasPrevious&&!Runtime.Previous.Equals(World)&&!AnimationMath.TryRelative(in Runtime.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>16f){ Moved=Matrix4x4.Identity; }
        Runtime.Previous=World;
        Runtime.HasPrevious=true;
        // 止めている布は、体から見た形を変えない。
        if(!Cloth.Simulated){ return; }
        List<SoftBodies.Body>Around=[];
        Bodies.In(in ToLocal,Around);
        var Air=Vector3.Zero;
        if(Cloth.Wind!=0f){ Air=Vector3.TransformNormal(WindField.At(Effects.Scene,new(World.M41,World.M42,World.M43)),ToLocal)*Cloth.Wind; }
        Simulation.Advance(Runtime.Palette,in Moved,Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),Vector3.TransformNormal(new Vector3(0f,GravityQuery.Visual.Y*Cloth.Gravity,0f),ToLocal),Air,
            [..Around.Select(static Body=>new GarmentBody(Body.Start,Body.End,Body.Radius,Body.Velocity))]);
        Roster.SetGeneratedVertices(Entity,Simulation.Vertices,Renderer,KeepsOrder:true);
    }
}
