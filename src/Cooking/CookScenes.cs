using System.Text.Json;
using AIGameEngine.SceneAnalysis.Json;
namespace AIGameEngine.Cooking;
/// <summary>
/// 場面を読む調理処理のための、ゲームの場面の一覧。中に置いた場面(<c>scene</c>、<c>overrides</c>、<c>removeComponents</c>)を、ゲームのビルドと同じ規則で展開して渡す。
/// 調理処理は場面のファイルを直接読まず、必ずここから読む。直接読むと、置いた場面の中の物が抜ける。
/// </summary>
/// <param name="ProjectDirectory">ゲームのプロジェクトのフォルダ。<c>Scenes</c>と<c>Plugins/&lt;名前&gt;/Scenes</c>を探す。</param>
public sealed class CookScenes(string ProjectDirectory) {
    /// <summary>展開した場面は、書いてある場面より深くなる。</summary>
    private static readonly JsonDocumentOptions Options=new() { AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=512 };
    /// <summary>覚えておく展開結果の合計の文字数。超えたら忘れて、次に要るときに作り直す。</summary>
    private const long MaximumExpanded=64L<<20;
    private readonly Dictionary<string,(string Text,string[]Problems)>Expanded=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string>RawTexts=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,SceneJsonValue>Parsed=new(StringComparer.OrdinalIgnoreCase);
    private SceneJsonValue Parse(string Path,string Text){
        if(this.Parsed.TryGetValue(Path,out var Known)){ return Known; }
        var Result=SceneJsonReader.Parse(Text);
        this.Parsed.Add(Path,Result);
        return Result;
    }
    private long ExpandedLength;
    private SceneJsonLibrary?Library;
    private List<(string Path,string Name,HashSet<string>Places)>?Placing;
    /// <summary>ほかの場面を置いているか、受け継いでいるか。文字だけを見るので、そうでないのに true になることがある。</summary>
    public static bool UsesScenes(string Text)=>Text.Contains("\"scene\"",StringComparison.Ordinal);
    /// <summary>ゲームの<c>Scenes</c>にある場面の絶対パス。名前順。</summary>
    public IEnumerable<string> Files=>Json(Path.Combine(ProjectDirectory,"Scenes"));
    /// <summary>展開した場面を読む。読めないファイルは <see cref="JsonException"/> か <see cref="IOException"/> にする。</summary>
    /// <param name="Problems">展開できなかった場所の説明。ゲームのビルドも同じ誤りを報告する。</param>
    public JsonDocument Read(string ScenePath,ICollection<string>?Problems=null)=>JsonDocument.Parse(this.Expand(Path.GetFullPath(ScenePath),Problems),Options);
    /// <summary>
    /// <paramref name="ScenePath"/>を中に置くか受け継ぐ、ゲームの<c>Scenes</c>の場面。間にほかの場面をはさむ物も含む。
    /// 同じ名前の出力を両方の場面が作るとき、どちらが書くかを決めるのに使う。
    /// </summary>
    public IReadOnlyList<string> PlacedBy(string ScenePath){
        var Input=Path.GetFullPath(ScenePath);
        this.Placing??=[..this.ReadPlacing()];
        if(this.NameOf(Input) is not { }Name){ return []; }
        HashSet<string>Reached=new(StringComparer.Ordinal) { Name };
        List<string>Found=[];
        for(var Changed=true;Changed;){
            Changed=false;
            foreach(var Scene in this.Placing){
                if(Reached.Contains(Scene.Name)||!Scene.Places.Overlaps(Reached)){ continue; }
                Reached.Add(Scene.Name);
                Found.Add(Scene.Path);
                Changed=true;
            }
        }
        var Own=Path.GetFullPath(Path.Combine(ProjectDirectory,"Scenes"))+Path.DirectorySeparatorChar;
        return [..Found.Where(Scene=>Scene.StartsWith(Own,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)];
    }
    /// <summary>
    /// <paramref name="Value"/>の名前の出力を、代わりに書く場面。自分で書くなら null。
    /// 部品として置かれる場面は、同じ名前の部品を持つ、置いた側の場面に任せる。置いた側だけが、周りの物と、置いた時に変えた値を知っているからである。
    /// 起動シーン(<c>startupOrder</c>つき)は、置かれていても自分で書く。
    /// </summary>
    /// <param name="ComponentType">出力の名前を決める部品の型。</param>
    /// <param name="Member">名前を書くメンバー。書いていなければ<paramref name="Default"/>。</param>
    public string?WriterInstead(string ScenePath,string ComponentType,string Member,string Default,string Value){
        var Placing=this.PlacedBy(ScenePath);
        if(Placing.Count==0){ return null; }
        using(var Own=this.Read(ScenePath)){
            if(Own.RootElement.TryGetProperty("startupOrder",out _)){ return null; }
        }
        foreach(var Scene in Placing){
            using var Document=this.Read(Scene);
            if(Document.RootElement.TryGetProperty("root",out var Root)&&Names(Root,ComponentType,Member,Default).Contains(Value,StringComparer.Ordinal)){ return Scene; }
        }
        return null;
    }
    private static IEnumerable<string> Names(JsonElement Node,string ComponentType,string Member,string Default){
        if(Node.ValueKind!=JsonValueKind.Object){ yield break; }
        foreach(var Component in Items(Node,"components")){
            if(Component.ValueKind!=JsonValueKind.Object||!Component.TryGetProperty("type",out var Type)||Type.ValueKind!=JsonValueKind.String||Type.GetString()!=ComponentType){ continue; }
            if(Component.TryGetProperty("members",out var Members)&&Members.ValueKind==JsonValueKind.Object&&Members.TryGetProperty(Member,out var Name)&&Name.ValueKind==JsonValueKind.String){
                yield return Name.GetString()!;
            } else {
                yield return Default;
            }
        }
        foreach(var Child in Items(Node,"children")){
            foreach(var Name in Names(Child,ComponentType,Member,Default)){ yield return Name; }
        }
    }
    private static IEnumerable<JsonElement> Items(JsonElement Node,string Key){
        if(!Node.TryGetProperty(Key,out var List)||List.ValueKind!=JsonValueKind.Array){ return []; }
        return List.EnumerateArray();
    }
    private string ReadRawText(string FullPath){
        if(this.RawTexts.TryGetValue(FullPath,out var Cached)){
            return Cached;
        }
        var Text=File.ReadAllText(FullPath);
        this.RawTexts[FullPath]=Text;
        return Text;
    }
    private string Expand(string ScenePath,ICollection<string>?Problems){
        if(this.Expanded.TryGetValue(ScenePath,out var Known)){
            foreach(var Problem in Known.Problems){ Problems?.Add(Problem); }
            return Known.Text;
        }
        var Text=this.ReadRawText(ScenePath);
        if(!UsesScenes(Text)){ return Text; }
        this.Library??=SceneJsonLibrary.Build(this.AllFiles().Select(Scene=>new KeyValuePair<string,string>(Scene,this.ReadRawText(Scene))),File=>this.Parse(File.Key,File.Value));
        try {
            List<string>Found=[];
            var Result=SceneJsonComposer.ComposeText(Text,this.Parse(ScenePath,Text),this.Library,(_,_,Message)=>Found.Add(Message));
            foreach(var Problem in Found){ Problems?.Add(Problem); }
            if(this.ExpandedLength+Result.Length>MaximumExpanded){
                this.Expanded.Clear();
                this.ExpandedLength=0;
            }
            this.Expanded[ScenePath]=(Result,[..Found]);
            this.ExpandedLength+=Result.Length;
            return Result;
        }
        catch(SceneJsonException Exception){
            throw new JsonException(Exception.Message,Exception);
        }
    }
    private IEnumerable<(string Path,string Name,HashSet<string>Places)>ReadPlacing(){
        foreach(var Scene in this.AllFiles()){
            var Text=this.ReadRawText(Scene);
            if(!UsesScenes(Text)){ continue; }
            SceneJsonValue Document;
            try { Document=this.Parse(Scene,Text); }
            catch(SceneJsonException){ continue; }
            if(SceneJsonLibrary.NameOf(Document) is not { }Name||Document.Get("root") is not { }Root){ continue; }
            HashSet<string>Places=new(StringComparer.Ordinal);
            Collect(Root,Places);
            if(Places.Count>0){ yield return (Scene,Name,Places); }
        }
    }
    private static void Collect(SceneJsonValue Node,HashSet<string>Places){
        if(Node.Kind!=SceneJsonKind.Object){ return; }
        if(Node.Get("scene") is { Kind:SceneJsonKind.String,Text:{ }Name }){ Places.Add(Name); }
        foreach(var Key in (string[])["children","overrides"]){
            if(Node.Get(Key) is not { Kind:SceneJsonKind.Array }List){ continue; }
            foreach(var Item in List.Items){ Collect(Item,Places); }
        }
    }
    private string?NameOf(string Path){
        try { return SceneJsonLibrary.NameOf(this.Parse(Path,this.ReadRawText(Path))); }
        catch(SceneJsonException){ return null; }
    }
    private IEnumerable<string> AllFiles(){
        foreach(var Scene in this.Files){ yield return Scene; }
        var Plugins=Path.Combine(ProjectDirectory,"Plugins");
        if(!Directory.Exists(Plugins)){ yield break; }
        foreach(var Plugin in Directory.EnumerateDirectories(Plugins).Order(StringComparer.Ordinal)){
            foreach(var Scene in Json(Path.Combine(Plugin,"Scenes"))){ yield return Scene; }
        }
    }
    private static IEnumerable<string> Json(string Folder){
        if(!Directory.Exists(Folder)){ return []; }
        return Directory.EnumerateFiles(Folder,"*.json",SearchOption.AllDirectories).Select(Path.GetFullPath).Order(StringComparer.Ordinal);
    }
}
