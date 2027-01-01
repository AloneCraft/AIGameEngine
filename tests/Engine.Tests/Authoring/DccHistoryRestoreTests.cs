using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>道具と AI の指示が作ったファイルと、シーンに置いた物を、履歴から本当に戻せるか。</summary>
public sealed class DccHistoryRestoreTests:IDisposable{
    private const string ScenePath="Scenes/Main.json";
    private const string EmptyScene="""{"schemaVersion":3,"root":{"id":"11111111-1111-4111-8111-111111111111","name":"根","components":[],"children":[]}}""";
    private readonly string Root=Path.Combine(Path.GetTempPath(),"aige_dcc_history_"+Guid.NewGuid().ToString("N"));
    private readonly GameWorkspace Workspace;

    public DccHistoryRestoreTests(){
        this.MakeGame("Game");
        this.MakeGame("Other");
        this.Workspace=new(EngineRoot(),this.Root,null);
    }
    public void Dispose()=>Directory.Delete(this.Root,recursive:true);

    private static string EngineRoot(){
        var Folder=new DirectoryInfo(AppContext.BaseDirectory);
        while(Folder!=null&&!File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){Folder=Folder.Parent;}
        return Folder!.FullName;
    }
    private void MakeGame(string Name){
        Directory.CreateDirectory(Path.Combine(this.Root,Name,"Scenes"));
        File.WriteAllText(Path.Combine(this.Root,Name,"game.json"),"""{"template":"Own"}""");
        File.WriteAllText(Path.Combine(this.Root,Name,Name+".csproj"),"<Project />");
        File.WriteAllText(Path.Combine(this.Root,Name,ScenePath),EmptyScene);
    }
    private string Full(string Relative,string Game="Game")=>Path.Combine(this.Root,Game,Relative);
    private string Read(string Relative)=>File.ReadAllText(this.Full(Relative));
    private static DccHistory Open(string Folder,int MaxNodes=200,long MaxStoreBytes=1L<<30)=>DccHistory.Open(Folder,static ()=>new(),MaxNodes,MaxStoreBytes);
    private DccHistory Open()=>Open(Path.Combine(this.Root,"Game"));
    private string Pillar(DccHistory History,string Name,string? Prompt=null){
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game",Name,"pillar");
        return History.Commit("石柱 "+Name,Prompt==null?"Author":"AI",static _=>{},Prompt);
    }
    private static List<string> Files(string Folder)=>[..Directory.EnumerateFiles(Folder,"*",SearchOption.AllDirectories)
        .Select(Item=>Path.GetRelativePath(Folder,Item).Replace('\\','/')).Where(static Item=>Item[0]!='.').Order(StringComparer.Ordinal)];
    private List<string> Files()=>Files(Path.Combine(this.Root,"Game"));
    private static string[] NamesIn(string Scene)=>[..JsonNode.Parse(Scene)!["root"]!["children"]!.AsArray().Select(static Node=>(string)Node!["name"]!)];
    private static string Change(string Scene,Action<JsonObject> Edit){
        var Node=JsonNode.Parse(Scene)!.AsObject();
        Edit(Node);
        return Node.ToJsonString();
    }

    /// <summary>画面で開いているシーンの代わり。</summary>
    private sealed class OpenScene(string Path_,string Text):IDccOpenDocuments{
        internal string Text=Text;
        internal int Shown;
        internal HashSet<string> Editing=[];
        internal bool Fails;
        public string? SceneText(string Wanted)=>Wanted==Path_?this.Text:null;
        public bool IsBeingEdited(string Wanted)=>this.Editing.Contains(Wanted);
        public void ShowScene(string Wanted,string Before,string After){
            if(this.Fails){throw new InvalidOperationException("画面に出せない");}
            Assert.Equal(Path_,Wanted);
            Assert.Equal(this.Text,Before);
            this.Text=After;
            this.Shown++;
        }
    }

    [Fact,Trait("Category","Unit")]public void UndoAndRedoRestoreFilesAndScene(){
        var History=this.Open();
        var (FilesBefore,SceneBefore)=(this.Files(),this.Read(ScenePath));
        this.Pillar(History,"門柱");
        var (FilesAfter,SceneAfter)=(this.Files(),this.Read(ScenePath));
        var Model=File.ReadAllBytes(this.Full("Assets/Models/門柱.glb"));
        Assert.NotEqual(FilesBefore,FilesAfter);
        Assert.Equal(["門柱"],NamesIn(SceneAfter));
        {
            //元に戻すと、ファイルもシーンも作る前と同じになる
            var Result=History.Apply(History.PlanUndo()!);
            Assert.Equal(FilesBefore,this.Files());
            Assert.Equal(SceneBefore,this.Read(ScenePath));
            Assert.Empty(Result.Kept);
            Assert.False(Directory.Exists(this.Full("Assets/Models")));
        }
        {
            //開き直しても、やり直せる
            History=this.Open();
            History.Apply(History.PlanRedo()!);
            Assert.Equal(FilesAfter,this.Files());
            Assert.Equal(SceneAfter,this.Read(ScenePath));
            Assert.Equal(Model,File.ReadAllBytes(this.Full("Assets/Models/門柱.glb")));
        }
    }

    [Fact,Trait("Category","Unit")]public void SwitchingBranchesMovesBothWays(){
        var History=this.Open();
        var Start=History.Tree.CurrentNodeId;
        var A=this.Pillar(History,"A");
        var WithA=this.Files();
        History.Apply(History.PlanSwitch(Start));
        var B=this.Pillar(History,"B");
        var WithB=this.Files();
        Assert.Equal(["B"],NamesIn(this.Read(ScenePath)));
        History.Apply(History.PlanSwitch(A));
        Assert.Equal(WithA,this.Files());
        Assert.Equal(["A"],NamesIn(this.Read(ScenePath)));
        History.Apply(History.PlanSwitch(B));
        Assert.Equal(WithB,this.Files());
        Assert.Equal(["B"],NamesIn(this.Read(ScenePath)));
    }

    [Fact,Trait("Category","Unit")]public void FilesEditedByHandAreKeptUnlessForced(){
        var History=this.Open();
        DccAiCommandService.GenerateVfx(this.Workspace,"Game","火花","fire_explosion",PlaceInScene:false);
        var Made=History.Commit("火花","Author",static _=>{});
        var Code=Assert.Single(this.Files(),static Item=>Item.EndsWith(".cs",StringComparison.Ordinal)&&Item.Contains("火花",StringComparison.Ordinal));
        File.AppendAllText(this.Full(Code),"// 自分で足した行\n");
        var Mine=this.Read(Code);
        {
            //手で直した物は残り、ほかは戻る。何を残したかが分かる
            var Plan=History.PlanUndo()!;
            Assert.True(Plan.HasHandEdits);
            var Result=History.Apply(Plan);
            Assert.Equal(Mine,this.Read(Code));
            Assert.Equal(Code,Assert.Single(Result.Kept).Path);
            Assert.Contains(Code,Result.Describe(),StringComparison.Ordinal);
            Assert.DoesNotContain(this.Files(),static Item=>Item.EndsWith(".vfx.json",StringComparison.Ordinal));
        }
        {
            //進み直しても、手で直した物は消えない
            History.Apply(History.PlanSwitch(Made));
            Assert.Equal(Mine,this.Read(Code));
        }
        {
            //控えを取ってから戻すと、消えるが、控えの記録へ切り替えれば戻る
            History.Apply(History.Force(History.PlanUndo()!));
            Assert.False(File.Exists(this.Full(Code)));
            var Kept=Assert.Single(History.Tree.Nodes.Values,static Node=>Node.Label=="手で直した物の控え");
            History.Apply(History.PlanSwitch(Kept.NodeId));
            Assert.Equal(Mine,this.Read(Code));
        }
    }

    [Fact,Trait("Category","Unit")]public void OnlyLineBreaksChangedIsNotAHandEdit(){
        var History=this.Open();
        DccAiCommandService.GenerateVfx(this.Workspace,"Game","Spark","fire_explosion",PlaceInScene:false);
        History.Commit("火花","Author",static _=>{});
        foreach(var Item in this.Files().Where(static Item=>Item.EndsWith(".cs",StringComparison.Ordinal))){
            File.WriteAllText(this.Full(Item),this.Read(Item).ReplaceLineEndings("\n").Replace("\n","\r\n",StringComparison.Ordinal));
        }
        Assert.Empty(History.Apply(History.PlanUndo()!).Kept);
        Assert.DoesNotContain(this.Files(),static Item=>Item.EndsWith(".cs",StringComparison.Ordinal));
    }

    [Fact,Trait("Category","Unit")]public void FailurePutsEverythingBack(){
        var History=this.Open();
        this.Pillar(History,"A");
        var Current=History.Tree.CurrentNodeId;
        var (Before,SceneBefore)=(this.Files(),this.Read(ScenePath));
        {
            //最後のシーンの反映で失敗しても、消したファイルが戻る
            var Scene=new OpenScene(ScenePath,SceneBefore){Fails=true};
            Assert.ThrowsAny<Exception>(()=>History.Apply(History.PlanUndo(Scene)!,Scene));
            Assert.Equal(Before,this.Files());
            Assert.Equal(Current,History.Tree.CurrentNodeId);
        }
        {
            //ほかのプログラムが使っていて消せないファイルがあるとき
            using(File.Open(this.Full("Assets/Models/A.glb"),FileMode.Open,FileAccess.Read,FileShare.Read)){
                Assert.ThrowsAny<Exception>(()=>History.Apply(History.PlanUndo()!));
            }
            Assert.Equal(Before,this.Files());
            Assert.Equal(SceneBefore,this.Read(ScenePath));
            Assert.Equal(Current,History.Tree.CurrentNodeId);
        }
        {
            //案を作った後に変わった物は、書き換えない
            var Plan=History.PlanUndo()!;
            File.WriteAllText(this.Full("Assets/Models/A.shape.json"),"{}");
            Assert.ThrowsAny<Exception>(()=>History.Apply(Plan));
            Assert.Equal(Before,this.Files());
            Assert.Equal("{}",this.Read("Assets/Models/A.shape.json"));
        }
    }

    [Fact,Trait("Category","Unit")]public void UnsavedOpenSceneKeepsHandWork(){
        var History=this.Open();
        var Scene=new OpenScene(ScenePath,EmptyScene);
        string? Place(Func<Document,(string Text,string Id)> How){
            var Before=Scene.Text;
            Scene.Text=How(new(ScenePath,Before,"new")).Text;
            History.TextEdited(ScenePath,Before,Scene.Text);
            return ScenePath;
        }
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","A","pillar",OpenScene:Place);
        History.Commit("A","AI",static _=>{},"ai-1");
        // 人が、保存しないまま物を足し、根の名前を変えた。
        Scene.Text=Change(Scene.Text,static Node=>{
            Node["root"]!["children"]!.AsArray().Add(JsonNode.Parse("""{"id":"22222222-2222-4222-8222-222222222222","name":"人の木","components":[],"children":[]}"""));
            Node["root"]!["name"]="人の根";
        });
        var Result=History.Apply(History.PlanUndo(Scene)!,Scene);
        Assert.Equal(1,Scene.Shown);
        Assert.Equal(["人の木"],NamesIn(Scene.Text));
        Assert.Contains("人の根",JsonNode.Parse(Scene.Text)!["root"]!["name"]!.ToString(),StringComparison.Ordinal);
        Assert.Empty(Result.Kept);
        // 開いているシーンは画面だけを変え、ファイルは保存するまで変えない。
        Assert.Equal(EmptyScene,this.Read(ScenePath));
        Assert.Equal(["Game.csproj","Scenes/Main.json","game.json"],this.Files());
    }

    [Fact,Trait("Category","Unit")]public void MovedObjectAndItsModelAreKeptTogether(){
        var History=this.Open();
        this.Pillar(History,"A");
        var Moved=Change(this.Read(ScenePath),static Node=>{
            Node["root"]!["children"]![0]!["components"]!.AsArray().OfType<JsonObject>().First(static Part=>((string)Part["type"]!).EndsWith("Transform",StringComparison.Ordinal))["members"]!["Position"]=JsonNode.Parse("""{"R":5,"U":0,"F":0}""");
        });
        File.WriteAllText(this.Full(ScenePath),Moved);
        {
            //動かした物は残し、モデルも消さない
            var Result=History.Apply(History.PlanUndo()!);
            Assert.Equal(["A"],NamesIn(this.Read(ScenePath)));
            Assert.True(File.Exists(this.Full("Assets/Models/A.glb")));
            Assert.Contains(Result.Kept,static Item=>Item.State==DccRestoreState.InUse);
            Assert.Contains(Result.Kept,static Item=>Item.Path==ScenePath&&Item.Note.Contains('A',StringComparison.Ordinal));
            History.Apply(History.PlanRedo()!);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Moved),JsonNode.Parse(this.Read(ScenePath))));
        }
        {
            //控えを取ってから戻すと、どちらも消え、控えへ切り替えると動かした場所も戻る
            History.Apply(History.Force(History.PlanUndo()!));
            Assert.Empty(NamesIn(this.Read(ScenePath)));
            Assert.False(File.Exists(this.Full("Assets/Models/A.glb")));
            History.Apply(History.PlanSwitch(Assert.Single(History.Tree.Nodes.Values,static Node=>Node.Label=="手で直した物の控え").NodeId));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Moved),JsonNode.Parse(this.Read(ScenePath))));
            Assert.True(File.Exists(this.Full("Assets/Models/A.glb")));
        }
    }

    [Fact,Trait("Category","Unit")]public void CancellingAiLeavesLaterHandWork(){
        var History=this.Open();
        this.Pillar(History,"AI1","ai-1");
        this.Pillar(History,"AI2","ai-1");
        this.Pillar(History,"Mine");
        var Result=History.Apply(History.PlanUndoAi()!);
        Assert.Empty(Result.Kept);
        Assert.Equal(["Mine"],NamesIn(this.Read(ScenePath)));
        Assert.Equal(["Assets/Models/Mine.glb","Assets/Models/Mine.shape.json"],this.Files().Where(static Item=>Item.StartsWith("Assets/",StringComparison.Ordinal)));
        // 同じ指示を 2 回は取り消さない。取り消したことも、元に戻せる。
        Assert.Null(History.PlanUndoAi());
        History.Apply(History.PlanUndo()!);
        Assert.Equal(["AI1","AI2","Mine"],NamesIn(this.Read(ScenePath)).Order(StringComparer.Ordinal));
    }

    [Fact,Trait("Category","Unit")]public void TakesOnlyTheChosenFilesFromAnotherBranch(){
        var History=this.Open();
        var Start=History.Tree.CurrentNodeId;
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","A","pillar",PlaceInScene:false);
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","B","pillar",PlaceInScene:false);
        var Both=History.Commit("2 つ","Author",static State=>State.Sections["Lookdev"]=new(){["Name"]="夜"});
        History.Apply(History.PlanSwitch(Start));
        Assert.Contains(History.Compare(Both),static Item=>Item.Path=="Assets/Models/B.glb"&&Item.State==DccRestoreState.Restore);
        History.Apply(History.PlanTake(Both,new HashSet<string>{"Assets/Models/B.glb","Assets/Models/B.shape.json"},new HashSet<string>{"Lookdev"}));
        Assert.Equal(["Assets/Models/B.glb","Assets/Models/B.shape.json"],this.Files().Where(static Item=>Item.StartsWith("Assets/",StringComparison.Ordinal)));
        Assert.Equal("夜",History.Tree.CurrentState.Sections["Lookdev"]["Name"]);
        History.Apply(History.PlanUndo()!);
        Assert.DoesNotContain(this.Files(),static Item=>Item.StartsWith("Assets/",StringComparison.Ordinal));
    }

    [Fact,Trait("Category","Unit")]public void GamesDoNotMix(){
        var Mine=this.Open();
        var Theirs=Open(Path.Combine(this.Root,"Other"));
        DccAiCommandService.GenerateGeometry(this.Workspace,"Other","よそ","pillar");
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","うち","pillar");
        Mine.Commit("うち","Author",static _=>{});
        Theirs.Commit("よそ","Author",static _=>{});
        Assert.All(Mine.Tree.Nodes[Mine.Tree.CurrentNodeId].Changes,static Item=>Assert.DoesNotContain("よそ",Item.Path,StringComparison.Ordinal));
        Mine.Apply(Mine.PlanUndo()!);
        Assert.True(File.Exists(this.Full("Assets/Models/よそ.glb","Other")));
        Assert.Equal(["よそ"],NamesIn(File.ReadAllText(this.Full(ScenePath,"Other"))));
    }

    [Fact,Trait("Category","Unit")]public void SceneUndoBringsBackRemovedAssets(){
        var History=this.Open();
        this.Pillar(History,"A");
        var WithPillar=this.Read(ScenePath);
        History.Apply(History.PlanUndo()!);
        Assert.Empty(History.BringBack(this.Read(ScenePath)));
        Assert.Contains("Assets/Models/A.glb",History.BringBack(WithPillar));
        Assert.True(File.Exists(this.Full("Assets/Models/A.glb")));
        Assert.True(File.Exists(this.Full("Assets/Models/A.shape.json")));
        Assert.Empty(History.BringBack(WithPillar));
    }

    [Fact,Trait("Category","Unit")]public void BrokenHistoryFileIsKeptUnderAnotherName(){
        foreach(var Broken in new[]{"{ これは JSON ではない","{}","""{"currentNodeId":"node-1","nextSequence":2,"nodes":[{"nodeId":"node-0","label":"a","actor":"b","state":{},"children":["node-1"]}]}"""}){
            Directory.CreateDirectory(this.Full(".cge"));
            File.WriteAllText(this.Full(".cge/dcc-history.json"),Broken);
            var History=this.Open();
            var Notice=History.TakeNotice();
            Assert.Contains("壊れて",Notice,StringComparison.Ordinal);
            Assert.Null(History.TakeNotice());
            History.Commit("次","Author",static _=>{});
            var Kept=Assert.Single(Directory.GetFiles(this.Full(".cge"),"*壊れた控え*"));
            Assert.Equal(Broken,File.ReadAllText(Kept));
            Assert.Null(this.Open().TakeNotice());
            File.Delete(Kept);
        }
    }

    [Fact,Trait("Category","Unit")]public void OldRecordsAndCopiesAreDroppedFromTheOldest(){
        var Folder=Path.Combine(this.Root,"Game");
        {
            //件数の上限
            var History=Open(Folder,MaxNodes:4);
            for(var Index=0;Index<8;Index++){this.Pillar(History,"P"+Index);}
            Assert.Equal(4,History.Tree.Nodes.Count);
            var Before=this.Files();
            for(var Index=0;Index<3;Index++){History.Apply(History.PlanUndo()!);}
            Assert.Null(History.PlanUndo());
            Assert.Equal(5,NamesIn(this.Read(ScenePath)).Length);
            Open(Folder).Apply(Open(Folder).PlanSwitch(History.Tree.PathTo(History.Tree.Nodes.Values.Single(static Node=>Node.Children.Count==0).NodeId)[^1].NodeId));
            Assert.Equal(Before,this.Files());
        }
        {
            //控えの量の上限。作った物そのものは消えない
            var Before=this.Files().Count;
            var History=Open(Folder,MaxStoreBytes:1);
            this.Pillar(History,"Last");
            Assert.Single(History.Tree.Nodes);
            Assert.Equal(0,History.Store.TotalBytes);
            Assert.Equal(Before+2,this.Files().Count);
        }
    }

    [Fact,Trait("Category","Unit")]public void TooLargeFilesAreReportedAndLeftAlone(){
        var History=this.Open();
        History.Store.MaxFileBytes=2000;
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","A","pillar",PlaceInScene:false);
        History.Commit("A","Author",static _=>{});
        Assert.True(new FileInfo(this.Full("Assets/Models/A.glb")).Length>2000);
        var Result=History.Apply(History.PlanUndo()!);
        Assert.Contains(Result.Kept,static Item=>Item.State==DccRestoreState.NoCopy&&Item.Path=="Assets/Models/A.glb");
        Assert.True(File.Exists(this.Full("Assets/Models/A.glb")));
    }

    [Fact,Trait("Category","Unit")]public void WorkDoneOutsideTheStudioJoinsTheHistory(){
        var Folder=Path.Combine(this.Root,"Game");
        DccHistory.WatchOutside(Folder);
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","外の柱","pillar");
        DccHistory.LeaveForStudio(Folder,"外の道具");
        var History=this.Open();
        Assert.Equal("外の道具",History.Tree.Nodes[History.Tree.CurrentNodeId].Label);
        History.Apply(History.PlanUndoAi()!);
        Assert.Empty(NamesIn(this.Read(ScenePath)));
        Assert.False(File.Exists(this.Full("Assets/Models/外の柱.glb")));
        Assert.Equal(0,this.Open().AbsorbOutside());
    }

    [Fact,Trait("Category","Unit")]public void OldHistoryWithoutCopiesStillOpens(){
        Directory.CreateDirectory(this.Full(".cge"));
        File.WriteAllText(this.Full(".cge/dcc-history.json"),"""
            {"currentNodeId":"node-1","nextSequence":2,"nodes":[
            {"nodeId":"node-0","label":"初期シーン","actor":"System","state":{"sections":{}},"children":["node-1"],"lastVisitedChildId":"node-1"},
            {"nodeId":"node-1","parentId":"node-0","label":"音楽保存","actor":"Author","state":{"sections":{"Timeline":{"SequenceJson":"{\"a\":1}"}}},"children":[]}]}
            """);
        var History=this.Open();
        Assert.Null(History.TakeNotice());
        Assert.Equal("{\"a\":1}",History.Store.ReadText(History.Tree.CurrentState.Sections["Timeline"][DccHistory.StoredTextKey]));
        Assert.Empty(History.Apply(History.PlanUndo()!).Changed);
    }

    [Fact,Trait("Category","Unit")]public void FailedToolLeavesNothingBehind(){
        var History=this.Open();
        this.Pillar(History,"残す柱");
        var (FilesBefore,SceneBefore,Count)=(this.Files(),this.Read(ScenePath),History.Tree.Nodes.Count);
        var Kept=this.Read("Assets/Models/残す柱.shape.json");
        // 新しく作った物は消え、上書きした物は前の中身に戻る。記録は増えない。
        AIGameEngine.Authoring.Dcc.File.WriteAllText(this.Full("Assets/Models/残す柱.shape.json"),"書きかけ");
        DccAiCommandService.GenerateGeometry(this.Workspace,"Game","途中の柱","pillar");
        Assert.Empty(History.RevertPending());
        Assert.Equal(FilesBefore,this.Files());
        Assert.Equal(SceneBefore,this.Read(ScenePath));
        Assert.Equal(Kept,this.Read("Assets/Models/残す柱.shape.json"));
        Assert.Equal(Count,History.Tree.Nodes.Count);
        // ほかのプログラムが使っていて片付けられない物は、名前を返して、後で履歴から戻せるようにする。
        AIGameEngine.Authoring.Dcc.File.WriteAllText(this.Full("Assets/memo.txt"),"道具");
        using(new FileStream(this.Full("Assets/memo.txt"),FileMode.Open,FileAccess.Read,FileShare.Read)){
            Assert.Equal(["Assets/memo.txt"],History.RevertPending());
        }
        Assert.Equal("道具",this.Read("Assets/memo.txt"));
        Assert.Equal(Count+1,History.Tree.Nodes.Count);
    }
}
