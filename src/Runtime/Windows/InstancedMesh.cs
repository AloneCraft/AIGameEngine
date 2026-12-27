using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 同じメッシュを大勢まとめて描く Entity。<see cref="Transform"/> と一緒に付けると、<see cref="InstancedMeshes.Add"/> で作ったメッシュを描く。
/// 1 つずつの位置は、この Entity から見た値にする。Entity を破棄すると描かれなくなる。
/// </summary>
public struct InstancedMesh:IRuntimeComponent {
    /// <summary><see cref="InstancedMeshes.Add"/> が返した番号。</summary>
    public int Handle;
}
/// <summary>
/// 同じメッシュを大勢まとめて描く入口。System の引数の <c>EngineHost Host</c> から <c>Host.InstancedMeshes</c> で使う。
/// レベルを読み込んだ後（<see cref="IsReady"/>）に <see cref="Add"/> でメッシュを作り、<see cref="InstancedMesh"/> を付けた Entity を作り、
/// 置き方が変わったときだけ <see cref="Set"/> を呼ぶ。人の群れ、草、同じ形の建物などに使う。
/// </summary>
public sealed class InstancedMeshes {
    private readonly EngineHost Host;
    private readonly List<(int Mesh,int Material)>Entries=[];
    internal InstancedMeshes(EngineHost Host){
        this.Host=Host;
    }
    /// <summary>レベルの描画の準備ができ、メッシュを足せるか。</summary>
    public bool IsReady=>this.Host.Renderer is not null&&this.Host.Roster is not null;
    /// <summary>メッシュと材質を足し、番号を返す。<paramref name="Mesh"/> には <see cref="StageMeshCreateInfo.Instancing"/> が要る。最初は 0 個。</summary>
    public int Add(StageMeshCreateInfo Mesh,StageMaterialCreateInfo Material){
        if(this.Host.Renderer is not{ }Renderer||this.Host.Roster is not{ }Roster){
            throw new InvalidOperationException("The level has no renderer yet.");
        }
        if(Mesh.Instancing is null){
            throw new ArgumentException("The mesh has no instancing settings.",nameof(Mesh));
        }
        this.Entries.Add(Roster.AddInstancedMesh(Mesh,Material,Renderer,this.Host));
        return this.Entries.Count-1;
    }
    /// <summary>次のフレームから描く数と置き方。次に呼ぶまで同じ置き方で描く。</summary>
    /// <param name="Pieces">1 つずつの値。<see cref="StageInstancingCreateInfo.HasPieces"/> のメッシュだけに、置く数と同じだけ渡す。</param>
    public void Set(int Handle,ReadOnlySpan<StageMeshInstance>Instances,ReadOnlySpan<StageMeshPiece>Pieces=default)=>
        (this.Host.Renderer??throw new InvalidOperationException("The level has no renderer yet.")).SetMeshInstances(this.Entries[Handle].Mesh,Instances,Pieces);
    internal (int Mesh,int Material)?Find(int Handle){
        if(Handle<0||Handle>=this.Entries.Count){ return null; }
        return this.Entries[Handle];
    }
}
/// <summary><see cref="InstancedMesh"/> があり、まだ描画されていない Entity に、レンダラーのオブジェクトを割り当てる。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct InstancedMeshBind:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref InstancedMesh Mesh,EngineHost Host,ref State State){
        if(Host.InstancedMeshes.Find(Mesh.Handle) is{ }Entry){
            Host.Roster?.BindInstancedMesh(Entity,in Transform,Entry.Mesh,Entry.Material,Host,ref State);
        }
    }
}
