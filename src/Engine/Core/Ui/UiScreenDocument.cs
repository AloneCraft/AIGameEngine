using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary>字の一切れ。<see cref="Type"/> が空なら、書いてあるとおりの <see cref="Literal"/>。そうでなければ ECS の値 <c>{Type.Member}</c>。</summary>
public readonly record struct UiTemplatePart(string Literal,string Type,string Member) {
    /// <summary>繰り返しの行を表す言葉。</summary>
    public const string Row="行";
    public bool IsBinding=>this.Type.Length>0;
}
/// <summary><c>{勇者.体力}/{勇者.最大体力}</c> のような、字と ECS の値のつなぎ。</summary>
public static class UiTemplate {
    /// <summary>読めなければ <see langword="null"/> と、その理由。</summary>
    public static IReadOnlyList<UiTemplatePart>?Parse(string Text,out string Reason){
        var Parts=new List<UiTemplatePart>();
        var Offset=0;
        while(Offset<Text.Length){
            var Open=Text.IndexOfAny(['{','}'],Offset);
            if(Open<0){
                Parts.Add(new(Text[Offset..],"",""));
                break;
            }
            if(Text[Open]=='}'){
                Reason="対になる { が無い。";
                return null;
            }
            if(Open>Offset){ Parts.Add(new(Text[Offset..Open],"","")); }
            var Close=Text.IndexOfAny(['{','}'],Open+1);
            if(Close<0||Text[Close]=='{'){
                Reason="{ が閉じていない。";
                return null;
            }
            var Path=Text[(Open+1)..Close].Split('.');
            if(Path.Length>2||!Path.All(IsIdentifier)||(Path.Length==1&&Path[0]!=UiTemplatePart.Row)){
                Reason=$"{{{Text[(Open+1)..Close]}}} は値の書き方に合わない。";
                return null;
            }
            var Member="";
            if(Path.Length==2){ Member=Path[1]; }
            Parts.Add(new("",Path[0],Member));
            Offset=Close+1;
        }
        Reason="";
        return Parts;
    }
    /// <summary>C# の型と項目の名前に使えるか。</summary>
    internal static bool IsIdentifier(string Name)=>Name.Length>0&&(char.IsLetter(Name[0])||Name[0]=='_')&&Name.All(static Letter=>char.IsLetterOrDigit(Letter)||Letter=='_');
}
/// <summary>画面の部品 1 つ。</summary>
public sealed class UiPart {
    internal UiPart(UiKind Kind,string Name,SourceLocation Location,UiPart?Parent,IReadOnlyDictionary<string,UiJsonNode>Values){
        this.Kind=Kind;
        this.Name=Name;
        this.Location=Location;
        this.Parent=Parent;
        this.Values=Values;
        this.Level=1;
        for(var Owner=Parent;Owner is not null;Owner=Owner.Parent){
            if(Owner is { Kind:UiKind.Menu,IsOuterMenu:false }){ this.Level++; }
        }
        this.IsOuterMenu=Kind==UiKind.Menu&&!this.Ancestors.Any(static Owner=>Owner.Kind==UiKind.Menu);
    }
    public UiKind Kind { get; }
    public string Name { get; }
    /// <summary><c>kind</c> か、無ければ部品の <c>{</c> の場所。</summary>
    public SourceLocation Location { get; }
    public UiPart?Parent { get; }
    public IReadOnlyList<UiPart>Children { get;internal set; }=[];
    /// <summary>書いてある項目のうち、正しい物。<c>kind</c>、<c>name</c>、<c>children</c> は入れない。</summary>
    public IReadOnlyDictionary<string,UiJsonNode>Values { get; }
    /// <summary>入っているメニューの深さ。一番外側のメニューの中と、どのメニューにも入っていない部品は 1。</summary>
    public int Level { get; }
    public bool IsOuterMenu { get; }
    /// <summary>押せるか。入れ子のメニューは、開く行として押せる。</summary>
    public bool IsPressable=>this.Kind is UiKind.Item or UiKind.Toggle or UiKind.Slider||(this.Kind==UiKind.Menu&&!this.IsOuterMenu)||(this.Kind==UiKind.Text&&this.Values.ContainsKey("action"));
    /// <summary>内側から順に、この部品を入れている部品。</summary>
    public IEnumerable<UiPart>Ancestors{
        get{
            for(var Owner=this.Parent;Owner is not null;Owner=Owner.Parent){ yield return Owner; }
        }
    }
    /// <summary>自分と、中にある部品の全部。ファイルに書いた順。</summary>
    public IEnumerable<UiPart>All=>this.Children.SelectMany(static Child=>Child.All).Prepend(this);
}
/// <summary>
/// 画面の意味を書いたファイル（<c>.cgeui</c>）。何があり、押すと何が起きるかだけを持ち、色、位置、大きさ、動きは持たない。
/// 型の名前とイベントの名前が本当にあるかは、C# を知らないここでは調べない。
/// </summary>
public sealed class UiScreenDocument {
    public const string Schema="cge-ui/1";
    public const string Extension=".cgeui";
    private UiScreenDocument(UiPart Root){
        this.Root=Root;
        this.Parts=[.. Root.All];
    }
    public UiPart Root { get; }
    /// <summary>ファイルに書いた順の、全部の部品。</summary>
    public IReadOnlyList<UiPart>Parts { get; }
    public string File=>this.Root.Location.FilePath??"";
    public UiPart?Find(string Name)=>this.Parts.FirstOrDefault(Part=>Part.Name==Name);
    /// <summary>
    /// 読んで調べる。書き間違いは <paramref name="Problems"/> へ全部入れる。JSON として読めない時と、別の形式の時だけ <see langword="null"/> を返す。
    /// 書き間違いがある画面を使ってよいかは、<see cref="UiProblems.HasErrors"/> で決める。
    /// </summary>
    public static UiScreenDocument?Read(ReadOnlyMemory<byte>Utf8,string File,UiProblems Problems){
        if(UiJsonNode.Parse(Utf8,File,Problems) is not { }Json||!UiShape.IsSchema(Json,Schema,Problems)){ return null; }
        return new(new UiScreenReader(Problems).Read(Json));
    }
}
