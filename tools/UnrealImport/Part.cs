using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport;
/// <summary>UE の部品（Component）1 つ。Blueprint の書き出しとマップの書き出しで、同じ形に読む。</summary>
internal sealed partial class Part{
    internal required string Name { get; init; }
    /// <summary><c>/Script/Engine.StaticMeshComponent</c> の、点より後ろ。</summary>
    internal required string Class { get; init; }
    internal required string ClassPath { get; init; }
    internal string? Parent { get; set; }
    /// <summary>場所を持つ部品か。持たない部品（移動の計算など）は、場面には置かない。</summary>
    internal bool HasPlace { get; init; }
    internal Place Relative { get; set; }=Place.Identity;
    internal Place World { get; init; }=Place.Identity;
    internal bool Visible { get; set; }=true;
    internal string? Mesh { get; init; }
    /// <summary>この部品を持つ、置いた物。地形の画像のように、物の中にしか無い素材を読むとき使う。</summary>
    internal UnrealObject? Owner { get; set; }
    internal string?[] Materials { get; init; }=[];
    internal Place[]? Instances { get; init; }
    internal JsonElement? Light { get; init; }
    internal JsonElement? Text { get; init; }
    /// <summary>文字の並べ方のために、部品の上へずらした量（cm）。</summary>
    internal double Up { get; set; }
    /// <summary>UE の明るさの値に掛けると、正面の光度（カンデラ）になる数。</summary>
    internal double CandelaScale { get; set; }
    internal string Collision { get; init; }="";
    /// <summary>物理で動かす、と図が後から決めることのある部品か。</summary>
    internal bool MayMove { get; set; }
    /// <summary>骨のある形なら、体の全部か一部を物理で動かす、と図が後から決めることのある部品か。</summary>
    internal bool MayLimp { get; set; }
    /// <summary>歩く体（Character）の根の部品だけが持つ、歩き方の部品。</summary>
    internal Part? Movement { get; set; }
    /// <summary>歩く体の、見た目の部品か。</summary>
    internal bool IsWalkerMesh { get; set; }
    /// <summary>画面の部品なら、その見た目と置き方。</summary>
    internal JsonObject? Card { get; init; }
    /// <summary>中に別の画面の Blueprint を置いた部品なら、そのクラスの場所。</summary>
    internal string? Nested { get; init; }
    /// <summary>既定と違う値。文字のまま持つ。</summary>
    internal Dictionary<string,string> Values { get; }=new(StringComparer.Ordinal);
    private readonly List<UnrealObject> Taken=[];
    internal static Part Read(JsonElement Row){
        var ClassPath=Row.GetProperty("class").GetString()!;
        var HasRelative=Row.TryGetProperty("relative",out var Relative);
        var HasWorld=Row.TryGetProperty("world",out var World);
        return new(){
            Name=Row.GetProperty("name").GetString()!,ClassPath=ClassPath,Class=ClassPath[(ClassPath.LastIndexOf('.')+1)..],
            Parent=Text_(Row,"parent"),HasPlace=HasRelative||HasWorld,
            Relative=PlaceOf(HasRelative,Relative),World=PlaceOf(HasWorld,World),
            Visible=!Row.TryGetProperty("visible",out var Visible)||Visible.GetBoolean(),
            Mesh=Text_(Row,"mesh"),
            Materials=ReadMaterials(Row),
            Instances=ReadInstances(Row),
            Light=Element(Row,"light"),Text=Element(Row,"text"),
            Collision=Text_(Row,"collision")??"",
        };
    }
    private static Place PlaceOf(bool Has,JsonElement Value){
        if(Has){ return Place.Read(Value); }
        return Place.Identity;
    }
    private static string?[] ReadMaterials(JsonElement Row){
        if(!Row.TryGetProperty("materials",out var Items)){ return []; }
        return [.. Items.EnumerateArray().Select(static Item=>Item.GetString())];
    }
    private static Place[]? ReadInstances(JsonElement Row){
        if(!Row.TryGetProperty("instances",out var Items)){ return null; }
        return [.. Items.EnumerateArray().Select(Place.Read)];
    }
    /// <summary>並べた形の、部品から見た置き方。大きさが 0 の軸を持つ物は、書き出しの向きが失われているので、元の行列から作り直す。</summary>
    internal Place[] Spots(){
        if(this.Instances is not { } Known){ return []; }
        var Written=new Dictionary<int,string>();
        foreach(var (Index,Text) in this.Taken.SelectMany(static Item=>Item.Rows("PerInstanceSMData"))){ Written[Index]=Text; }
        return [.. Known.Select((Item,Index)=>{
            if(Item.Sx*Item.Sy*Item.Sz!=0||!Written.TryGetValue(Index,out var Text)){ return Item.RelativeTo(this.World); }
            var Rows=UnrealText.Struct(UnrealText.Struct(Text).GetValueOrDefault("Transform"));
            double[] Row(string Name){
                var Values=UnrealText.Struct(Rows.GetValueOrDefault(Name));
                return [UnrealText.Number(Values.GetValueOrDefault("X"),0),UnrealText.Number(Values.GetValueOrDefault("Y"),0),UnrealText.Number(Values.GetValueOrDefault("Z"),0)];
            }
            return Place.FromRows(Row("XPlane"),Row("YPlane"),Row("ZPlane"),Row("WPlane"));
        })];
    }
    private static JsonElement? Element(JsonElement Row,string Name){
        if(Row.TryGetProperty(Name,out var Found)){ return Found.Clone(); }
        return null;
    }
    private static string? Text_(JsonElement Row,string Name){
        if(Row.TryGetProperty(Name,out var Found)&&Found.ValueKind==JsonValueKind.String){ return Found.GetString(); }
        return null;
    }
    /// <summary>親の Blueprint で決めた値を受け継ぎ、その上に、自分に書いてある値を重ね直す。</summary>
    internal void Inherit(Part Parent){
        foreach(var (Name,Value) in Parent.Values){ this.Values[Name]=Value; }
        foreach(var Object in this.Taken){ this.Apply(Object); }
        this.MayMove|=Parent.MayMove;
        this.MayLimp|=Parent.MayLimp;
    }
    /// <summary>
    /// 物の根の部品。ほかの物にくっ付けた物では、根の親はくっ付けた先の部品で、名前が自分の部品と同じことがある。
    /// どれが根かは、UE の書き出しに書いてある。書いていない物だけ、親の名前で見分ける。
    /// </summary>
    internal static Part? RootOf(List<Part> Parts,UnrealObject? Values){
        if(Values?.Get("RootComponent") is { } Known&&Parts.Find(Item=>Item.Name==Known.Trim('"')) is { } Written){ return Written; }
        var Names=Parts.Select(static Item=>Item.Name).ToHashSet(StringComparer.Ordinal);
        return Parts.Find(Item=>Item.Parent is null||!Names.Contains(Item.Parent));
    }
    /// <summary>歩く体なら、根と見た目の部品に印を付ける。UE の Character は、カプセルの寸法と当たりの既定が、ただのカプセルと違う。</summary>
    internal static void MarkWalker(Part? Movement,Part Root,IEnumerable<Part> Parts){
        if(Movement is null||Root.Class!="CapsuleComponent"){ return; }
        Root.Movement=Movement;
        Root.MayMove=true;
        Root.Values.TryAdd("CapsuleRadius","34");
        Root.Values.TryAdd("CapsuleHalfHeight","88");
        foreach(var Part in Parts){ Part.IsWalkerMesh|=Part.Name=="Mesh"&&Part.Class=="SkeletalMeshComponent"; }
    }
    private void Apply(UnrealObject Object){
        Inherited.Apply(this.Values,Object);
        // 並べる図は、部品の中のもう 1 つの物（PCGGraphInstance）が指す。
        if(this.Class=="PCGComponent"&&Object.Children.Select(static Item=>Item.Get("Graph")).LastOrDefault(static Item=>Item is not null) is { } Graph){ this.Values["Graph"]=Graph; }
    }
    internal void Take(UnrealObject? Object){
        if(Object is null){ return; }
        this.Taken.Add(Object);
        this.Apply(Object);
        if(UnrealText.Bool(this.Values.GetValueOrDefault("bHiddenInGame"),false)){ this.Visible=false; }
    }
    [GeneratedRegex("Name=\"([^\"]+)\",TypeDefHandle=[^)]*\\)\\), \\(DataInterface=\"[^']*'([^']+)'\"")]private static partial Regex Overridden();
    /// <summary>粒子の部品が、値として渡している体。値の名前と、置いた物の名前。</summary>
    internal IEnumerable<(string Parameter,string Actor)> Bodies(){
        foreach(Match Found in Overridden().Matches(this.Value("InstanceParameterOverrides")??"")){
            var Body=this.Taken.SelectMany(static Item=>Item.Children).LastOrDefault(Item=>Item.Name==Found.Groups[2].Value&&Item.Get("SoftSourceActor") is not null)?.Get("SoftSourceActor");
            if(Body is not null){ yield return (Found.Groups[1].Value,UnrealText.Unquote(Body).Split('.')[^1]); }
        }
    }
    internal string? Value(string Name)=>this.Values.GetValueOrDefault(Name);
    internal double Number(string Name,double Fallback)=>UnrealText.Number(this.Value(Name),Fallback);
}
/// <summary>場面の物 1 つに付ける部品。型の名前と、値。</summary>
internal sealed class Pieces{
    internal List<(string Type,JsonObject Members)> Items { get; }=[];
    /// <summary>置き方と名前の印のほかに、何も無いか。</summary>
    internal bool Bare=>this.Items.TrueForAll(static Item=>Item.Type==Convert.TransformType||Item.Type.EndsWith(".UE.UE部品",StringComparison.Ordinal));
    /// <summary>UE では 1 つの部品だが、エンジンでは子の物に分ける部分（体に付いた布）。</summary>
    internal List<(string Name,Pieces Pieces)> Under { get; }=[];
    internal void Add(string Type,JsonObject? Members=null)=>this.Items.Add((Type,Members??[]));
    /// <summary><see cref="Under"/> の物の番号。親の番号から決まる。</summary>
    internal static string UnderId(string Parent,string Name)=>UnrealImport.Source.Id(Parent+":"+Name);
    /// <summary><see cref="Under"/> を、子の並びにする。</summary>
    internal IEnumerable<JsonNode> UnderNodes(string Parent)=>this.Under.Select(Item=>Item.Pieces.Node(UnderId(Parent,Item.Name),Item.Name));
    internal JsonNode Node(string Id,string Name)=>new JsonObject{ ["id"]=Id,["name"]=Name,["components"]=this.ToJson(),["children"]=new JsonArray([.. this.UnderNodes(Id)]) };
    internal JsonArray ToJson()=>[.. this.Items.Select(static Item=>(JsonNode)new JsonObject{ ["type"]=Item.Type,["members"]=Item.Members.DeepClone() })];
}
