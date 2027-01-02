using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.CodeAnalysis;
/// <summary>
/// 画面の知らせを受ける System の時期を決める。知らせは FrameInput で送り、そのフレームの終わりに消える。
/// 固定ティックは 1 フレームに 0 回のことがあり、ゲームを止めた画面では必ずそうなるので、固定ティックでは受けられない。
/// 受けた System が続けて送る知らせも、同じ理由で FrameInput の中で受ける。
/// </summary>
internal static class UiEventTiming{
    private const int FrameInput=0;
    private static readonly string[]TickPhases=["","FixedSimulation","PhysicsSimulation","PostPhysics"];
    private static bool IsTick(int Phase)=>Phase>FrameInput&&Phase<TickPhases.Length;

    internal static ImmutableArray<GameSystemResult>Apply(ImmutableArray<GameSystemResult>Systems,UiBindingModel Model,List<Diagnostic>Diagnostics){
        if(Model.Events.IsEmpty){return Systems;}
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
            if((Work.WrongSender(Index)??Work.WrongReceiver(Index,Mine)) is {}Wrong){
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
            if(!Received.Contains(Event.Type)){Diagnostics.Add(Diagnostic.Create(UiBindingDiagnostics.NeverReceived,Event.Written,Event.Name));}
        }
        return Result.ToImmutable();
    }
    private static bool IsJudged(GameSystemResult System)=>System.Diagnostics.Length==0&&!UiBindingEmitter.IsMade(System);
    private static string[]ReadBy(GameSystemResult System)=>[.. System.Methods.SelectMany(static Method=>Method.EventReads).Select(static Read=>Read.EventTypeFullyQualifiedName).Distinct(StringComparer.Ordinal)];
    private static IEnumerable<string>WrittenBy(GameSystemResult System)=>System.Methods.SelectMany(static Method=>Method.EventWrites).Select(static Written=>Written.EventTypeFullyQualifiedName);
    private static string NameOf(string Type)=>Type.Substring(Type.LastIndexOfAny(['.',':'])+1);

    /// <summary>動かした後の時期と、画面から始まる知らせの全部。</summary>
    private sealed class Timing{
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
                    if(!IsJudged(System)||this.Fed(System).Length==0){continue;}
                    if(!System.PhaseIsExplicit){this.Phases[Index]=FrameInput;}
                    if(this.Phases[Index]!=FrameInput){continue;}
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
            if(this.Pressed.Contains(Event)){return T("画面の知らせ ","UI event ","aviso de pantalla ","界面通知 ","화면 알림 ")+NameOf(Event);}
            return T("画面の知らせに続く ","event following a UI event, ","aviso posterior a uno de pantalla, ","界面通知引发的事件 ","화면 알림에 이어지는 ")+NameOf(Event);
        }
        internal Diagnostic?WrongSender(int Index){
            var System=this.Systems[Index];
            if(!IsTick(this.Phases[Index])||WrittenBy(System).FirstOrDefault(Written=>this.All.Contains(Written)&&this.HasFreeReceiver(Written)) is not {}Event){return null;}
            var Other=T("画面","the UI","la pantalla","界面","화면");
            if(!this.Pressed.Contains(Event)){Other=T("画面の知らせを受けた System ","a System that received a UI event ","un System que recibió un aviso de pantalla ","接收界面通知的 System ","화면 알림을 받은 System ");}
            return Diagnostic.Create(UiBindingDiagnostics.MissedInTicks,System.DeclarationLocation,
                T($"{System.ClassName} は {TickPhases[this.Phases[Index]]} で {NameOf(Event)} を送るが、同じイベントを{Other}も FrameInput で送る。受ける時期が決まらない。イベントを 2 つに分け、受けた所で同じ処理を呼ぶ。",$"{System.ClassName} sends {NameOf(Event)} in {TickPhases[this.Phases[Index]]}, but {Other} also sends the same event in FrameInput. The time of reception cannot be determined. Split it into two events and call the same code where they are received.",$"{System.ClassName} envía {NameOf(Event)} en {TickPhases[this.Phases[Index]]}, pero {Other} también envía el mismo evento en FrameInput. No se puede decidir cuándo se recibe. Divídalo en dos eventos y llame al mismo proceso al recibirlos.",$"{System.ClassName} 在 {TickPhases[this.Phases[Index]]} 发送 {NameOf(Event)}，但{Other}也在 FrameInput 发送同一事件。无法确定接收时机。请拆成两个事件，并在接收处调用相同的处理。",$"{System.ClassName}은(는) {TickPhases[this.Phases[Index]]}에서 {NameOf(Event)}을(를) 보내지만, 같은 이벤트를 {Other}도 FrameInput에서 보냅니다. 받는 시점을 정할 수 없습니다. 이벤트를 둘로 나누고 받는 곳에서 같은 처리를 호출하세요."));
        }
        /// <summary>時期を書かずに受ける System があるか。Presentation と書いた受け手には、FrameInput で送った分も固定ティックで送った分も届く。</summary>
        private bool HasFreeReceiver(string Event)=>this.Systems.Any(System=>IsJudged(System)&&!System.PhaseIsExplicit&&ReadBy(System).Contains(Event));
        internal Diagnostic?WrongReceiver(int Index,string[]Mine){
            var System=this.Systems[Index];
            if(Mine.Length==0){return null;}
            if(System.PhaseIsExplicit){
                if(!IsTick(System.Phase)){return null;}
                return Diagnostic.Create(UiBindingDiagnostics.MissedInTicks,System.DeclarationLocation,
                    T($"{System.ClassName} は{this.Named(Mine[0])} を {TickPhases[System.Phase]} で受ける。ティックが進まないフレームや、ゲームを止めた画面では届かない。[SystemPhase(SystemPhase.FrameInput)] にするか、時期を書かない。",$"{System.ClassName} receives the {this.Named(Mine[0])} in {TickPhases[System.Phase]}. It does not arrive on frames where no tick advances or on screens that pause the game. Use [SystemPhase(SystemPhase.FrameInput)] or do not specify the phase.",$"{System.ClassName} recibe el {this.Named(Mine[0])} en {TickPhases[System.Phase]}. No llega en los fotogramas en que no avanza el tick ni en pantallas con el juego detenido. Use [SystemPhase(SystemPhase.FrameInput)] o no indique la fase.",$"{System.ClassName} 在 {TickPhases[System.Phase]} 接收{this.Named(Mine[0])}。在 tick 不推进的帧或暂停游戏的界面上收不到。请改为 [SystemPhase(SystemPhase.FrameInput)]，或不指定时机。",$"{System.ClassName}은(는) {this.Named(Mine[0])}을(를) {TickPhases[System.Phase]}에서 받습니다. 틱이 진행되지 않는 프레임이나 게임을 멈춘 화면에서는 도착하지 않습니다. [SystemPhase(SystemPhase.FrameInput)]로 하거나 시점을 지정하지 마세요."));
            }
            foreach(var Other in ReadBy(System).Except(Mine)){
                for(var Sender=0;Sender<this.Systems.Length;Sender++){
                    if(!IsTick(this.Phases[Sender])||!WrittenBy(this.Systems[Sender]).Contains(Other)){continue;}
                    return Diagnostic.Create(UiBindingDiagnostics.MissedInTicks,System.DeclarationLocation,
                        T($"{System.ClassName} は、{this.Named(Mine[0])} と、{TickPhases[this.Phases[Sender]]} の {this.Systems[Sender].ClassName} が送る {NameOf(Other)} の両方を受ける。受ける時期が 1 つに決まらない。別の System に分ける。",$"{System.ClassName} receives both the {this.Named(Mine[0])} and {NameOf(Other)}, which {this.Systems[Sender].ClassName} sends in {TickPhases[this.Phases[Sender]]}. The time of reception cannot be decided. Split it into separate Systems.",$"{System.ClassName} recibe tanto el {this.Named(Mine[0])} como {NameOf(Other)}, que {this.Systems[Sender].ClassName} envía en {TickPhases[this.Phases[Sender]]}. No se puede fijar un único momento de recepción. Sepárelo en distintos System.",$"{System.ClassName} 同时接收{this.Named(Mine[0])}以及 {this.Systems[Sender].ClassName} 在 {TickPhases[this.Phases[Sender]]} 发送的 {NameOf(Other)}。无法确定唯一的接收时机。请拆分为不同的 System。",$"{System.ClassName}은(는) {this.Named(Mine[0])}과(와) {TickPhases[this.Phases[Sender]]}의 {this.Systems[Sender].ClassName}이(가) 보내는 {NameOf(Other)}을(를) 모두 받습니다. 받는 시점을 하나로 정할 수 없습니다. 다른 System으로 나누세요."));
                }
            }
            return null;
        }
    }
}
