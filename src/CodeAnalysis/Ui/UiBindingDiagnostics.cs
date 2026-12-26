using Microsoft.CodeAnalysis;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>画面ファイル（<c>.cgeui</c>）と C# の間の間違い。画面を書く人が読むので、<c>cge ui check</c> と同じ日本語で書く。</summary>
internal static class UiBindingDiagnostics {
    private const string Category="CSharpGameEngine.Entities.CodeGen";
    internal static readonly DiagnosticDescriptor WrongValue=new(
        id:"SYSGEN048",
        title:"画面の値が C# に合わない",
        messageFormat:"{0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor WrongEvent=new(
        id:"SYSGEN049",
        title:"画面の知らせが C# に合わない",
        messageFormat:"{0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor MissedInTicks=new(
        id:"SYSGEN050",
        title:"画面の知らせが届かない時期",
        messageFormat:"{0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor NeverReceived=new(
        id:"SYSGEN051",
        title:"画面の知らせを受ける System が無い",
        messageFormat:"知らせ {0} を受ける System が無いので、押しても何も起きない。Update(in {0} 知らせ) と書いた System を作る。",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Warning,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor RunsEveryFrame=new(
        id:"SYSGEN052",
        title:"毎ティックの処理が、毎フレームに移る",
        messageFormat:"{0} は画面の知らせ {1} を受けるので FrameInput で動く。知らせを受けない Update も、ティックごとではなくフレームごとに動く。別の System に分ける。このままでよければ [SystemPhase(SystemPhase.FrameInput)] を書く。",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Warning,
        isEnabledByDefault:true);
}
