using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>
/// 画面の知らせを受ける System の時期を決める。知らせは FrameInput で送り、そのフレームの終わりに消える。
/// 固定ティックは 1 フレームに 0 回のことがあり、ゲームを止めた画面では必ずそうなるので、固定ティックでは受けられない。
/// 受けた System が続けて送る知らせも、同じ理由で FrameInput の中で受ける。
/// </summary>
internal static class UiEventTiming {
    private const int FrameInput=0;
    private static readonly string[]TickPhases=["","FixedSimulation","PhysicsSimulation","PostPhysics"];
    private static bool IsTick(int Phase)=>Phase>FrameInput&&Phase<TickPhases.Length;

    internal static ImmutableArray<GameSystemResult>Apply(ImmutableArray<GameSystemResult>Systems,UiBindingModel Model,List<Diagnostic>Diagnostics){
        if(Model.Events.IsEmpty){ return Systems; }
        var Pressed=new HashSet<string>(Model.Events.Select(static Event=>Event.Type),StringComparer.Ordinal);
        var Work=new Timing(Systems,Pressed);
        var Result=ImmutableArray.CreateBuilder<GameSystemResult>(Systems.Length);
        for(var Index=0;Index<Systems.Length;Index++){
            var System=Systems[Index];
            var Mine=Work.Fed(System);
            if(!IsJudged(System)){
                Result.Add(System);
                continue;
            }
            if((Work.WrongSender(Index)??Work.WrongReceiver(Index,Mine)) is { }Wrong){
                Diagnostics.Add(Wrong);
                Result.Add(System.WithDiagnostics([Wrong]));
                continue;
            }
            if(Mine.Length==0||System.PhaseIsExplicit){
                Result.Add(System);
                continue;
            }
            if(System.Phase!=FrameInput&&System.Methods.Any(static Method=>Method.Role==GameSystemMethodRole.Dispatch&&Method.EventReads.IsEmpty)){
                Diagnostics.Add(Diagnostic.Create(UiBindingDiagnostics.RunsEveryFrame,System.DeclarationLocation,System.ClassName,NameOf(Mine[0])));
            }
            Result.Add(System.With(FrameInput,System.RunsAfterSystemFullyQualifiedNames));
        }
        var Received=new HashSet<string>(Systems.SelectMany(ReadBy),StringComparer.Ordinal);
        foreach(var Event in Model.Events){
            if(!Received.Contains(Event.Type)){ Diagnostics.Add(Diagnostic.Create(UiBindingDiagnostics.NeverReceived,Event.Written,Event.Name)); }
        }
        return Result.ToImmutable();
    }
    private static bool IsJudged(GameSystemResult System)=>System.Diagnostics.Length==0&&!UiBindingEmitter.IsMade(System);
    private static string[]ReadBy(GameSystemResult System)=>[.. System.Methods.SelectMany(static Method=>Method.EventReads).Select(static Read=>Read.EventTypeFullyQualifiedName).Distinct(StringComparer.Ordinal)];
    private static IEnumerable<string>WrittenBy(GameSystemResult System)=>System.Methods.SelectMany(static Method=>Method.EventWrites).Select(static Written=>Written.EventTypeFullyQualifiedName);
    private static string NameOf(string Type)=>Type.Substring(Type.LastIndexOfAny(['.',':'])+1);

    /// <summary>動かした後の時期と、画面から始まる知らせの全部。</summary>
    private sealed class Timing {
        private readonly ImmutableArray<GameSystemResult>Systems;
        private readonly HashSet<string>Pressed;
        private readonly int[]Phases;
        private readonly HashSet<string>All;
        internal Timing(ImmutableArray<GameSystemResult>Systems,HashSet<string>Pressed){
            this.Systems=Systems;
            this.Pressed=Pressed;
            this.Phases=[.. Systems.Select(static System=>System.Phase)];
            this.All=new(Pressed,StringComparer.Ordinal);
            // 受けた System が送る知らせを、増えなくなるまでたどる。
            for(var IsChanged=true;IsChanged;){
                IsChanged=false;
                for(var Index=0;Index<Systems.Length;Index++){
                    var System=Systems[Index];
                    if(!IsJudged(System)||this.Fed(System).Length==0){ continue; }
                    if(!System.PhaseIsExplicit){ this.Phases[Index]=FrameInput; }
                    if(this.Phases[Index]!=FrameInput){ continue; }
                    // 前から FrameInput で動く System では、画面の知らせを受けない処理が送る物は、画面と関係が無い。移した System では、どの処理も送る時期が変わる。
                    var IsMoved=System.Phase!=FrameInput;
                    foreach(var Event in System.Methods.Where(Method=>IsMoved||Method.EventReads.Any(Read=>this.All.Contains(Read.EventTypeFullyQualifiedName))).SelectMany(static Method=>Method.EventWrites)){
                        IsChanged|=this.All.Add(Event.EventTypeFullyQualifiedName);
                    }
                }
            }
        }
        /// <summary>この System が受ける、画面から始まる知らせ。</summary>
        internal string[]Fed(GameSystemResult System)=>[.. ReadBy(System).Where(this.All.Contains)];
        private string Named(string Event){
            if(this.Pressed.Contains(Event)){ return "画面の知らせ "+NameOf(Event); }
            return "画面の知らせに続く "+NameOf(Event);
        }
        internal Diagnostic?WrongSender(int Index){
            var System=this.Systems[Index];
            if(!IsTick(this.Phases[Index])||WrittenBy(System).FirstOrDefault(Written=>this.All.Contains(Written)&&this.HasFreeReceiver(Written)) is not { }Event){ return null; }
            var Other="画面";
            if(!this.Pressed.Contains(Event)){ Other="画面の知らせを受けた System "; }
            return Diagnostic.Create(UiBindingDiagnostics.MissedInTicks,System.DeclarationLocation,
                $"{System.ClassName} は {TickPhases[this.Phases[Index]]} で {NameOf(Event)} を送るが、同じイベントを{Other}も FrameInput で送る。受ける時期が決まらない。イベントを 2 つに分け、受けた所で同じ処理を呼ぶ。");
        }
        /// <summary>時期を書かずに受ける System があるか。Presentation と書いた受け手には、FrameInput で送った分も固定ティックで送った分も届く。</summary>
        private bool HasFreeReceiver(string Event)=>this.Systems.Any(System=>IsJudged(System)&&!System.PhaseIsExplicit&&ReadBy(System).Contains(Event));
        internal Diagnostic?WrongReceiver(int Index,string[]Mine){
            var System=this.Systems[Index];
            if(Mine.Length==0){ return null; }
            if(System.PhaseIsExplicit){
                if(!IsTick(System.Phase)){ return null; }
                return Diagnostic.Create(UiBindingDiagnostics.MissedInTicks,System.DeclarationLocation,
                    $"{System.ClassName} は{this.Named(Mine[0])} を {TickPhases[System.Phase]} で受ける。ティックが進まないフレームや、ゲームを止めた画面では届かない。[SystemPhase(SystemPhase.FrameInput)] にするか、時期を書かない。");
            }
            foreach(var Other in ReadBy(System).Except(Mine)){
                for(var Sender=0;Sender<this.Systems.Length;Sender++){
                    if(!IsTick(this.Phases[Sender])||!WrittenBy(this.Systems[Sender]).Contains(Other)){ continue; }
                    return Diagnostic.Create(UiBindingDiagnostics.MissedInTicks,System.DeclarationLocation,
                        $"{System.ClassName} は、{this.Named(Mine[0])} と、{TickPhases[this.Phases[Sender]]} の {this.Systems[Sender].ClassName} が送る {NameOf(Other)} の両方を受ける。受ける時期が 1 つに決まらない。別の System に分ける。");
                }
            }
            return null;
        }
    }
}
