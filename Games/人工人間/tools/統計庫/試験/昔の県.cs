using System.Runtime.CompilerServices;
using DuckDB.NET.Data;

namespace 統計庫;

public class 昔の県の試験 {
    private static string 道具の所([CallerFilePath]string 所="")=>Path.Combine(Path.GetDirectoryName(所)!,"..");

    /// <summary>本物の 2 つの表と、どの年も 3,000 万人の全国の人口から、割合を作る。</summary>
    private static DuckDBConnection 作る(){
        DuckDBConnection 線=new("Data Source=:memory:");
        線.Open();
        庫.実行(線,"create schema 必ず");
        庫.実行(線,"create table 必ず.国の人口 as select 'JPN' 国,年::integer 年,3e7 値,2e7 下,4.5e7 上,'遠い材料' 段,'試し' 方法 from range(1,1920) t(年)");
        庫.実行(線,$"create table 必ず.昔の調査 as select 種類,名,年::integer 年,人::double 人 from read_csv({庫.文字(Path.Combine(道具の所(),"読み取り","昔の県と旧国.csv"))},all_varchar=true,header=true)");
        庫.実行(線,$"create table 必ず.県と旧国 as select * replace(\"1873年の人\"::double as \"1873年の人\") from read_csv({庫.文字(Path.Combine(道具の所(),"帳簿","県と旧国.csv"))},all_varchar=true,header=true)");
        庫.実行(線,"create table 必ず.県の人口の材料 as select distinct c.地域コード,s.年,s.人 値 from 必ず.昔の調査 s join 必ず.県と旧国 c on c.当時の県=s.名 where s.種類='県の調査' and s.年=1920");
        庫.実行(線,全国の庫.読む("昔の県.sql"));
        return 線;
    }

    [Fact,Trait("Category","Unit")]public void 昔の割合(){
        using var 線=作る();
        {
            //表どうしの検算に、どれも外れない
            Assert.Empty(庫.文の列(線,"select 内容 from 必ず.昔の止まる理由"));
        }
        foreach(var 年 in new[]{ 1,200,1000,1600,1721,1860,1873,1900,1919 }){
            //どの年も、47 の県の和と、70 の国の和が 1 になる
            Assert.Equal(["47 1.0","70 1.0"],庫.文の列(線,$"select count(*)||' '||round(sum(割合),9) from 必ず.昔の割合({年}) group by 地域コード like '旧国%' order by count(*)"));
        }
        {
            //国の全部が 1 つの県になった所は、県と旧国の割合が同じ
            Assert.Equal("0",庫.文の列(線,"select count(*)::varchar from 必ず.昔の割合(1721) a join 必ず.昔の割合(1721) b on a.地域コード='29000' and b.地域コード='旧国-大和' where abs(a.割合/b.割合-1)>1e-9").Single());
        }
        {
            //昔ほど幅が広い
            Assert.Equal("true",庫.文の列(線,"select (a.上<b.上 and b.上<c.上 and c.上<d.上)::varchar from 必ず.昔の割合(1900) a join 必ず.昔の割合(1700) b using(地域コード) join 必ず.昔の割合(1000) c using(地域コード) join 必ず.昔の割合(1) d using(地域コード) where 地域コード='01000'").Single());
        }
    }

    [Fact,Trait("Category","Unit")]public void その年の旧国(){
        using var 線=作る();
        {
            //琉球のほかの 69 の国を返す。値は幅の中にある
            Assert.Equal("69 0",庫.文の列(線,"select count(*)||' '||count(*) filter(値 not between 下 and 上) from 必ず.その年の旧国(1721)").Single());
        }
        {
            //1920 年からは答えない
            Assert.Empty(庫.文の列(線,"select 地域名 from 必ず.その年の旧国(1920)"));
        }
    }
}
