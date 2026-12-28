using System.Globalization;

namespace 人工人間;

/// <summary>
/// 家族の種類ごとの平均年収で採点する。全国家計構造調査の 2014 年、2019 年、2024 年を合わせる。作り方に使わず、値は表示しない。
/// 比べ方と線は、一宮市の年収の欄を開く前に決めた。愛知県の行で確かめると、3 回を平均した外れは 2.8% だった。
/// </summary>
/// <param name="目標">夫婦のみ、夫婦と子、そのほか、ひとりの平均年収（万円）。</param>
/// <param name="世帯の数">調べた世帯の数。3 回の合計。</param>
internal sealed record 平均年収(double[]目標,int[]世帯の数) {
    internal const int 揺れの回数=2000;
    private const int 種の数=4;

    internal static 平均年収 読む(string 根){
        var 全国=File.ReadLines(Path.Combine(根,"全国","家族の種類ごとの平均年収.csv")).Skip(1).Select(static 行=>行.Split(',')).ToDictionary(static 行=>行[0],static 行=>行[1..].Select(static 値=>double.Parse(値,CultureInfo.InvariantCulture)).ToArray());
        var 就業=全国["就業構造基本調査_2022"];
        var 和=new double[種の数];
        var 世帯の数=new int[種の数];
        foreach(var 年 in new[]{ 2014,2019,2024 }){
            var (平均,数)=一回([..File.ReadLines(Path.Combine(根,"取っておく",$"家族の種類ごとの平均年収_{年}.csv"))]);
            var 家計=全国[$"家計の調査_{年}"];
            for(var 種=0;種<種の数;種++){
                和[種]+=平均[種]*就業[種]/家計[種]*数[種];
                世帯の数[種]+=数[種];
            }
        }
        return new([..和.Select((値,種)=>値/世帯の数[種])],世帯の数);
    }

    /// <summary>1 回の調査の、4 つの平均年収（万円）と調べた世帯の数。そのほかは、全体から残りの 3 つを引いて求める。</summary>
    internal static (double[]平均,int[]数) 一回(string[]文){
        var 列=文[0].Split(',');
        var 行=文.Skip(1).Select(static 値=>値.Split(',')).Where(static 値=>値.Contains("0_全世帯")).ToArray();
        string[]名=["0_総世帯","111_夫婦のみの世帯","112_夫婦と未婚の子供が１人の世帯","113_夫婦と未婚の子供が２人の世帯","夫婦と未婚の子供が３人以上の世帯","2_単身世帯"];
        var 位置=名.Select(名=>Array.FindIndex(列,値=>値.EndsWith(名,StringComparison.Ordinal))).ToArray();
        if(位置.Contains(-1)){ throw new InvalidDataException("家族の種類の列がそろっていない"); }
        string[]文字(string 項目){
            var 一行=行.Single(行=>行.Contains(項目));
            return [..位置.Select(位=>一行[位])];
        }
        double[]値(string 項目)=>[..文字(項目).Select(static 値=>double.Parse(値,CultureInfo.InvariantCulture))];
        double[]まとめる(double[]値)=>[値[1],値[2]+値[3]+値[4],値[0]-値[1]-値[2]-値[3]-値[4]-値[5],値[5]];
        var 分布=値("世帯数分布");
        // 年収は千円で載っている。
        var 総額=まとめる([..値("2_年間収入").Zip(分布,static (年収,世帯)=>年収/10*世帯)]);
        // 調べた世帯が少ない欄は「X」で伏せてある。0 と数えるので、その分は「そのほか」に入る。
        double[]数=[..文字("集計世帯数（概数）").Select(static 値=>{
            if(値=="X"){ return 0; }
            return double.Parse(値,CultureInfo.InvariantCulture);
        })];
        return ([..総額.Zip(まとめる(分布),static (額,世帯)=>額/世帯)],[..まとめる(数).Select(static 数=>(int)数)]);
    }

    /// <summary>［家族の種類］。世帯ごとの年収。</summary>
    internal static int[][]世帯の年収(人口 人口){
        var 結果=Enumerable.Range(0,種の数).Select(static _=>new List<int>()).ToArray();
        for(var 番=0;番<人口.世帯.Length;番++){
            var 家族=人口.家族(番);
            var 種=家族の種類.調べる(家族);
            if(種<0){ continue; }
            var 合計=0;
            foreach(ref readonly var 人 in 家族){ 合計+=人.年収+人.年金; }
            結果[種 switch{ 家族の種類.夫婦のみ=>0,家族の種類.夫婦と子=>1,家族の種類.ひとり=>3,_=>2 }].Add(合計);
        }
        return [..結果.Select(static 並び=>並び.ToArray())];
    }

    /// <summary>4 つの平均年収の外れの平均。</summary>
    internal static double 外れ(double[]平均,double[]目標)=>平均.Zip(目標,static (値,目)=>Math.Abs(値/目-1)).Average();

    internal double 外れ(int[][]年収)=>外れ([..年収.Select(static 並び=>並び.Average())],this.目標);

    /// <summary>住民から、調査と同じ数の世帯を選んだ時の外れ。小さい順に返す。</summary>
    internal double[]揺れ(int[][]年収,乱数 乱数){
        double[]平均=[..年収.Select(static 並び=>並び.Average())];
        var 結果=new double[揺れの回数];
        for(var 回=0;回<結果.Length;回++){
            var 見本=new double[種の数];
            for(var 種=0;種<種の数;種++){
                var 和=0.0;
                for(var 番=0;番<this.世帯の数[種];番++){ 和+=年収[種][乱数.整数(年収[種].Length)]; }
                見本[種]=和/this.世帯の数[種];
            }
            結果[回]=外れ(平均,見本);
        }
        Array.Sort(結果);
        return 結果;
    }
}
