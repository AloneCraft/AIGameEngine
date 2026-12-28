using System.Globalization;
using System.IO.Compression;
using System.Text;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>国の値 1 つ。文字は書かれたまま。倍は、文字に掛けて人や件にする数。年は西暦で、復元には 1 年からの物がある。</summary>
internal readonly record struct 国の値(string 国,string 国名,int 年,string 時点,string 項目,string 性,int?下限,int?上限,string 文字,int 倍);

/// <summary>世界の国の値と、明治と大正の全国の値を読む。見出しが覚えた物と違えば止まる。</summary>
internal static class 世界 {
    internal const string 国連の指標="国連_世界人口推計2024_指標";
    internal const string 国連の年齢="国連_世界人口推計2024_年齢5歳";
    internal const string 国連の生命表="国連_世界人口推計2024_生命表";
    internal const string マディソン="マディソン2023_人口と1人あたりの経済";
    internal const string クリオ="クリオインフラ_国の人口1500から2000";
    internal const string 年鑑="日本統計年鑑_人口の推移1872から1920";
    private const string 世界全体="WLD";
    private const string 年の中="7月1日";

    internal static IEnumerable<国の値>読む(string 名,string 所)=>名 switch{
        国連の指標=>指標(圧縮した行(所)),
        国連の年齢=>年齢(圧縮した行(所)),
        国連の生命表=>生命表(圧縮した行(所)),
        マディソン=>マディソンの表(原本.行(所,4),原本.行(所,5)),
        クリオ=>クリオの表(原本.行(所)),
        年鑑=>年鑑の表(原本.行(所)),
        _=>throw new InvalidDataException($"{名}: 読み方が分からない"),
    };

    private static IEnumerable<string[]>圧縮した行(string 所){
        using var 読=new StreamReader(new GZipStream(File.OpenRead(所),CompressionMode.Decompress),new UTF8Encoding(true,true));
        while(表.分ける(読) is { } 値){ yield return 値; }
    }

    private static int 数(string 文)=>int.Parse(文,CultureInfo.InvariantCulture);

    /// <summary>国と世界全体だけを使う。大陸や所得のまとまりは、国から足せる。</summary>
    private static IEnumerable<(string 国,string 名,int 年,Func<string,string>値)>国連の行(IEnumerable<string[]>行){
        Dictionary<string,int>?列=null;
        foreach(var 一行 in 行){
            if(列 is null){
                列=一行.Select(static (名,番)=>(名,番)).ToDictionary(static 一つ=>一つ.名,static 一つ=>一つ.番);
                continue;
            }
            var 今=列;
            string 値(string 名)=>一行[今[名]];
            if(値("Variant")!="Medium"){ throw new InvalidDataException($"知らない見通し「{値("Variant")}」がある"); }
            var 種類=値("LocTypeName");
            if(種類=="Country/Area"){
                if(値("ISO3_code").Length!=3){ throw new InvalidDataException($"国の記号がない: {値("Location")}"); }
                yield return (値("ISO3_code"),値("Location"),数(値("Time")),値);
            }else if(種類=="World"){
                yield return (世界全体,"World",数(値("Time")),値);
            }
        }
    }

    internal static IEnumerable<国の値>指標(IEnumerable<string[]>行){
        (string 列,string 項目,string 性,int 倍)[]使う=[("TPopulation1July","人口","総数",1000),("TPopulationMale1July","人口","男",1000),("TPopulationFemale1July","人口","女",1000),("Births","出生数","総数",1000),("Deaths","死亡数","総数",1000),("NetMigrations","純移動","総数",1000),("TFR","合計特殊出生率","総数",1),("LEx","平均寿命","総数",1),("LExMale","平均寿命","男",1),("LExFemale","平均寿命","女",1),("IMR","乳児死亡率（1,000 人あたり）","総数",1)];
        foreach(var (国,名,年,値) in 国連の行(行)){
            foreach(var (列,項目,性,倍) in 使う){
                var 時点="1年間";
                if(項目=="人口"){ 時点=年の中; }
                if(値(列).Length>0){ yield return new(国,名,年,時点,項目,性,null,null,値(列),倍); }
            }
        }
    }

    internal static IEnumerable<国の値>年齢(IEnumerable<string[]>行){
        foreach(var (国,名,年,値) in 国連の行(行)){
            var 下=数(値("AgeGrpStart"));
            int?上=下+数(値("AgeGrpSpan"));
            // 一番上は「100 歳以上」で、幅に -1 と書いてある。
            if(値("AgeGrp").EndsWith('+')){ 上=null; }
            foreach(var (列,性) in new[]{ ("PopMale","男"),("PopFemale","女"),("PopTotal","総数") }){ yield return new(国,名,年,年の中,"人口",性,下,上,値(列),1000); }
        }
    }

    /// <summary>10 万人が生まれた時に、その年齢の間を生きる年数の合計。男女を合わせた物だけを使う。</summary>
    internal static IEnumerable<国の値>生命表(IEnumerable<string[]>行){
        foreach(var (国,名,年,値) in 国連の行(行)){
            if(値("Sex")!="Total"){ continue; }
            var 下=数(値("AgeGrpStart"));
            int?上=下+数(値("AgeGrpSpan"));
            if(値("AgeGrp").EndsWith('+')){ 上=null; }
            yield return new(国,名,年,"1年間","生存延べ年数","総数",下,上,値("Lx"),1);
        }
    }

    internal static IEnumerable<国の値>マディソンの表(IEnumerable<string[]>国ごと,IEnumerable<string[]>まとまり){
        var 見出し=false;
        foreach(var 行 in 国ごと){
            if(!見出し){
                if(!行.SequenceEqual(["countrycode","country","region","year","gdppc","pop"])){ throw new InvalidDataException("マディソンの見出しが違う"); }
                見出し=true;
                continue;
            }
            if(行.Length>4&&行[4].Length>0){ yield return new(行[0],行[1],数(行[3]),年の中,"1人あたりの経済（2011年の物価、国際ドル）","総数",null,null,行[4],1); }
            if(行.Length>5&&行[5].Length>0){ yield return new(行[0],行[1],数(行[3]),年の中,"人口","総数",null,null,行[5],1000); }
        }
        var 世界の列=-1;
        foreach(var 行 in まとまり){
            if(世界の列<0){
                世界の列=Array.IndexOf(行,"World Population");
            }else if(行.Length>世界の列&&行[世界の列].Length>0&&行[0].Length>0){
                yield return new(世界全体,"World",数(行[0]),年の中,"人口","総数",null,null,行[世界の列],1000);
            }
        }
        if(世界の列<0){ throw new InvalidDataException("マディソンの、世界全体の列がない"); }
    }

    /// <summary>今の国の行だけを使う。昔の国の行には、値が入っていない。</summary>
    internal static IEnumerable<国の値>クリオの表(IEnumerable<string[]>行){
        string[]?見出し=null;
        foreach(var 一行 in 行){
            if(見出し is null){
                if(一行.FirstOrDefault("")=="in thousands"||一行.FirstOrDefault("")=="Total Population"){ continue; }
                if(一行.Length<7||一行[2]!="ccode"||一行[6]!="1500"){ throw new InvalidDataException("クリオインフラの見出しが違う"); }
                見出し=一行;
                continue;
            }
            for(var 列=6;列<一行.Length;列++){
                if(一行[列].Length>0){ yield return new(数(一行[2]).ToString("000",CultureInfo.InvariantCulture),一行[3],数(見出し[列]),"その年","人口","総数",null,null,一行[列],1000); }
            }
        }
    }

    internal static IEnumerable<国の値>年鑑の表(IEnumerable<string[]>行){
        var 中=false;
        foreach(var 一行 in 行){
            if(!中){
                if(一行.Length>4&&一行[2]=="Total"){ 中=一行[3]=="Male"&&一行[4]=="Female"; }
                continue;
            }
            if(一行.Length<9||!int.TryParse(一行[1],CultureInfo.InvariantCulture,out var 年)){ continue; }
            foreach(var (列,性) in new[]{ (2,"総数"),(3,"男"),(4,"女") }){ yield return new("JPN","日本",年,"1月1日","人口",性,null,null,一行[列],1000); }
            yield return new("JPN","日本",年,"1年間","出生数","総数",null,null,一行[7],1000);
            yield return new("JPN","日本",年,"1年間","死亡数","総数",null,null,一行[8],1000);
        }
    }

    internal static int 入れる(string ふつうの根,string 名,IEnumerable<国の値>値){
        var 所=Directory.CreateDirectory(Path.Combine(ふつうの根,"元_世界")).FullName;
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,"create table 国(国 varchar,国名 varchar,年 integer,時点 varchar,項目 varchar,性 varchar,年齢の下限 integer,年齢の上限 integer,文字 varchar,倍 integer)");
        var 個=0;
        using(var 足す=線.CreateAppender("国")){
            foreach(var 一つ in 値){
                足す.CreateRow().AppendValue(一つ.国).AppendValue(一つ.国名).AppendValue(一つ.年).AppendValue(一つ.時点).AppendValue(一つ.項目).AppendValue(一つ.性).AppendValue(一つ.下限).AppendValue(一つ.上限).AppendValue(一つ.文字).AppendValue(一つ.倍).EndRow();
                個++;
            }
        }
        if(個==0){ throw new InvalidDataException($"{名}: 値が 1 つもない"); }
        全国の庫.書く(線,"国",Path.Combine(所,名+".parquet"),"all");
        return 個;
    }
}
