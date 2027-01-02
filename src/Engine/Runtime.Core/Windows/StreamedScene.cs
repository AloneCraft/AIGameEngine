using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 近づくと場面を読み込み、離れると片付ける場所。読み込んだ場面の根は、この Entity の場所に置く。
/// 名前は、始めに <see cref="SceneStreaming.Register{TScene}"/> で場面と結び付ける。
/// </summary>
/// <name ja="読み込み区域" en="Streamed scene" es="Escena en streaming" zh="流送场景" ko="스트리밍 씬"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,40)]
public struct StreamedScene(){
    /// <summary>読み込む場面の名前。</summary>
    /// <summary xml:lang="en">Name of the scene to load.</summary>
    /// <summary xml:lang="es">Nombre de la escena que se carga.</summary>
    /// <summary xml:lang="zh">要加载的场景名称。</summary>
    /// <summary xml:lang="ko">불러올 씬 이름.</summary>
    /// <name ja="場面の名前" en="Scene" es="Escena" zh="场景" ko="씬"/>
    public string Scene="";
    /// <summary>見る物がこの距離（m）より近づくと読み込む。</summary>
    /// <summary xml:lang="en">Loads when the viewer comes closer than this distance (m).</summary>
    /// <summary xml:lang="es">Se carga cuando el observador se acerca a menos de esta distancia (m).</summary>
    /// <summary xml:lang="zh">观察者靠近到此距离（m）以内时加载。</summary>
    /// <summary xml:lang="ko">보는 대상이 이 거리(m)보다 가까워지면 불러옵니다.</summary>
    /// <name ja="読み込む距離" en="Load distance" es="Distancia de carga" zh="加载距离" ko="로드 거리"/>
    public float LoadDistance=40f;
    /// <summary>この距離（m）より離れると片付ける。<see cref="LoadDistance"/> より小さければ、同じ値として扱う。</summary>
    /// <summary xml:lang="en">Unloads when farther than this distance (m). If smaller than <see cref="LoadDistance"/>, it is treated as the same value.</summary>
    /// <summary xml:lang="es">Se descarga al alejarse más de esta distancia (m). Si es menor que <see cref="LoadDistance"/>, se trata como el mismo valor.</summary>
    /// <summary xml:lang="zh">离开超过此距离（m）时卸载。小于 <see cref="LoadDistance"/> 时按相同值处理。</summary>
    /// <summary xml:lang="ko">이 거리(m)보다 멀어지면 정리합니다. <see cref="LoadDistance"/>보다 작으면 같은 값으로 봅니다.</summary>
    /// <name ja="片付ける距離" en="Unload distance" es="Distancia de descarga" zh="卸载距离" ko="언로드 거리"/>
    public float UnloadDistance=50f;
    /// <summary>空でなければ、同じ名前の <see cref="DataLayer"/> が入っている間だけ読み込む。</summary>
    /// <summary xml:lang="en">If not empty, loads only while a <see cref="DataLayer"/> of the same name is on.</summary>
    /// <summary xml:lang="es">Si no está vacío, solo se carga mientras haya activado un <see cref="DataLayer"/> con el mismo nombre.</summary>
    /// <summary xml:lang="zh">不为空时，仅在同名 <see cref="DataLayer"/> 启用期间加载。</summary>
    /// <summary xml:lang="ko">비어 있지 않으면 같은 이름의 <see cref="DataLayer"/>가 켜져 있는 동안에만 불러옵니다.</summary>
    /// <name ja="データレイヤー" en="Data layer" es="Capa de datos" zh="数据层" ko="데이터 레이어"/>
    public string Layer="";
}
/// <summary>場面の組み合わせを切り替える札。同じ名前の札が 1 つでも入っていれば、その層は入っている。</summary>
/// <name ja="データレイヤー" en="Data layer" es="Capa de datos" zh="数据层" ko="데이터 레이어"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,41)]
public struct DataLayer(){
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name="";
    /// <name ja="有効" en="Enabled" es="Activada" zh="启用" ko="사용"/>
    public bool On=true;
}
/// <summary>この Entity の近くも読み込む。1 つも無ければ、カメラの場所から決める。</summary>
/// <name ja="読み込みの中心" en="Streaming source" es="Origen de streaming" zh="流送源" ko="스트리밍 소스"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,42)]
public struct StreamingSource;
/// <summary><see cref="StreamedScene"/> の今の様子。</summary>
public struct StreamedSceneRuntime:IRuntimeComponent<StreamedScene>{
    public bool Loaded;
    /// <summary>見る物までの距離（m）。</summary>
    public float Distance;
    /// <summary>読み込みたいが、名前に合う場面が結び付いていない。</summary>
    public bool Missing;
    /// <summary>読み込んだ回数。</summary>
    public int Loads;
}
/// <summary><see cref="StreamedScene"/> が読み込んだ場面 1 つ。エンジンが作り、片付けると消す。保存に入るので、読み直した後も、どの場面がどの印の物かが分かる。</summary>
public struct StreamedSceneLoad{
    /// <summary><see cref="StreamedScene"/> を持つ Entity。</summary>
    public Entity Owner;
    public SceneInstance Instance;
}
/// <summary>場面の名前と、読み込んだ物の対応。System の引数に <c>SceneStreaming Streaming</c> と書く。</summary>
[EngineService]
public sealed class SceneStreaming{
    private delegate SceneInstance Place(AIGameEngine.Entities.World World,Logical.Vector3 Position);
    private readonly Dictionary<string,Place>Scenes=new(StringComparer.Ordinal);
    /// <summary>このフレームの <see cref="StreamedSceneLoad"/> を、印の Entity から引く表。正本は ECS にあり、毎フレーム作り直す。</summary>
    private readonly Dictionary<Entity,(SceneInstance Instance,Entity Record,bool Seen)>Loaded=[];
    internal readonly List<Logical.Vector3>Sources=[];
    internal readonly HashSet<string>Layers=new(StringComparer.Ordinal);
    /// <summary>1 フレームに読み込む場面の数。多いほど早くそろい、1 フレームの重さは増える。</summary>
    public int LoadsPerFrame{get;set;}=1;
    internal int Started;
    /// <summary>今、読み込まれている場面の数。</summary>
    public int LoadedCount=>this.Loaded.Count;
    /// <summary>場面 <typeparamref name="TScene"/> を <paramref name="Name"/> で読み込めるようにする。</summary>
    public void Register<TScene>(string Name)where TScene:ISpawnableScene=>this.Scenes[Name]=static(AIGameEngine.Entities.World World,Logical.Vector3 Position)=>TScene.InstantiateDeferredAt(World,Position);
    internal bool Knows(string Name)=>Name is not null&&this.Scenes.ContainsKey(Name);
    internal void Begin(){
        this.Loaded.Clear();
        this.Sources.Clear();
        this.Layers.Clear();
        this.Started=0;
    }
    /// <summary>読み込んである場面を表に入れる。同じ印の 2 つ目は片付ける。</summary>
    internal void Hold(Entity Record,in StreamedSceneLoad Load,ref State State){
        if(!this.Loaded.TryAdd(Load.Owner,(Load.Instance,Record,false))){Release(Load.Instance,Record,ref State);}
    }
    internal bool IsLoaded(Entity Entity)=>this.Loaded.ContainsKey(Entity);
    internal void Touch(Entity Entity){
        if(this.Loaded.TryGetValue(Entity,out var Held)){this.Loaded[Entity]=Held with{Seen=true};}
    }
    internal void Load(Entity Entity,string Name,Logical.Vector3 Position,ref State State){
        this.Started++;
        var Instance=this.Scenes[Name](State.World,Position);
        this.Loaded[Entity]=(Instance,State.World.CreateDeferred(new StreamedSceneLoad{Owner=Entity,Instance=Instance}),true);
    }
    internal void Unload(Entity Entity,ref State State){
        if(this.Loaded.Remove(Entity,out var Held)){Release(Held.Instance,Held.Record,ref State);}
    }
    /// <summary>印の Entity が無くなった場面を片付ける。</summary>
    internal void ReleaseUnseen(ref State State){
        foreach(var Entity in this.Loaded.Keys.ToArray()){
            if(!this.Loaded[Entity].Seen){this.Unload(Entity,ref State);}
        }
    }
    private static void Release(SceneInstance Instance,Entity Record,ref State State){
        State.World.UnloadSceneDeferred(Instance);
        State.World.DestroyDeferred(Record);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(Present))]
public struct SceneStreamingBegin:IWorldSystem{
    public void Update(SceneStreaming Streaming)=>Streaming.Begin();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SceneStreamingBegin))]
public struct SceneStreamingCollect:ISystem{
    public void Spawn(ref StreamedSceneLoad Load){}
    public void Update(Entity Entity,in StreamedSceneLoad Load,SceneStreaming Streaming,ref State State)=>Streaming.Hold(Entity,in Load,ref State);
    public void Update(in DataLayer Layer,SceneStreaming Streaming){
        if(Layer.On&&!string.IsNullOrEmpty(Layer.Name)){Streaming.Layers.Add(Layer.Name);}
    }
    public void Update(Entity Entity,in Transform Transform,in StreamingSource Source,SceneStreaming Streaming,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success){Streaming.Sources.Add(new(World.M41,World.M42,World.M43));}
    }
}
/// <summary>読み込みと片付け。フレームの最後に行うので、同じフレームの System は途中の様子を見ない。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SceneStreamingCollect))]
public struct StreamedSceneUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in StreamedScene Scene,ref StreamedSceneRuntime Runtime,SceneStreaming Streaming,EngineHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){return;}
        Streaming.Touch(Entity);
        var Place=new Logical.Vector3(World.M41,World.M42,World.M43);
        var Nearest=float.PositiveInfinity;
        foreach(var Source in Streaming.Sources){
            if((Source-Place).TryToSingle(out System.Numerics.Vector3 Offset)){Nearest=MathF.Min(Nearest,Offset.Length());}
        }
        if(Streaming.Sources.Count==0&&Host.TryGetCameraPose(out var Pose,out _)&&(new Logical.Vector3(Pose.M41,Pose.M42,Pose.M43)-Place).TryToSingle(out System.Numerics.Vector3 FromCamera)){Nearest=FromCamera.Length();}
        Runtime.Distance=Nearest;
        var Allowed=string.IsNullOrEmpty(Scene.Layer)||Streaming.Layers.Contains(Scene.Layer);
        var Loaded=Streaming.IsLoaded(Entity);
        Runtime.Missing=false;
        if(Loaded&&(!Allowed||Nearest>MathF.Max(Scene.LoadDistance,Scene.UnloadDistance))){
            Streaming.Unload(Entity,ref State);
            Loaded=false;
        }else if(!Loaded&&Allowed&&Nearest<=Scene.LoadDistance){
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
public struct SceneStreamingRelease:IWorldSystem{
    public void Update(SceneStreaming Streaming,ref State State)=>Streaming.ReleaseUnseen(ref State);
}
