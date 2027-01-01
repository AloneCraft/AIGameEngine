namespace AIGameEngine.Authoring.Tests;

public sealed class FolderMoveTests{
    [Fact,Trait("Category","Unit")]public void Run(){
        var Root=Directory.CreateTempSubdirectory("folder-move-").FullName;
        var From=Path.Combine(Root,"作りかけ");
        var To=Path.Combine(Root,"完成");
        var Inside=Path.Combine(From,"中身.txt");
        try{
            {
                //ほかのプログラムが一瞬だけ開いていても、閉じるのを待って移す。
                Directory.CreateDirectory(From);
                File.WriteAllText(Inside,"a");
                var Reading=File.Open(Inside,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                var Close=new Thread(()=>{
                    Thread.Sleep(150);
                    Reading.Dispose();
                });
                Close.Start();
                FolderMove.Run(From,To);
                Close.Join();
                Assert.Equal("a",File.ReadAllText(Path.Combine(To,"中身.txt")));
                Assert.False(Directory.Exists(From));
            }
            {
                //移す先に同じ名前があるときと、元がないときは、待たずに失敗する。
                Directory.CreateDirectory(From);
                var Clock=System.Diagnostics.Stopwatch.StartNew();
                Assert.Throws<IOException>(()=>FolderMove.Run(From,To));
                Assert.Throws<DirectoryNotFoundException>(()=>FolderMove.Run(Path.Combine(Root,"ない"),Path.Combine(Root,"先")));
                Assert.True(Clock.Elapsed<TimeSpan.FromSeconds(1));
            }
            {
                //ずっと使われていれば、元の誤りで失敗し、中身は元の場所に残る。
                File.WriteAllText(Inside,"b");
                using var Reading=File.Open(Inside,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                Assert.ThrowsAny<Exception>(()=>FolderMove.Run(From,Path.Combine(Root,"別")));
                Assert.Equal("b",File.ReadAllText(Inside));
            }
        }finally{Directory.Delete(Root,true);}
    }
}
