using System.ComponentModel;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

[EditorBrowsable(EditorBrowsableState.Never)]
public enum EntityCommandKind:byte {
    Create,
    Move,
    Destroy,
    SceneBegin,
    SceneAttach,
    SceneEnd,
    SceneUnload,
    CellUnload,
}

[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct EntityCommand(EntityCommandKind Kind,int MoveIndex,Entity Entity,SceneInstance Scene,WorldCellId Cell);

/// <summary>World内の構造変更コマンドを一元的に順序付けるストリーム。</summary>
public sealed class EntityCommandBuffer {
    private readonly ChunkBuffer<EntityCommand>Items=new();
    private int PendingDestroyCount;
    private int PendingSceneUnloadCount;
    private int PendingCellUnloadCount;
    private int SystemExecutionDepth;
    [EditorBrowsable(EditorBrowsableState.Never)]
    public int Count=>this.Items.Count;
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool IsSystemExecuting=>this.SystemExecutionDepth>0;
    internal int Destroys=>this.PendingDestroyCount;
    internal int SceneUnloads=>this.PendingSceneUnloadCount;
    internal int CellUnloads=>this.PendingCellUnloadCount;
    public void Destroy(Entity Entity){
        this.Items.Add(new(EntityCommandKind.Destroy,-1,Entity,default,default));
        this.PendingDestroyCount=checked(this.PendingDestroyCount+1);
    }
    public void UnloadScene(SceneInstance Scene){
        this.Items.Add(new(EntityCommandKind.SceneUnload,-1,default,Scene,default));
        this.PendingSceneUnloadCount=checked(this.PendingSceneUnloadCount+1);
    }
    public void UnloadCell(WorldCellId Cell){
        if(!Cell.IsValid){ throw new ArgumentException("A valid world-cell ID is required.",nameof(Cell)); }
        this.Items.Add(new(EntityCommandKind.CellUnload,-1,default,default,Cell));
        this.PendingCellUnloadCount=checked(this.PendingCellUnloadCount+1);
    }
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void Create(int MoveIndex)=>this.Items.Add(new(EntityCommandKind.Create,MoveIndex,default,default,default));
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void Move(int MoveIndex)=>this.Items.Add(new(EntityCommandKind.Move,MoveIndex,default,default,default));
    internal void BeginScene(SceneInstance Scene)=>this.Items.Add(new(EntityCommandKind.SceneBegin,-1,default,Scene,default));
    internal void AttachScene(SceneInstance Scene,Entity Entity)=>this.Items.Add(new(EntityCommandKind.SceneAttach,-1,Entity,Scene,default));
    internal void EndScene(SceneInstance Scene,Entity Root)=>this.Items.Add(new(EntityCommandKind.SceneEnd,-1,Root,Scene,default));
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ref EntityCommand GetRefUnchecked(int Index)=>ref this.Items.GetRefUnchecked(Index);
    internal void BeginSystemExecution()=>this.SystemExecutionDepth=checked(this.SystemExecutionDepth+1);
    internal void EndSystemExecution(){
        if(this.SystemExecutionDepth<=0){ throw new InvalidOperationException("System execution is not active."); }
        this.SystemExecutionDepth--;
    }
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void CompletePlayback(){
        this.Items.Clear();
        this.PendingDestroyCount=0;
        this.PendingSceneUnloadCount=0;
        this.PendingCellUnloadCount=0;
    }
}
