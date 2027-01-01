using DuckDB.NET.Data;
using 人工人間;
using 人工人間.社会;
using 人工人間.試験の道具;

namespace 試験;

public class 人の記録 {
    [Fact]public void 書く(){
        var 人口=共有.作り方.作る(1,100_000);
        using 人工人間.社会.世界 世界=new(人口,7,true);
        var 所=Path.Combine(Path.GetTempPath(),$"人の記録_{Guid.NewGuid():N}.duckdb");
        try{
            var (人数,件数)=人工人間.社会.人の記録.書く(所,世界,2020,24,7);
            var 記録=世界.記録();
            using DuckDBConnection 線=new($"Data Source={所}");
            線.Open();
            long 数(string 文){
                using var 命令=線.CreateCommand();
                命令.CommandText=文;
                return Convert.ToInt64(命令.ExecuteScalar());
            }
            long 起きた(string 種類)=>数($"SELECT count(*) FROM 出来事 WHERE 種類='{種類}'");
            {
                // 書いた行の数が合い、番号は 1 人に 1 つ
                Assert.Equal(人数,数("SELECT count(*) FROM 人"));
                Assert.Equal(人数,数("SELECT count(DISTINCT 番号) FROM 人"));
                Assert.Equal(件数,数("SELECT count(*) FROM 出来事"));
                Assert.Equal(人口.人.Length,数("SELECT count(*) FROM 人 WHERE 現れた月=0"));
            }
            {
                // 出生、死亡、転入、転出は、社会の毎月の集計と同じ数
                Assert.Equal(記録.Sum(static 月=>月.出生),起きた("出生"));
                Assert.Equal(記録.Sum(static 月=>月.死亡),起きた("死亡"));
                Assert.Equal(記録.Sum(static 月=>月.転入),起きた("転入"));
                Assert.Equal(記録.Sum(static 月=>月.転出),起きた("転出"));
                Assert.Equal(世界.市.人口,人数-起きた("死亡")-起きた("転出"));
            }
            {
                // 結婚は夫婦 1 組を 1 件と数える。離婚も同じ。同じ月のうちに相手がいなくなると、その組は残らないので、少しの差は許す
                long 組(string 種類)=>数($"SELECT count(*) FROM (SELECT DISTINCT 月,least(番号,coalesce(相手,-1)),greatest(番号,coalesce(相手,-1)) FROM 出来事 WHERE 種類='{種類}')");
                var (結婚,離婚)=(記録.Sum(static 月=>月.結婚),記録.Sum(static 月=>月.離婚));
                Assert.InRange(組("結婚"),結婚*0.98,結婚*1.02);
                Assert.InRange(組("離婚"),離婚*0.98,離婚*1.02);
            }
            {
                // 犯罪と検挙は、社会の毎月の集計と同じ数
                Assert.True(起きた("犯罪")>0);
                Assert.Equal(記録.Sum(static 月=>月.犯罪),起きた("犯罪"));
                Assert.Equal(記録.Sum(static 月=>月.検挙),起きた("検挙"));
                Assert.Equal(記録.Sum(static 月=>月.起訴),起きた("起訴"));
                Assert.Equal(記録.Sum(static 月=>月.解雇),起きた("解雇"));
            }
            {
                // いなくなった人には、その後の出来事がない
                Assert.Equal(0,数("SELECT count(*) FROM 出来事 AS 後 JOIN 出来事 AS 去 USING(番号) WHERE 去.種類 IN('死亡','転出') AND 後.月>去.月"));
            }
        }finally{
            File.Delete(所);
        }
    }
}
