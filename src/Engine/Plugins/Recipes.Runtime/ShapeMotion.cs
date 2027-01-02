using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Behaviour;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Recipes;

/// <summary>
/// 計算済みの動き（<c>.cgemotion</c>）を再生して描く。色と質感は、同じ物の <c>SurfaceMaterial</c> か <c>PrimitiveMaterial</c> で決める。
/// 見た目だけで、当たりは付かない。同じ物に <c>SequenceTarget</c> を付けると、シーケンサーの <c>effect</c> のトラックで時刻を決められる。
/// </summary>
/// <name ja="焼いた動き" en="Baked motion" es="Movimiento horneado" zh="烘焙动画" ko="베이크 모션"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,36)]
public struct ShapeMotion(){
    /// <summary>焼いた動き。例: <c>Assets/Baked/Flag.cgemotion</c>。</summary>
    /// <name ja="動きのアセット" en="Motion asset" es="Asset de movimiento" zh="动作资产" ko="모션 애셋"/>
    /// <summary xml:lang="en">Baked motion. E.g. <c>Assets/Baked/Flag.cgemotion</c>.</summary>
    /// <summary xml:lang="es">Movimiento horneado. Ej.: <c>Assets/Baked/Flag.cgemotion</c>.</summary>
    /// <summary xml:lang="zh">烘焙好的动作。例如 <c>Assets/Baked/Flag.cgemotion</c>。</summary>
    /// <summary xml:lang="ko">구워 둔 움직임. 예: <c>Assets/Baked/Flag.cgemotion</c>.</summary>
    public string AssetPath="";
    /// <summary>始める時刻（秒）。同じ動きをいくつも置くときに、ずらせる。</summary>
    /// <name ja="開始時刻" en="Start time" es="Tiempo inicial" zh="起始时间" ko="시작 시간"/>
    /// <summary xml:lang="en">Start time (seconds). Use it to offset copies of the same motion.</summary>
    /// <summary xml:lang="es">Tiempo de inicio (segundos). Sirve para desfasar varias copias del mismo movimiento.</summary>
    /// <summary xml:lang="zh">开始时刻（秒）。放置多个相同动作时可用来错开。</summary>
    /// <summary xml:lang="ko">시작 시각(초). 같은 움직임을 여러 개 놓을 때 어긋나게 할 수 있습니다.</summary>
    public float Start=0f;
    /// <name ja="再生速度" en="Play rate" es="Velocidad de reproducción" zh="播放速率" ko="재생 속도"/>
    public float Speed=1f;
    /// <name ja="ループ" en="Loop" es="Bucle" zh="循环" ko="루프"/>
    public bool Loop=true;
}
public struct ShapeMotionRuntime:IRuntimeComponent<ShapeMotion>{
    /// <summary>始めてからの時間（秒）。</summary>
    public float Seconds;
    /// <summary>シーケンサーが時刻を決めたか。決めた後は、自分では進まない。</summary>
    internal bool IsLed;
    internal string?Loaded;
    internal MotionSurface?Surface;
    internal bool Ready;
}
/// <summary>読み込んだ動き。同じファイルを使う物で分け合う。</summary>
[EngineService]
public sealed class MotionClips{
    private readonly Dictionary<string,MotionClip?>Loaded=new(StringComparer.Ordinal);
    internal MotionClip?Find(string AssetPath){
        if(this.Loaded.TryGetValue(AssetPath,out var Found)){return Found;}
        try{
            using var Input=File.OpenRead(ContentRoot.Resolve(AssetPath));
            Found=MotionClip.Read(Input);
        }catch(Exception Error) when(Error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){
            // 同じ知らせを毎フレーム出さないように、読めなかったことも覚える。
            global::AIGameEngine.Contracts.EngineDiagnostics.Report("CGE-MOTION",$"{AssetPath}: {Error.Message}");
        }
        this.Loaded.Add(AssetPath,Found);
        return Found;
    }
}
/// <summary>シーケンサーの時刻に合わせる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceShow))]
public struct ShapeMotionLead:ISystem{
    public void Update(Entity Entity,ref ShapeMotionRuntime Runtime,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(!Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Effect,out var Value)||!Value.Number.R.TryToSingle(out var Seconds)){return;}
        Runtime.Seconds=Seconds;
        Runtime.IsLed=true;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct ShapeMotionUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in ShapeMotion Motion,ref ShapeMotionRuntime Runtime,MotionClips Clips,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Host.Renderer is not {} Renderer||string.IsNullOrEmpty(Motion.AssetPath)||Clips.Find(Motion.AssetPath) is not {} Clip){return;}
        if(Runtime.Loaded!=Motion.AssetPath||Runtime.Surface is null){
            Runtime.Loaded=Motion.AssetPath;
            Runtime.Surface=new(Clip);
            Runtime.Ready=false;
        }
        if(!Runtime.Ready){
            Runtime.Ready=Roster.SetGeneratedMesh(Entity,in Transform,Runtime.Surface.Mesh(),Host,ref State,static (Source,World)=>World.TryGetComponent(Source,out ShapeMotion _));
            if(!Runtime.Ready){return;}
        }
        if(!Runtime.IsLed){Runtime.Seconds+=Math.Clamp(State.FrameDeltaSeconds,0f,0.1f)*Motion.Speed;}
        Runtime.Surface.Move(TimeIn(Clip.Length,Motion.Start+Runtime.Seconds,Motion.Loop));
        Roster.SetGeneratedVertices(Entity,Runtime.Surface.Vertices,Renderer);
    }
    /// <summary>くり返す動きでは、最後のコマの次が始めのコマになる。</summary>
    internal static float TimeIn(float Length,float Seconds,bool Loop){
        if(!Loop||!(Length>0f)){return Seconds;}
        return Seconds-MathF.Floor(Seconds/Length)*Length;
    }
}
