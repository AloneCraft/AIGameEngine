using Microsoft.CodeAnalysis;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.CodeAnalysis;
/// <summary>画面ファイル（<c>.cgeui</c>）と C# の間の間違い。画面を書く人が読むので、<c>cge ui check</c> と同じ日本語で書く。</summary>
internal static class UiBindingDiagnostics{
    private const string Category="AIGameEngine.Entities.CodeGen";
    internal static readonly DiagnosticDescriptor WrongValue=new(
        id:"SYSGEN048",
        title:T("画面の値が C# に合わない","UI value does not match C#","El valor de pantalla no concuerda con C#","界面的值与 C# 不匹配","화면의 값이 C#과 맞지 않음"),
        messageFormat:"{0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor WrongEvent=new(
        id:"SYSGEN049",
        title:T("画面の知らせが C# に合わない","UI event does not match C#","El aviso de pantalla no concuerda con C#","界面通知与 C# 不匹配","화면 알림이 C#과 맞지 않음"),
        messageFormat:"{0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor MissedInTicks=new(
        id:"SYSGEN050",
        title:T("画面の知らせが届かない時期","UI event arrives at a time it cannot be received","El aviso de pantalla no llega en ese momento","界面通知无法送达的时机","화면 알림이 도착하지 않는 시점"),
        messageFormat:"{0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor NeverReceived=new(
        id:"SYSGEN051",
        title:T("画面の知らせを受ける System が無い","No System receives the UI event","Ningún System recibe el aviso de pantalla","没有接收界面通知的 System","화면 알림을 받는 System이 없음"),
        messageFormat:T("知らせ {0} を受ける System が無いので、押しても何も起きない。Update(in {0} 知らせ) と書いた System を作る。","No System receives event {0}, so pressing does nothing. Write a System with Update(in {0} evento).","Ningún System recibe el aviso {0}, así que al pulsar no pasa nada. Cree un System con Update(in {0} aviso).","没有接收通知 {0} 的 System，按下后不会发生任何事。请编写带 Update(in {0} 通知) 的 System。","알림 {0}을(를) 받는 System이 없어 눌러도 아무 일도 일어나지 않습니다. Update(in {0} 알림)을 가진 System을 만드세요."),
        category:Category,
        defaultSeverity:DiagnosticSeverity.Warning,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor RunsEveryFrame=new(
        id:"SYSGEN052",
        title:T("毎ティックの処理が、毎フレームに移る","Per-tick processing moves to every frame","El proceso por tick pasa a ejecutarse cada fotograma","每 tick 的处理改为每帧执行","매 틱 처리가 매 프레임으로 옮겨짐"),
        messageFormat:T("{0} は画面の知らせ {1} を受けるので FrameInput で動く。知らせを受けない Update も、ティックごとではなくフレームごとに動く。別の System に分ける。このままでよければ [SystemPhase(SystemPhase.FrameInput)] を書く。","{0} receives UI event {1}, so it runs in FrameInput. An Update that does not receive events also runs per frame rather than per tick. Split it into another System. If this is intended, write [SystemPhase(SystemPhase.FrameInput)].","{0} recibe el aviso de pantalla {1}, por lo que se ejecuta en FrameInput. Un Update que no recibe avisos también se ejecuta por fotograma y no por tick. Sepárelo en otro System. Si es lo que quiere, escriba [SystemPhase(SystemPhase.FrameInput)].","{0} 接收界面通知 {1}，因此在 FrameInput 运行。不接收通知的 Update 也会按帧而不是按 tick 运行。请拆分为另一个 System。若确实需要如此，请写 [SystemPhase(SystemPhase.FrameInput)]。","{0}은(는) 화면 알림 {1}을(를) 받으므로 FrameInput에서 동작합니다. 알림을 받지 않는 Update도 틱이 아니라 프레임마다 동작합니다. 다른 System으로 나누세요. 이대로 괜찮으면 [SystemPhase(SystemPhase.FrameInput)]를 쓰세요."),
        category:Category,
        defaultSeverity:DiagnosticSeverity.Warning,
        isEnabledByDefault:true);
}
