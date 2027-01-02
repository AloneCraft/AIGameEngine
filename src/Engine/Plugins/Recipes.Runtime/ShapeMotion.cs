using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Behaviour;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Recipes;

/// <summary>
/// 計算済みの動き（<c>.cgemotion</c>）を再生して描く。色と質感は、同じ物の <c>SurfaceMaterial</c> か <c>PrimitiveMaterial</c> で決める。
/// 見た目だけで、当たりは付かない。同じ物に <c>SequenceTarget</c> を付けると、シーケンサーの <c>effect</c> のトラックで時刻を決められる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,36)]
public struct ShapeMotion(){
    /// <summary>焼いた動き。例: <c>Assets/Baked/Flag.cgemotion</c>。</summary>
    public string AssetPath="";
    /// <summary>始める時刻（秒）。同じ動きをいくつも置くときに、ずらせる。</summary>
    public float Start=0f;
    public float Speed=1f;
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
