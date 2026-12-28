using System.Text;
using System.Text.Json;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui.Cli;
#pragma warning disable CS0618 // UiTheme は次の版で無くなる。それまでは、前の形式の値も調べる。
/// <summary>前の形式 <c>cge-ui-theme/1</c> の検査。<see cref="UiTheme"/> が読めない値を、行を付けて返す。次の版で、形式と一緒に消す。</summary>
internal static class UiOldLook {
    /// <summary>画面ファイルに当てている時の誤りと、当てていない時の警告。</summary>
    internal const string Message=$"前の形式 {UiTheme.Schema} は使えない。",Warning=$"前の形式 {UiTheme.Schema} は、次の版で使えなくなる。";
    internal const string Fix=$"{UiLook.Schema} の形に書き直す。項目ごとの移し方は、エンジンの Document/ゲーム画面のUI/前の部品から移す/lv2.md。";
    /// <summary>前の形式なら、<c>schema</c> の場所。</summary>
    internal static SourceLocation?Find(ReadOnlyMemory<byte>Utf8,string File){
        if(UiJsonNode.Parse(Utf8,File,new())?.Find("schema") is { Kind:JsonValueKind.String,Text:UiTheme.Schema }Schema){ return Schema.Location; }
        return null;
    }
    internal static void Check(ReadOnlyMemory<byte>Utf8,string File,UiProblems Problems){
        // UiTheme は間違いの場所を持たないので、1 項目だけの見た目を作って読ませ、断られた項目の行を使う。
        foreach(var Member in UiJsonNode.Parse(Utf8,File,Problems)?.Members??[]){
            if(Member.Name=="schema"){ continue; }
            var One=$"{{\"schema\":\"{UiTheme.Schema}\",{JsonSerializer.Serialize(Member.Name)}:{Member.Value.ToJson()}}}";
            try { UiTheme.Parse(Encoding.UTF8.GetBytes(One)); }
            catch(FormatException Failure){ Problems.Error(UiProblemKind.WrongValue,Member.Value.Location,$"\"{Member.Name}\" の値 {Member.Value.ToJson()} を読めない。",Failure.Message); }
        }
    }
}
