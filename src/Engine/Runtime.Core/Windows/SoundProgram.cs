using AIGameEngine.Audio;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// ゲームの C# が作り続ける音を鳴らす。<see cref="Name"/> は <see cref="Audio.AddProgram"/> で登録した名前。
/// 音量・場所・高さ・鳴らす、止めるは、同じ Entity の <see cref="AudioSource"/> が決める。
/// </summary>
/// <name ja="プログラムの音" en="Sound program" es="Sonido programado" zh="程序声音" ko="프로그램 사운드"/>
[SceneComponentOrder(SceneComponentCategory.Audio,12)]
public struct SoundProgram(){
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name="";
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioListenerSync))]
[RunsBefore(typeof(AudioSourceSync))]
public struct SoundProgramSync:ISystem{
    public void Update(Entity Entity,in SoundProgram Program,ref AudioSource Source){
        if(!string.IsNullOrEmpty(Program.Name)){Source.Sound=Program.Name;}
    }
}
public sealed partial class Audio{
    private sealed class Running{
        internal required string Name;
        internal required SoundStreamPlayer Player;
        internal bool Driven;
        internal AudioTrackLevels Levels;
    }
    private readonly Dictionary<string,Func<Entity,ISoundStream>>Programs=new(StringComparer.Ordinal);
    private readonly Dictionary<Entity,Running>Streams=[];
    private readonly List<Entity>StreamsDone=[];
    /// <summary>作り続ける音を名前で登録する。鳴らし始めるたびに <paramref name="Make"/> を呼び、鳴らす Entity を渡す。</summary>
    public void AddProgram(string Name,Func<Entity,ISoundStream>Make){
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        ArgumentNullException.ThrowIfNull(Make);
        this.Programs[Name]=Make;
    }
    public bool HasProgram(string Name)=>this.Programs.ContainsKey(Name);
    /// <summary>この Entity が今鳴らしている、作り続ける音。鳴っていなければ null。</summary>
    public ISoundStream?Playing(Entity Entity){
        if(this.Streams.TryGetValue(Entity,out var Found)){return Found.Player.Stream;}
        return null;
    }
    /// <summary><c>.wav</c> を読む。読めなければ null。同じ音は 1 度だけ読む。</summary>
    public PcmClip?Clip(string Sound)=>this.Load(Sound);
    /// <summary>登録した音なら鳴らして true。</summary>
    private bool DriveProgram(Entity Entity,ref AudioSource Source,in AudioSpatialMix Mix,float DeltaSeconds){
        if(string.IsNullOrEmpty(Source.Sound)||!this.Programs.TryGetValue(Source.Sound,out var Make)){return false;}
        if(!this.Streams.TryGetValue(Entity,out var Now)||Now.Name!=Source.Sound||Source.Elapsed==0f){
            if(Now is not null){Now.Player.Stop(this.StreamOutput);}
            this.Streams[Entity]=Now=new(){Name=Source.Sound,Player=new(Make(Entity))};
            this.SourcesPlayed++;
        }
        Now.Driven=true;
        var Gain=0f;
        if(float.IsFinite(Source.Volume)){Gain=Math.Clamp(Source.Volume,0f,4f)*Mix.Attenuation;}
        var Levels=new AudioTrackLevels(Gain,Mix.Pan,AudioPlayhead.ClampPitch(Source.Pitch));
        Now.Levels=Levels;
        if(Now.Player.Drive(this.StreamOutput,in Levels,DeltaSeconds)){
            Source.Elapsed+=MathF.Max(DeltaSeconds,1e-6f);
            return true;
        }
        Source.Playing=false;
        Source.Elapsed=0f;
        return true;
    }
    /// <summary>このフレームに鳴らさなかった、作り続ける音を止める。</summary>
    private void EndPrograms(){
        foreach(var (Entity,Now) in this.Streams){
            if(!Now.Driven){this.StreamsDone.Add(Entity);}
            Now.Driven=false;
        }
        foreach(var Entity in this.StreamsDone){
            this.Streams[Entity].Player.Stop(this.StreamOutput);
            this.Streams.Remove(Entity);
        }
        this.StreamsDone.Clear();
    }
    private IAudioStreamOutput?StreamOutput=>this.Host.AudioStreamOutput;
}
