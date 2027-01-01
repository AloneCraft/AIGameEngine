using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Effects;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Server;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 体に付いた布（服、マント、体の骨で動く旗）。<see cref="SkeletalMesh"/> を持つ Entity の子に、ずれの無い場所で置く。
/// 留めた点は体の動きに付いて動き、残りは重力と <see cref="WindSource"/> の風で揺れて、素材の決めた体の形と <see cref="SoftCollider"/> に当たる。
/// 色と質感は <see cref="MeshMaterials"/>・<see cref="PrimitiveMaterial"/>・<see cref="SurfaceMaterial"/> で決める。見た目だけで、ゲームの状態には影響しない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,14)]
public struct SkinnedCloth(){
    /// <summary>布の素材（.cgecloth）の道。</summary>
    public string Asset="";
    /// <summary>揺らすか。false の間は、今の形のまま体と一緒に動く。</summary>
    public bool Simulated=true;
    /// <summary>重力と風の倍率。</summary>
    public float Gravity=1f;
    public float Wind=1f;
    /// <summary>同じ体の布を重ねる順。大きい番号の布は、小さい番号の布の表（素材の点の法線の向き）の外側を通る。同じ番号の布どうしは当たらない。</summary>
    public int Layer=0;
}
public struct SkinnedClothRuntime:IRuntimeComponent<SkinnedCloth>{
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
/// <summary>このフレームに進める布。同じ体の布を、内側から順に進める。</summary>
[EngineService]
public sealed class WornCloths{
    /// <param name="Body">布を着ている体。</param>
    /// <param name="Moves">false なら、今の形のまま、外側の布を押しのけるだけ。</param>
    internal readonly record struct Cloth(Entity Entity,Entity Body,int Layer,bool Moves,GarmentSimulation Simulation,Matrix4x4[]Palette,Matrix4x4 Moved,Vector3 Pull,Vector3 Wind,GarmentBody[]Around);
    private static readonly Comparison<Cloth>InsideFirst=static(A,B)=>{
        var Order=A.Layer.CompareTo(B.Layer);
        if(Order!=0){return Order;}
        return A.Entity.Index.CompareTo(B.Entity.Index);
    };
    private readonly List<Cloth>Cloths=[];
    private readonly List<GarmentSimulation>Inside=[];
    internal void Add(in Cloth Cloth)=>this.Cloths.Add(Cloth);
    /// <summary>集めた布を内側から順に進め、見せる形を渡す。控えは、フレームをまたいで残さない。</summary>
    internal void Run(float Seconds,RenderRoster Roster,RenderServer Renderer){
        this.Cloths.Sort(InsideFirst);
        for(var Index=0;Index<this.Cloths.Count;Index++){
            var Now=this.Cloths[Index];
            if(!Now.Moves){
                Now.Simulation.Rest();
                continue;
            }
            this.Inside.Clear();
            for(var Other=0;Other<Index&&this.Cloths[Other].Layer<Now.Layer;Other++){
                if(this.Cloths[Other].Body==Now.Body){this.Inside.Add(this.Cloths[Other].Simulation);}
            }
            Now.Simulation.Advance(Now.Palette,Now.Moved,Seconds,Now.Pull,Now.Wind,Now.Around,CollectionsMarshal.AsSpan(this.Inside));
            Roster.SetGeneratedVertices(Now.Entity,Now.Simulation.Vertices,Renderer,KeepsOrder:true);
        }
        this.Cloths.Clear();
        this.Inside.Clear();
    }
}
/// <summary>布の素材の控え。</summary>
[EngineService]
public sealed class ClothAssets{
    private readonly Dictionary<string,ClothGarment?>Loaded=new(StringComparer.Ordinal);
    private readonly List<string>DiagnosticList=[];
    /// <summary>素材を読めなかった理由。1 つの素材につき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    internal void Report(string Message){
        if(!this.DiagnosticList.Contains(Message)){this.DiagnosticList.Add(Message);}
    }
    internal ClothGarment?Load(string Name){
        if(this.Loaded.TryGetValue(Name,out var Known)){return Known;}
        ClothGarment?Garment=null;
        try{
            if(ScreenUi.ReadBesideTheGame(Name) is {}Bytes){Garment=ClothGarment.Parse(Bytes);}else{this.Report($"The cloth '{Name}' was not found.");}
        }catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            this.Report($"The cloth '{Name}' could not be read: {Error.Message}");
        }
        this.Loaded.Add(Name,Garment);
        return Garment;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SoftBodiesCollect))]
[RunsBefore(typeof(TransformSync))]
public struct SkinnedClothUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in SkinnedCloth Cloth,ref SkinnedClothRuntime Runtime,in Parent<SkeletalMeshRuntime>Owner,ClothAssets Assets,WornCloths Worn,SoftBodies Bodies,EffectServer Effects,EngineHost Host,ref State State){
        if(Host.Roster is not {}Roster||Host.Renderer is not {}Renderer||string.IsNullOrEmpty(Cloth.Asset)||Owner.Value.Skeleton is not {}Skeleton||Owner.Value.Palette is not {}Pose
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){return;}
        if(Runtime.Simulation is null||!string.Equals(Runtime.Built,Cloth.Asset,StringComparison.Ordinal)){
            if(Assets.Load(Cloth.Asset) is not {}Loaded){return;}
            var Made=new GarmentSimulation(Loaded);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Made.Mesh,Host,ref State)){return;}
            (Runtime.Simulation,Runtime.Garment,Runtime.Built,Runtime.Skeleton,Runtime.HasPrevious)=(Made,Loaded,Cloth.Asset,null,false);
        }
        var (Simulation,Garment)=(Runtime.Simulation,Runtime.Garment!);
        if(!ReferenceEquals(Runtime.Skeleton,Skeleton)||Runtime.Joints is null||Runtime.Palette is null){
            Runtime.Skeleton=Skeleton;
            Runtime.Joints=Array.ConvertAll(Garment.Joints,Skeleton.IndexOf);
            Runtime.Palette=new Matrix4x4[Garment.Joints.Length];
            Simulation.Reset();
            var Missing=Array.IndexOf(Runtime.Joints,-1);
            if(Missing>=0){Assets.Report($"The cloth '{Cloth.Asset}' needs the joint '{Garment.Joints[Missing]}', which the body does not have.");}
        }
        for(var Index=0;Index<Runtime.Joints.Length;Index++){
            Runtime.Palette[Index]=Matrix4x4.Identity;
            if(Runtime.Joints[Index]>=0&&Pose[Runtime.Joints[Index]].M44!=0f){Runtime.Palette[Index]=Pose[Runtime.Joints[Index]];}
        }
        var Moved=Matrix4x4.Identity;
        if(Runtime.HasPrevious&&!Runtime.Previous.Equals(World)&&!AnimationMath.TryRelative(in Runtime.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>16f){Moved=Matrix4x4.Identity;}
        Runtime.Previous=World;
        Runtime.HasPrevious=true;
        // 止めている布は、体から見た形を変えない。
        if(!Cloth.Simulated){
            Worn.Add(new(Entity,Owner.Entity,Cloth.Layer,false,Simulation,Runtime.Palette,Moved,Vector3.Zero,Vector3.Zero,[]));
            return;
        }
        List<SoftBodies.Body>Around=[];
        Bodies.In(in ToLocal,Around);
        var Air=Vector3.Zero;
        if(Cloth.Wind!=0f){Air=Vector3.TransformNormal(WindField.At(Effects.Scene,new(World.M41,World.M42,World.M43)),ToLocal)*Cloth.Wind;}
        Worn.Add(new(Entity,Owner.Entity,Cloth.Layer,true,Simulation,Runtime.Palette,Moved,Vector3.TransformNormal(new Vector3(0f,GravityQuery.Visual.Y*Cloth.Gravity,0f),ToLocal),Air,
            [..Around.Select(static Body=>new GarmentBody(Body.Start,Body.End,Body.Radius,Body.Velocity))]));
    }
}
/// <summary><see cref="SkinnedClothUpdate"/> が集めた布を、内側から順に進めて描画へ渡す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkinnedClothUpdate))]
[RunsBefore(typeof(TransformSync))]
public struct WornClothsRun:IWorldSystem{
    public void Update(WornCloths Worn,EngineHost Host,ref State State){
        if(Host.Roster is not {}Roster||Host.Renderer is not {}Renderer){return;}
        Worn.Run(Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),Roster,Renderer);
    }
}
