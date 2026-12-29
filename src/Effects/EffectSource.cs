using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// 段が <c>in</c> で受ける、場面から集めた値。<see cref="Wind"/> や <see cref="SceneSurface"/> と同じ形で、ゲームやプラグインも足せる。
/// 値は <see cref="EffectTable"/> 1 つだけを持つ struct で書き、その中身を CPU の <see cref="Gather"/> が刻みごとに集める。
/// </summary>
public interface IEffectSource {
    /// <summary>置いた物の近くの値を集める。場所は、どれも固定点からの差（m）で書く。</summary>
    /// <param name="Last">同じ固定点で前に集めた物。変わっていなければ、そのまま返す。初めは空。</param>
    /// <returns>段が読む語。空なら「ない」。</returns>
    static abstract uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last);
}

/// <summary>集める範囲。</summary>
/// <param name="Entity">効果を付けた物。</param>
/// <param name="Reach">置いた物から集める広さ（m）。効果の <c>public float Reach</c>。</param>
public readonly record struct EffectNear(Entity Entity,EffectFrame Frame,float Reach);

/// <summary>粒がぶつかる形 1 つ。場所は固定点からの差。</summary>
/// <param name="Kind"><see cref="SceneShapes"/> の種類。</param>
/// <param name="A">中心、または 1 番目の角。</param>
/// <param name="B">大きさ、または 2 番目の角。</param>
/// <param name="C">3 番目の角。</param>
public readonly record struct EffectPiece(uint Kind,Vector3 A,Vector3 B,Vector3 C,Quaternion Turn,Vector3 Velocity) {
    /// <param name="Half">中心から面までの長さ。</param>
    public static EffectPiece Box(Vector3 Center,Vector3 Half,Quaternion Turn,Vector3 Velocity)=>new(SceneShapes.Box,Center,Half,default,Turn,Velocity);
    /// <param name="HalfHeight">上下（Y）の、まっすぐな部分の半分の長さ。0 なら球になる。</param>
    public static EffectPiece Capsule(Vector3 Center,float Radius,float HalfHeight,Quaternion Turn,Vector3 Velocity)=>new(SceneShapes.Capsule,Center,new(Radius,HalfHeight,Radius),default,Turn,Velocity);
    /// <summary>表は、角が右回りに見える側。</summary>
    public static EffectPiece Triangle(Vector3 First,Vector3 Second,Vector3 Third)=>new(SceneShapes.Triangle,First,Second,Third,Quaternion.Identity,default);

    internal (Vector3 Low,Vector3 High)Bounds(){
        if(this.Kind==SceneShapes.Triangle){ return (Vector3.Min(this.A,Vector3.Min(this.B,this.C)),Vector3.Max(this.A,Vector3.Max(this.B,this.C))); }
        var Half=this.B;
        if(this.Kind==SceneShapes.Capsule){ Half.Y+=Half.X; }
        var Reach=Vector3.Abs(Vector3.Transform(new Vector3(Half.X,0f,0f),this.Turn))+Vector3.Abs(Vector3.Transform(new Vector3(0f,Half.Y,0f),this.Turn))+Vector3.Abs(Vector3.Transform(new Vector3(0f,0f,Half.Z),this.Turn));
        return (this.A-Reach,this.A+Reach);
    }
    internal float DistanceTo(Vector3 Point){
        var (Low,High)=this.Bounds();
        return Vector3.DistanceSquared(Point,Vector3.Clamp(Point,Low,High));
    }
    internal void Write(Span<uint>Words){
        var Writer=new EffectWriter(Words);
        Writer.Write(this.Kind);
        Writer.Write(this.A);
        if(this.Kind==SceneShapes.Triangle){
            Writer.Write(this.B);
            Writer.Write(this.C);
        }else{
            var Turn=this.Turn;
            Writer.Copy(in Turn);
            Writer.Write(this.B);
            Writer.Write(this.Velocity);
        }
    }
}

/// <summary>物に付いている形の三角形と、その置き方。</summary>
/// <param name="Positions">形から見た角。同じ形なら、いつも同じ配列を渡す。</param>
/// <param name="Place">形の中心の、固定点からの差。</param>
/// <param name="Right">形から見た +X の、世界での向きと大きさ。</param>
public readonly record struct EffectTriangles(Vector3[]Positions,int[]Indices,Vector3 Place,Vector3 Right,Vector3 Up,Vector3 Forward);

/// <summary>効果が場面の形を調べる入口。エンジンの物理と地形につなぐ側が実装する。</summary>
public interface IEffectSurroundings {
    /// <summary>地形が変わるたびに変わる番号。地形がなければ 0。</summary>
    int GroundVersion { get; }
    /// <summary>箱の中にかかる、ぶつかる形を、いつも同じ順で集める。</summary>
    /// <param name="Self">効果を付けた物。その形は入れない。</param>
    /// <param name="Anchor">場所を測る固定点。</param>
    void Collect(Entity Self,Logical.Vector3 Anchor,Logical.Vector3 From,Logical.Vector3 To,List<EffectPiece>Pieces);
    /// <summary>真上か真下の地面の高さ。</summary>
    bool TryGround(Logical.Vector3 Place,out LogicalScalar Height);
    /// <summary>物に付いている形。なければ、親をたどって探す。</summary>
    bool TryMesh(Entity Entity,Logical.Vector3 Anchor,out EffectTriangles Mesh);
    /// <summary>粒に置くモデルの三角形。</summary>
    bool TryShape(string AssetPath,out Vector3[]Positions,out int[]Indices);
}

/// <summary>この刻みの場面。効果は、ここから読むだけで、何も書かない。</summary>
public sealed class EffectScene {
    /// <summary>これより長く動かすと、風の乱れが初めに戻る（秒）。長いと、float の刻みが粗くなる。</summary>
    private const ulong LongestTime=4096;
    /// <summary>遊びの時刻（秒）。</summary>
    public float Time { get; private set; }
    /// <summary>形を持たない場面では null。</summary>
    internal IEffectSurroundings?Surroundings { get; private set; }
    internal List<EffectWind>Winds { get; }=[];
    internal List<EffectWater>Waters { get; }=[];
    /// <summary>種類ごとの <see cref="Kept{T}"/>。</summary>
    private readonly Dictionary<Type,object>Others=[];
    private sealed class Kept<T>:List<T> {
        internal ulong Turn;
    }
    private ulong Turn;

    /// <summary>この刻みの周囲の問い合わせ先を設定する。</summary>
    public void SetSurroundings(IEffectSurroundings?Surroundings)=>this.Surroundings=Surroundings;
    /// <summary>前の刻みで集めた物を捨てて、新しい刻みを始める。</summary>
    public void Begin(IEffectSurroundings?Surroundings,ulong Tick,int TickRate){
        this.Surroundings=Surroundings;
        this.Begin(Tick,TickRate);
    }
    /// <summary>前の刻みで集めた物を捨てて、新しい刻みを始める。</summary>
    public void Begin(ulong Tick,int TickRate){
        var Rate=(ulong)Math.Max(TickRate,1);
        this.Time=Tick/Rate%LongestTime+Tick%Rate/(float)Rate;
        this.Winds.Clear();
        this.Waters.Clear();
        this.Turn++;
    }
    /// <summary>この刻みだけ吹く風を足す。</summary>
    public void Add(in EffectWind Wind)=>this.Winds.Add(Wind);
    /// <summary>この刻みの水の広がりを足す。</summary>
    public void Add(EffectWater Water)=>this.Waters.Add(Water);
    /// <summary>この刻みだけの値を足す。ゲームやプラグインの <see cref="IEffectSource"/> が、<see cref="All"/> で読む。</summary>
    public void Put<T>(in T Item) where T:struct {
        if(!this.Others.TryGetValue(typeof(T),out var Found)){
            Found=new Kept<T>();
            this.Others.Add(typeof(T),Found);
        }
        var Items=(Kept<T>)Found;
        if(Items.Turn!=this.Turn){
            Items.Turn=this.Turn;
            Items.Clear();
        }
        Items.Add(Item);
    }
    /// <summary>この刻みに <see cref="Put"/> で足された値。足した順に並ぶ。</summary>
    public ReadOnlySpan<T>All<T>() where T:struct {
        if(this.Others.TryGetValue(typeof(T),out var Found)&&Found is Kept<T>Items&&Items.Turn==this.Turn){ return CollectionsMarshal.AsSpan(Items); }
        return [];
    }
}

/// <summary>固定ティックごとに、場面を読む準備をする。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
public struct EffectSceneBegin:IWorldSystem {
    public void Update(EffectServer Effects,in State State)=>Effects.Scene.Begin(State.FixedTick,State.FixedTickRate);
}

/// <summary>
/// 集め終わった印。場面を読む準備をする <see cref="EffectSceneBegin"/> の後、これの前に、風や水を集める System を動かす。
/// 効果の値を集める System は、この後に動く。
/// </summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
public struct EffectSceneReady:IWorldSystem {
    public void Update(EffectServer Effects){ }
}
