using System.Globalization;

namespace 統計庫;

/// <summary>1 つの市区町村の、性と年齢の組（行）× 内訳（列）の人数。</summary>
internal sealed record 市の表(string コード,double[]値,double[]行の計,double[]列の計,double 総数);

/// <summary>
/// 値が分かっている市区町村をわざと隠し、合計と、ほかの地域の形から当てて、外れを測る。隠した値は、当てる側へ渡さない。
/// 人が 1 人もいない市区町村は、当てる相手にしない。
/// </summary>
internal static class 隠して当てる {
    internal const string 総数だけ="総数だけ。どの欄も同じ数";
    internal const string 総数と全国="総数と、全国の形";
    internal const string 総数と県="総数と、県の形";
    internal const string 総数と似た市="総数と、人数の近い市の形";
    internal const string 合計だけ="2 種類の合計だけ";
    internal const string 合計と全国="2 種類の合計と、全国の形";
    internal const string 合計と県="2 種類の合計と、県の形";
    internal const string 合計と似た市="2 種類の合計と、似た市の形";
    internal static readonly string[]方法=[総数だけ,総数と全国,総数と県,総数と似た市,合計だけ,合計と全国,合計と県,合計と似た市];
    /// <summary>［仮定］似た市として形を借りる数。</summary>
    internal const int 似た市の数=20;
    /// <summary>幅の中に入ってほしい割合。</summary>
    internal const double 決めた割合=0.9;
    /// <summary>幅を決める時の、当てた人数の区切り。</summary>
    private static readonly double[]区切り=[1,3,10,30,100,300,1000,3000];
    internal static int 段の数=>区切り.Length+1;

    internal static int 段(double 当てた数){
        var 番=Array.FindIndex(区切り,一つ=>当てた数<一つ);
        if(番<0){ return 区切り.Length; }
        return 番;
    }

    /// <summary>形に、行の計と列の計が合うまで、かわるがわる倍を掛ける。形が 0 の所は、合計に合わせられるように、ごく小さい数にしておく。</summary>
    internal static double[]合わせる(double[]形,double[]行の計,double[]列の計){
        var 出=形.Select(static 値=>Math.Max(値,1e-9)).ToArray();
        var 列=列の計.Length;
        for(var 回=0;回<500;回++){
            for(var 番=0;番<行の計.Length;番++){
                var 今=出.AsSpan(番*列,列);
                var 和=0d;
                foreach(var 値 in 今){ 和+=値; }
                var 倍=0d;
                if(和>0){ 倍=行の計[番]/和; }
                foreach(ref var 値 in 今){ 値*=倍; }
            }
            var 外れ=0d;
            for(var 番=0;番<列;番++){
                var 和=0d;
                for(var 所=番;所<出.Length;所+=列){ 和+=出[所]; }
                外れ=Math.Max(外れ,Math.Abs(和-列の計[番]));
                var 倍=0d;
                if(和>0){ 倍=列の計[番]/和; }
                for(var 所=番;所<出.Length;所+=列){ 出[所]*=倍; }
            }
            if(外れ<1e-3){ break; }
        }
        return 出;
    }

    private static double[]割合にする(IReadOnlyList<double>値){
        var 和=値.Sum();
        return [..値.Select(一つ=>一つ/Math.Max(和,1e-9))];
    }

    private static double[]足す(IEnumerable<市の表>元,int 数){
        var 出=new double[数];
        foreach(var 一つ in 元){
            for(var 番=0;番<数;番++){ 出[番]+=一つ.値[番]; }
        }
        return 出;
    }

    private static double[]引く(double[]全部,double[]一つ)=>[..全部.Zip(一つ,static (甲,乙)=>甲-乙)];

    /// <summary>人数の大きさと、2 種類の合計の割合が近い市を選ぶ。組み合わせの中身は見ない。</summary>
    private static double[]特徴(市の表 市)=>[Math.Log(市.総数)/20,..割合にする(市.行の計),..割合にする(市.列の計)];

    private static double 離れ(double[]甲,double[]乙){
        var 和=0d;
        for(var 番=0;番<甲.Length;番++){ 和+=(甲[番]-乙[番])*(甲[番]-乙[番]); }
        return 和;
    }

    /// <summary>1 つの市を、全部の方法で当てる。使うのは、その市の合計と、その市を除いたほかの市の表だけ。</summary>
    internal static double[][][]当てる(IReadOnlyList<市の表>市,int 行の数,int 列の数){
        var 欄=行の数*列の数;
        var 全国=足す(市,欄);
        var 県=市.GroupBy(static 一つ=>一つ.コード[..2]).ToDictionary(static 組=>組.Key,組=>足す(組,欄));
        var 特徴の列=市.Select(特徴).ToArray();
        var 出=new double[市.Count][][];
        Parallel.For(0,市.Count,new ParallelOptions{ MaxDegreeOfParallelism=3 },番=>{
            var 相手=市[番];
            var 全国の形=引く(全国,相手.値);
            var 県の形=引く(県[相手.コード[..2]],相手.値);
            double[]近い市(Func<int,double>遠さ)=>足す(Enumerable.Range(0,市.Count).Where(ほか=>ほか!=番).OrderBy(遠さ).Take(似た市の数).Select(ほか=>市[ほか]),欄);
            // 総数しか分からない時は、総数だけで選ぶ。
            var 人数の近い市=近い市(ほか=>Math.Abs(Math.Log(市[ほか].総数/相手.総数)));
            var 似た市=近い市(ほか=>離れ(特徴の列[ほか],特徴の列[番]));
            double[]総数で(double[]形)=>[..割合にする(形).Select(値=>値*相手.総数)];
            double[]合計で(double[]形)=>合わせる(形,相手.行の計,相手.列の計);
            var 同じ=Enumerable.Repeat(1d,欄).ToArray();
            出[番]=[総数で(同じ),総数で(全国の形),総数で(県の形),総数で(人数の近い市),合計で(同じ),合計で(全国の形),合計で(県の形),合計で(似た市)];
        });
        return 出;
    }

    /// <summary>欄ごとの外れの合計を、人数で割る。</summary>
    internal static double 外れ(double[]当てた,市の表 本当)=>当てた.Zip(本当.値,static (甲,乙)=>Math.Abs(甲-乙)).Sum()/本当.総数;

    /// <summary>当てた人数の段ごとに、外れの大きさを人数の平方根で割った物の、決めた割合の点を求める。</summary>
    internal static double[]幅を決める(IEnumerable<(double 当てた,double 本当)>組){
        var 段ごと=Enumerable.Range(0,段の数).Select(static _=>new List<double>()).ToArray();
        foreach(var (当てた,本当) in 組){ 段ごと[段(当てた)].Add(Math.Abs(当てた-本当)/Math.Sqrt(当てた+1)); }
        return [..段ごと.Select(static 列=>{
            if(列.Count==0){ return double.NaN; }
            列.Sort();
            return 列[Math.Min(列.Count-1,(int)Math.Ceiling(決めた割合*(列.Count+1))-1)];
        })];
    }

    internal static (double 低い,double 高い)幅(double 当てた,double[]決めた幅){
        var 半分=決めた幅[段(当てた)]*Math.Sqrt(当てた+1);
        return (Math.Max(0,当てた-半分),当てた+半分);
    }

    /// <summary>ふつうの側の全国のデータベースから、市町村と区の表を読む。内訳は、足すと総数になる物だけを並べる。</summary>
    internal static (List<市の表>市,int 行の数,int 列の数)読む(DuckDB.NET.Data.DuckDBConnection 線,string 資料,string 軸,IReadOnlyList<string>内訳){
        var 元=庫.行(線,$"""
            select 地域コード,性,coalesce(年齢の下限,-1),{軸},値 from 使う
            where 資料={庫.文字(資料)} and 国籍='国籍総数' and 数えた物='人' and not 再掲 and 年齢の種類 in('区間','総数') and 性 in('男','女') and 段 in('市町村','区') and {軸} in({string.Join(',',内訳.Append("総数").Select(庫.文字))})
            """);
        static double 数(string 文)=>double.Parse(文,CultureInfo.InvariantCulture);
        var 齢=元.Select(static 行=>行[2]).Where(static 文=>文!="-1").Distinct().OrderBy(数).ToArray();
        List<市の表>出=[];
        foreach(var 組 in 元.GroupBy(static 行=>行[0]).OrderBy(static 組=>組.Key,StringComparer.Ordinal)){
            var 値=組.ToDictionary(static 行=>(行[1],行[2],行[3]),static 行=>数(行[4]));
            string[]両方=["男","女"];
            var 中=両方.SelectMany(性=>齢.SelectMany(一つ=>内訳.Select(項=>値[(性,一つ,項)]))).ToArray();
            var 行の計=中.Chunk(内訳.Count).Select(static 一つ=>一つ.Sum()).ToArray();
            var 公式の行の計=両方.SelectMany(性=>齢.Select(一つ=>値[(性,一つ,"総数")])).ToArray();
            var 列の計=Enumerable.Range(0,内訳.Count).Select(番=>中.Where((_,所)=>所%内訳.Count==番).Sum()).ToArray();
            var 公式の列の計=内訳.Select(項=>両方.Sum(性=>値[(性,"-1",項)])).ToArray();
            if(!行の計.SequenceEqual(公式の行の計)||!列の計.SequenceEqual(公式の列の計)){ throw new InvalidDataException($"{資料}: 内訳の和が、公式の総数と合わない市がある"); }
            var 総数=中.Sum();
            if(総数>0){ 出.Add(new(組.Key,中,行の計,列の計,総数)); }
        }
        return (出,齢.Length*2,内訳.Count);
    }

    /// <summary>県のコードで 2 つに分ける。幅は片方の県だけで決め、もう片方の県で、中に入る割合を確かめる。</summary>
    internal static bool 決める側か(市の表 市)=>int.Parse(市.コード.AsSpan(0,2),CultureInfo.InvariantCulture)%2==0;

    internal static double 点(IEnumerable<double>値,double 割合){
        var 列=値.Order().ToArray();
        return 列[(int)Math.Round(割合*(列.Length-1))];
    }

    internal static void する(DuckDB.NET.Data.DuckDBConnection 線,TextWriter 先){
        foreach(var (資料,軸,内訳) in new (string,string,string[])[]{
            ("国勢調査2020_年齢と産業","産業",["農業,林業","漁業","鉱業,採石業,砂利採取業","建設業","製造業","電気・ガス・熱供給・水道業","情報通信業","運輸業,郵便業","卸売業,小売業","金融業,保険業","不動産業,物品賃貸業","学術研究,専門・技術サービス業","宿泊業,飲食サービス業","生活関連サービス業,娯楽業","教育,学習支援業","医療,福祉","複合サービス事業","サービス業(他に分類されないもの)","公務(他に分類されるものを除く)","分類不能の産業"]),
            ("国勢調査2020_年齢と学歴","学歴",["小学校","中学校","高校・旧中","短大・高専","大学","大学院","卒業者の不詳","在学者","未就学者","不詳"]),
            ("国勢調査2020_年齢と働いているか","労働力状態",["主に仕事","家事のほか仕事","通学のかたわら仕事","休業者","完全失業者","家事","通学","その他"]),
            ("国勢調査2020_年齢と配偶関係","配偶関係",["未婚","有配偶","死別","離別"]),
        }){
            var (市,行の数,列の数)=読む(線,資料,軸,内訳);
            var 当てた=当てる(市,行の数,列の数);
            先.WriteLine($"{資料}: 市町村と区 {市.Count}、1 つに {行の数*列の数} 欄");
            for(var 番=0;番<方法.Length;番++){
                var 外れの列=市.Select((一つ,所)=>(外れ:外れ(当てた[所][番],一つ),一つ.総数)).ToArray();
                var 小さい=外れの列.Where(static 一つ=>一つ.総数<5000).Select(static 一つ=>一つ.外れ);
                var 大きい=外れの列.Where(static 一つ=>一つ.総数>=100000).Select(static 一つ=>一つ.外れ);
                IEnumerable<(double,double)>組(bool 決める側)=>市.SelectMany((一つ,所)=>{
                    if(決める側か(一つ)!=決める側){ return []; }
                    return 当てた[所][番].Zip(一つ.値);
                });
                var 決めた幅=幅を決める(組(true));
                var 中=new long[段の数];
                var 全部=new long[段の数];
                foreach(var (値,本当) in 組(false)){
                    var 場所=段(値);
                    全部[場所]++;
                    var (低い,高い)=幅(値,決めた幅);
                    if(本当>=低い&&本当<=高い){ 中[場所]++; }
                }
                var 段の割合=中.Zip(全部).Where(static 一つ=>一つ.Second>=200).Select(static 一つ=>(double)一つ.First/一つ.Second).ToArray();
                先.WriteLine(string.Create(CultureInfo.InvariantCulture,$"  {方法[番]}: 外れの真ん中 {点(外れの列.Select(static 一つ=>一つ.外れ),0.5):P1}、悪い方から 1 割 {点(外れの列.Select(static 一つ=>一つ.外れ),0.9):P1}、小さい町 {点(小さい,0.5):P1}、大きい市 {点(大きい,0.5):P1}。幅の中 {(double)中.Sum()/全部.Sum():P1}、人数の段ごと {段の割合.Min():P1}〜{段の割合.Max():P1}"));
            }
        }
    }
}
