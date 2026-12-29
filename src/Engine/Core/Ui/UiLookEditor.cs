namespace CSharpGameEngine.Ui;
/// <summary>
/// 見た目ファイル 1 つの編集。間違いが増える変更は受け付けず、理由と場所を返す。
/// 書くのは自分のファイルだけで、土台（<c>base</c>）は変えない。土台から来た値を直すと、自分のファイルに同じ鍵が足される。
/// </summary>
public sealed class UiLookEditor {
    private readonly Func<string,ReadOnlyMemory<byte>?>ReadBase;
    public UiLookEditor(UiTextDocument Document,Func<string,ReadOnlyMemory<byte>?>ReadBase){
        this.Document=Document;
        this.ReadBase=ReadBase;
    }
    public UiTextDocument Document { get; }
    /// <summary>今の中身の見た目。読めなければ <see langword="null"/>。</summary>
    public UiLook?Look()=>UiLook.Read(this.Document.Current,this.Document.File,this.ReadBase,new UiProblems());
    /// <returns>受け付けたら空。断ったら、その変更で増える間違い。中身は変わらない。</returns>
    public IReadOnlyList<UiProblem>TrySet(string Json,params object[]Path)=>this.Try(Copy=>Copy.Set(Json,Path));
    /// <returns>受け付けたら空。断ったら、その変更で増える間違い。</returns>
    public IReadOnlyList<UiProblem>TryInsert(string Json,params object[]Path)=>this.Try(Copy=>Copy.Insert(Json,Path));
    /// <returns>受け付けたら空。断ったら、その変更で増える間違い。</returns>
    public IReadOnlyList<UiProblem>TryRemove(params object[]Path)=>this.Try(Copy=>Copy.Remove(Path));
    private IReadOnlyList<UiProblem>Try(Action<UiTextDocument>Change){
        var Copy=new UiTextDocument(this.Document.Current,this.Document.File);
        Change(Copy);
        var Before=this.Errors(this.Document.Current).Select(Key).ToHashSet();
        var Added=this.Errors(Copy.Current).Where(Item=>!Before.Contains(Key(Item))).ToArray();
        if(Added.Length==0){ this.Document.Replace(Copy.Current); }
        return Added;
    }
    private IEnumerable<UiProblem>Errors(byte[]Utf8){
        var Problems=new UiProblems();
        UiLook.Read(Utf8,this.Document.File,this.ReadBase,Problems);
        return Problems.Items.Where(static Item=>Item.Severity==CSharpGameEngine.Core.DiagnosticSeverity.Error);
    }
    /// <summary>直すと行がずれるので、行と列は比べない。</summary>
    private static (UiProblemKind,string,string)Key(UiProblem Item)=>(Item.Kind,Item.Location.FilePath??"",Item.Message);
}
