using System.Globalization;

namespace 人工人間;

/// <summary>
/// 始めの日に、22 歳から上で学校にいる人を、大学生と大学院生に分ける割合。国勢調査は学校の種類を分けていないので、愛知県の就業構造基本調査から借りる。
/// 専門学校と短大にいる人は、大学生に入れる［仮定］。
/// </summary>
internal sealed class 在学の決まり {
    /// <summary>これより若い人は、大学院生にしない。</summary>
    internal const int 大学院の最低=22;
    /// <summary>区切りは、20〜24 歳と、25 歳から上の 2 つ。25 歳から上は見本の人数が少ないので、まとめる。</summary>
    private const int 区の最低=20,区の境=25,区の数=2;

    /// <summary>［性］［区切り］。学校にいる人のうち、大学院生の割合。</summary>
    internal readonly double[][]割合;

    /// <summary>年は、調査の年。始めの日より前に公表された物を使う。</summary>
    internal 在学の決まり(string 根,string 年){
        var 行=File.ReadLines(Path.Combine(根,"愛知県",$"在学者の学校_{年}.csv")).Skip(1).Select(static 行=>行.Split(',')).Select(static 欄=>(性:Array.IndexOf<string>(["男","女"],欄[0]),年齢:数(欄[1]),在学:数(欄[2]),大学院:数(欄[3]))).ToArray();
        this.割合=[..Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,区の数).Select(区=>{
            var 組=行.Where(欄=>欄.性==性&&欄.年齢>=区の最低&&区を決める((int)欄.年齢)==区).ToArray();
            return 組.Sum(static 欄=>欄.大学院)/組.Sum(static 欄=>欄.在学);
        }).ToArray())];
        if(this.割合.Any(static 組=>組.Any(static 値=>!(値 is >=0 and <=1)))){ throw new InvalidDataException("大学院生の割合が 0 から 1 にない"); }
    }

    internal static bool 学校にいる(in 人 人)=>人.学歴==学歴.在学||人.働き is 働き.通学 or 働き.通学のかたわら仕事;

    /// <summary>
    /// ［性］［区切り］。22 歳から上で学校にいる 1 人が、大学院生である見込み（10 億分の 1）。20 歳と 21 歳には大学院生がいないので、
    /// 20〜24 歳の大学院生の全部を、22〜24 歳の人に割り当てる。
    /// </summary>
    internal int[][]見込み(人口 人口){
        var 全部=new int[2,区の数];
        var なれる=new int[2,区の数];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(人.年齢<区の最低||!学校にいる(人)){ continue; }
            var 区=区を決める(人.年齢);
            全部[人.性,区]++;
            if(人.年齢>=大学院の最低){ なれる[人.性,区]++; }
        }
        return [..this.割合.Select((組,性)=>組.Select((値,区)=>(int)Math.Round(動態の率.目盛*Math.Min(1,値*全部[性,区]/Math.Max(なれる[性,区],1)))).ToArray())];
    }

    internal static int 区を決める(int 年齢){
        if(年齢<区の境){ return 0; }
        return 1;
    }

    private static double 数(string 文)=>double.Parse(文,CultureInfo.InvariantCulture);
}
