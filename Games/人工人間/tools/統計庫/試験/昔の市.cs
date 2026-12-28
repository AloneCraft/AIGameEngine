using DuckDB.NET.Data;

namespace 統計庫;

public class 昔の市の試験 {
    [Fact,Trait("Category","Unit")]public void 昔の市の割合(){
        using DuckDBConnection 線=new("Data Source=:memory:");
        線.Open();
        // 1 つの県に、町のある市（600 人、町は 300 人）と、町のない市（400 人）がある。全国の人口は、1873 年に 500 人だった。
        foreach(var 文 in new[]{
            "create schema 必ず",
            "create table 必ず.国の人口 as select 'JPN' 国,年::integer 年,500.0 値 from range(1,1920) t(年)",
            "create table 必ず.支点 as select 地域コード,1920 年,'総数' 性,'総数' 年齢,値 from (values('00000',1000.0),('01000',1000.0),('01001',600.0),('01002',400.0)) t(地域コード,値)",
            "create table 必ず.昔の節 as select '01000' 地域コード,年,1.0 割合 from (values(1873),(1920)) t(年)",
            "create table 必ず.明治の町 as select '01001' 地域コード,年,人 from (values(1873,100.0),(1920,300.0)) t(年,人)",
            全国の庫.読む("昔の市.sql"),
        }){ 庫.実行(線,文); }
        string[]出す(int 年)=>[..庫.文の列(線,$"select round(倍*今,4)||' '||round(町の分,4) from 必ず.昔の市の割合({年}) join (values('01001',0.6),('01002',0.4)) t(地域コード,今) using(地域コード) order by 地域コード")];
        {
            //町は 500 人のうち 100 人。残りの 400 人を、町でない 300 人と 400 人の比で分ける
            Assert.Equal(["0.5429 0.3684","0.4571 0.0"],出す(1873));
        }
        {
            //初めの調べより前は、初めの調べの割合のまま
            Assert.Equal(出す(1873),出す(1700));
        }
        {
            //1920 年は、国勢調査の割合に戻る
            Assert.Equal(["0.6 0.5","0.4 0.0"],出す(1920));
        }
        Assert.Empty(庫.文の列(線,"select 内容 from 必ず.昔の市の止まる理由"));
    }
}
