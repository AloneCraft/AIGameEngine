using System.Globalization;
using System.Text.RegularExpressions;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>15 歳以上の人の分かれ方の、1 つの値。書かれたままの文字を持つ。区域の日は、その市町村の範囲がいつの物か。</summary>
internal readonly record struct 内訳の値(string 問い,int 年,string 区域の日,string コード,string 地域,int 年齢の下限,string 区分,string 文字);

/// <summary>昔の産業、配偶関係、学歴の表を読む。見出しを言葉で探し、見つからなければ止まる。</summary>
internal static partial class 内訳の表 {
    internal const string 産業="産業";
    internal const string 配偶関係="配偶関係";
    internal const string 学歴="学歴";
    /// <summary>年齢で分けていない値の印。</summary>
    internal const int 全部の年齢=-1;
    private static readonly string[]配偶の区分=["未婚","有配偶","死別","離別"];

    [GeneratedRegex(@"^(\d{4})年?$")]private static partial Regex 年の形();
    [GeneratedRegex(@"^\d{2}$|^\d{5}$")]private static partial Regex コードの形();
    [GeneratedRegex(@"^\d{1,2}$")]private static partial Regex 県の番号の形();

    private static string 整える(string 文)=>string.Concat(文.Where(static 字=>!char.IsWhiteSpace(字)));
    private static string 欄(string[]行,int 列){
        if((uint)列<(uint)行.Length){ return 行[列]; }
        return "";
    }

    private static int 探す(string[]行,string 文,int 何番目=0){
        for(var 列=0;列<行.Length;列++){
            if(整える(行[列])==文&&何番目--==0){ return 列; }
        }
        throw new InvalidDataException($"見出しの「{文}」がない");
    }

    private static int 始まりを探す(string[]行,string 文){
        var 列=Array.FindIndex(行,一つ=>整える(一つ).StartsWith(文,StringComparison.Ordinal));
        if(列<0){ throw new InvalidDataException($"見出しの「{文}」がない"); }
        return 列;
    }

    private static string 五桁(string コード){
        if(コード.Length==2){ return コード+"000"; }
        return コード;
    }

    /// <summary>県ごとの、市区町村の表（2010 年と 2015 年）。男女と年齢の総数の行だけを使う。印が d の行は人口集中地区、b は市部と郡部の合計なので、使わない。</summary>
    internal static IEnumerable<内訳の値>県ごとの表(IEnumerable<string[]>行,string 問い,int 年){
        (int 列,string 区分)[]列たち=[];
        var 名="";
        foreach(var 値 in 行){
            if(列たち.Length==0){
                if(欄(値,2)!="地域コード"){ continue; }
                if(問い==配偶関係){
                    列たち=[(始まりを探す(値,"総数（配偶関係）"),"総数"),..配偶の区分.Select(文=>(探す(値,文),文))];
                }else{
                    列たち=[(始まりを探す(値,"総数（教育）"),"総数"),(始まりを探す(値,"小学校・中学校"),"初等"),(始まりを探す(値,"高校・旧中"),"中等"),(始まりを探す(値,"短大・高専"),"高等"),(始まりを探す(値,"大学・大学院"),"高等"),(始まりを探す(値,"在学者"),"在学"),(始まりを探す(値,"未就学者"),"未就学")];
                }
                continue;
            }
            var コード=欄(値,2);
            if(コード.Length==0){
                名=string.Concat(値.Skip(4).Take(6)).Trim();
                continue;
            }
            var 使う=問い==配偶関係&&値[1]=="01"&&値[4]=="nen5F.0000"||問い==学歴&&値[4]=="danjo.0000"&&値[6]=="nen5G.0000";
            if(!使う||値[3] is not ("a" or "0" or "1" or "2" or "3")){ continue; }
            foreach(var (列,区分) in 列たち){ yield return new(問い,年,$"{年}-10-01",コード,名,全部の年齢,区分,値[列]); }
        }
        if(列たち.Length==0){ throw new InvalidDataException("見出しの行がない"); }
    }

    /// <summary>「統計でみる市区町村のすがた」の、労働の表。項目の番号と、値の年を確かめてから読む。</summary>
    internal static IEnumerable<内訳の値>すがたの表(IEnumerable<string[]>行,int 年,string 区域の日){
        (int 列,string 区分)[]列たち=[];
        var 年を見た=false;
        foreach(var 値 in 行){
            if(列たち.Length==0){
                if(値.Contains("F1102")){ 列たち=[(探す(値,"F1102"),"総数"),(探す(値,"F2201"),"第1次産業"),(探す(値,"F2211"),"第2次産業"),(探す(値,"F2221"),"第3次産業")]; }
                continue;
            }
            if(!年を見た){
                年を見た=列たち.All(一つ=>整える(欄(値,一つ.列))==年.ToString(CultureInfo.InvariantCulture));
                continue;
            }
            var コード=整える(値[0]);
            if(!コードの形().IsMatch(コード)){ continue; }
            foreach(var (列,区分) in 列たち){ yield return new(産業,年,区域の日,五桁(コード),整える(値[1]),全部の年齢,区分,欄(値,列)); }
        }
        if(!年を見た){ throw new InvalidDataException($"値の年が {年} 年と書かれていない"); }
    }

    /// <summary>時系列の、産業か労働力状態の表。人の数の列だけを使う。「※」の列は、公式に不詳を補った値で、労働力状態の就業者だけを別の区分として使う。</summary>
    internal static IEnumerable<内訳の値>時系列の表(IEnumerable<string[]>行,bool 産業か){
        using var 流=行.GetEnumerator();
        while(流.MoveNext()&&流.Current.FirstOrDefault("") is not ("地域" or "男女")){ }
        var 県か=流.Current[0]=="地域";
        List<(int 列,int 年)>年たち=[];
        while(年たち.Count==0&&流.MoveNext()){ 年たち=[..流.Current.Select(static (文,列)=>(列,合う:年の形().Match(整える(文)))).Where(static 一つ=>一つ.合う.Success).Select(static 一つ=>(一つ.列,int.Parse(一つ.合う.Groups[1].ValueSpan,CultureInfo.InvariantCulture)))]; }
        if(年たち.Count==0){ throw new InvalidDataException("年の見出しがない"); }
        // 右には、割合の列が同じ年の並びで続く。年が前より戻った所で止める。
        var 補った列=年たち.SkipWhile((一つ,番)=>番==0||一つ.年>年たち[番-1].年).ToArray();
        年たち=[..年たち.TakeWhile((一つ,番)=>番==0||一つ.年>年たち[番-1].年)];
        if(!産業か&&(補った列.Length!=2||!流.MoveNext()||補った列.Any(一つ=>整える(欄(流.Current,一つ.列))!="※"))){ throw new InvalidDataException("不詳を補った列の印がない"); }
        var ずれ=0;
        if(県か){ ずれ=1; }
        HashSet<(string,string,string)>見た=[];
        while(流.MoveNext()){
            var 値=流.Current;
            if(欄(値,ずれ)!="総数"){ continue; }
            var 地域="00000_全国";
            if(県か){ 地域=値[0]; }
            string 区分;
            if(産業か){
                区分=値[ずれ+1];
                var 名=欄(値,ずれ+3);
                if(名.StartsWith("（再掲）",StringComparison.Ordinal)){ continue; }
                if(区分=="-"){ 区分=名; }
                if(区分 is not ("総数" or "第1次産業" or "第2次産業" or "第3次産業" or "分類不能の産業")){ throw new InvalidDataException($"知らない産業の区分「{区分}」がある"); }
                if(!見た.Add((地域,区分,名))){ throw new InvalidDataException($"{地域}: 同じ産業の行が 2 つある"); }
            }else{
                区分=値[ずれ+1] switch{ "総数"=>"15歳以上","就業者"=>"総数","労働力人口" or "非労働力人口"=>"労働力の分かる人",_=>"" };
                if(区分.Length==0){ continue; }
            }
            foreach(var (列,年) in 年たち){ yield return new(産業,年,$"{年}-10-01",地域[..5],地域[6..],全部の年齢,区分,欄(値,列)); }
            if(!産業か&&区分=="総数"){
                foreach(var (列,年) in 補った列){ yield return new(産業,年,$"{年}-10-01",地域[..5],地域[6..],全部の年齢,"就業者（補った値）",欄(値,列)); }
            }
        }
    }

    /// <summary>「日本の人口」の、全国の年齢別の学歴。最初の塊が、男女の総数。</summary>
    internal static IEnumerable<内訳の値>全国の学歴の表(IEnumerable<string[]>行,int 年){
        (int 列,string 区分)[]列たち=[];
        var 中=false;
        foreach(var 値 in 行){
            if(列たち.Length==0){
                if(!値.Any(static 文=>整える(文)=="初等教育")){ continue; }
                列たち=学歴の列(値);
                continue;
            }
            var 頭=整える(欄(値,1));
            if(頭=="総数"){ 中=true; }else if(頭=="男"){ yield break; }
            if(!中){ continue; }
            var 齢=全部の年齢;
            if(頭.Length==0&&!int.TryParse(欄(値,2),CultureInfo.InvariantCulture,out 齢)){ continue; }
            foreach(var (列,区分) in 列たち){ yield return new(学歴,年,$"{年}-10-01","00000","全国",齢,区分,欄(値,列)); }
        }
        throw new InvalidDataException("男女の総数の終わりが見つからない");
    }

    private static (int 列,string 区分)[]学歴の列(string[]見出し){
        var 初等=探す(見出し,"初等教育");
        // 在学者と未就学者は 1 つ上の行に書いてあるが、いつも高等教育の右に並ぶ。
        return [(初等-2,"総数"),(初等,"初等"),(探す(見出し,"中等教育"),"中等"),(探す(見出し,"高等教育"),"高等"),(初等+3,"在学"),(初等+4,"未就学")];
    }

    /// <summary>「日本の人口」の、県ごとの学歴か配偶関係。番号のない行は、全国と人口集中地区。</summary>
    internal static IEnumerable<内訳の値>県の表(IEnumerable<string[]>行,string 問い,int 年){
        (int 列,string 区分)[]列たち=[];
        var 県の数=0;
        foreach(var 値 in 行){
            if(列たち.Length==0){
                if(問い==学歴&&値.Any(static 文=>整える(文)=="初等教育")){ 列たち=学歴の列(値); }
                // 男と女の人数が並ぶ。同じ区分は、後で足す。
                if(問い==配偶関係&&値.Any(static 文=>整える(文)=="有配偶")){ 列たち=[..Enumerable.Range(0,2).SelectMany(番=>配偶の区分.Prepend("総数").Select(文=>(探す(値,文,番),文)))]; }
                continue;
            }
            var 所=Array.FindIndex(値,static 文=>県の番号の形().IsMatch(整える(文)));
            if(所 is <0 or >6||県の数==47){ continue; }
            県の数++;
            var 番号=整える(値[所]).PadLeft(2,'0');
            if(番号!=県の数.ToString("00",CultureInfo.InvariantCulture)){ throw new InvalidDataException($"県の番号が並びと違う: {番号}"); }
            foreach(var (列,区分) in 列たち){ yield return new(問い,年,$"{年}-10-01",番号+"000",整える(値[所+1]),全部の年齢,区分,欄(値,列)); }
        }
        if(県の数!=47){ throw new InvalidDataException($"県が {県の数} しかない"); }
    }

    /// <summary>資料の名前から、読み方を決める。</summary>
    internal static IEnumerable<内訳の値>読む(string 名,int 年,string 所)=>名 switch{
        _ when 名.StartsWith("統計でみる市区町村のすがた",StringComparison.Ordinal)=>すがたの表(原本.行(所),年,名[13..17] switch{ "2007"=>"2006-03-31","2010"=>"2009-03-31","2013"=>"2012-03-31","2018"=>"2018-03-31",_=>throw new InvalidDataException($"{名}: 市町村の範囲の日が分からない") }),
        "国勢調査1950から2020_労働力状態_県"=>時系列の表(原本.行(所),false),
        _ when 名.Contains("_産業_",StringComparison.Ordinal)=>時系列の表(原本.行(所),true),
        "国勢調査2005から2010_配偶関係_県"=>県の表(原本.行(所),配偶関係,2010).Concat(県の表(原本.行(所,1),配偶関係,2005)),
        _ when 名.EndsWith("_配偶関係_県",StringComparison.Ordinal)=>県の表(原本.行(所),配偶関係,年),
        _ when 名.EndsWith("_学歴_県",StringComparison.Ordinal)=>県の表(原本.行(所),学歴,年),
        _ when 名.EndsWith("_年齢と学歴_全国",StringComparison.Ordinal)=>全国の学歴の表(原本.行(所),年),
        _ when 名.Contains("_年齢と配偶関係",StringComparison.Ordinal)=>県ごとの表(原本.行(所),配偶関係,年),
        _ when 名.Contains("_年齢と学歴",StringComparison.Ordinal)=>県ごとの表(原本.行(所),学歴,年),
        _=>throw new InvalidDataException($"{名}: 読み方が分からない"),
    };

    /// <summary>一宮市のために取った愛知県の表も、同じ読み方で使う。</summary>
    internal static bool 対象か(資料 一つ)=>一つ.読み方=="内訳"||一つ.名 is "国勢調査2010_年齢と配偶関係" or "国勢調査2015_年齢と配偶関係" or "国勢調査2010_年齢と学歴";
}

/// <summary>読んだ値を 2 つの側に分けて入れ、答えの表を作る。</summary>
internal sealed class 内訳(string ふつうの根,string 保管の根) {
    private const string 列の宣言="(資料 varchar,問い varchar,年 integer,区域の日 varchar,地域コード varchar,地域名 varchar,年齢の下限 integer,区分 varchar,文字 varchar)";
    internal string ふつう=>Path.Combine(ふつうの根,"元_内訳");
    private string 保管=>Path.Combine(保管の根,"元_内訳");

    internal (int ふつうの値,int 封印した値)入れる(IEnumerable<(string 資料,IEnumerable<内訳の値>値)>表たち,封印 封印){
        Directory.CreateDirectory(this.ふつう);
        Directory.CreateDirectory(this.保管);
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,$"create table ふつう{列の宣言};create table 保管{列の宣言}");
        var ふつうの値=0;
        var 封印した値=0;
        using(var ふつうへ=線.CreateAppender("ふつう")){
            using var 保管へ=線.CreateAppender("保管");
            foreach(var (資料,値) in 表たち){
                var 前=ふつうの値;
                foreach(var 一つ in 値){
                    if(一つ.コード.Length!=5||!一つ.コード.All(char.IsAsciiDigit)||一つ.地域.Length==0){ throw new InvalidDataException($"{資料}: 地域のコードか名前が読めない"); }
                    var 先=ふつうへ;
                    if(封印.封印した地域か([一つ.コード,一つ.地域])){
                        先=保管へ;
                        封印した値++;
                    }else{
                        ふつうの値++;
                    }
                    先.CreateRow().AppendValue(資料).AppendValue(一つ.問い).AppendValue(一つ.年).AppendValue(一つ.区域の日).AppendValue(一つ.コード).AppendValue(一つ.地域).AppendValue(一つ.年齢の下限).AppendValue(一つ.区分).AppendValue(一つ.文字).EndRow();
                }
                if(前==ふつうの値){ throw new InvalidDataException($"{資料}: 値が 1 つもない"); }
            }
        }
        全国の庫.書く(線,"保管",Path.Combine(this.保管,"値.parquet"),"all");
        全国の庫.書く(線,"ふつう",Path.Combine(this.ふつう,"値.parquet"),"all");
        return (ふつうの値,封印した値);
    }

    /// <summary>窓口に、15 歳以上の人の分かれ方を足す。</summary>
    internal void 作る(DuckDBConnection 線,ILookup<string,移り>移り,IReadOnlyList<訂正>直し,bool 止めるか){
        庫.実行(線,$"create schema 内訳;create table 内訳.元 as select * exclude(文字),文字,case when trim(文字) in('-','－') then 0 else try_cast(replace(文字,',','') as double) end 値 from ({訂正の帳簿.重ねる(訂正の帳簿.内訳の表,ふつうの根,直し)});create table 内訳.今へ(区域の日 varchar,コード varchar,今のコード varchar,分かれた boolean)");
        var 昔=庫.行(線,"select distinct 区域の日,地域コード from 内訳.元 where 地域コード not like '%000'");
        using(var 足す=線.CreateAppender("内訳","今へ")){
            foreach(var 行 in 昔){
                foreach(var (コード,分かれた) in 合併.たどる(行[1],行[0],移り)){ 足す.CreateRow().AppendValue(行[0]).AppendValue(行[1]).AppendValue(コード).AppendValue(分かれた).EndRow(); }
            }
        }
        庫.実行(線,全国の庫.読む("内訳.sql"));
        var 悪い=庫.文の列(線,"select 内容 from 内訳.止まる理由 limit 20");
        if(止めるか&&悪い.Count>0){ throw new InvalidDataException("分かれ方の検算に外れた。\n"+string.Join('\n',悪い)); }
    }
}
