using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 近づくと場面を読み込み、離れると片付ける場所。読み込んだ場面の根は、この Entity の場所に置く。
/// 名前は、始めに <see cref="SceneStreaming.Register{TScene}"/> で場面と結び付ける。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,40)]
public struct StreamedScene() {
    /// <summary>読み込む場面の名前。</summary>
    public string Scene="";
    /// <summary>見る物がこの距離（m）より近づくと読み込む。</summary>
    public float LoadDistance=40f;
    /// <summary>この距離（m）より離れると片付ける。<see cref="LoadDistance"/> より小さければ、同じ値として扱う。</summary>
    public float UnloadDistance=50f;
    /// <summary>空でなければ、同じ名前の <see cref="DataLayer"/> が入っている間だけ読み込む。</summary>
    public string Layer="";
}
/// <summary>場面の組み合わせを切り替える札。同じ名前の札が 1 つでも入っていれば、その層は入っている。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,41)]
public struct DataLayer() {
    public string Name="";
    public bool On=true;
}
/// <summary>この Entity の近くも読み込む。1 つも無ければ、カメラの場所から決める。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,42)]
public struct StreamingSource;
/// <summary><see cref="StreamedScene"/> の今の様子。</summary>
public struct StreamedSceneRuntime:IRuntimeComponent<StreamedScene> {
    public bool Loaded;
    /// <summary>見る物までの距離（m）。</summary>
    public float Distance;
    /// <summary>読み込みたいが、名前に合う場面が結び付いていない。</summary>
    public bool Missing;
    /// <summary>読み込んだ回数。</summary>
    public int Loads;
}
/// <summary><see cref="StreamedScene"/> が読み込んだ場面 1 つ。エンジンが作り、片付けると消す。保存に入るので、読み直した後も、どの場面がどの印の物かが分かる。</summary>
public struct StreamedSceneLoad {
    /// <summary><see cref="StreamedScene"/> を持つ Entity。</summary>
    public Entity Owner;
    public SceneInstance Instance;
}
/// <summary>場面の名前と、読み込んだ物の対応。System の引数に <c>SceneStreaming Streaming</c> と書く。</summary>
[EngineService]
public sealed class SceneStreaming {
    private delegate SceneInstance Place(ref CSharpGameEngine.Entities.World World,Logical.Vector3 Position);
    private readonly Dictionary<string,Place>Scenes=new(StringComparer.Ordinal);
    /// <summary>このフレームの <see cref="StreamedSceneLoad"/> を、印の Entity から引く表。正本は ECS にあり、毎フレーム作り直す。</summary>
    private readonly Dictionary<Entity,(SceneInstance Instance,Entity Record,bool Seen)>Loaded=[];
    internal readonly List<Logical.Vector3>Sources=[];
    internal readonly HashSet<string>Layers=new(StringComparer.Ordinal);
    /// <summary>1 フレームに読み込む場面の数。多いほど早くそろい、1 フレームの重さは増える。</summary>
    public int LoadsPerFrame { get;set; }=1;
    internal int Started;
    /// <summary>今、読み込まれている場面の数。</summary>
    public int LoadedCount=>this.Loaded.Count;
    /// <summary>場面 <typeparamref name="TScene"/> を <paramref name="Name"/> で読み込めるようにする。</summary>
    public void Register<TScene>(string Name)where TScene:ISpawnableScene=>this.Scenes[Name]=static(ref CSharpGameEngine.Entities.World World,Logical.Vector3 Position)=>TScene.InstantiateDeferredAt(ref World,Position);
    internal bool Knows(string Name)=>Name is not null&&this.Scenes.ContainsKey(Name);
    internal void Begin(){
        this.Loaded.Clear();
        this.Sources.Clear();
        this.Layers.Clear();
        this.Started=0;
    }
    /// <summary>読み込んである場面を表に入れる。同じ印の 2 つ目は片付ける。</summary>
    internal void Hold(Entity Record,in StreamedSceneLoad Load,ref State State){
        if(!this.Loaded.TryAdd(Load.Owner,(Load.Instance,Record,false))){ Release(Load.Instance,Record,ref State); }
    }
    internal bool IsLoaded(Entity Entity)=>this.Loaded.ContainsKey(Entity);
    internal void Touch(Entity Entity){
        if(this.Loaded.TryGetValue(Entity,out var Held)){ this.Loaded[Entity]=Held with { Seen=true }; }
    }
    internal void Load(Entity Entity,string Name,Logical.Vector3 Position,ref State State){
        this.Started++;
        var Instance=this.Scenes[Name](ref State.World,Position);
        this.Loaded[Entity]=(Instance,State.World.CreateDeferred(new StreamedSceneLoad { Owner=Entity,Instance=Instance }),true);
    }
    internal void Unload(Entity Entity,ref State State){
        if(this.Loaded.Remove(Entity,out var Held)){ Release(Held.Instance,Held.Record,ref State); }
    }
    /// <summary>印の Entity が無くなった場面を片付ける。</summary>
    internal void ReleaseUnseen(ref State State){
        foreach(var Entity in this.Loaded.Keys.ToArray()){
            if(!this.Loaded[Entity].Seen){ this.Unload(Entity,ref State); }
        }
    }
    private static void Release(SceneInstance Instance,Entity Record,ref State State){
        State.World.UnloadSceneDeferred(Instance,ref State);
        State.World.DestroyDeferred(Record,ref State);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(Present))]
internal struct SceneStreamingBegin:IWorldSystem {
    public void Update(SceneStreaming Streaming,ref State State)=>Streaming.Begin();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SceneStreamingBegin))]
internal struct SceneStreamingCollect:ISystem {
    public void Spawn(ref StreamedSceneLoad Load){}
    public void Update(Entity Entity,in StreamedSceneLoad Load,SceneStreaming Streaming,ref State State)=>Streaming.Hold(Entity,in Load,ref State);
    public void Update(in DataLayer Layer,SceneStreaming Streaming){
        if(Layer.On&&!string.IsNullOrEmpty(Layer.Name)){ Streaming.Layers.Add(Layer.Name); }
    }
    public void Update(Entity Entity,in Transform Transform,in StreamingSource Source,SceneStreaming Streaming,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success){ Streaming.Sources.Add(new(World.M41,World.M42,World.M43)); }
    }
}
/// <summary>読み込みと片付け。フレームの最後に行うので、同じフレームの System は途中の様子を見ない。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SceneStreamingCollect))]
internal struct StreamedSceneUpdate:ISystem {
    public void Update(Entity Entity,in Transform Transform,in StreamedScene Scene,ref StreamedSceneRuntime Runtime,SceneStreaming Streaming,EngineHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){ return; }
        Streaming.Touch(Entity);
        var Place=new Logical.Vector3(World.M41,World.M42,World.M43);
        var Nearest=float.PositiveInfinity;
        foreach(var Source in Streaming.Sources){
            if((Source-Place).TryToSingle(out System.Numerics.Vector3 Offset)){ Nearest=MathF.Min(Nearest,Offset.Length()); }
        }
        if(Streaming.Sources.Count==0&&Host.TryGetCameraPose(out var Pose,out _)&&(new Logical.Vector3(Pose.M41,Pose.M42,Pose.M43)-Place).TryToSingle(out System.Numerics.Vector3 FromCamera)){ Nearest=FromCamera.Length(); }
        Runtime.Distance=Nearest;
        var Allowed=string.IsNullOrEmpty(Scene.Layer)||Streaming.Layers.Contains(Scene.Layer);
        var Loaded=Streaming.IsLoaded(Entity);
        Runtime.Missing=false;
        if(Loaded&&(!Allowed||Nearest>MathF.Max(Scene.LoadDistance,Scene.UnloadDistance))){
            Streaming.Unload(Entity,ref State);
            Loaded=false;
        } else if(!Loaded&&Allowed&&Nearest<=Scene.LoadDistance){
            Runtime.Missing=!Streaming.Knows(Scene.Scene);
            if(!Runtime.Missing&&Streaming.Started<Math.Max(Streaming.LoadsPerFrame,1)){
                Streaming.Load(Entity,Scene.Scene,Place,ref State);
                Runtime.Loads++;
                Loaded=true;
            }
        }
        Runtime.Loaded=Loaded;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(StreamedSceneUpdate))]
internal struct SceneStreamingRelease:IWorldSystem {
    public void Update(SceneStreaming Streaming,ref State State)=>Streaming.ReleaseUnseen(ref State);
}
