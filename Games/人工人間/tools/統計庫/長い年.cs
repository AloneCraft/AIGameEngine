using System.Globalization;
using System.Text.RegularExpressions;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>時系列の表の 1 つの値。書かれたままの文字を持つ。</summary>
internal readonly record struct 年の値(int 年,string 扱い,string コード,string 地域,string 性,string 年齢,string 配偶関係,string 文字);

/// <summary>国勢調査の時系列の表を読む。1 つのファイルに何年分も入っている。見出しが覚えた物と違えば止まる。</summary>
internal static partial class 時系列 {
    internal const string 数えた値="数えた値";
    internal const string 補った値="公式に不詳を補った値";
    private static readonly string[]三区分=["総数","15歳未満","15～64歳","65歳以上"];
    private static readonly string[]両方と総数=["総数","男","女"];

    [GeneratedRegex(@"^(\d{4})年$")]private static partial Regex 年の形();

    private static int 年(string 文){
        var 合う=年の形().Match(文);
        if(!合う.Success){ throw new InvalidDataException($"年の見出し「{文}」が読めない"); }
        return int.Parse(合う.Groups[1].ValueSpan,CultureInfo.InvariantCulture);
    }

    private static void 同じか(string 場所,string 本当,string 覚え){
        if(本当.Trim()!=覚え){ throw new InvalidDataException($"{場所}の見出しが「{本当}」で、「{覚え}」ではない"); }
    }

    /// <summary>市区町村の年齢 3 区分。1 枚のシートが 1 つの年。題に「不詳補完値」とあるシートは、公式の推計。</summary>
    internal static IEnumerable<年の値>三区分の表(IEnumerable<string[]>行){
        using var 流=行.GetEnumerator();
        var 扱い="";
        while(流.MoveNext()){
            var 題=流.Current.FirstOrDefault("");
            if(題.StartsWith("第６表",StringComparison.Ordinal)){
                扱い=数えた値;
                if(題.Contains("不詳補完値",StringComparison.Ordinal)){ 扱い=補った値; }
            }
            if(題=="年次（西暦）"){ break; }
        }
        if(扱い.Length==0||!流.MoveNext()){ throw new InvalidDataException("題か見出しがない"); }
        for(var 番=0;番<3;番++){ 同じか("男女",流.Current[4+番*4],両方と総数[番]); }
        流.MoveNext();
        for(var 番=0;番<12;番++){ 同じか("年齢",流.Current[4+番],三区分[番%4]); }
        流.MoveNext();
        for(var 番=0;番<12;番++){ 同じか("単位",流.Current[4+番],"（人）"); }
        while(流.MoveNext()){
            var 値=流.Current;
            if(値.Length<16||値[0].Length==0){ continue; }
            for(var 番=0;番<12;番++){ yield return new(年(値[0]),扱い,値[2],値[3],両方と総数[番/4],三区分[番%4],"",値[4+番]); }
        }
    }

    /// <summary>県の 5 歳ごとの人口。年が横に、県と年齢が縦に並ぶ。「※」の列は、公式に不詳を補った値。</summary>
    internal static IEnumerable<年の値>県の五歳の表(IEnumerable<string[]>行){
        using var 流=行.GetEnumerator();
        while(流.MoveNext()&&流.Current.FirstOrDefault("")!="地域"){ }
        var 年の行=流.Current;
        流.MoveNext();
        流.MoveNext();
        var 性の行=流.Current;
        流.MoveNext();
        var 印の行=流.Current;
        流.MoveNext();
        var 単位の行=流.Current;
        List<(int 列,int 年,string 扱い)>組=[];
        for(var 列=2;列<年の行.Length;列+=7){
            var 扱い=数えた値;
            if(列<印の行.Length&&印の行[列]=="※"){ 扱い=補った値; }
            組.Add((列,年(年の行[列]),扱い));
            for(var 番=0;番<3;番++){
                同じか("男女",性の行[列+番],両方と総数[番]);
                同じか("単位",単位の行[列+番],"（人）");
            }
        }
        if(組.Count<20){ throw new InvalidDataException("年の数が少なすぎる"); }
        while(流.MoveNext()){
            var 値=流.Current;
            if(値.Length<3||値[0].Length==0){ continue; }
            var 名=値[0].Split('_');
            foreach(var (列,何年,扱い) in 組){
                for(var 番=0;番<3;番++){
                    if(列+番<値.Length&&値[列+番].Length>0){ yield return new(何年,扱い,名[0],名[^1],両方と総数[番],値[1],"",値[列+番]); }
                }
            }
        }
    }

    /// <summary>全国の、男女、年齢、配偶関係。</summary>
    internal static IEnumerable<年の値>全国の配偶関係の表(IEnumerable<string[]>行){
        using var 流=行.GetEnumerator();
        while(流.MoveNext()&&流.Current.FirstOrDefault("")!="年次（西暦）"){ }
        流.MoveNext();
        string[]区分=["総数","未婚","有配偶","死別","離別"];
        for(var 番=0;番<5;番++){ 同じか("配偶関係",流.Current[5+番],区分[番]); }
        流.MoveNext();
        while(流.MoveNext()){
            var 値=流.Current;
            if(値.Length<6||値[0].Length==0){ continue; }
            var 扱い=数えた値;
            if(値[4]=="※"){ 扱い=補った値; }
            for(var 番=0;番<5&&5+番<値.Length;番++){
                if(値[5+番].Length>0){ yield return new(年(値[0]),扱い,"00000","全国",値[2],値[3],区分[番],値[5+番]); }
            }
        }
    }
}

/// <summary>1920 年から 2020 年までの、長い年の表。封印した地域の行は、保管場所の側へ分ける。</summary>
internal sealed class 長い年(string ふつうの根,string 保管の根) {
    internal const string 三区分="国勢調査1980から2020_年齢3区分_";
    internal const string 県の五歳="国勢調査1920から2020_年齢5歳_県";
    internal const string 配偶関係="国勢調査1920から2020_配偶関係_全国";
    internal const string 廃置分合="市区町村の廃置分合1970から2020";
    private const string 列の宣言="(年 integer,扱い varchar,地域コード varchar,地域名 varchar,性 varchar,年齢 varchar,配偶関係 varchar,文字 varchar)";
    internal string ふつう=>Path.Combine(ふつうの根,"元_長い年");
    internal string 保管=>Path.Combine(保管の根,"元_長い年");

    internal (int ふつうの値,int 封印した値)入れる(string 資料,IEnumerable<年の値>値,封印 封印){
        Directory.CreateDirectory(this.ふつう);
        Directory.CreateDirectory(this.保管);
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,$"create table ふつう{列の宣言};create table 保管{列の宣言}");
        var ふつうの値=0;
        var 封印した値=0;
        using(var ふつうへ=線.CreateAppender("ふつう")){
            using var 保管へ=線.CreateAppender("保管");
            foreach(var 一つ in 値){
                if(一つ.コード.Length!=5||!一つ.コード.All(char.IsAsciiDigit)){ throw new InvalidDataException($"{資料}: 地域のコード「{一つ.コード}」が読めない"); }
                var 先=ふつうへ;
                if(封印.封印した地域か([一つ.コード,一つ.地域])){
                    先=保管へ;
                    封印した値++;
                }else{
                    ふつうの値++;
                }
                先.CreateRow().AppendValue(一つ.年).AppendValue(一つ.扱い).AppendValue(一つ.コード).AppendValue(一つ.地域).AppendValue(一つ.性).AppendValue(一つ.年齢).AppendValue(一つ.配偶関係).AppendValue(一つ.文字).EndRow();
            }
        }
        if(ふつうの値==0){ throw new InvalidDataException($"{資料}: 値が 1 つもない"); }
        全国の庫.書く(線,"保管",Path.Combine(this.保管,資料+".parquet"),"all");
        全国の庫.書く(線,"ふつう",Path.Combine(this.ふつう,資料+".parquet"),"all");
        return (ふつうの値,封印した値);
    }
}
