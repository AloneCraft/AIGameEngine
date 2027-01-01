using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccQuestTests{
    private static DccQuestNode Node(string Id,DccQuestNodeKind Kind,string Needs="",string Sets="")=>new(){Id=Id,Title=Id,Kind=Kind,RequiredFlag=Needs,SetFlag=Sets};
    private static DccQuestGraphRecipe Graph(DccQuestNode[] Nodes,params (string From,string To)[] Ways)=>new(){Name="試し",Nodes=[..Nodes],Edges=[..Ways.Select(static Way=>new DccQuestEdge(Way.From,Way.To))]};

    [Fact]
    public void Audit(){
        {
            //見本は、どちらの終わりにも着ける
            foreach(var Preset in new[]{"main_quest","branch_mystery"}){
                var Report=DccQuestGraphAnalyzer.Audit(DccQuestGraphRecipe.CreatePreset(Preset));
                Assert.True(Report.Passed,Report.Summary+string.Join('/',Report.Problems.Select(static Problem=>Problem.Text)));
                Assert.Equal(Report.EndingCount,Report.ReachableEndingCount);
            }
        }
        {
            //道のない節と、誰も立てない旗
            var Recipe=DccQuestGraphRecipe.CreatePreset();
            Recipe.Nodes.Add(Node("orphan",DccQuestNodeKind.Dialogue,"missing_flag"));
            var Report=DccQuestGraphAnalyzer.Audit(Recipe);
            Assert.False(Report.Passed);
            Assert.Contains("orphan",Report.UnreachableNodeIds);
            Assert.Contains("missing_flag",Report.UndefinedFlags);
        }
        {
            //旗を立てずに来られる道があると、そこで止まる
            var Recipe=Graph([Node("a",DccQuestNodeKind.Start),Node("b",DccQuestNodeKind.Dialogue,Sets:"鍵"),Node("c",DccQuestNodeKind.Dialogue),Node("d",DccQuestNodeKind.Ending,"鍵")],("a","b"),("a","c"),("b","c"),("c","d"));
            var Report=DccQuestGraphAnalyzer.Audit(Recipe);
            Assert.Equal(["c"],Report.DeadlockNodeIds);
            Assert.Equal(1,Report.ReachableEndingCount);
            //ゲームが立てる旗なら、止まらない
            Recipe.OutsideFlags.Add("鍵");
            Assert.True(DccQuestGraphAnalyzer.Audit(Recipe).Passed);
        }
        {
            //回り続けるだけの道
            var Report=DccQuestGraphAnalyzer.Audit(Graph([Node("a",DccQuestNodeKind.Start),Node("b",DccQuestNodeKind.Dialogue),Node("c",DccQuestNodeKind.Dialogue),Node("d",DccQuestNodeKind.Ending)],("a","b"),("b","c"),("c","b"),("a","d")));
            Assert.Equal(["b","c"],Report.EndlessNodeIds.Order());
            Assert.Empty(Report.DeadlockNodeIds);
        }
        {
            //条件の節は上の道を先に通るので、下の道だけが要る節へは着けない
            var Report=DccQuestGraphAnalyzer.Audit(Graph([Node("a",DccQuestNodeKind.Start),Node("b",DccQuestNodeKind.Condition),Node("c",DccQuestNodeKind.Ending),Node("d",DccQuestNodeKind.Ending)],("a","b"),("b","c"),("b","d")));
            Assert.Equal(["d"],Report.UnreachableNodeIds);
        }
        {
            //始まりがない、空、同じ番号
            Assert.False(DccQuestGraphAnalyzer.Audit(Graph([])).Passed);
            Assert.False(DccQuestGraphAnalyzer.Audit(Graph([Node("a",DccQuestNodeKind.Ending)])).Passed);
            Assert.False(DccQuestGraphAnalyzer.Audit(Graph([Node("a",DccQuestNodeKind.Start),Node("a",DccQuestNodeKind.Ending)],("a","a"))).Passed);
        }
    }

    [Fact]
    public void ExportToDialogueScript(){
        var Recipe=DccQuestGraphRecipe.CreatePreset();
        var Script=DccQuestGraphAnalyzer.ExportToDialogueScript(Recipe);
        Assert.NotEmpty(Script.Lines);
        //訳していない英語を、訳したように見せない
        Assert.All(Script.Lines,static Line=>Assert.Equal("",Line.TextEn));
        //せりふのない節からは作らない
        Recipe.Nodes.Add(Node("silent",DccQuestNodeKind.Dialogue));
        Assert.Throws<InvalidOperationException>(()=>DccQuestGraphAnalyzer.ExportToDialogueScript(Recipe,"silent"));
    }

    [Fact]
    public void Edits(){
        var Recipe=DccQuestGraphRecipe.CreateEmpty("新しい話");
        Assert.True(DccQuestGraphAnalyzer.Audit(Recipe).Passed);
        var Choice=DccQuestEdits.AddNode(Recipe,DccQuestNodeKind.Choice,10,20);
        Assert.Throws<InvalidOperationException>(()=>DccQuestEdits.AddNode(Recipe,DccQuestNodeKind.Start,0,0));
        var Way=DccQuestEdits.Connect(Recipe,"node1",Choice.Id);
        DccQuestEdits.Connect(Recipe,Choice.Id,"node2");
        Assert.Throws<InvalidOperationException>(()=>DccQuestEdits.Connect(Recipe,"node1",Choice.Id));
        Assert.Throws<InvalidOperationException>(()=>DccQuestEdits.Connect(Recipe,"node2",Choice.Id));
        Way=DccQuestEdits.Relabel(Recipe,Way,"森へ");
        DccQuestEdits.MoveUp(Recipe,Way);
        Assert.Equal("森へ",Recipe.Edges[0].ChoiceLabel);
        //保存して読み直しても同じ
        Assert.Equal(Recipe.ToJson(),DccQuestGraphRecipe.ReadJson(Recipe.ToJson()).ToJson());
        DccQuestEdits.RemoveNode(Recipe,Choice.Id);
        Assert.Equal(2,Recipe.Nodes.Count);
        Assert.Single(Recipe.Edges);
        //番号は、残っている物と重ならない
        Assert.Equal("node3",DccQuestEdits.AddNode(Recipe,DccQuestNodeKind.Ending,0,0).Id);
    }

    [Fact]
    public void SaveAndPlace(){
        using var Folder=new TemporaryFolder();
        var Recipe=DccQuestGraphRecipe.CreatePreset("main_quest","古い \"神殿\"");
        var Saved=DccAssetBridge.SaveQuestGraphAsset(Folder.Path,Recipe);
        Assert.Equal(Recipe.ToJson(),DccQuestGraphRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        Assert.All(Saved.SidecarRelativePaths,Relative=>Assert.True(File.Exists(Path.Combine(Folder.Path,Relative))));
        //保存し直せる。手で直した C# は上書きしない
        DccAssetBridge.SaveQuestGraphAsset(Folder.Path,Recipe);
        var Source=Path.Combine(Folder.Path,Saved.SidecarRelativePaths[0]);
        File.AppendAllText(Source,"// 手で足した行\n");
        Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveQuestGraphAsset(Folder.Path,Recipe));
        Assert.Contains("手で足した行",File.ReadAllText(Source));
        //置き直しても増えず、人が変えた値が残る
        var First=DccQuestScene.Place(TestScenes.Empty(),Recipe,Folder.Path,out var Note);
        var Edited=First.Text.Replace("\"ReadSeconds\": 4","\"ReadSeconds\": 9");
        Assert.NotEqual(First.Text,Edited);
        var Second=DccQuestScene.Place(TestScenes.Of(Edited),Recipe,Folder.Path,out _);
        Assert.Equal(First.Id,Second.Id);
        Assert.Contains("\"ReadSeconds\": 9",Second.Text);
        Assert.Single(JsonNode.Parse(Second.Text)!["root"]!["children"]!.AsArray());
        //字体がなければ知らせ、後で入れて置き直すと付く
        Assert.Contains("字体",Note);
        Directory.CreateDirectory(Path.Combine(Folder.Path,"Assets"));
        File.WriteAllBytes(Path.Combine(Folder.Path,"Assets","jp.cgefont"),[]);
        var Third=DccQuestScene.Place(TestScenes.Of(Second.Text),Recipe,Folder.Path,out Note);
        Assert.Contains("\"Font\": \"Assets/jp.cgefont\"",Third.Text);
        //ゲームの字体に無い字があれば、その字を知らせる
        Assert.Contains("賢",Note);
        //エンジンの場所が分かれば、日本語の字体と許諾の文をゲームに写す
        var Fourth=DccQuestScene.Place(TestScenes.Empty(),Recipe,Folder.Path,out Note,DccUiHudTests.Engine);
        Assert.Equal("",Note);
        Assert.Contains("\"Font\": \"Assets/Fonts/NotoSansJP.cgefont\"",Fourth.Text);
        Assert.Equal(2,Directory.GetFiles(Path.Combine(Folder.Path,"Assets","Fonts")).Length);
    }
}

/// <summary>試験が終わると消えるフォルダー。</summary>
internal sealed class TemporaryFolder:IDisposable{
    public string Path{get;}=Directory.CreateTempSubdirectory("aige-dcc-").FullName;
    public void Dispose()=>Directory.Delete(this.Path,true);
}

internal static class TestScenes{
    internal static Document Of(string Text)=>new("Scenes/Main.json",Text,"");
    internal static Document Empty(params JsonNode[] Children)=>Of(new JsonObject{
        ["schemaVersion"]=3,["namespace"]="Test",["className"]="Main",
        ["root"]=new JsonObject{["id"]="root",["name"]="Main",["components"]=new JsonArray(),["children"]=new JsonArray(Children)}
    }.ToJsonString());
    /// <summary>当たりのある箱。</summary>
    internal static JsonObject Box(string Name,float R,float U,float F,float Width,float Height,float Depth)=>Node(Name,R,U,F,new JsonObject{
        ["type"]="AIGameEngine.Runtime.Physics.Collider",
        ["members"]=new JsonObject{["Shape"]="Box",["HalfExtents"]=new JsonObject{["R"]=Width/2,["U"]=Height/2,["F"]=Depth/2}}
    });
    internal static JsonObject Character(string Name,float R,float U,float F)=>Node(Name,R,U,F,new JsonObject{["type"]="AIGameEngine.Runtime.Character.CharacterMotion",["members"]=new JsonObject()});
    internal static JsonObject Node(string Name,float R,float U,float F,params JsonObject[] Parts)=>new(){
        ["id"]="id-"+Name,["name"]=Name,
        ["components"]=new JsonArray([new JsonObject{["type"]="AIGameEngine.Entities.Transform",["members"]=new JsonObject{["Position"]=new JsonObject{["R"]=R,["U"]=U,["F"]=F}}},..Parts]),
        ["children"]=new JsonArray()
    };
}
