using System.Globalization;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>
/// 世界の国の、西暦 1 年から 1949 年までの人口を、昔の復元からつなぐ。国連の推計がある 1950 年の値に合わせてそろえる。
/// 復元のない国は、世界全体の中の割合が変わらないと置く。
/// </summary>
internal static class 国の系列 {
    internal const int 国連の始め=1950;
    internal const string 世界全体="WLD";
    internal const string 日本="JPN";

    /// <summary>1 つの復元。値のある年の間は、毎年同じ率で動いたと見る。</summary>
    internal sealed class 復元(SortedList<int,double>点){
        internal IList<int>年たち=>点.Keys;
        internal int 初め=>点.Keys[0];
        internal int 終わり=>点.Keys[^1];
        internal bool ある(int 年)=>点.Count>0&&年>=this.初め&&年<=this.終わり;
        internal double 値(int 年){
            if(点.TryGetValue(年,out var 今)){ return 今; }
            var 後=0;
            while(点.Keys[後]<年){ 後++; }
            var (甲,乙)=(点.Keys[後-1],点.Keys[後]);
            return 点[甲]*Math.Pow(点[乙]/点[甲],(double)(年-甲)/(乙-甲));
        }
    }

    private const string 復元なし="この国の復元がないので、世界全体と同じ割合で動いたと置いた";

    internal readonly record struct 答え(double 値,double 下,double 上,string 段,string 方法,int 離れ);

    /// <summary>
    /// 復元を、頼る順に並べて、昔へ向けてつなぐ。境目で段差が出ないように、古い側に比を掛ける。
    /// 下と上は、つないだ値と、それぞれの復元の元の値の、一番小さい物と一番大きい物。
    /// </summary>
    internal static 答え つなぐ(IReadOnlyList<(string 名,復元 列)>順,int 年,int 基の年,double 基の値,Func<int,double>世界){
        var 倍=1.0;
        var 境=基の年;
        var 値=基の値;
        foreach(var (名,列) in 順){
            if(!列.ある(境)){ continue; }
            倍=値/列.値(境);
            if(列.ある(年)){
                値=列.値(年)*倍;
                var 全部=順.Where(一つ=>一つ.列.ある(年)).Select(一つ=>一つ.列.値(年)).Append(値).ToArray();
                return new(値,全部.Min(),全部.Max(),"遠い材料",$"{名}の復元を、国連か国勢調査の値につないだ",0);
            }
            if(列.初め<境){ (境,値)=(列.初め,列.値(列.初め)*倍); }
        }
        値*=世界(年)/世界(境);
        return new(値,値,値,"遠い材料",復元なし,境-年);
    }

    /// <summary>世界全体。1820 年より前は、そこに値のある国の合計の動きを使う。</summary>
    internal static Func<int,double>世界の動き(復元 世界,IReadOnlyCollection<復元>国たち){
        var 覚え=new Dictionary<int,double>();
        return 年=>{
            if(世界.ある(年)){ return 世界.値(年); }
            if(!覚え.TryGetValue(年,out var 値)){
                var ある=国たち.Where(国=>国.ある(年)&&国.ある(世界.初め)).ToArray();
                値=世界.値(世界.初め)*ある.Sum(国=>国.値(年))/ある.Sum(国=>国.値(世界.初め));
                覚え[年]=値;
            }
            return 値;
        };
    }

    internal static void 作る(DuckDBConnection 線){
        Dictionary<(string 国,string 資料),復元>全部=[];
        foreach(var 組 in 庫.行(線,"select 国,資料,年,値 from 必ず.国の復元 order by 1,2,3").GroupBy(static 行=>(行[0],行[1]))){
            全部[組.Key]=new(new(組.ToDictionary(static 行=>int.Parse(行[2],CultureInfo.InvariantCulture),static 行=>double.Parse(行[3],CultureInfo.InvariantCulture))));
        }
        var 国連=全部.Where(static 一つ=>一つ.Key.資料=="国連").ToDictionary(static 一つ=>一つ.Key.国,static 一つ=>一つ.Value);
        var 国勢調査=double.Parse(庫.行(線,"select sum(値) from 必ず.県の人口の材料 where 年=1920")[0][0],CultureInfo.InvariantCulture);
        var 動き=世界の動き(全部[(世界全体,"マディソン")],[..全部.Where(static 一つ=>一つ.Key.資料=="マディソン"&&一つ.Key.国!=世界全体).Select(static 一つ=>一つ.Value)]);
        using var 足す=線.CreateAppender("必ず","国の昔");
        using var 試し=線.CreateAppender("必ず","試し");
        void 記す(string 種類,int 基,int 離れ,string 国,double 規模,double 比)=>試し.CreateRow().AppendValue(種類).AppendValue("総数").AppendValue(基).AppendValue(離れ).AppendValue(国).AppendValue(規模).AppendValue(比).EndRow();
        foreach(var (国,今) in 国連){
            復元?探す(string 資料)=>全部.GetValueOrDefault((国,資料));
            var 順=new[]{ "統計年鑑","マディソン","クリオ" }.Where(名=>探す(名) is not null).Select(名=>(名,探す(名)!)).ToArray();
            var (基の年,基の値)=(国連の始め,今.値(国連の始め));
            if(国==日本){ (基の年,基の値)=(1920,国勢調査); }
            for(var 年=1;年<基の年;年++){
                var 一つ=つなぐ(順,年,基の年,基の値,動き);
                // 1820 年より前の世界全体は、復元のある国の合計の動きそのもの。
                if(国==世界全体&&一つ.離れ>0){ 一つ=一つ with{ 方法="復元のある国の合計の動きを、1820 年の世界全体の値につないだ",離れ=0 }; }
                足す.CreateRow().AppendValue(国).AppendValue(年).AppendValue(一つ.値).AppendValue(一つ.下).AppendValue(一つ.上).AppendValue(一つ.段).AppendValue(一つ.方法).AppendValue(一つ.離れ).EndRow();
            }
            if(国==世界全体){ continue; }
            var マ=探す("マディソン");
            var ク=探す("クリオ");
            // 2 つの復元の違い。写し合っている値（違いが 1,000 分の 5 より小さい物）は、違いの大きさを測る役に立たないので外す。
            if(マ is not null&&ク is not null){
                foreach(var 年 in ク.年たち.Where(年=>年<国連の始め&&マ.ある(年))){
                    var 比=マ.値(年)/ク.値(年);
                    if(Math.Abs(Math.Log(比))<0.005){ continue; }
                    // どちらが正しいか分からないので、両方の向きを数える。
                    記す("復元の違い",国連の始め,国連の始め-年,国,マ.値(年),比);
                    記す("復元の違い",国連の始め,国連の始め-年,国,マ.値(年),1/比);
                }
            }
            if(マ is not null){
                // 復元のある国でわざと隠し、世界の中の割合が変わらないと置いて当てる。
                foreach(var 基 in マ.年たち.Where(static 年=>年 is 1000 or 1500 or 1700 or 1820 or 1870 or 1900 or 1920 or 1950)){
                    foreach(var 先 in マ.年たち.Where(年=>年<基&&(年<1820||年%10==0))){ 記す("国を世界から昔へ",基,基-先,国,マ.値(基),マ.値(先)/(マ.値(基)/動き(基)*動き(先))); }
                }
                // 国連の推計そのものの確かさ。別に作られた推計との違いで測る。
                foreach(var 年 in マ.年たち.Where(年=>年%5==0&&今.ある(年)&&年<=2020)){
                    記す("推計の違い",年,1,国,今.値(年),マ.値(年)/今.値(年));
                    記す("推計の違い",年,1,国,今.値(年),今.値(年)/マ.値(年));
                }
            }
            // 見通しの確かさ。直前の 10 年の伸びが続くと置いた当て方の外れ。国連の作り方はこれより良いので、広めの幅になる。
            for(var 基=1960;基<2020;基+=5){
                for(var 先=基+5;先<=2020;先+=5){ 記す("国を先へ",基,先-基,国,今.値(基),今.値(先)/(今.値(基)*Math.Pow(今.値(基)/今.値(基-10),(先-基)/10.0))); }
            }
        }
    }
}
