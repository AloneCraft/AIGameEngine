using Target=AIGameEngine.Authoring.BehaviorGraphWatchFile;

namespace AIGameEngine.Authoring.Tests;

public sealed class BehaviorGraphWatchFile{
    [Fact,Trait("Category","Unit")]public void Read(){
        var Name=Path.GetTempFileName();
        try{
            File.WriteAllText(Name,"""{"version":1,"graphs":[{"graph":"A.見張り","entity":"3:1","tick":42,"result":"Running","running":["Root","呼ぶ/Root"]},{"graph":"B","entity":"4:2","tick":1,"result":"Failure","running":[]}]}""");
            var Found=Target.Read(Name);
            Assert.Equal(2,Found.Count);
            Assert.Equal(("A.見張り","3:1",42L,"Running"),(Found[0].Graph,Found[0].Entity,Found[0].Tick,Found[0].Result));
            Assert.Equal(["Root","呼ぶ/Root"],Found[0].Running);
            Assert.Empty(Found[1].Running);
            //ゲームが置き換えている最中でも読める
            using(new FileStream(Name,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete)){Assert.Equal(2,Target.Read(Name).Count);}
            //書きかけ、知らない版、違う形、無いファイルは空
            foreach(var Bad in new[]{"","{","[]","""{"version":2,"graphs":[]}""","""{"version":1}""","""{"version":1,"graphs":[{"graph":"A"}]}"""}){
                File.WriteAllText(Name,Bad);
                Assert.Empty(Target.Read(Name));
            }
        }finally{File.Delete(Name);}
        Assert.Empty(Target.Read(Name));
    }
}
