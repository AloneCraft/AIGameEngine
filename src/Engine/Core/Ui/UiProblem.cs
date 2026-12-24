using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary>画面ファイルと見た目ファイルで見つかる、書き間違いの種類。</summary>
public enum UiProblemKind:byte {
    /// <summary>JSON として読めない。UTF-8 でない場合も含む。</summary>
    BrokenJson,
    /// <summary>形式の名前（<c>schema</c>）が違う。</summary>
    WrongSchema,
    /// <summary>同じ鍵が 1 つの所に 2 回ある。</summary>
    DuplicateKey,
    /// <summary>知らない言葉（項目、種類、状態、値の名前）。</summary>
    UnknownWord,
    /// <summary>言葉は正しいが、そこには書けない。</summary>
    Misplaced,
    /// <summary>要る項目が無い。</summary>
    MissingEntry,
    /// <summary>値の型、範囲、形が違う。</summary>
    WrongValue,
    /// <summary>画面の中か、画面全体の飾りの中で、同じ名前が 2 回ある。</summary>
    DuplicateName,
    /// <summary>部品の置き方の決まりに合わない。</summary>
    Placement,
    /// <summary>同じメニューの中で <c>access</c> が重なる。</summary>
    DuplicateAccess,
    /// <summary>状態の差には書けない物、または状態の差にだけ書ける物。</summary>
    WrongState,
    /// <summary><c>every</c> を書けない所の <c>every</c>。</summary>
    WrongEvery,
    /// <summary>指した名前（<c>$</c> の値、部品、飾り、メニュー）が無い。</summary>
    UnknownName,
    /// <summary>印の絵が見た目に無い。</summary>
    MissingIcon,
    /// <summary>単位の書き方が見た目に無い。</summary>
    MissingUnit,
    /// <summary>画面で使う種類の鍵が見た目に無い。</summary>
    MissingRule,
    /// <summary>出す字が、字体に無い。</summary>
    MissingGlyph,
    /// <summary>縁取りが、字体の持つ幅より太い。</summary>
    ThickOutline,
    /// <summary>同じ層の飾りの順が重なる。</summary>
    DuplicateOrder,
    /// <summary>時間割の最後の鍵が、元の値に戻らない。</summary>
    ClipEnd,
    /// <summary>土台にできない見た目ファイル。</summary>
    WrongBase,
    /// <summary>ファイルが無い。</summary>
    MissingFile,
    /// <summary>書いてあるが、使われない。警告にする。</summary>
    Unused,
}
/// <summary>見つけた書き間違い 1 つ。<paramref name="Fix"/> は、正しい書き方か、近い言葉。</summary>
public sealed record UiProblem(UiProblemKind Kind,DiagnosticSeverity Severity,SourceLocation Location,string Message,string Fix) {
    public override string ToString()=>$"{this.Location}: {this.Severity} {this.Kind}: {this.Message} {this.Fix}";
}
/// <summary>見つけた書き間違いの入れ物。同じ物は 1 つにまとめ、ファイル、行、列の順に返す。</summary>
public sealed class UiProblems {
    private readonly HashSet<UiProblem>Found=[];
    public bool HasErrors { get;private set; }
    public IReadOnlyList<UiProblem>Items=>[.. this.Found.OrderBy(static Item=>Item.Location.FilePath,StringComparer.Ordinal).ThenBy(static Item=>Item.Location.Line).ThenBy(static Item=>Item.Location.Column).ThenBy(static Item=>Item.Kind).ThenBy(static Item=>Item.Message,StringComparer.Ordinal)];
    public void Error(UiProblemKind Kind,SourceLocation Location,string Message,string Fix){
        this.HasErrors=true;
        this.Found.Add(new(Kind,DiagnosticSeverity.Error,Location,Message,Fix));
    }
    public void Warning(UiProblemKind Kind,SourceLocation Location,string Message,string Fix)=>this.Found.Add(new(Kind,DiagnosticSeverity.Warning,Location,Message,Fix));
}
