using System.Globalization;
using System.Text;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>1 つの市区町村について、ゲームが読む 2020 年の表の一式を、原本から直接作る。市の値がない所は、県の値を借りて、どこを借りたかを返す。</summary>
internal static class 市の一式 {
    private const string 見本の市="一宮市/";
    private const string 見本の県="23";
    /// <summary>数をそのまま書くと、1 バイトの数として書き込まれるので、型を決めておく。</summary>
    private static readonly int 形の版=1;
    /// <summary>まだ数が出ていない欄の印。出生が 5 人未満の時などに使われる。</summary>
    private const string 出していない="…";
    /// <summary>計算だけに使い、そのままは書き出さない資料。</summary>
    private static readonly string[]計算の材料=["国勢調査2015_年齢と配偶関係"];
    private const string 在学の資料="就業構造基本調査2017_年齢と教育_愛知県";
    private static readonly string[]純移動率の材料=["国勢調査2020_人口_年齢各歳","国勢調査2020_年齢と配偶関係","国勢調査2015_補った_人口_年齢各歳","生命表2015_市区町村"];

    internal readonly record struct 一つの表(string 名,string 文,string 印);

    /// <summary>1 つの資料から読んだ物。借りた欄がなければ、印は「元の値」になる。</summary>
    internal readonly record struct 材料(読んだ表 表,string 印);

    /// <param name="原本の所">資料の名前から、原本のファイルの場所を返す。</param>
    /// <param name="人口の割合">県の人口の中の、市の人口の割合。県の数を借りる時に掛ける。</param>
    internal static List<一つの表>作る(帳簿 帳,Func<string,string>原本の所,対象の市 市,対象の市 県,double 人口の割合){
        if(帳.封印.封印した地域か([市.コード,市.名])){ throw new InvalidOperationException($"{市.名}は封印してある。書き出さない"); }
        var 元の形=帳.開く("CSVの形");
        // 一宮市の名前で始まる表だけが、市ごとの表である。
        表 形=new(元の形.見出し,[..元の形.行.Where(行=>元の形.値(行,"CSV").StartsWith(見本の市,StringComparison.Ordinal))]);
        string[]資料たち=[..形.行.SelectMany(行=>形.値(行,"資料").Split(';')).Concat(計算の材料).Append(在学の資料).Distinct()];
        Dictionary<string,材料>読んだ=[];
        var 直し=new 訂正の帳簿(帳.所).効く物;
        Parallel.ForEach(資料たち,new ParallelOptions{ MaxDegreeOfParallelism=3 },名=>{
            var 出=読む(帳,原本の所,名,市,県,人口の割合,直し);
            if(出 is { } 物){ lock(読んだ){ 読んだ[名]=物; } }
        });
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.帳簿を入れる(線,帳);
        元を入れる(線,読んだ);
        List<一つの表>全部=[];
        foreach(var 行 in 形.行){
            var 名=市.名+"/"+形.値(行,"CSV")[見本の市.Length..];
            var 元=形.値(行,"資料").Split(';');
            if(元.All(読んだ.ContainsKey)){
                全部.Add(new(名,書き出し.作る(線,new 表(形.見出し,[行])).Single().文,印をまとめる(元,読んだ)));
            }else{
                全部.Add(new(名,"","ない"));
            }
        }
        庫.実行(線,全国の庫.読む("作る.sql"));
        全部.Add(new(市.名+"/純移動率.csv",書き出し.純移動率(名=>全部.Single(一つ=>一つ.名==$"{市.名}/{名}.csv").文),印をまとめる(純移動率の材料,読んだ)+"から計算"));
        全部.Add(new(市.名+"/未婚の変化_2015-2020.csv",書き出し.未婚の変化(線).Single().文,印をまとめる(計算の材料,読んだ)+"から計算"));
        全部.Add(new(県.名+"/在学者の学校_2017.csv",書き出し.在学者の学校(線,在学の資料),"県の値"));
        return 全部;
    }

    private static string 印をまとめる(string[]元,Dictionary<string,材料>読んだ)=>string.Join('・',元.Select(一つ=>{
        var 印=読んだ[一つ].印;
        if(元.Length>1&&印!="元の値"){ 印=一つ+"は"+印; }
        return 印;
    }).Distinct());

    internal static 材料?読む(帳簿 帳,Func<string,string>原本の所,string 名,対象の市 市,対象の市 県,double 人口の割合,IReadOnlyList<訂正>?直し=null){
        var 所=名;
        // 町の表と人口動態の総覧は、県ごとにファイルが分かれている。
        var 県ごと=帳.資料.ContainsKey($"{名}_01北海道");
        if(県ごと&&市.コード[..2]!=見本の県){ 所=$"{名}_{市.コード[..2]}{県.名}"; }
        if(名==在学の資料){ return new(表の形.合う形で読む(名,帳.形[名],原本の所(名),帳.封印,県),"県の値"); }
        var 率か=名.StartsWith("生命表",StringComparison.Ordinal)||名.Contains("出生率",StringComparison.Ordinal);
        try{
            var 表=表の形.合う形で読む(名,帳.形[名],原本の所(所),帳.封印,市);
            var 重ねた=訂正の帳簿.市の表に重ねる(表,名,市.コード,直し??[]);
            if(市.区に分かれるか){
                区の名を付ける(表);
                市の全体を残す(表,市);
            }
            if(伏せた町を外す(表) is >0 and var 町){ return new(表,$"元の値（人数を伏せた {町} の町は、合わせた先の町に含む）"); }
            if(重ねた.Count>0){ return new(表,$"元の値（訂正 {string.Join('、',重ねた)} を重ねた）"); }
            if(!率か||!表.値.Any(static 欄=>欄.文字==出していない)){ return new(表,"元の値"); }
            var 県の表=表の形.合う形で読む(名,帳.形[名],原本の所(所),帳.封印,県);
            var 県の値=県の表.値.GroupBy(static 欄=>欄.列).ToDictionary(static 組=>組.Key,static 組=>組.First().文字);
            var 数=表.値.Count(static 欄=>欄.文字==出していない);
            for(var 番=0;番<表.値.Count;番++){
                if(表.値[番].文字==出していない){ 表.値[番]=表.値[番] with{ 文字=県の値[表.値[番].列] }; }
            }
            return new(表,$"出していない {数} 欄だけ、県の率を借りた");
        }catch(市の行がない){
        }
        try{
            var 表=表の形.合う形で読む(名,帳.形[名],原本の所(所),帳.封印,県);
            訂正の帳簿.市の表に重ねる(表,名,県.コード,直し??[]);
            if(率か){ return new(表,"県の率を借りた"); }
            var 桁=3;
            if(県ごと){ 桁=0; }
            for(var 番=0;番<表.値.Count;番++){
                if(double.TryParse(表.値[番].文字.Replace(",",""),NumberStyles.Float,CultureInfo.InvariantCulture,out var 値)){ 表.値[番]=表.値[番] with{ 文字=Math.Round(値*人口の割合,桁).ToString(CultureInfo.InvariantCulture) }; }
            }
            return new(表,"県の数に、人口の割合を掛けた");
        }catch(市の行がない){
            return null;
        }
    }

    /// <summary>人の少ない町は数が伏せてあり、隣の町の行に足してある。足した先だけを残せば、合計は変わらない。</summary>
    private static int 伏せた町を外す(読んだ表 表){
        if(!表.左.Any(static 一つ=>一つ.軸=="秘匿処理")){ return 0; }
        // 下の丁目が全部伏せてある町は、秘匿の印がなく、値だけが全部「X」になっている。
        var 伏せた=表.値.GroupBy(static 欄=>欄.行).Where(static 組=>組.All(static 欄=>欄.文字=="X")).Select(static 組=>組.Key).ToHashSet();
        if(伏せた.Count==0){ return 0; }
        var 段=表.左.Where(static 一つ=>一つ.軸=="地域階層レベル").ToDictionary(static 一つ=>一つ.行,static 一つ=>一つ.文字);
        // 4 段目は字と丁目で、町の一式には出さない。
        var 数=表.左.Where(一つ=>一つ.軸=="町丁字コード"&&伏せた.Contains(一つ.行)&&段[一つ.行]!="4").Select(static 一つ=>一つ.文字).Distinct().Count();
        表.左.RemoveAll(一つ=>伏せた.Contains(一つ.行));
        表.値.RemoveAll(欄=>伏せた.Contains(欄.行));
        return 数;
    }

    /// <summary>年の途中で政令指定都市になった年は、なる前の分だけの、番号の付いた行も残る。名前だけの行が 1 年の全体なので、あればそれだけを使う。</summary>
    private static void 市の全体を残す(読んだ表 表,対象の市 市){
        var 全体=表.左.Where(一つ=>表の形.整える(一つ.文字)==市.名).Select(static 一つ=>一つ.行).ToHashSet();
        var 途中=表.左.Where(一つ=>!全体.Contains(一つ.行)&&一つ.軸=="地域").Select(static 一つ=>一つ.行).ToHashSet();
        if(全体.Count==0||途中.Count==0){ return; }
        表.左.RemoveAll(一つ=>途中.Contains(一つ.行));
        表.値.RemoveAll(欄=>途中.Contains(欄.行));
    }

    /// <summary>町の番号と名前は、区が違うと重なる。名前の前に区の名前を付けて、別の町と分かるようにする。</summary>
    private static void 区の名を付ける(読んだ表 表){
        if(!表.左.Any(static 一つ=>一つ.軸=="町丁字コード")){ return; }
        var 区=表.左.Where(static 一つ=>一つ.軸=="市区町村名").ToDictionary(static 一つ=>一つ.行,static 一つ=>一つ.文字);
        for(var 番=0;番<表.左.Count;番++){
            var (行,軸,文字)=表.左[番];
            if(軸=="大字・町名"){ 表.左[番]=(行,軸,string.Join(' ',((string[])[区[行],文字]).Where(static 文=>文.Length>0))); }
        }
    }

    private static void 元を入れる(DuckDBConnection 線,Dictionary<string,材料>読んだ){
        庫.実行(線,"create temp table 仮の値(資料 varchar,形の版 integer,行 integer,列 integer,文字 varchar);create temp table 仮の見出し(資料 varchar,形の版 integer,向き varchar,行 integer,列 integer,軸 varchar,文字 varchar)");
        using(var 値へ=線.CreateAppender("仮の値")){
            foreach(var (名,(表,_)) in 読んだ){
                foreach(var 欄 in 表.値){ 値へ.CreateRow().AppendValue(名).AppendValue(形の版).AppendValue(欄.行).AppendValue(欄.列).AppendValue(欄.文字).EndRow(); }
            }
        }
        using(var 見出しへ=線.CreateAppender("仮の見出し")){
            foreach(var (名,(表,_)) in 読んだ){
                foreach(var (行,軸,文字) in 表.左){ 見出しへ.CreateRow().AppendValue(名).AppendValue(形の版).AppendValue("左").AppendValue(行).AppendValue((int?)null).AppendValue(軸).AppendValue(文字).EndRow(); }
                foreach(var 欄 in 表.上){ 見出しへ.CreateRow().AppendValue(名).AppendValue(形の版).AppendValue("上").AppendValue((int?)null).AppendValue(欄.列).AppendValue(欄.軸).AppendValue(欄.文字).EndRow(); }
            }
        }
        庫.実行(線,"create table 元.値 as from 仮の値 order by 資料,行,列;create table 元.見出し as from 仮の見出し order by 資料,行,列");
    }

    /// <summary>どの表が元の値で、どこを借りたかの一覧。</summary>
    internal static string 印の表(IEnumerable<一つの表>全部){
        StringBuilder 文=new("表,値の生まれ方\n");
        foreach(var 一つ in 全部){ 文.Append(一つ.名).Append(',').Append(一つ.印).Append('\n'); }
        return 文.ToString();
    }
}
