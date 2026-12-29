using System.Globalization;
using System.Numerics;
namespace CSharpGameEngine.Ui;
/// <summary>画面か下位メニューの、開閉の時間。1 本の時間を、開く時は前へ、閉じる時は後ろへ進める。</summary>
internal sealed class UiSpan {
    /// <summary>中の部品の、一番長い動きの長さ。まだ決めていなければ無限。</summary>
    private float Length=float.PositiveInfinity;
    private float Now;
    /// <param name="IsDone">開き終えた所から始める。</param>
    internal UiSpan(bool IsDone=false){
        this.HasTurned=!IsDone;
        if(IsDone){ this.Length=0f; }
    }
    internal bool IsClosing { get;private set; }
    /// <summary>このフレームに、開き始めたか、閉じ始めた。</summary>
    internal bool HasTurned { get;private set; }
    /// <summary>開き切っている。</summary>
    internal bool IsWhole=>this.Now>=this.Length;
    /// <summary>閉じ終えた。</summary>
    internal bool IsGone=>this.IsClosing&&this.Now<=0f;
    /// <summary>閉じていれば 0、開き切っていれば 1。</summary>
    internal float Share{
        get{
            if(this.IsWhole){ return 1f; }
            return this.Now/this.Length;
        }
    }
    internal void Turn(bool IsClosing){
        if(this.IsClosing==IsClosing){ return; }
        this.IsClosing=IsClosing;
        this.HasTurned=true;
    }
    /// <param name="LengthOf">今見えている部品から決めた長さ。動いている間だけ調べる。</param>
    internal void Advance(float Seconds,bool IsStill,Func<float>LengthOf){
        if(this.IsWhole&&!this.IsClosing){ return; }
        var WasWhole=this.IsWhole;
        this.Length=LengthOf();
        if(IsStill){ this.Length=0f; }
        if(WasWhole){ this.Now=this.Length; }
        if(this.IsClosing){ this.Now=Math.Max(0f,this.Now-Seconds); }
        else { this.Now=Math.Min(this.Length,this.Now+Seconds); }
    }
    internal void Settle()=>this.HasTurned=false;
    /// <summary><c>closed</c> の入り具合。</summary>
    internal float ClosedAt(UiMotionTime Time,int Order){
        if(this.IsWhole){ return 0f; }
        return 1f-Time.At(this.Now,Order);
    }
}
/// <summary>前の値から次の値へ進む 1 つの値。</summary>
internal sealed class UiSlide {
    private Vector2 From,To;
    private float Elapsed;
    private string Key="";
    private long Frame;
    internal Vector2 Shown { get;private set; }
    /// <param name="Key">向かう相手の名前。同じなら、相手が動いても、進み具合はそのまま。</param>
    internal void Follow(UiMotion Motion,Vector2 Target,string Key,UiMotionTime Time){
        var IsNew=this.Frame==0L||this.Frame!=Motion.Frame-1;
        this.Frame=Motion.Frame;
        if(IsNew||Motion.IsStill){ this.Jump(Target,Key); }
        else if(this.Key!=Key){ (this.From,this.Key,this.Elapsed)=(this.Shown,Key,0f); }
        this.To=Target;
        this.Elapsed+=Motion.Seconds;
        this.Shown=Mix(this.From,this.To,Time.At(this.Elapsed));
    }
    private void Jump(Vector2 Target,string Key)=>(this.From,this.Shown,this.Key,this.Elapsed)=(Target,Target,Key,float.PositiveInfinity);
    /// <summary>今の値を、動かさずに替える。</summary>
    internal void Set(Vector2 Target)=>this.Jump(Target,this.Key);
    private static Vector2 Mix(Vector2 From,Vector2 To,float Share)=>new(UiPose.Mix(From.X,To.X,Share),UiPose.Mix(From.Y,To.Y,Share));
}
/// <summary>動く相手 1 つ。画面の部品か、エンジンが作る部品。中の部品と飾りの進み具合も、ここにまとめて持つ。</summary>
internal sealed class UiActor(UiMotion Motion) {
    /// <summary>1 つの相手の、状態ごとの進み具合。並びは <see cref="UiLayers.States"/> と同じ。</summary>
    private sealed class Track(int Count) {
        internal readonly float[]Shares=new float[Count],Waits=new float[Count],Weights=new float[Count];
        internal long Frame;
    }
    /// <summary>流れている時間割。</summary>
    private sealed class Run(UiClip Clip) {
        internal readonly UiClip Clip=Clip;
        internal readonly int[]Steps=new int[Clip.Tracks.Count];
        internal float Elapsed;
        /// <returns>まだ流れているか。</returns>
        internal bool Advance(float Seconds){
            this.Elapsed+=Seconds;
            var IsLast=true;
            for(var Index=0;Index<this.Steps.Length;Index++){
                var Track=this.Clip.Tracks[Index];
                if(!Track.IsStep){ continue; }
                // 鍵の間が 1 フレームより短くても、必ず 1 フレームは見せる。
                this.Steps[Index]=Math.Min(this.Steps[Index]+1,Track.StepAt(this.Elapsed));
                IsLast&=this.Steps[Index]==Track.Last;
            }
            return this.Elapsed<this.Clip.Length||!IsLast;
        }
    }
    /// <summary>1 字ずつの、出てからの秒数。</summary>
    private sealed class Spelling {
        internal string Text="";
        internal string[]Letters=[];
        internal float[]Ages=[];
        internal long Frame;
    }
    private readonly Dictionary<UiLayers,Track>Tracks=[];
    private readonly Dictionary<UiLayers,UiSlide>Slides=[];
    private readonly Dictionary<UiLayers,Spelling>Spellings=[];
    private readonly Dictionary<UiLayers,UiReel>Reels=[];
    private readonly Dictionary<UiLayers,UiSceneSlide>Scenes=[];
    private readonly List<Run>Runs=[];
    private string?Value;
    private bool IsNew=true;
    /// <summary>動かさずに入る状態。</summary>
    private UiStates Snapped;
    /// <summary>最初に現れた時の、1 つ前の状態。無ければ、今の状態のまま現れる。</summary>
    private UiStates Before;
    private int Order;
    private UiSpan?Own;
    internal long Frame { get;private set; }
    internal UiStates Active { get;private set; }
    /// <summary>1 字ずつ出す文の、最後に出ていた字数。閉じる間は、これを使い続ける。</summary>
    internal int Letters { get;set; }=int.MaxValue;
    /// <summary>流れている時間割の、値ごとの今。</summary>
    internal List<UiPlay>Plays { get; }=[];

    /// <param name="Prior">初めて現れるなら、ここから動かし始める状態。無ければ、動かさずに出す。</param>
    /// <param name="Own">下位メニューの中なら、その開閉の時間。</param>
    internal void Enter(UiStates Active,UiStates?Prior,int Order,UiSpan?Own,string Key,IReadOnlyList<UiClip>Clips,UiNode?Node){
        var Old=this.Active;
        this.IsNew=this.Frame==0L;
        if(this.IsNew){ Old=Prior??Active; }
        (this.Before,this.Active,this.Order,this.Own,this.Frame)=(Old,Active,Order,Own,Motion.Frame);
        var Entered=Active&~Old;
        var IsByPlayer=Motion.IsChosenByPlayer(Key);
        this.Snapped=UiStates.None;
        // エンジンが選んだ物は、動かさずに選んだ姿にする。
        if(!IsByPlayer){ this.Snapped=UiStates.Selected; }
        for(var Index=this.Runs.Count-1;Index>=0;Index--){
            if(!this.Runs[Index].Advance(Motion.Seconds)){ this.Runs.RemoveAt(Index); }
        }
        if(Clips.Count>0){
            var Fired=Motion.OpeningOf(Own);
            if((Entered&UiStates.Hover)!=0){ Fired|=UiTriggers.Hover; }
            if((Entered&UiStates.Pressed)!=0){ Fired|=UiTriggers.Pressed; }
            if((Entered&UiStates.Selected)!=0&&IsByPlayer){ Fired|=UiTriggers.Selected; }
            if(Motion.IsActivated(Key)){ Fired|=UiTriggers.Activated; }
            if(Node is not null&&Clips.Any(static Clip=>Clip.Trigger==UiTriggers.Changed)){
                var Now=ValueOf(Node);
                if(this.Value is { }Last&&Last!=Now){ Fired|=UiTriggers.Changed; }
                this.Value=Now;
            }
            foreach(var Clip in Clips){
                if((Clip.Trigger&Fired)!=0){ this.Start(Clip); }
            }
        }
        this.Plays.Clear();
        foreach(var Run in this.Runs){
            for(var Index=0;Index<Run.Steps.Length;Index++){ this.Plays.Add(new(Run.Clip.Tracks[Index],Run.Elapsed,Run.Steps[Index])); }
        }
    }
    /// <summary>もう流れていれば、頭から流し直す。</summary>
    private void Start(UiClip Clip){
        if(Clip.Sound.Length>0){ Motion.Sounds.Add(Clip.Sound); }
        this.Runs.RemoveAll(Run=>ReferenceEquals(Run.Clip,Clip));
        if(!Motion.IsStill&&Clip.Tracks.Count>0){ this.Runs.Add(new(Clip)); }
    }
    private static string ValueOf(UiNode Node){
        if(Node.Kind==UiKind.Toggle){ return Node.IsOn.ToString()??""; }
        if(Node.Range is { }Range){ return Range.Value.ToString("R",CultureInfo.InvariantCulture); }
        return Node.TextOf("value");
    }
    /// <summary>状態ごとの、今の入り具合。</summary>
    internal float[]WeightsOf(UiLayers Layers){
        if(Layers.States.Length==0){ return Layers.WeightsAt(UiStates.None); }
        if(!this.Tracks.TryGetValue(Layers,out var Track)){ this.Tracks.Add(Layers,Track=new(Layers.States.Length)); }
        if(Track.Frame==Motion.Frame){ return Track.Weights; }
        var HasBefore=Track.Frame==Motion.Frame-1&&Track.Frame>0L;
        Track.Frame=Motion.Frame;
        for(var Index=0;Index<Layers.States.Length;Index++){
            var State=Layers.States[Index];
            var Time=Layers.Times[Index];
            if(State==UiStates.Closed){
                Track.Weights[Index]=this.ClosedAt(Time);
                continue;
            }
            var IsOn=(this.Active&State)!=0;
            if(!HasBefore){
                // 部品と一緒に現れたなら前の状態から、後から出たなら今の状態から始める。
                var First=this.Active;
                if(this.IsNew){ First=this.Before; }
                Track.Waits[Index]=0f;
                Track.Shares[Index]=0f;
                if((First&State)!=0){ Track.Shares[Index]=1f; }
            }
            if(Motion.IsStill||(IsOn&&(this.Snapped&State)!=0&&(this.Before&State)==0)){
                Track.Shares[Index]=0f;
                if(IsOn){ Track.Shares[Index]=1f; }
            }else if(IsOn){
                Track.Waits[Index]+=Motion.Seconds;
                var Ready=Track.Waits[Index]-Time.Delay-Time.Each*this.Order;
                if(Ready>=0f){ Track.Shares[Index]=Math.Min(1f,Track.Shares[Index]+Time.StepOf(Math.Min(Ready,Motion.Seconds))); }
            }else{
                Track.Waits[Index]=0f;
                Track.Shares[Index]=Math.Max(0f,Track.Shares[Index]-Time.StepOf(Motion.Seconds));
            }
            Track.Weights[Index]=UiEase.At(Time.Ease,Track.Shares[Index]);
        }
        return Track.Weights;
    }
    /// <summary><c>closed</c> の入り具合。画面と下位メニューの、大きい方。</summary>
    internal float ClosedAt(UiMotionTime Time)=>Math.Max(Motion.Screen.ClosedAt(Time,this.Order),this.Own?.ClosedAt(Time,this.Order)??0f);
    internal UiSlide SlideOf(UiLayers Layers){
        if(!this.Slides.TryGetValue(Layers,out var Found)){ this.Slides.Add(Layers,Found=new()); }
        return Found;
    }
    /// <summary>連番の絵の、今見せる番号。</summary>
    internal int FrameOf(UiLayers Layers,UiFrames Frames,string Source){
        if(!this.Reels.TryGetValue(Layers,out var Found)){ this.Reels.Add(Layers,Found=new()); }
        var Delay=0f;
        // 出ていない時の姿があれば、待つ間は見えない。無ければ、1 枚目を見せて待つ。
        if(Layers.Closed is null&&(Motion.OpeningOf(this.Own)&UiTriggers.Opened)!=0){ Delay=Layers.Base?.Motion?.Delay??0f; }
        return Found.At(Motion,Frames,Source,Delay);
    }
    internal UiSceneSlide SceneOf(UiLayers Layers){
        if(!this.Scenes.TryGetValue(Layers,out var Found)){ this.Scenes.Add(Layers,Found=new()); }
        return Found;
    }
    /// <summary>1 字ずつの、出具合。全部出ていれば <see langword="null"/>。</summary>
    internal float[]?LettersOf(UiLayers Layers,string Text,UiMotionTime Time){
        if(!this.Spellings.TryGetValue(Layers,out var Found)){ this.Spellings.Add(Layers,Found=new()); }
        var IsNew=Found.Frame==0L||Found.Frame!=Motion.Frame-1;
        Found.Frame=Motion.Frame;
        for(var Index=0;Index<Found.Ages.Length;Index++){ Found.Ages[Index]+=Motion.Seconds; }
        if(IsNew||Found.Text!=Text){
            string[]Now=[.. UiText.LettersOf(Text).Where(static Letter=>Letter[0] is not ('\n' or '\r'))];
            var Ages=new float[Now.Length];
            for(var Index=0;Index<Now.Length;Index++){
                if(!IsNew&&Index<Found.Letters.Length&&Found.Letters[Index]==Now[Index]){ Ages[Index]=Found.Ages[Index]; }
            }
            (Found.Text,Found.Letters,Found.Ages)=(Text,Now,Ages);
        }
        if(Motion.IsStill){
            Array.Fill(Found.Ages,float.PositiveInfinity);
            return null;
        }
        var Result=new float[Found.Ages.Length];
        var IsWhole=true;
        for(var Index=0;Index<Result.Length;Index++){
            Result[Index]=Time.At(Found.Ages[Index],Index);
            IsWhole&=Result[Index]>=1f;
        }
        if(IsWhole){ return null; }
        return Result;
    }
}
/// <summary>描く入れ物 1 つ。画面そのものか、メニュー。</summary>
/// <param name="Depth">画面そのものは 0、一番外側のメニューは 1。</param>
/// <param name="Own">下位メニューなら、その開閉の時間。</param>
/// <param name="IsLeaving">もう閉じている。絵だけが残る。</param>
/// <param name="IsHidden">絵は出さない。効果音のために、きっかけだけを調べる。</param>
internal sealed record UiStage(UiBox Box,int Depth,UiSpan?Own=null,bool IsLeaving=false,bool IsHidden=false) {
    internal string Key { get; }=Box.Node!.Key;
    /// <summary><c>replace</c> の下位に替わってからの秒数。</summary>
    internal float?Replaced { get;init; }
}
/// <summary>
/// 画面 1 枚の動きの控え。時間を持つのはここだけで、捨てても、動きの途中の姿が消えるだけになる。ECS の状態には書かない。
/// <see cref="UiMenuPainter.Paint"/> を呼ぶたびに、前に呼んだ時からの時間だけ進む。
/// </summary>
public sealed class UiMotion {
    private readonly Dictionary<(UiKind Kind,string Key),UiActor>Actors=[];
    private readonly HashSet<string>Activated=new(StringComparer.Ordinal);
    /// <summary>描いていない親のメニューと、そこから開いている下位の行。</summary>
    private Dictionary<string,string>Under=new(StringComparer.Ordinal);
    private string Player="";
    private long Last=-1L;
    /// <param name="IsOpened">もう開いている画面なら true。開く動きをしない。見た目を替えた時と、読み直した時に使う。</param>
    public UiMotion(bool IsOpened=false){
        this.Screen=new(IsOpened);
    }
    /// <summary>「動きを減らす」。どの動きも、すぐに終わりの姿にする。効果音は鳴らす。</summary>
    public bool IsStill { get;set; }
    public bool IsClosing=>this.Screen.IsClosing;
    /// <summary>閉じる動きが終わった。もう描く物は無い。</summary>
    public bool IsGone=>this.Screen.IsGone;
    /// <summary>鳴らす音のファイル。受け取った側が空にする。</summary>
    public IList<string>Sounds { get; }=[];
    /// <summary>場面の姿を決めているメニュー。閉じる間は、最後に開いていた物のまま。</summary>
    internal string Deepest { get;set; }="";
    internal UiSpan Screen { get; }
    internal long Frame { get;private set; }
    /// <summary>前に描いた時からの秒数。</summary>
    internal float Seconds { get;private set; }
    internal IReadOnlyList<UiStage>Stages { get;private set; }=[];
    internal IReadOnlyList<UiBox>Mades { get;private set; }=[];

    public void Open()=>this.Screen.Turn(false);
    public void Close()=>this.Screen.Turn(true);
    /// <summary>遊ぶ人が、この部品を選んだ。</summary>
    /// <param name="Key"><see cref="UiNode.Key"/>。</param>
    public void Choose(string Key)=>this.Player=Key;
    /// <summary>遊ぶ人が、この部品を決定した。</summary>
    public void Activate(string Key)=>this.Activated.Add(Key);
    internal bool IsChosenByPlayer(string Key)=>this.Player==Key;
    internal bool IsActivated(string Key)=>this.Activated.Contains(Key);
    /// <summary>このフレームに起きた、開閉のきっかけ。</summary>
    internal UiTriggers OpeningOf(UiSpan?Own){
        var Result=UiTriggers.None;
        void Look(UiSpan?Span){
            if(Span is not { HasTurned:true }){ return; }
            if(Span.IsClosing){ Result|=UiTriggers.Closed; }
            else { Result|=UiTriggers.Opened; }
        }
        Look(this.Screen);
        Look(Own);
        return Result;
    }

    /// <summary>時間を進め、描く入れ物を決める。</summary>
    internal void Begin(UiMenu Menu,UiMenuLayout Layout,IReadOnlyList<string>Opened,UiClock Clock){
        this.Frame++;
        this.Seconds=0f;
        if(this.Last>=0L){ this.Seconds=Math.Max(0L,Clock.Microseconds-this.Last)/UiClock.PerSecond; }
        this.Last=Clock.Microseconds;
        if(!this.IsClosing){
            this.Stages=this.Arrange(Menu,Layout,Opened);
            this.Mades=Layout.Mades;
        }else{
            // 下位の字だけが後に残らないように、開いている下位も一緒に閉じ始める。
            foreach(var Stage in this.Stages){ Stage.Own?.Turn(true); }
        }
        foreach(var Stage in this.Stages){ Stage.Own?.Advance(this.Seconds,this.IsStill,()=>LengthOf(Menu,Stage.Box)); }
        this.Screen.Advance(this.Seconds,this.IsStill,()=>this.Stages.Select(Stage=>LengthOf(Menu,Stage.Box)).Concat(this.Mades.Select(Box=>Menu.MadeLayersOf(Box.Kind).LengthOf(UiStates.Closed,0))).Concat(Menu.Scene.Decors.Select(static Decor=>Decor.Layers.LengthOf(UiStates.Closed,0))).DefaultIfEmpty(0f).Max());
    }
    private List<UiStage>Arrange(UiMenu Menu,UiMenuLayout Layout,IReadOnlyList<string>Opened){
        var Result=new List<UiStage>();
        var IsFirst=this.Stages.Count==0;
        int DepthOf(string Key){
            for(var Index=0;Index<Opened.Count;Index++){
                if(Opened[Index]==Key){ return Index+1; }
            }
            return 0;
        }
        foreach(var Box in Layout.Layers){
            var Depth=DepthOf(Box.Node!.Key);
            if(Box.Kind==UiKind.Screen){ Depth=0; }
            UiSpan?Own=null;
            if(Depth>1){
                Own=this.Stages.FirstOrDefault(Stage=>Stage.Key==Box.Node.Key)?.Own;
                // 画面と一緒に開いた下位は、画面の時間だけで動かす。替わった親が戻った時も、開き直しではない。
                Own??=new(IsFirst||this.Under.ContainsKey(Box.Node.Key));
                Own.Turn(false);
            }
            Result.Add(new(Box,Depth,Own));
        }
        foreach(var Before in this.Stages){
            if(Result.Exists(Stage=>Stage.Key==Before.Key)){ continue; }
            if(DepthOf(Before.Key)>0){
                // 下位に替わった親は、open の姿へ動き終わるまで残す。
                var Length=Menu.LayersOf(Before.Box.Part!).LengthOf(UiStates.Open,0);
                if(this.IsStill){ Length=0f; }
                var Age=(Before.Replaced??0f)+this.Seconds;
                if(Before.Replaced is not null&&Age>=Length){ continue; }
                Result.Add(Before with { IsLeaving=false,Replaced=Age,IsHidden=Length<=0f });
                continue;
            }
            if(Before.Own is not { IsGone:false }Own){ continue; }
            Own.Turn(true);
            Result.Add(Before with { IsLeaving=true,Replaced=null,IsHidden=false });
        }
        // 同じ深さなら、去る物を奥にする。
        return [.. Result.OrderBy(static Stage=>Stage.Depth).ThenByDescending(static Stage=>Stage.IsLeaving)];
    }
    /// <summary>中の部品の、一番長い開閉の長さ。</summary>
    private static float LengthOf(UiMenu Menu,UiBox Surface){
        var Result=Menu.LayersOf(Surface.Part!).LengthOf(UiStates.Closed,0);
        void Look(UiBox Owner){
            foreach(var Box in Owner.Children){
                Result=Math.Max(Result,Menu.RowLayersOf(Box.Part!).LengthOf(UiStates.Closed,Box.Order));
                if(Box.Kind==UiKind.Group){ Look(Box); }
            }
        }
        Look(Surface);
        return Result;
    }
    /// <summary>相手 1 つの、このフレームの状態を決める。</summary>
    /// <param name="Kind">入れ子のメニューでは、親の中の行と、開いた中身で違う種類になる。</param>
    internal UiActor Enter(UiKind Kind,string Key,UiStates Active,UiStage?Stage,int Order,IReadOnlyList<UiClip>Clips,UiNode?Node){
        if(!this.Actors.TryGetValue((Kind,Key),out var Actor)){ this.Actors.Add((Kind,Key),Actor=new(this)); }
        UiStates?Prior=null;
        // 下位に替わっていた親が戻ってきた。open の姿から動かす。
        if(Stage is not null&&this.Under.TryGetValue(Stage.Key,out var Child)&&(Key==Stage.Key||Key==Child)){ Prior=UiStates.Open; }
        Actor.Enter(Active,Prior,Order,Stage?.Own,Key,Clips,Node);
        return Actor;
    }
    /// <summary>最後に描いた時の状態。</summary>
    internal UiStates LastOf(UiKind Kind,string Key)=>this.Actors.GetValueOrDefault((Kind,Key))?.Active??UiStates.None;
    /// <summary>いなくなった相手を忘れる。</summary>
    internal void End(IReadOnlyList<string>Opened){
        foreach(var (Key,Actor) in this.Actors){
            if(Actor.Frame!=this.Frame){ this.Actors.Remove(Key); }
        }
        this.Under=new(StringComparer.Ordinal);
        for(var Index=0;Index+1<Opened.Count;Index++){
            if(!this.Stages.Any(Stage=>Stage.Key==Opened[Index])){ this.Under.Add(Opened[Index],Opened[Index+1]); }
        }
        foreach(var Stage in this.Stages){ Stage.Own?.Settle(); }
        this.Screen.Settle();
        this.Player="";
        this.Activated.Clear();
    }
}
