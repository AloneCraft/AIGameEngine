using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary><see cref="BentMesh"/> で、曲線に沿わせる形の軸。</summary>
public enum BendAxis:byte { R,U,F }
/// <summary>
/// 1 つの形を、始めと終わりの点・進み方で決まる曲線に沿って曲げて描く（UE の Spline Mesh）。管、つる、しっぽ、道など。<see cref="StaticMesh"/> の代わりに付ける。
/// 値を変えると、次のフレームに形を作り直す。材質は <see cref="MeshMaterials"/> で替えられる。当たり判定は付かない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,12)]
public struct BentMesh() {
    /// <summary>形の素材。アプリケーションのベースディレクトリからの相対パス。</summary>
    public string AssetPath=string.Empty;
    /// <summary>曲線に沿わせる軸。形のこの向きの端から端までが、曲線の始めから終わりまでになる。</summary>
    public BendAxis Axis=BendAxis.R;
    public Logical.Vector3 Start=Logical.Vector3.Zero;
    /// <summary>始めの点での進み方（曲線全体を 1 とした速さ）。</summary>
    public Logical.Vector3 StartTangent=new(1,0,0);
    public Logical.Vector3 End=new(1,0,0);
    public Logical.Vector3 EndTangent=new(1,0,0);
    /// <summary>断面の上の向き。曲線の進む向きと平行にしない。</summary>
    public Logical.Vector3 Up=new(0,1,0);
    /// <summary>断面の、横と縦の大きさ。</summary>
    public float StartWidth=1f;
    public float StartHeight=1f;
    public float EndWidth=1f;
    public float EndHeight=1f;
    /// <summary>進む向きのまわりの、断面の回り方。</summary>
    [Angle(AngleUnit.Radians)]public float StartRoll=0f;
    [Angle(AngleUnit.Radians)]public float EndRoll=0f;
}
/// <summary>どの値から <see cref="BentMesh"/> の形を作ったか。</summary>
public struct BentMeshRuntime:IRuntimeComponent<BentMesh> {
    public bool Ready;
    public BentMesh Built;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct BentMeshBuild:ISystem {
    public void Update(Entity Entity,in Transform Transform,in BentMesh Mesh,ref BentMeshRuntime Runtime,EngineHost Host,ref State State){
        if(Runtime.Ready&&Runtime.Built.Equals(Mesh)||Host.Roster is not { } Roster||!Roster.SetBentMesh(Entity,in Transform,in Mesh,Host,ref State)){ return; }
        Runtime.Ready=true;
        Runtime.Built=Mesh;
    }
}
/// <summary>形の頂点を曲線に沿わせる計算。</summary>
internal readonly struct MeshBender {
    private readonly Vector3 Start,StartTangent,End,EndTangent,Up;
    private readonly BentMesh Mesh;
    private readonly float Low;
    private readonly float Length;
    private MeshBender(in BentMesh Mesh,Vector3 Start,Vector3 StartTangent,Vector3 End,Vector3 EndTangent,Vector3 Up,float Low,float Length){
        (this.Mesh,this.Start,this.StartTangent,this.End,this.EndTangent,this.Up)=(Mesh,Start,StartTangent,End,EndTangent,Up);
        (this.Low,this.Length)=(Low,Length);
    }
    /// <param name="Low">曲線に沿わせる軸での、形の始まり。</param>
    /// <param name="High">形の終わり。</param>
    internal static bool TryCreate(in BentMesh Mesh,float Low,float High,out MeshBender Bender){
        Bender=default;
        if(!(High-Low>1e-6f)||!Mesh.Start.TryToSingle(out Vector3 Start)||!Mesh.StartTangent.TryToSingle(out Vector3 StartTangent)||!Mesh.End.TryToSingle(out Vector3 End)
            ||!Mesh.EndTangent.TryToSingle(out Vector3 EndTangent)||!Mesh.Up.TryToSingle(out Vector3 Up)){ return false; }
        Bender=new(in Mesh,Start,StartTangent,End,EndTangent,Up,Low,High-Low);
        return true;
    }
    internal static float Along(BendAxis Axis,Vector3 Point)=>Axis switch { BendAxis.R=>Point.X,BendAxis.U=>Point.Y,_=>Point.Z };
    /// <summary>曲線の上の、場所と断面の向き。</summary>
    private (Vector3 Place,Vector3 Forward,Vector3 Side,Vector3 Top) Frame(float At){
        var (Square,Cube)=(At*At,At*At*At);
        var Place=this.Start*(2f*Cube-3f*Square+1f)+this.StartTangent*(Cube-2f*Square+At)+this.EndTangent*(Cube-Square)+this.End*(3f*Square-2f*Cube);
        var Forward=Unit(this.Start*(6f*Square-6f*At)+this.StartTangent*(3f*Square-4f*At+1f)+this.EndTangent*(3f*Square-2f*At)+this.End*(6f*At-6f*Square),Unit(this.End-this.Start,Vector3.UnitX));
        var Side=Vector3.Cross(this.Up,Forward);
        if(Side.LengthSquared()<1e-10f){
            var Other=Vector3.UnitX;
            if(MathF.Abs(Forward.X)>0.9f){ Other=Vector3.UnitZ; }
            Side=Vector3.Cross(Other,Forward);
        }
        Side=Vector3.Normalize(Side);
        var Top=Vector3.Cross(Forward,Side);
        var (Sine,Cosine)=MathF.SinCos(float.Lerp(this.Mesh.StartRoll,this.Mesh.EndRoll,At));
        return (Place,Forward,Side*Cosine-Top*Sine,Top*Cosine+Side*Sine);
    }
    private static Vector3 Unit(Vector3 Value,Vector3 Fallback){
        if(Value.LengthSquared()<1e-12f){ return Fallback; }
        return Vector3.Normalize(Value);
    }
    /// <summary>軸に沿う量、断面の横、断面の縦に分ける。まっすぐな曲線（軸と同じ向き、上は U）では、形が元のままになる。</summary>
    private static (float Along,float Side,float Top) Split(BendAxis Axis,Vector3 Value)=>Axis switch {
        BendAxis.R=>(Value.X,-Value.Z,Value.Y),
        BendAxis.U=>(Value.Y,Value.X,-Value.Z),
        _=>(Value.Z,Value.X,Value.Y),
    };
    internal (Vector3 Position,Vector3 Normal,Vector3 Tangent) Bend(Vector3 Position,Vector3 Normal,Vector3 Tangent){
        var Axis=this.Mesh.Axis;
        var From=Split(Axis,Position);
        var At=(From.Along-this.Low)/this.Length;
        var Frame=this.Frame(At);
        var Width=float.Lerp(this.Mesh.StartWidth,this.Mesh.EndWidth,At);
        var Height=float.Lerp(this.Mesh.StartHeight,this.Mesh.EndHeight,At);
        Vector3 Turn(Vector3 Value){
            var Parts=Split(Axis,Value);
            return Frame.Forward*Parts.Along+Frame.Side*Parts.Side+Frame.Top*Parts.Top;
        }
        return (Frame.Place+Frame.Side*(From.Side*Width)+Frame.Top*(From.Top*Height),Unit(Turn(Normal),Frame.Top),Unit(Turn(Tangent),Frame.Forward));
    }
    internal StageMeshCreateInfo Build(in StageMeshCreateInfo Source,Matrix4x4 Local){
        var Count=Source.Positions.Count;
        var (Positions,Normals,Tangents)=(new Vector3[Count],new Vector3[Count],new Vector4[Count]);
        for(var Index=0;Index<Count;Index++){
            var Old=Source.Tangents[Index];
            var New=this.Bend(Vector3.Transform(Source.Positions[Index],Local),Vector3.TransformNormal(Source.Normals[Index],Local),Vector3.TransformNormal(new(Old.X,Old.Y,Old.Z),Local));
            (Positions[Index],Normals[Index],Tangents[Index])=(New.Position,New.Normal,new(New.Tangent,Old.W));
        }
        return new(){ Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Source.Uvs,Indices=Source.Indices,Extras=Source.Extras };
    }
}
internal sealed partial class RenderRoster {
    /// <summary>曲げた形の番号。元の形の部分の数だけ並ぶ。</summary>
    private readonly Dictionary<Entity,(string Asset,int[]Meshes)>BentOwners=[];
    internal bool SetBentMesh(Entity Source,in Transform Transform,in BentMesh Mesh,EngineHost Host,ref State State){
        if(Host.Renderer is not { } Renderer||string.IsNullOrEmpty(Mesh.AssetPath)){ return false; }
        // 形の素材を替えたときは、部分の数が変わるので割り当て直す。
        if(this.BentOwners.TryGetValue(Source,out var Owned)&&Owned.Asset!=Mesh.AssetPath){
            this.Fail(Mesh.AssetPath,$"The BentMesh on {Source} cannot change its asset after it was drawn.");
            return true;
        }
        if(Owned.Meshes is null&&this.Bound.Contains(Source)||!this.TryGetStaticAsset(ContentRoot.Resolve(Mesh.AssetPath),Renderer,Host,out var Asset)){ return false; }
        var (Low,High)=(float.MaxValue,float.MinValue);
        foreach(var Part in Asset.Objects){
            foreach(var Position in Renderer.MeshSource(Part.MeshIndex).Positions){
                var At=MeshBender.Along(Mesh.Axis,Vector3.Transform(Position,Part.LocalTransform));
                (Low,High)=(MathF.Min(Low,At),MathF.Max(High,At));
            }
        }
        if(!MeshBender.TryCreate(in Mesh,Low,High,out var Bender)){ return true; }
        var Built=Asset.Objects.Select(Part=>Bender.Build(Renderer.MeshSource(Part.MeshIndex),Part.LocalTransform)).ToArray();
        if(Owned.Meshes is { } Meshes){
            for(var Index=0;Index<Built.Length;Index++){ Renderer.ReplaceMesh(Meshes[Index],Built[Index]); }
            return true;
        }
        Meshes=new int[Built.Length];
        for(var Index=0;Index<Built.Length;Index++){
            if(this.FreeGenerated.TryPop(out Meshes[Index])){ Renderer.ReplaceMesh(Meshes[Index],Built[Index]); } else { Meshes[Index]=Renderer.AddMesh(Built[Index]); }
        }
        this.BindObjects(Source,in Transform,[.. Asset.Objects.Select((Part,Index)=>Part with { MeshIndex=Meshes[Index],LocalTransform=Matrix4x4.Identity })],Renderer,Host,ref State);
        if(!this.Bound.Contains(Source)){
            foreach(var Index in Meshes){ this.FreeGenerated.Push(Index); }
            return false;
        }
        this.BentOwners.Add(Source,(Mesh.AssetPath,Meshes));
        return true;
    }
    private void ReleaseBentMesh(Entity Source){
        if(!this.BentOwners.Remove(Source,out var Owned)){ return; }
        foreach(var Index in Owned.Meshes){ this.FreeGenerated.Push(Index); }
    }
}
