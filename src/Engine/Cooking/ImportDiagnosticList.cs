using System.Collections.Immutable;
using System.Globalization;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Cooking;
/// <summary>
/// 取り込みの知らせを、<see cref="Maximum"/> 件まで集める。多すぎるときは、軽い知らせから省き、誤りを最後まで残す。
/// 省いたときは、最後の 1 行で、ほかに何件あるかを知らせる。その行の重さは、省いた物のうちいちばん重い知らせに合わせる。
/// </summary>
public sealed class ImportDiagnosticList{
    public const int Maximum=256;
    private readonly List<ImportDiagnostic>Items=[];
    private int Omitted;
    private ImportSeverity Heaviest;
    /// <summary>誤りが 1 件でも届いたか。</summary>
    public bool Failed{get;private set;}
    public void Add(ImportDiagnostic Diagnostic){
        this.Failed|=Diagnostic.Severity==ImportSeverity.Error;
        if(this.Items.Count<Maximum){
            this.Items.Add(Diagnostic);
            return;
        }
        this.Omitted++;
        var Lightest=this.Items.Min(static Item=>Item.Severity);
        if(Diagnostic.Severity<=Lightest){
            this.Heaviest=Heavier(this.Heaviest,Diagnostic.Severity);
            return;
        }
        this.Heaviest=Heavier(this.Heaviest,Lightest);
        this.Items.RemoveAt(this.Items.FindLastIndex(Item=>Item.Severity==Lightest));
        this.Items.Add(Diagnostic);
    }
    public ImmutableArray<ImportDiagnostic>ToImmutable(){
        if(this.Omitted==0){return [..this.Items];}
        // 最後の 1 行の場所を空けるために、いちばん軽い知らせを、もう 1 件省く。
        var Lightest=this.Items.Min(static Item=>Item.Severity);
        var Last=this.Items.FindLastIndex(Item=>Item.Severity==Lightest);
        var Count=(this.Omitted+1).ToString("N0",CultureInfo.InvariantCulture);
        return [..this.Items.Where((_,Index)=>Index!=Last),new(Heavier(this.Heaviest,Lightest),"IMP804","cge.pipeline@1",this.Items[Last].Phase,T($"知らせが多いため、ほかに {Count} 件を省きました。",$"Too many notices; {Count} more were omitted.",$"Hay demasiados avisos; se omitieron {Count} más.",$"通知过多，另省略了 {Count} 条。",$"알림이 많아 {Count}건을 더 생략했습니다."),this.Items[Last].Location)];
    }
    private static ImportSeverity Heavier(ImportSeverity A,ImportSeverity B)=>(ImportSeverity)Math.Max((byte)A,(byte)B);
}
