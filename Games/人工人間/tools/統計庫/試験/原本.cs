using System.IO.Compression;

namespace 統計庫;

public class 原本の試験 {
    private static string 箱(string 根,params string[]名){
        var 所=Path.Combine(根,"箱");
        using var 先=ZipFile.Open(所,ZipArchiveMode.Create);
        foreach(var 一つ in 名){
            using var 書=new StreamWriter(先.CreateEntry(一つ).Open());
            書.Write(一つ);
        }
        return 所;
    }

    [Fact]public void 中身だけにする(){
        {
            //箱の説明を捨て、中の 1 つだけを残す
            using 仮の所 所=new();
            var 物=箱(所.根,"表.xlsx","MANIFEST.TXT");
            原本.中身だけにする(物);
            Assert.Equal("表.xlsx",File.ReadAllText(物));
        }
        {
            //2 つ入っていたら、どちらか分からないので止まる
            using 仮の所 所=new();
            Assert.Throws<InvalidDataException>(()=>原本.中身だけにする(箱(所.根,"甲","乙")));
        }
    }
}
