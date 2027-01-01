namespace AIGameEngine.Authoring.Tests;

public sealed class ProfileLevelsTests:IDisposable{
    private readonly string Root=Directory.CreateTempSubdirectory("cge-levels-").FullName;
    private readonly Authoring.GameWorkspace Workspace;
    public ProfileLevelsTests(){
        var Engine=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(Engine.FullName,"AIGameEngine.slnx"))){Engine=Engine.Parent!;}
        this.Workspace=new(Engine.FullName,this.Root,null);
        var Scenes=Directory.CreateDirectory(Path.Combine(this.Root,"Play","Scenes")).FullName;
        File.WriteAllText(Path.Combine(this.Root,"Play","game.json"),"""{"template":"Own"}""");
        File.WriteAllText(Path.Combine(Scenes,"Boot.json"),"""{"namespace":"Play","className":"Boot","startupOrder":0,"root":{"components":[{"type":"AIGameEngine.Runtime.Windows.AppHost"}]}}""");
        File.WriteAllText(Path.Combine(Scenes,"Lvl_First.json"),"""{"namespace":"Play","className":"First","startupOrder":1,"root":{}}""");
        File.WriteAllText(Path.Combine(Scenes,"Player.json"),"""{"namespace":"Play","className":"Player","startupOrder":2,"root":{}}""");
        File.WriteAllText(Path.Combine(Scenes,"Lvl_Second.json"),"""{"namespace":"Play","className":"Second","root":{}}""");
    }
    public void Dispose()=>Directory.Delete(this.Root,true);

    [Fact]public void List(){
        var Levels=ProfileLevels.List(this.Workspace,"Play");
        Assert.Equal(["Boot","Lvl_First","Lvl_Second","Player"],Levels.Select(static Item=>Item.Name));
        Assert.Equal(["Boot"],Levels.Where(static Item=>Item.Boot).Select(static Item=>Item.Name));
        Assert.Equal("Play.Second",Levels.Single(static Item=>!Item.Startup).ClassName);
    }

    [Fact]public void Choose(){
        {
            //省くと起動時のレベル。何も差し替えない
            var Choice=ProfileLevels.Choose(this.Workspace,"Play",null);
            Assert.Equal("Lvl_First",Choice.Name);
            Assert.Equal(["Boot","Lvl_First","Player"],Choice.Scenes.Order());
            Assert.Empty(Choice.Variables);
        }
        {
            //起動時に読み込まないレベルは、起動時のレベルの代わりに読み込む
            var Choice=ProfileLevels.Choose(this.Workspace,"Play","Scenes/Lvl_Second.json");
            Assert.Equal("Lvl_Second",Choice.Name);
            Assert.Equal(["Boot","Lvl_Second","Player"],Choice.Scenes.Order());
            Assert.Equal("Play.Second",Choice.Variables["CGE_AUTOMATION_LEVEL"]);
            Assert.Equal("Play.First",Choice.Variables["CGE_AUTOMATION_LEVEL_AT"]);
            Assert.Equal("1",Choice.Variables["CGE_AUTOMATION_LEVEL_REPLACE"]);
        }
        {
            //ないレベルは断る
            Assert.Throws<InvalidDataException>(()=>ProfileLevels.Choose(this.Workspace,"Play","Nothing"));
        }
    }

    [Fact]public void Conditions(){
        var Folder=Directory.CreateDirectory(Path.Combine(this.Root,"old")).FullName;
        var Evidence=Path.Combine(Folder,"result.json");
        //レベルを記録していない古い結果
        File.WriteAllText(Evidence,"""{"game":"Play","request":{"frames":240,"input":""},"result":{"summary":"","evidence":"","recordings":[],"singleRecordings":[],"skipFrames":0,"report":null}}""");
        var Text=ProfileText.Conditions(Profiling.Load(Evidence));
        Assert.Contains("測ったレベル: 記録なし",Text);
        Assert.Contains("操作なしで測った",Text);
    }
}
