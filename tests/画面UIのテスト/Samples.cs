using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>見本のファイルの場所と、試験で使う読み方。</summary>
internal static class Samples{
    internal static readonly string Repository=FindRepository();
    /// <summary><c>Assets/</c> を持つ、見本のゲームのフォルダー。</summary>
    internal static readonly string Project=Path.Combine(Repository,"tests","画面UIのテスト","見本");
    internal static string PathOf(string Name)=>Path.Combine(Project,"Assets","UI",Name);
    internal static string Text(string Name)=>File.ReadAllText(PathOf(Name));

    internal static UiScreenDocument Screen(string Json){
        var Problems=new UiProblems();
        var Result=UiScreenDocument.Read(Encoding.UTF8.GetBytes(Json),"画面.cgeui",Problems);
        Assert.Empty(Problems.Items);
        return Result!;
    }
    internal static UiLook Look(string Json,string?Base=null){
        var Problems=new UiProblems();
        var Result=UiLook.Read(Encoding.UTF8.GetBytes(Json),"見た目.cgeuitheme",_=>{
            if(Base is null){ return null; }
            return Encoding.UTF8.GetBytes(Base);
        },Problems);
        Assert.Empty(Problems.Items);
        return Result!;
    }
    /// <summary>項目の順番だけを、種から決まる順に入れ替える。並び（<c>[...]</c>）の順は意味があるので変えない。</summary>
    internal static JsonNode?Shuffle(JsonNode?Node,Random Random){
        switch(Node){
            case JsonObject Owner:{
                var Names=Owner.Select(Item=>Item.Key).ToArray();
                Random.Shuffle(Names);
                var Result=new JsonObject();
                foreach(var Name in Names){ Result.Add(Name,Shuffle(Owner[Name],Random)); }
                return Result;
            }
            case JsonArray List:return new JsonArray([.. List.Select(Item=>Shuffle(Item,Random))]);
            default:return Node?.DeepClone();
        }
    }
    /// <summary>
    /// 値を 1 つずつ、意味の無い <c>{"?":"?"}</c> に置き換えた JSON を全部作る。<c>Line</c> は置き換えた値の行。1 行に 1 つの値だけを書くので、行で場所が決まる。
    /// </summary>
    internal static IEnumerable<(string Json,int Line,string Path)>Broken(string Json){
        var Paths=new List<string>();
        void Collect(JsonNode?Node){
            if(Node is null){ return; }
            Paths.Add(Node.GetPath());
            if(Node is JsonObject Owner){ foreach(var(_,Value)in Owner){ Collect(Value); } }
            if(Node is JsonArray List){ foreach(var Item in List){ Collect(Item); } }
        }
        Collect(JsonNode.Parse(Json));
        for(var Index=1;Index<Paths.Count;Index++){
            var Count=0;
            JsonNode?Replace(JsonNode?Node){
                if(Node is not null&&Count++==Index){ return new JsonObject{["?"]="?"}; }
                return Node switch{
                    JsonObject Owner=>new JsonObject(Owner.Select(Member=>KeyValuePair.Create(Member.Key,Replace(Member.Value)))),
                    JsonArray List=>new JsonArray([.. List.Select(Replace)]),
                    _=>Node?.DeepClone(),
                };
            }
            var Text=Replace(JsonNode.Parse(Json))!.ToJsonString(new(){WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
            yield return (Text,Text.Split('\n').ToList().FindIndex(Line=>Line.Contains("\"?\"")),Paths[Index]);
        }
    }
    /// <summary>項目の順番によらない書き方。</summary>
    internal static string Canonical(UiJsonNode Node){
        static JsonNode?Sort(JsonNode?Item)=>Item switch{
            JsonObject Owner=>new JsonObject(Owner.OrderBy(Member=>Member.Key,StringComparer.Ordinal).Select(Member=>KeyValuePair.Create(Member.Key,Sort(Member.Value)))),
            JsonArray List=>new JsonArray([.. List.Select(Sort)]),
            _=>Item?.DeepClone(),
        };
        return Sort(JsonNode.Parse(Node.ToJson()))?.ToJsonString()??"null";
    }
    private static string FindRepository(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){ return Folder.FullName; }
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx のあるフォルダーが見つからない。");
    }
}
