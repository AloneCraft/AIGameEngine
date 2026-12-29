using System.Globalization;

namespace 人工人間.社会;

/// <summary>2020 年から 5 年動かした後の一般世帯の数を、性と世帯主の年齢ごとの 1 人の世帯と、ほかの世帯に分けて、国勢調査と比べる。2025 年の値は比べるだけに使う［Validation_Lv2 の「世帯の数の内訳」］。</summary>
internal static class 世帯の内訳 {
    private const int 月数=60;
    /// <summary>15〜19 歳から、5 歳ごと。最後は 85 歳から。</summary>
    private const int 組の数=15;
    private static readonly string[]性の名=["1_男","2_女"];

    private sealed class 数 {
        /// <summary>［性］［年齢の組］。</summary>
        internal readonly double[,]人=new double[2,組の数],一人=new double[2,組の数];
        internal double 世帯;
    }

    internal static int する(int くじの数){
        var (住民,率)=振り返り.始めの住民(2020);
        var 結果=new (数 始め,数 終わり,int 悪い)[くじの数];
        Parallel.For(0,くじの数,new(){ MaxDegreeOfParallelism=4 },番=>{
            using 世界 世界=new(住民,(ulong)番+1,2020,率,true,new(効き:アプリの効き.合わせた値,感染症:広まり.感染症));
            var 始め=数える(世界);
            for(var 月=0;月<月数;月++){ 世界.進める(); }
            結果[番]=(始め,数える(世界),検査.する(世界).Values.Sum());
        });
        var 始め=平均([..結果.Select(static 一つ=>一つ.始め)]);
        var 終わり=平均([..結果.Select(static 一つ=>一つ.終わり)]);
        var (前,後)=(国勢調査(Path.Combine(決まり.統計の根,"一宮市")),国勢調査(Path.Combine(決まり.統計の根,"2025年","一宮市")));
        Console.WriteLine($"2020年10月から{月数}か月、くじ {くじの数} 通りの平均。つじつまの合わない物 {結果.Sum(static 一つ=>一つ.悪い)} 件");
        double 全部(double[,]表)=>表.Cast<double>().Sum();
        Console.WriteLine("| 一般世帯の数 | 2020年：シミュレーション／国勢調査 | 2025年：シミュレーション／国勢調査 |");
        Console.WriteLine("|---|---|---|");
        Console.WriteLine($"| 全部 | {始め.世帯:N0}／{前.世帯:N0} | {終わり.世帯:N0}／{後.世帯:N0} |");
        Console.WriteLine($"| 1人の世帯 | {全部(始め.一人):N0}／{全部(前.一人):N0} | {全部(終わり.一人):N0}／{全部(後.一人):N0} |");
        Console.WriteLine($"| ほかの世帯（国勢調査は家族の種類の分からない世帯を含む） | {始め.世帯-全部(始め.一人):N0}／{前.世帯-全部(前.一人):N0} | {終わり.世帯-全部(終わり.一人):N0}／{後.世帯-全部(後.一人):N0} |");
        Console.WriteLine("2025年の、性と年齢ごとの1人の世帯（シミュレーション／国勢調査）。多すぎる分は、人が多い分と、1人で暮らす割合が高い分に分ける。");
        Console.WriteLine("| 性 | 年齢 | 人口 | 1人の世帯 | 割合 | 2020年の実際の割合 | 多すぎる数：人が多い分 | 多すぎる数：割合が高い分 |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|");
        for(var 性=0;性<2;性++){
            var (人の分,割合の分)=(0.0,0.0);
            for(var 組=0;組<組の数;組++){
                var (人,一人,実の人,実の一人)=(終わり.人[性,組],終わり.一人[性,組],後.人[性,組],後.一人[性,組]);
                var (割合,実の割合)=(一人/人,実の一人/実の人);
                var (甲,乙)=((人-実の人)*実の割合,(割合-実の割合)*人);
                人の分+=甲;
                割合の分+=乙;
                var 年齢=$"{15+組*5}〜{19+組*5}";
                if(組==組の数-1){ 年齢="85以上"; }
                Console.WriteLine($"| {性の名[性][2..]} | {年齢} | {人:N0}／{実の人:N0} | {一人:N0}／{実の一人:N0} | {割合:P1}／{実の割合:P1} | {前.一人[性,組]/前.人[性,組]:P1} | {甲:N0} | {乙:N0} |");
            }
            Console.WriteLine($"| {性の名[性][2..]} | 計 | | | | | {人の分:N0} | {割合の分:N0} |");
        }
        return Convert.ToInt32(結果.Sum(static 一つ=>一つ.悪い)>0);
        static 数 平均(数[]並び){
            数 和=new(){ 世帯=並び.Average(static 一つ=>一つ.世帯) };
            for(var 性=0;性<2;性++){
                for(var 組=0;組<組の数;組++){
                    和.人[性,組]=並び.Average(一つ=>一つ.人[性,組]);
                    和.一人[性,組]=並び.Average(一つ=>一つ.一人[性,組]);
                }
            }
            return 和;
        }
    }

    private static 数 数える(世界 世界){
        数 結果=new();
        foreach(var (家,人たち) in 世界.家族()){
            if(!家.施設){ 結果.世帯++; }
            foreach(var 一人 in 人たち){
                var 年齢=一人.身元.年齢(世界.月);
                if(年齢<15){ continue; }
                var 組=Math.Min((年齢-15)/5,組の数-1);
                結果.人[一人.身元.性,組]++;
                if(!家.施設&&家.人数==1){ 結果.一人[一人.身元.性,組]++; }
            }
        }
        return 結果;
    }

    /// <summary>人口は配偶関係の表の性と年齢の合計、1 人の世帯は世帯主の表の単独世帯。</summary>
    private static 数 国勢調査(string 所){
        統計の表 配偶=new(Path.Combine(所,"年齢と配偶関係.csv"),"男女","配偶関係"),主=new(Path.Combine(所,"世帯主と家族の種類.csv"),"世帯主の男女","世帯主の年齢");
        数 結果=new(){ 世帯=主.値("0_総数|00_総数","0_総数") };
        var 単独=主.値の列.Single(static 列=>列.EndsWith("単独世帯",StringComparison.Ordinal)&&!列.StartsWith('R'));
        var 年齢の列=配偶.値の列.Where(static 列=>!列.StartsWith('R')&&char.IsAsciiDigit(列[(列.IndexOf('_')+1)..][0])).ToArray();
        for(var 性=0;性<2;性++){
            foreach(var 列 in 年齢の列){
                var 後ろ=列[(列.IndexOf('_')+1)..];
                var 下=int.Parse(string.Concat(後ろ.TakeWhile(char.IsAsciiDigit)),CultureInfo.InvariantCulture);
                結果.人[性,Math.Min((下-15)/5,組の数-1)]+=配偶.値($"{性の名[性]}|0_総数",列);
            }
            for(var 組=0;組<組の数;組++){
                var 行=$"{組+2:00}_{15+組*5}～{19+組*5}歳";
                if(組==組の数-1){ 行="16_85歳以上"; }
                結果.一人[性,組]=主.値($"{性の名[性]}|{行}",単独);
            }
            // 世帯主の年齢の分からない 1 人の世帯（2020 年は約 16%）は、性ごとに、年齢の分かる世帯の割合で割り振る。
            var 分かる=Enumerable.Range(0,組の数).Sum(組=>結果.一人[性,組]);
            var 倍=主.値($"{性の名[性]}|00_総数",単独)/分かる;
            for(var 組=0;組<組の数;組++){ 結果.一人[性,組]*=倍; }
        }
        return 結果;
    }
}
