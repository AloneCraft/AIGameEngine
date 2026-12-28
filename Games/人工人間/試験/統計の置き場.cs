namespace 人工人間;

public class 統計の置き場の試験 {
    [Fact,Trait("Category","Unit")]public void 市の表(){
        var 根=Directory.CreateTempSubdirectory("置き場").FullName;
        try{
            {
                //何も書いていなければ、一宮市
                Assert.Equal(Path.Combine(根,"一宮市","人口.csv"),統計の置き場.市の表(根,"人口.csv"));
            }
            {
                //対象の市が書いてあれば、その市と県
                File.WriteAllText(Path.Combine(根,"対象の市.csv"),"市,県\n鳥取市,鳥取県\n");
                Assert.Equal(Path.Combine(根,"鳥取市","人口.csv"),統計の置き場.市の表(根,"人口.csv"));
                Assert.Equal(Path.Combine(根,"鳥取県","学校.csv"),統計の置き場.県の表(根,"学校.csv"));
            }
        }finally{
            Directory.Delete(根,true);
        }
    }
}
