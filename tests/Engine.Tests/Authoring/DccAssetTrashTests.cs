using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccAssetTrashTests:IDisposable{
    private readonly string Game=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"cge-trash-"+Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()=>Directory.Delete(this.Game,recursive:true);

    private string Full(string Relative)=>Path.Combine(this.Game,Relative);

    private void Put(string Relative,string Text){
        Directory.CreateDirectory(Path.GetDirectoryName(this.Full(Relative))!);
        File.WriteAllText(this.Full(Relative),Text);
    }

    [Fact,Trait("Category","Unit")]
    public void MoveUnused(){
        this.Put("Scenes/Main.json","""{"a":"Assets/使う.png"}""");
        this.Put("Assets/使う.png","使う");
        this.Put("Assets/古い.png","1 回目");
        this.Put("Assets/古い.png.meta","付属");
        {
            //使っている物が混ざっていたら、1 つも移さない
            Assert.Throws<InvalidOperationException>(()=>DccAssetTrash.MoveUnused(this.Game,["Assets/古い.png","Assets/使う.png"]));
            Assert.True(File.Exists(this.Full("Assets/古い.png")));
            Assert.Empty(DccAssetTrash.List(this.Game));
        }
        {
            //付属のファイルも一緒に移す。同じ名前を 2 回移しても、前の退避が残る
            DccAssetTrash.MoveUnused(this.Game,["Assets/古い.png"]);
            Assert.False(File.Exists(this.Full("Assets/古い.png")));
            Assert.False(File.Exists(this.Full("Assets/古い.png.meta")));
            this.Put("Assets/古い.png","2 回目");
            DccAssetTrash.MoveUnused(this.Game,["Assets/古い.png"]);
            var Kept=DccAssetTrash.List(this.Game).Select(Batch=>File.ReadAllText(Path.Combine(this.Game,DccAssetTrash.FolderName,Batch.Id,"Assets","古い.png"))).ToArray();
            Assert.Equal(["2 回目","1 回目"],Kept);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Repair(){
        const string Before="""{"a":"Assets/前/門.glb","b":"Assets/前/門.glb.txt"}""";
        this.Put("Scenes/Main.json",Before);
        this.Put("Assets/後/門.glb","形");
        var (Count,Batch)=DccAssetTrash.Repair(this.Game,DccAssetDependencyAnalyzer.Scan(this.Game).BrokenReferences);
        Assert.Equal(1,Count);
        Assert.Equal("""{"a":"Assets/後/門.glb","b":"Assets/前/門.glb.txt"}""",File.ReadAllText(this.Full("Scenes/Main.json")));
        {
            //直した後に人が書き換えたら、戻さない
            this.Put("Scenes/Main.json","人の編集");
            Assert.Single(DccAssetTrash.Restore(this.Game,Batch!.Id).Kept);
            Assert.Equal("人の編集",File.ReadAllText(this.Full("Scenes/Main.json")));
        }
        {
            //直したままなら、元の中身に戻る
            this.Put("Scenes/Main.json","""{"a":"Assets/後/門.glb","b":"Assets/前/門.glb.txt"}""");
            Assert.Empty(DccAssetTrash.Restore(this.Game,Batch.Id).Kept);
            Assert.Equal(Before,File.ReadAllText(this.Full("Scenes/Main.json")));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Restore(){
        {
            //移した物が、元の場所に元の中身で戻り、空の退避は残らない
            this.Put("Assets/絵/古い.png","中身");
            var Batch=DccAssetTrash.MoveUnused(this.Game,["Assets/絵/古い.png"]);
            Assert.Equal(["Assets/絵/古い.png"],DccAssetTrash.Restore(this.Game,Batch.Id).Restored);
            Assert.Equal("中身",File.ReadAllText(this.Full("Assets/絵/古い.png")));
            Assert.Empty(DccAssetTrash.List(this.Game));
        }
        {
            //元の場所に別の物があれば、どちらも残す
            var Batch=DccAssetTrash.MoveUnused(this.Game,["Assets/絵/古い.png"]);
            this.Put("Assets/絵/古い.png","新しい物");
            Assert.Single(DccAssetTrash.Restore(this.Game,Batch.Id).Kept);
            Assert.Equal("新しい物",File.ReadAllText(this.Full("Assets/絵/古い.png")));
            Assert.Equal("中身",File.ReadAllText(Path.Combine(this.Game,DccAssetTrash.FolderName,Batch.Id,"Assets/絵/古い.png")));
        }
        {
            //記録のない、前の版の退避も戻せる
            this.Put(".aige-trash/Assets/前の版.png","前");
            Assert.Equal(["Assets/前の版.png"],DccAssetTrash.Restore(this.Game,"").Restored);
            Assert.Equal("前",File.ReadAllText(this.Full("Assets/前の版.png")));
            Assert.Single(DccAssetTrash.List(this.Game));
        }
    }
}
