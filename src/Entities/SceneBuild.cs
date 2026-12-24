using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Entities;
/// <summary>
/// 場面の Entity を、どう作るか。生成コードは node の並びを 1 度だけ書き、すぐ作る・後で作る・場所を指定する・区画に作る、の違いをこの値で受け取る。
/// </summary>
public readonly struct SceneBuild {
    private enum Placement:byte { Authored,Position,Pose }
    public SceneInstance Instance { get;private init;}
    /// <summary>System の中から安全な、構造変更キュー経由で作る。</summary>
    public bool Deferred { get;private init;}
    /// <summary>作る先の区画。<see cref="InCell"/> のときだけ使う。</summary>
    public WorldCellId Cell { get;private init;}
    public bool InCell { get;private init;}
    private string Definition { get;init;}
    private int Ordinal { get;init;}
    private Placement Moved { get;init;}
    private Logical.Vector3 Position { get;init;}
    private LogicalQuaternion Rotation { get;init;}
    public static SceneBuild Now(SceneInstance Instance,int Ordinal)=>new(){ Instance=Instance,Ordinal=Ordinal };
    public static SceneBuild Later(SceneInstance Instance,int Ordinal)=>new(){ Instance=Instance,Ordinal=Ordinal,Deferred=true };
    public static SceneBuild At(SceneInstance Instance,int Ordinal,Logical.Vector3 Position)=>
        new(){ Instance=Instance,Ordinal=Ordinal,Deferred=true,Moved=Placement.Position,Position=Position };
    public static SceneBuild At(SceneInstance Instance,int Ordinal,Logical.Vector3 Position,LogicalQuaternion Rotation)=>
        new(){ Instance=Instance,Ordinal=Ordinal,Deferred=true,Moved=Placement.Pose,Position=Position,Rotation=Rotation };
    public static SceneBuild ForCell(WorldCellId Cell,string Definition)=>new(){ Cell=Cell,InCell=true,Definition=Definition };
    /// <summary>根の node の置き場所。場所を指定して作るときだけ、場面に書いた値を置き換える。</summary>
    public Transform Root(Transform Authored)=>this.Moved switch {
        Placement.Position=>SceneSpawn.At(Authored,this.Position),
        Placement.Pose=>SceneSpawn.At(Authored,this.Position,this.Rotation),
        _=>Authored,
    };
    /// <summary>物理の安定 ID。区画の物は node の ID のまま（区画ごとに 1 度だけ作られる）、ほかは何個目の場面かを混ぜる（M0113）。</summary>
    public ulong StableId(ulong Node){
        if(this.InCell){ return Node; }
        return SceneStableIds.ForInstance(Node,this.Ordinal);
    }
    /// <summary>区画に作る node の、保存しても変わらない ID。</summary>
    public PersistentEntityId Persistent(string Path)=>new(CSharpGameEngine.Core.StableId.FromName(this.Cell.Value,this.Definition+"/"+Path));
    /// <summary>区画に作る前に、同じ ID の物がまだいないことを確かめる。</summary>
    public static void AssertAttachable(bool CanAttach){
        if(!CanAttach){ throw new InvalidOperationException("Persistent entity identity is already active."); }
    }
}
