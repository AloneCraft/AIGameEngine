using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 計算で作った形を描く Entity。<see cref="Transform"/> と一緒に付ける。色と質感は、同じ Entity の <see cref="SurfaceMaterial"/> か <see cref="PrimitiveMaterial"/> で決める。
/// 当たりは付かないので、要るときは <c>Collider</c> を別に置く。
/// </summary>
public struct ProceduralMesh:IRuntimeComponent {
    public ProceduralShape?Shape;
    /// <summary>間接光をさえぎるか。壁や床のような大きな物は true にする。</summary>
    public bool BlocksIndirectLight;
    internal ProceduralShape?Shown;
    internal int ShownVersion;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct ProceduralMeshBuild:ISystem {
    public void Update(Entity Entity,in Transform Transform,ref ProceduralMesh Mesh,EngineHost Host,ref State State){
        if(Mesh.Shape is not{ } Shape||Host.Roster is not{ } Roster||ReferenceEquals(Mesh.Shown,Shape)&&Mesh.ShownVersion==Shape.Version){ return; }
        if(Shape.ToStage(Mesh.BlocksIndirectLight) is not{ } Stage||!Roster.SetGeneratedMesh(Entity,in Transform,Stage,Host,ref State)){ return; }
        Mesh.Shown=Shape;
        Mesh.ShownVersion=Shape.Version;
    }
}
