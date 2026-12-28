using System.Globalization;
using System.Text.RegularExpressions;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>1 つの地域の、1 年の出来事の数か、寿命。書かれたままの文字を持つ。</summary>
internal readonly record struct 出来事の値(string 何,int 年,string コード,string 地域,string 文字);

/// <summary>生まれた人、亡くなった人、結婚、離婚の件数と、寿命の表を読む。見出しを言葉で確かめ、違えば止まる。</summary>
internal static partial class 出来事の表 {
    private const string 都区部="都区部";
    /// <summary>表の中での呼び名から、番号と名前。</summary>
    private static readonly Dictionary<string,(string コード,string 名)>区に分かれる市=new (string コード,string 名)[]{
        ("01100","札幌市"),("04100","仙台市"),("11100","さいたま市"),("12100","千葉市"),("14100","横浜市"),("14130","川崎市"),("14150","相模原市"),("15100","新潟市"),("22100","静岡市"),("22130","浜松市"),("23100","名古屋市"),
        ("26100","京都市"),("27100","大阪市"),("27140","堺市"),("28100","神戸市"),("33100","岡山市"),("34100","広島市"),("40100","北九州市"),("40130","福岡市"),("43100","熊本市"),
    }.ToDictionary(static 一つ=>一つ.名).Append(new(都区部,("13100","特別区部"))).ToDictionary();
    private static readonly (string 見出し,string 何)[]件数の列=[("出生数","出生"),("死亡数","死亡"),("婚姻件数","結婚"),("離婚件数","離婚")];

    [GeneratedRegex(@"^(\d{5})(\D.*)$")]private static partial Regex 市区町村の形();
    [GeneratedRegex(@"^(\d{2})(\D.*)$")]private static partial Regex 県の形();

    /// <summary>県ごとに分かれた、市区町村別の総覧。</summary>
    internal static IEnumerable<出来事の値>総覧(IEnumerable<string[]>行,int 年,int 県){
        int[]列たち=[];
        List<(string コード,string 名,string[]値)>市たち=[];
        Dictionary<string,string[]>名だけ=[];
        string[]?県の行=null;
        foreach(var 値 in 行){
            if(列たち.Length==0){
                if(値.Length>1&&表の形.整える(値[1])=="出生数"){ 列たち=列を探す(値); }
                continue;
            }
            var 頭=表の形.整える(値[0]);
            if(市区町村の形().Match(頭) is { Success:true } 市){
                市たち.Add((市.Groups[1].Value,市.Groups[2].Value,値));
            }else if(県の形().Match(頭) is { Success:true } 合う){
                if(県の行 is not null||int.Parse(合う.Groups[1].ValueSpan,CultureInfo.InvariantCulture)!=県){ throw new InvalidDataException($"県の行が 2 つあるか、番号が違う: {頭}"); }
                県の行=値;
                市たち.Insert(0,($"{県:00}000",合う.Groups[2].Value,値));
            }else if(頭==都区部||頭.EndsWith('市')){
                名だけ[頭]=値;
            }
        }
        if(列たち.Length==0){ throw new InvalidDataException("2 列目が「出生数」の、見出しの行がない"); }
        if(県の行 is null){ throw new InvalidDataException("県の行がない"); }
        // 政令指定都市と特別区部の全体は、番号がなく名前だけの行にある。同じ形で書いた、ほかの市の保健所の行は使わない。
        List<(string コード,string 名,string[]値)>大きい市=[];
        foreach(var (名,値) in 名だけ){
            if(区に分かれる市.TryGetValue(名,out var 一つ)){ 大きい市.Add((一つ.コード,一つ.名,値)); }
        }
        foreach(var (コード,名,値) in 市たち.Concat(大きい市)){
            // 区の行と、年の途中で変わる前の分だけの行は、大きい市の全体の中に入っている。
            if(コード[2]=='1'&&名.EndsWith('区')||大きい市.Any(一つ=>一つ.名==名&&一つ.コード!=コード)){ continue; }
            for(var 番=0;番<列たち.Length;番++){ yield return new(件数の列[番].何,年,コード,名,値[列たち[番]]); }
        }
    }

    /// <summary>1899 年からの、全国の件数。</summary>
    internal static IEnumerable<出来事の値>年ごとの全国(IEnumerable<string[]>行){
        int[]列たち=[];
        var 次の年=1899;
        foreach(var 値 in 行){
            if(列たち.Length==0){
                if(値.Length>1&&表の形.整える(値[1])=="出生数"){ 列たち=列を探す(値); }
                continue;
            }
            if(!int.TryParse(表の形.整える(値[0]),NumberStyles.None,CultureInfo.InvariantCulture,out var 年)){ continue; }
            // 1944 年から 1946 年は、戦災で資料がない。
            if(年!=次の年&&!(次の年==1944&&年==1947)){ throw new InvalidDataException($"{次の年} 年の行がない"); }
            次の年=年+1;
            for(var 番=0;番<列たち.Length;番++){ yield return new(件数の列[番].何,年,"00000","全国",値[列たち[番]]); }
        }
        if(列たち.Length==0){ throw new InvalidDataException("見出しの行がない"); }
    }

    private static int 年を読む(string 文){
        if(int.TryParse(表の形.整える(文).TrimEnd('年'),NumberStyles.None,CultureInfo.InvariantCulture,out var 年)){ return 年; }
        return 0;
    }

    /// <summary>県ごとの、年次別の件数。1947 年までは起きた場所で数えていて、後の年と比べられないので、住所で数えた 1950 年からを使う。</summary>
    internal static IEnumerable<出来事の値>県ごとの年次(IEnumerable<string[]>行,string 何){
        (int 列,int 年)[]年たち=[];
        var 県の数=0;
        foreach(var 値 in 行){
            if(年たち.Length==0){
                年たち=[..値.Select(static (文,列)=>(列,年:年を読む(文))).Where(static 一つ=>一つ.年 is >=1950 and <2100)];
                if(年たち.Length<10){ 年たち=[]; }
                continue;
            }
            if(県の形().Match(表の形.整える(値[0])) is not { Success:true } 合う||県の数==47){ continue; }
            県の数++;
            if(int.Parse(合う.Groups[1].ValueSpan,CultureInfo.InvariantCulture)!=県の数){ throw new InvalidDataException($"県の番号が並びと違う: {合う.Value}"); }
            foreach(var (列,年) in 年たち){ yield return new(何,年,$"{県の数:00}000",合う.Groups[2].Value,値[列]); }
        }
        if(県の数!=47){ throw new InvalidDataException($"県が {県の数} しかない"); }
    }

    private static int[]列を探す(string[]見出し)=>[..件数の列.Select(一つ=>{
        var 列=Array.FindIndex(見出し,文=>表の形.整える(文)==一つ.見出し);
        if(列<0){ throw new InvalidDataException($"見出しの「{一つ.見出し}」がない"); }
        return 列;
    })];

    /// <summary>市区町村別の生命表。0 歳の平均余命だけを使う。市区町村ごとの表が、縦に並ぶ。</summary>
    internal static IEnumerable<出来事の値>寿命(IEnumerable<string[]>行,int 年){
        var (コード,名,性)=("","","");
        foreach(var 値 in 行){
            var 頭=表の形.整える(値[0]);
            if(頭.StartsWith('表')&&頭.Length==6){
                (コード,性)=(頭[1..],"");
                名=表の形.整える(string.Concat(値.Skip(1)));
            }else if(頭=="年齢(x)"){
                if(表の形.整える(値[6])!="平均余命"){ throw new InvalidDataException($"{コード}: 平均余命の列が違う"); }
            }else if(頭 is "男" or "女"){
                性=頭;
            }else if(頭=="0"&&コード.Length>0){
                if(性.Length==0){ throw new InvalidDataException($"{コード}: 性が分からない"); }
                // 区は使わない。
                if(コード[2]=='1'&&コード!="13100"&&名.EndsWith('区')){ continue; }
                if(!コード.EndsWith("000",StringComparison.Ordinal)){ 名=名[(名.IndexOf('県',StringComparison.Ordinal)+1)..]; }
                yield return new("寿命_"+性,年,コード,名,値[6]);
            }
        }
    }

    private static readonly (string 項目,string 何)[]すがたの件数=[("A4101","出生"),("A4200","死亡"),("A9101","結婚"),("A9201","離婚")];
    private static readonly (string 項目,string 何)[]すがたの世帯=[("A710101","世帯_総数"),("A810105","世帯_1人"),("A810102","世帯_核家族")];
    private static readonly (string 項目,string 何)[]すがたの所得=[("C120110","所得_総額"),("C120120","所得_納税者")];

    /// <summary>「統計でみる市区町村のすがた」から、項目の番号で列を選んで読む。値の年は、番号の下の行に書いてある。</summary>
    internal static IEnumerable<出来事の値>すがた(IEnumerable<string[]>行,(string 項目,string 何,int 年)[]項目たち){
        int[]列たち=[];
        var 年を見た=false;
        foreach(var 値 in 行){
            if(列たち.Length==0){
                var 所=項目たち.Select(一つ=>Array.FindIndex(値,文=>表の形.整える(文)==一つ.項目)).ToArray();
                if(所.All(static 列=>列>=0)){ 列たち=所; }
                continue;
            }
            if(!年を見た){
                年を見た=列たち.Select(列=>年を読む(値.ElementAtOrDefault(列)??"")).SequenceEqual(項目たち.Select(static 一つ=>一つ.年));
                continue;
            }
            // 番号と名前の列は、古い版では左の端、新しい版では少し右にある。番号のすぐ右に、日本語の名前がある所を探す。
            var 番号=Array.FindIndex(値,0,列たち.Min(),文=>番号の形().IsMatch(文.Trim()));
            while(番号>=0&&!市区町村名か(値[番号+1])){ 番号=Array.FindIndex(値,番号+1,Math.Max(0,列たち.Min()-番号-1),文=>番号の形().IsMatch(文.Trim())); }
            if(番号<0){ continue; }
            var コード=値[番号].Trim();
            if(コード.Length<3){
                コード=コード.PadLeft(2,'0')+"000";
            }else{
                コード=コード.PadLeft(5,'0');
            }
            var 名=印を外す(値[番号+1]);
            if(コード[2]=='1'&&名.EndsWith('区')){ continue; }
            for(var 番=0;番<列たち.Length;番++){ yield return new(項目たち[番].何,項目たち[番].年,コード,名,値[列たち[番]]); }
        }
        if(!年を見た){ throw new InvalidDataException("項目の番号か、値の年が、思っていた物と違う"); }
    }

    private static bool 市区町村名か(string 文)=>印を外す(文) is { Length:>0 } 名&&名.All(static 字=>字>=0x3000);

    /// <summary>名前の前後に付いた、注の印を外す。</summary>
    private static string 印を外す(string 文)=>表の形.整える(文).Trim([..注の印]);

    private const string 注の印="0123456789０１２３４５６７８９()（）*＊※注";

    [GeneratedRegex(@"^\d{1,2}$|^\d{4,5}$")]private static partial Regex 番号の形();

    /// <summary>世帯の種類の時系列。年ごとに 7 つの列が並び、2 つ目の塊の世帯数が、一般世帯か普通世帯の数。</summary>
    internal static IEnumerable<出来事の値>世帯の種類(IEnumerable<string[]>行,string 種類){
        List<(int 列,int 年)>年たち=[];
        var 段=0;
        foreach(var 値 in 行){
            if(段==0){
                if(表の形.整える(値.FirstOrDefault(""))!="地域"){ continue; }
                年たち=[..値.Select(static (文,列)=>(列,年:年を読む(文))).Where(static 一つ=>一つ.年>1900)];
                段=1;
            }else if(段==1){
                if(年たち.Any(一つ=>!表の形.整える(値.ElementAtOrDefault(一つ.列+2)??"").StartsWith(種類,StringComparison.Ordinal))){ throw new InvalidDataException($"「{種類}」の列がない"); }
                段=2;
            }else if(県の番号の形().Match(表の形.整える(値.FirstOrDefault(""))) is { Success:true } 合う&&!値[0].Contains('（')){
                foreach(var (列,年) in 年たち){ yield return new("世帯_"+種類[..2],年,合う.Groups[1].Value,合う.Groups[2].Value,値.ElementAtOrDefault(列+2)??""); }
            }
        }
        if(段!=2){ throw new InvalidDataException("見出しの行がない"); }
    }

    [GeneratedRegex(@"^(\d{5})_(.+)$")]private static partial Regex 県の番号の形();

    /// <summary>世帯の人数の時系列から、全部の世帯と 1 人の世帯の数を取る。左が一般世帯、右が普通世帯。</summary>
    internal static IEnumerable<出来事の値>世帯の人数(IEnumerable<string[]>行){
        List<(int 列,int 年,string 種類)>年たち=[];
        var 普通の列=-1;
        var 数えた=0;
        foreach(var 値 in 行){
            if(普通の列<0){
                普通の列=Array.FindIndex(値,static 文=>表の形.整える(文).EndsWith("普通世帯",StringComparison.Ordinal));
                if(普通の列>=0&&表の形.整える(値[3])!="一般世帯"){ 普通の列=-1; }
                continue;
            }
            if(年たち.Count==0){
                foreach(var (文,列) in 値.Select(static (文,列)=>(文,列))){
                    var 種類="一般";
                    if(列>=普通の列){ 種類="普通"; }
                    if(年を読む(文)>1900){ 年たち.Add((列,年を読む(文),種類)); }
                }
                continue;
            }
            if(数えた<2&&表の形.整える(値.ElementAtOrDefault(1)??"") is "総数" or "1人"&&表の形.整える(値[0])=="世帯数"){
                数えた++;
                var 何="人数_1人_";
                if(表の形.整える(値[1])=="総数"){ 何="人数_総数_"; }
                foreach(var (列,年,種類) in 年たち){ yield return new(何+種類,年,"00000","全国",値[列]); }
            }
        }
        if(数えた!=2){ throw new InvalidDataException("総数と 1 人の行がない"); }
    }

    internal static bool 対象か(資料 一つ)=>一つ.読み方=="出来事"||一つ.名=="生命表2015_市区町村"||総覧の形().IsMatch(一つ.名);

    [GeneratedRegex(@"^人口動態統計\d{4}_総覧(_(\d\d).+?)?(_版\d+)?$")]private static partial Regex 総覧の形();

    [GeneratedRegex(@"^統計でみる市区町村のすがた(\d{4})_(人口世帯|経済基盤)$")]private static partial Regex すがたの形();

    /// <summary>見出しの読み替えの案で、読み替える先に書ける見出し。</summary>
    internal static string[]知っている見出し=>[..件数の列.Select(static 一つ=>一つ.見出し),..すがたの件数.Concat(すがたの世帯).Concat(すがたの所得).Select(static 一つ=>一つ.項目)];

    private static IEnumerable<string[]>シートの全部(string 所){
        for(var 番=1;;番++){
            string[][]行;
            try{
                行=[..原本.行(所,番)];
            }catch(ArgumentOutOfRangeException){
                yield break;
            }
            foreach(var 値 in 行){ yield return 値; }
        }
    }

    internal static IEnumerable<出来事の値>読む(string 名,int 年,string 所,IReadOnlyDictionary<string,string>?替え=null){
        // 直された表の 2 つ目の版は、名前の終わりに版が付く。読み方は同じ。
        名=名.Replace($"_版{見張り.版(名)}","");
        IEnumerable<string[]>全行()=>読み方の案.当てる(原本.行(所),替え??new Dictionary<string,string>());
        if(総覧の形().Match(名) is { Success:true } 合う){
            var 県=23;
            if(合う.Groups[2].Success){ 県=int.Parse(合う.Groups[2].ValueSpan,CultureInfo.InvariantCulture); }
            return 総覧(全行(),年,県);
        }
        if(すがたの形().Match(名) is { Success:true } 版){
            var 版の年=int.Parse(版.Groups[1].ValueSpan,CultureInfo.InvariantCulture);
            if(版.Groups[2].Value=="経済基盤"){ return すがた(全行(),[..すがたの所得.Select(一つ=>(一つ.項目,一つ.何,版の年-2))]); }
            // 件数は、県ごとの総覧がない 2009 年まで。世帯は、国勢調査の年が新しくなった版だけを使う。
            var 項目たち=版の年 switch{ 2007=>すがたの世帯.Select(static 一つ=>(一つ.項目,一つ.何,2005)),2013=>すがたの世帯.Select(static 一つ=>(一つ.項目,一つ.何,2010)),2018=>すがたの世帯.Select(static 一つ=>(一つ.項目,一つ.何,2015)),2023=>すがたの世帯.Select(static 一つ=>(一つ.項目,一つ.何,2020)),_=>[] };
            if(版の年<2013){ 項目たち=項目たち.Concat(すがたの件数.Select(一つ=>(一つ.項目,一つ.何,版の年-3))); }
            return すがた(全行(),[..項目たち]);
        }
        if(名.EndsWith("_世帯の種類_一般",StringComparison.Ordinal)){ return 世帯の種類(全行(),"一般世帯"); }
        if(名.EndsWith("_世帯の種類_普通",StringComparison.Ordinal)){ return 世帯の種類(全行(),"普通世帯"); }
        if(名.EndsWith("_世帯人員の人数_全国",StringComparison.Ordinal)){ return 世帯の人数(全行()); }
        if(名.EndsWith("_県",StringComparison.Ordinal)){ return 県ごとの年次(全行(),名.Split('_')[1].Replace("婚姻","結婚")); }
        if(名.EndsWith("_全国",StringComparison.Ordinal)){ return 年ごとの全国(全行()); }
        return 寿命(シートの全部(所),年);
    }
}

/// <summary>読んだ値を 2 つの側に分けて入れ、答えの表を作る。</summary>
internal sealed class 出来事(string ふつうの根,string 保管の根) {
    private const string 列の宣言="(資料 varchar,何 varchar,年 integer,地域コード varchar,地域名 varchar,文字 varchar)";
    internal string ふつう=>Path.Combine(ふつうの根,"元_出来事");
    private string 保管=>Path.Combine(保管の根,"元_出来事");

    /// <param name="残す">前に取り込んだ値を、読み直さずにそのまま使う資料。毎年の更新で、新しい表だけを読む時に渡す。</param>
    internal (int ふつうの値,int 封印した値)入れる(IReadOnlyList<(string 資料,Func<List<出来事の値>>読む)>表たち,封印 封印,IReadOnlySet<string>?残す=null){
        Directory.CreateDirectory(this.ふつう);
        Directory.CreateDirectory(this.保管);
        var 読んだ=new List<出来事の値>[表たち.Count];
        System.Collections.Concurrent.ConcurrentQueue<string>悪い=new();
        Parallel.For(0,表たち.Count,new ParallelOptions{ MaxDegreeOfParallelism=3 },番=>{
            try{
                読んだ[番]=表たち[番].読む();
            }catch(Exception 失敗)when(失敗 is InvalidDataException or InvalidOperationException or IndexOutOfRangeException or IOException){
                悪い.Enqueue($"{表たち[番].資料}: {失敗.Message}");
            }
        });
        if(!悪い.IsEmpty){ throw new InvalidDataException(string.Join('\n',悪い.Order(StringComparer.Ordinal))); }
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,$"create table ふつう{列の宣言};create table 保管{列の宣言}");
        if(残す is not null){
            foreach(var (表,所) in new[]{ ("ふつう",this.ふつう),("保管",this.保管) }){ 庫.実行(線,$"insert into {表} from read_parquet({庫.文字(Path.Combine(所,"値.parquet"))}) where 資料 in({string.Join(',',残す.Select(庫.文字))})"); }
            var 抜け=残す.Count-庫.数(線,"select count(distinct 資料) from (from ふつう union all from 保管)");
            if(抜け!=0){ throw new InvalidDataException($"前に取り込んだはずの資料のうち、{抜け} 個の値がない。先に「出来事を取り込む」を動かす"); }
        }
        var (ふつうの値,封印した値)=(0,0);
        using(var ふつうへ=線.CreateAppender("ふつう")){
            using var 保管へ=線.CreateAppender("保管");
            for(var 番=0;番<読んだ.Length;番++){
                if(読んだ[番].Count==0){ throw new InvalidDataException($"{表たち[番].資料}: 値が 1 つもない"); }
                foreach(var 一つ in 読んだ[番]){
                    var 先=ふつうへ;
                    if(封印.封印した地域か([一つ.コード,一つ.地域])){
                        先=保管へ;
                        封印した値++;
                    }else{
                        ふつうの値++;
                    }
                    先.CreateRow().AppendValue(表たち[番].資料).AppendValue(一つ.何).AppendValue(一つ.年).AppendValue(一つ.コード).AppendValue(一つ.地域).AppendValue(一つ.文字).EndRow();
                }
            }
        }
        // 市区町村の和が県と同じかは、封印した行も入れて、この中だけで調べる。値は出さない。
        var 合わない=庫.数(線,"""
            with 全 as(from ふつう union all from 保管),数 as(select *,case when trim(文字) in('-','－') then 0 else try_cast(replace(文字,',','') as bigint) end 値 from 全 where 資料 like '%総覧%' and 地域コード<>'00000')
            select count(*) from (select 何,年,left(地域コード,2) 県 from 数 group by all having sum(値) filter(地域コード like '%000')<>sum(値) filter(地域コード not like '%000') or count(値)<count(*))
            """);
        // 「すがた」の表は、2006 年に 2 つに分かれた山梨県の村の分が抜けている。沖縄県は、2005 年の離婚が 1 件だけ合わない。所得は、百万円で丸めてある。
        var 違う所=庫.文の列(線,"""
            with 全 as(from ふつう union all from 保管),数 as(select *,try_cast(replace(replace(trim(文字),',',''),'-','0') as double) 値 from 全 where 資料 like '%のすがた%')
            select 資料||' '||何||' 県'||県 from (select 資料,何,left(地域コード,2) 県,sum(値) filter(地域コード like '%000') 県の値,sum(値) filter(地域コード not like '%000') 和,count(*)-count(値) 空 from 数 group by all) where 県の値 is null or 和 is null or 空>0 or abs(和-県の値)>case when 県='19' then 県の値*0.005 when 何='所得_総額' then 100 else 1 end
            """);
        if(合わない>0||違う所.Count>0){ throw new InvalidDataException($"市区町村の和が県の値と違う組が、総覧に {合わない} ある。ほかに "+string.Join('、',違う所.Take(20))); }
        // どちらの側も確かめてから書く。
        foreach(var (表,所) in new[]{ ("ふつう",this.ふつう),("保管",this.保管) }){ 前と同じか(線,表,Path.Combine(所,"値.parquet")); }
        foreach(var (表,所) in new[]{ ("保管",this.保管),("ふつう",this.ふつう) }){ 書き替える(線,表,Path.Combine(所,"値.parquet")); }
        return (ふつうの値,封印した値);
    }

    /// <summary>毎年、新しい資料が増え、新しい版に替わった資料は抜ける。前からある資料の値が変わることは許さない。</summary>
    private static void 前と同じか(DuckDBConnection 線,string 表,string 先){
        if(!File.Exists(先)){ return; }
        var 前=$"read_parquet({庫.文字(先)})";
        var 違い=庫.文の列(線,$"with 両方 as(select 資料 from {表} intersect select 資料 from {前}),今 as(from {表} where 資料 in(from 両方)),昔 as(from {前} where 資料 in(from 両方)) select distinct 資料 from ((from 今 except all from 昔) union all (from 昔 except all from 今)) order by 1 limit 5");
        if(違い.Count>0){ throw new InvalidDataException($"前に取り込んだ値と違う資料がある: {string.Join('、',違い)}"); }
    }

    private static void 書き替える(DuckDBConnection 線,string 表,string 先){
        庫.実行(線,$"copy (from {表} order by all) to {庫.文字(先+".途中")} (format parquet)");
        File.Move(先+".途中",先,true);
    }

    /// <summary>窓口に、出来事と寿命を足す。</summary>
    internal void 作る(DuckDBConnection 線,ILookup<string,移り>移り,IReadOnlyList<訂正>直し,bool 止めるか){
        庫.実行(線,$"create schema 出来事;create table 出来事.元 as select * exclude(文字),文字,case when trim(文字) in('-','－') then 0 else try_cast(replace(trim(文字),',','') as double) end 値 from ({訂正の帳簿.重ねる(訂正の帳簿.出来事の表,ふつうの根,直し)});create table 出来事.今へ(資料 varchar,コード varchar,今のコード varchar,分かれた boolean)");
        // 年の途中で合併した町は、合併する前の分だけの行が、その年の表に残る。年の初めの範囲からたどる。
        // 「すがた」の市区町村の範囲は、版の前の年の春には決まっている。そこからたどる。
        var 昔=庫.行(線,"select distinct 資料,地域コード,case when 資料 like '%のすがた%' then (regexp_extract(資料,'(\\d{4})_',1)::int-1)||'-03-31' else 年||'-01-01' end from 出来事.元 where 地域コード not like '%000'");
        using(var 足す=線.CreateAppender("出来事","今へ")){
            foreach(var 行 in 昔){
                foreach(var (コード,分かれた) in 合併.たどる(行[1],行[2],移り)){ 足す.CreateRow().AppendValue(行[0]).AppendValue(行[1]).AppendValue(コード).AppendValue(分かれた).EndRow(); }
            }
        }
        // 件数を人口で割るための、年ごとの年齢 3 区分の人口。公式の件数のある、最後の年まで。
        var 最後=(int)庫.数(線,"select max(年) from 出来事.元 where 何='出生' and 地域コード='00000'");
        庫.実行(線,"create table 出来事.人(年 integer,地域コード varchar,若い double,働く double,年寄り double)");
        foreach(var 年 in Enumerable.Range(1899,5).Concat([1920,1930,1940]).Concat(Enumerable.Range(0,12).Select(static 番=>1950+番*5)).Concat(Enumerable.Range(2004,最後-2003)).Distinct()){
            庫.実行(線,$"insert into 出来事.人 select {年},地域コード,sum(値) filter(年齢='0～14歳'),sum(値) filter(年齢='15～64歳'),sum(値) filter(年齢='65歳以上') from 必ず.その年の日本({年}) where 性='総数' group by 地域コード");
        }
        庫.実行(線,全国の庫.読む("出来事.sql"));
        庫.実行(線,全国の庫.読む("世帯と所得.sql"));
        var 悪い=庫.文の列(線,"select 内容 from (from 出来事.止まる理由 union all from 出来事.家の止まる理由) order by 内容 limit 20");
        if(止めるか&&悪い.Count>0){ throw new InvalidDataException("出来事の検算に外れた。\n"+string.Join('\n',悪い)); }
    }
}
