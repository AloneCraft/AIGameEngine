using 人工人間;
using 人工人間.社会;
using 人工人間.試験の道具;

namespace 試験;

public class 世界 {
    [Fact]public void 進める(){
        var 人口=共有.作り方.作る(1,100_000);
        using 人工人間.社会.世界 世界=new(人口,7);
        Assert.Empty(検査.する(世界));
        {
            // 始めの日の年齢は、元の住民と同じ
            foreach(var (_,人) in 世界.家族()){ Assert.All(人,一人=>Assert.Equal(人口.人[一人.身元.番号].年齢,一人.身元.年齢(0))); }
        }
        // 始めの住民から、率だけで計算した 1 年の見込み。1 年の間に年を取る分は、生まれた月から計算する
        var (死ぬ,産む)=(0.0,0.0);
        foreach(var (_,人) in 世界.家族()){
            foreach(var (_,身元,_,_) in 人){
                var 生きている=1.0;
                for(var 月=0;月<12;月++){
                    var 見込み=決まり.率.死亡[身元.性][身元.年齢(月)]/(double)人工人間.動態の率.目盛;
                    死ぬ+=生きている*見込み;
                    var 番=身元.年齢(月)-人工人間.動態の率.産む最低;
                    if(身元.性==1&&番 is >=0 and <人工人間.動態の率.産む幅){ 産む+=生きている*決まり.率.出生[番]/12; }
                    生きている*=1-見込み;
                }
            }
        }
        世界.進める(12);
        var 記録=世界.記録();
        {
            // 毎月の出入りと、家族のつながりが、全員で合う
            Assert.Empty(検査.する(世界));
            Assert.Equal(12,記録.Count);
            Assert.Equal(人口.人.Length+記録.Sum(static 月=>月.出生)-記録.Sum(static 月=>月.死亡)+記録.Sum(static 月=>月.転入)-記録.Sum(static 月=>月.転出),世界.市.人口);
        }
        {
            // 数は、見込みの 4 標準偏差まで
            Assert.InRange(記録.Sum(static 月=>月.死亡),死ぬ-4*Math.Sqrt(死ぬ),死ぬ+4*Math.Sqrt(死ぬ));
            Assert.InRange(記録.Sum(static 月=>月.出生),産む-4*Math.Sqrt(産む),産む+4*Math.Sqrt(産む));
        }
        {
            // 同じ種なら同じ結果、違う種なら違う結果
            Assert.Equal(記録.Select(数),動かす(人口,7));
            Assert.NotEqual(記録.Select(数),動かす(人口,8));
        }
    }

    private static (int,int,int)数(月の記録 月)=>(月.出生,月.死亡,月.有配偶でない母の出生);

    private static (int,int,int)[]動かす(人口 人口,ulong 種){
        using 人工人間.社会.世界 世界=new(人口,種);
        世界.進める(12);
        return [..世界.記録().Select(数)];
    }

    /// <summary>検査が、わざと壊した世界を見つける。</summary>
    [Fact]public void 選んで進める(){
        // 出会い、結婚、離婚、出生を選択から起こす版。下見で合わせた後、1 年動かしても、家族とお金のつじつまが合う
        var 人口=共有.作り方.作る(1,60_000);
        using 人工人間.社会.世界 世界=new(人口,7,true);
        世界.進める(12);
        var 記録=世界.記録();
        Assert.Empty(検査.する(世界));
        Assert.Equal(人口.人.Length+記録.Sum(static 月=>月.出生)-記録.Sum(static 月=>月.死亡)+記録.Sum(static 月=>月.転入)-記録.Sum(static 月=>月.転出),世界.市.人口);
        {
            // 結婚と離婚と出生が起き、結婚した 2 人は互いを指す（検査が見る）
            Assert.True(記録.Sum(static 月=>月.結婚)>0);
            Assert.True(記録.Sum(static 月=>月.離婚)>0);
            Assert.True(記録.Sum(static 月=>月.出生)>0);
        }
        {
            // 同じ住民と種なら、同じ結果になる
            using 人工人間.社会.世界 もう一つ=new(人口,7,true);
            もう一つ.進める(12);
            Assert.Equal(記録,もう一つ.記録());
        }
    }

    [Fact]public void 壊した世界を見つける(){
        var 人口=共有.作り方.作る(1,20_000);
        void 見つかる(string 名,Action<人工人間.社会.世界>壊す){
            using 人工人間.社会.世界 世界=new(人口,1);
            世界.進める(3);
            壊す(世界);
            Assert.Contains(名,検査.する(世界).Keys);
        }
        static (CSharpGameEngine.Entities.Entity 印,暮らし 暮らし)探す(人工人間.社会.世界 世界,役 役){
            var 人=世界.家族().SelectMany(static 一つ=>一つ.人).First(人=>人.暮らし.役==(byte)役);
            return (人.印,人.暮らし);
        }
        見つかる("夫婦が互いを指していない",static 世界=>{
            var (印,暮らし)=探す(世界,役.夫);
            世界.World.書く(印,暮らし with{ 相手=暮らし.家 });
        });
        見つかる("世帯主が 1 人でない",static 世界=>{
            var (印,暮らし)=探す(世界,役.ひとり);
            世界.World.書く(印,暮らし with{ 世帯主=false });
        });
        見つかる("人口が、生きている人の数と違う",static 世界=>{
            // 人が、死亡の記録なしに家から消える
            var (_,暮らし)=探す(世界,役.夫);
            var 家=世界.World.家を読む(暮らし.家);
            家.先頭の人=世界.World.暮らしを読む(家.先頭の人).次の人;
            家.人数--;
            世界.World.書く(暮らし.家,家);
        });
    }
}
