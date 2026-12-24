using System.Collections.Immutable;
using CSharpGameEngine.SceneAnalysis.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>場面の中に置いた場面が、同じ中身を手で書いた場面と同じになるか。</summary>
public sealed class SceneJsonComposerSpec {
    private const string Transform="CSharpGameEngine.Entities.Transform";
    // 扉の場面。枠の下に取っ手がある。
    private static readonly string Door=Scene("Door","""
        {"id":"r","name":"扉","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{}},{"type":"Sample.C1","members":{"Value":1}}],"children":[
          {"id":"knob","name":"取っ手","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":2,"F":3}}},{"type":"Sample.C1","members":{"Value":2}},{"type":"Sample.C3","members":{"Value":0.5}}],"children":[
            {"id":"pin","name":"ねじ","components":[{"type":"Sample.C1","members":{"Value":3}}]}]}]}
        """);

    [Theory,Trait("Category","Unit")]
    // 置くだけ。名前と位置は、置いた側の値になる。
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door"}""",
        """{"id":"a","name":"扉","components":[T,{"type":"Sample.C1","members":{"Value":1}}],"children":[KNOB]}""")]
    // 一番上の部品の値を変え、部品と子を足す。
    [InlineData("""{"id":"a","name":"赤い扉","scene":"Sample.Scenes.Door","components":[{"type":"Sample.C1","members":{"Value":9}},{"type":"Sample.C5","members":{"Value":4}}],"children":[{"id":"z","name":"札"}]}""",
        """{"id":"a","name":"赤い扉","components":[T,{"type":"Sample.C1","members":{"Value":9}},{"type":"Sample.C5","members":{"Value":4}}],"children":[KNOB,{"id":"z","name":"札"}]}""")]
    // 一番上の部品を外す。
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","removeComponents":["Sample.C1"]}""",
        """{"id":"a","name":"扉","components":[T],"children":[KNOB]}""")]
    // 中の物の値を変える。書かなかった値は残る。
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","overrides":[{"node":"pin","name":"釘","components":[{"type":"Sample.C1","members":{"Value":8}}],"children":[{"id":"q","name":"頭"}]}]}""",
        """{"id":"a","name":"扉","components":[T,{"type":"Sample.C1","members":{"Value":1}}],"children":[{"id":"a/knob","name":"取っ手","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":2,"F":3}}},{"type":"Sample.C1","members":{"Value":2}},{"type":"Sample.C3","members":{"Value":0.5}}],"children":[{"id":"a/pin","name":"釘","components":[{"type":"Sample.C1","members":{"Value":8}}],"children":[{"id":"a/q","name":"頭"}]}]}]}""")]
    // 値を 1 つだけ変える。同じ部品の、書かなかった値は残る。
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","overrides":[{"node":"knob","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Scale":{"R":2,"U":2,"F":2}}}]}]}""",
        """{"id":"a","name":"扉","components":[T,{"type":"Sample.C1","members":{"Value":1}}],"children":[{"id":"a/knob","name":"取っ手","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":2,"F":3},"Scale":{"R":2,"U":2,"F":2}}},{"type":"Sample.C1","members":{"Value":2}},{"type":"Sample.C3","members":{"Value":0.5}}],"children":[{"id":"a/pin","name":"ねじ","components":[{"type":"Sample.C1","members":{"Value":3}}]}]}]}""")]
    // 中の物を子ごと外す。
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","overrides":[{"node":"knob","removed":true}]}""",
        """{"id":"a","name":"扉","components":[T,{"type":"Sample.C1","members":{"Value":1}}],"children":[]}""")]
    public void Compose(string Placed,string Expected){
        var Knob="""{"id":"a/knob","name":"取っ手","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":2,"F":3}}},{"type":"Sample.C1","members":{"Value":2}},{"type":"Sample.C3","members":{"Value":0.5}}],"children":[{"id":"a/pin","name":"ねじ","components":[{"type":"Sample.C1","members":{"Value":3}}]}]}""";
        Expected=Expected.Replace("KNOB",Knob,StringComparison.Ordinal).Replace("[T","[{\"type\":\""+Transform+"\",\"members\":{}}",StringComparison.Ordinal);
        // 場面の子として置いたときと、一番上で受け継いだときの両方。
        Same(Scene("Room","{\"id\":\"room\",\"children\":["+Expected+"]}"),Scene("Room","{\"id\":\"room\",\"children\":["+Placed+"]}"),Door);
        Same(Scene("BigDoor",Expected),Scene("BigDoor",Placed),Door);
    }

    [Fact,Trait("Category","Unit")]
    public void ComposeNested(){
        // 部屋の中の扉を、家が 2 つ使い、片方だけ取っ手を変える。
        var Room=Scene("Room","""{"id":"room","children":[{"id":"d1","scene":"Sample.Scenes.Door"},{"id":"d2","scene":"Sample.Scenes.Door"}]}""");
        var House=Scene("House","""{"id":"h","children":[{"id":"left","scene":"Sample.Scenes.Room","overrides":[{"node":"d2/pin","components":[{"type":"Sample.C1","members":{"Value":77}}]}]},{"id":"right","scene":"Sample.Scenes.Room"}]}""");
        var Text=SceneJsonComposer.ComposeText(House,Library(House,Room,Door),(_,_,Message)=>Assert.Fail(Message));
        var Root=SceneJsonReader.Parse(Text).Get("root")!;
        var Ids=new List<(string Id,string? Value)>();
        void Walk(SceneJsonValue Node){
            Ids.Add((Node.Get("id")!.Text!,Node.Get("components")?.Items.FirstOrDefault(static Item=>Item.Get("type")!.Text=="Sample.C1")?.Get("members")!.Get("Value")!.Text));
            foreach(var Child in Node.Get("children")?.Items??[]){ Walk(Child); }
        }
        Walk(Root);
        Assert.Equal(15,Ids.Count);
        Assert.Equal(15,Ids.Select(static Entry=>Entry.Id).Distinct().Count());
        Assert.Equal("left/d2/pin",Assert.Single(Ids,static Entry=>Entry.Value=="77").Id);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Nothing"}""","Sample.Scenes.Nothing")]
    [InlineData("""{"id":"a","scene":5}""","scene")]
    [InlineData("""{"id":"a","overrides":[]}""","overrides")]
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","overrides":[{"node":"none"}]}""","none")]
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","overrides":[{"node":"knob","colour":1}]}""","colour")]
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Door","removeComponents":["Sample.C4"]}""","Sample.C4")]
    // 自分自身を置く輪と、2 つの場面の輪。
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Room"}""","Sample.Scenes.Room")]
    [InlineData("""{"id":"a","scene":"Sample.Scenes.Loop"}""","Sample.Scenes.Loop")]
    public void Report(string Placed,string Expected){
        var Room=Scene("Room","{\"id\":\"room\",\"children\":["+Placed+"]}");
        var Loop=Scene("Loop","""{"id":"l","children":[{"id":"back","scene":"Sample.Scenes.Room"}]}""");
        var Found=new List<string>();
        SceneJsonComposer.ComposeText(Room,Library(Room,Door,Loop),(Start,End,Message)=>{
            Assert.InRange(Start,0,Room.Length);
            Assert.InRange(End,Start,Room.Length);
            Found.Add(Message);
        });
        Assert.Contains(Expected,Assert.Single(Found),StringComparison.Ordinal);
    }

    [Fact,Trait("Category","Unit")]
    public async Task Diagnose(){
        // 組み立ての誤りとして、置いた側のファイルの行に出る。
        var Room=Scene("Room","{\"id\":\"room\",\"children\":[\n{\"id\":\"a\",\"scene\":\"Sample.Scenes.Nothing\"}]}");
        var Diagnostics=await SceneInstantiateEmitterSpec.Analyze(("Room",Room),("Door",Door));
        var Problem=Assert.Single(Diagnostics);
        Assert.Equal("SCENE204",Problem.Id);
        Assert.EndsWith("Room.json",Problem.Location.GetLineSpan().Path,StringComparison.Ordinal);
        Assert.Contains("Sample.Scenes.Nothing",Problem.GetMessage(System.Globalization.CultureInfo.InvariantCulture),StringComparison.Ordinal);
        // 中の場面の値が悪いときも、置いた側では置いた場所を指す。
        var Bad=Scene("Door","""{"id":"r","components":[{"type":"Sample.C1","members":{"Value":"x"}}]}""");
        Diagnostics=await SceneInstantiateEmitterSpec.Analyze(("Room",Scene("Room","""{"id":"room","children":[{"id":"a","scene":"Sample.Scenes.Door"}]}""")),("Door",Bad));
        Assert.Contains(Diagnostics,static Item=>Item.Location.GetLineSpan().Path.EndsWith("Door.json",StringComparison.Ordinal)&&Item.Id=="SCENE203");
    }

    [Fact,Trait("Category","Unit")]
    public void Instantiate(){
        // 生成したコードを動かし、置いた 10 個の扉（根を含めて 31 個の物）が親子ごとできる。
        var Children=string.Join(",",Enumerable.Range(0,10).Select(static Index=>$$"""{"id":"d{{Index}}","scene":"Sample.Scenes.Door"}"""));
        var Level=Scene("Level","{\"id\":\"level\",\"children\":["+Children+"]}");
        var Run=SceneInstantiateEmitterSpec.Compile(Level,0,("Door",Door)).GetType("Sample.Runner",throwOnError:true)!.GetMethod("Run")!;
        Assert.Equal(31*2*100000+31,(int)Run.Invoke(null,null)!);
    }

    private static string Scene(string Name,string Root)=>"{\"schemaVersion\":3,\"namespace\":\"Sample.Scenes\",\"className\":\""+Name+"\",\"root\":"+Root+"}";
    private static SceneJsonLibrary Library(params string[] Texts)=>SceneJsonLibrary.Build(Texts.Select(static (Text,Index)=>new KeyValuePair<string,string>($"Scenes/{Index}.json",Text)));
    private static void Same(string Expected,string Placed,params string[] Others)=>
        Assert.Equal(Canonical(Expected),Canonical(SceneJsonComposer.ComposeText(Placed,Library([Placed,..Others]),(_,_,Message)=>Assert.Fail(Message))));
    /// <summary>空白とキーの順に左右されない形。空の一覧は、書かないのと同じ。</summary>
    private static string Canonical(string Text){
        static string Write(SceneJsonValue Value)=>Value.Kind switch{
            SceneJsonKind.Object=>"{"+string.Join(",",Value.Properties.Where(static Property=>!(Property.Name is "children" or "components"&&Property.Value.Items.Count==0))
                .OrderBy(static Property=>Property.Name,StringComparer.Ordinal).Select(static Property=>Property.Name+":"+Write(Property.Value)))+"}",
            SceneJsonKind.Array=>"["+string.Join(",",Value.Items.Select(Write))+"]",
            SceneJsonKind.String=>"\""+Value.Text+"\"",
            _=>Value.Text??Value.Kind.ToString()
        };
        return Write(SceneJsonReader.Parse(Text));
    }
}
