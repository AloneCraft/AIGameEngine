using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 遺伝の決まり {
    private static readonly 人工人間.遺伝の決まり 決まり=人工人間.遺伝の決まり.無関係;

    [Fact]public void 始祖(){
        const int 数=100_000;
        double[]値=[..Enumerable.Range(0,数).Select(static 番=>世代の試し.値(決まり.始祖(new(1,2,(ulong)番)),3))];
        Assert.InRange(値.Average(),-0.0127,0.0127);
        Assert.InRange(世代の試し.分散(値),0.982,1.018);
    }

    [Fact]public void 子(){
        const int 数=40_000;
        var 父=Enumerable.Range(0,数).Select(static 番=>決まり.始祖(new(1,1,(ulong)番))).ToArray();
        var 母=Enumerable.Range(0,数).Select(static 番=>決まり.始祖(new(1,2,(ulong)番))).ToArray();
        遺伝[]産む(ulong 用途)=>[..Enumerable.Range(0,数).Select(番=>決まり.子(父[番],母[番],new(1,用途,(ulong)番)))];
        double[]一つ(遺伝[]人,int 特性=0)=>[..人.Select(値=>世代の試し.値(値,特性))];
        var (兄,弟)=(産む(3),産む(4));
        {
            // 親子ときょうだいの相関は 0.5。揺れの標準偏差は約 0.004
            Assert.InRange(世代の試し.相関(一つ(父),一つ(兄)),0.48,0.52);
            Assert.InRange(世代の試し.相関(一つ(母),一つ(兄)),0.48,0.52);
            Assert.InRange(世代の試し.相関(一つ(弟),一つ(兄)),0.48,0.52);
        }
        {
            // 別の特性どうしは無関係
            Assert.InRange(世代の試し.相関(一つ(兄),一つ(兄,1)),-0.02,0.02);
        }
        {
            // 同じくじなら、同じ子
            Assert.Equal(兄[5],決まり.子(父[5],母[5],new(1,3,5)));
        }
    }

    /// <summary>作る順の段2から先へ進む条件。30 世代で、分散が理論の幅に入る。</summary>
    [Fact]public void 三十世代(){
        const int 人数=10_000,世代=30;
        {
            // 理論の揺れの 4 倍まで。20 通り × 5 特性の全部で確かめる
            Parallel.For(1,21,種=>{
                foreach(var 一つ in 世代の試し.する(決まり,人数,世代,(ulong)種)){
                    Assert.InRange(一つ.分散,1-4*世代の試し.分散の揺れ(人数),1+4*世代の試し.分散の揺れ(人数));
                    Assert.InRange(一つ.平均,-4*世代の試し.平均の揺れ(人数,世代),4*世代の試し.平均の揺れ(人数,世代));
                }
            });
        }
        {
            // 似た者どうしの結婚では、分散が 1÷(1−夫婦の相関) へ近づく
            var 身長=世代の試し.する(決まり,40_000,世代,1,1)[0];
            Assert.InRange(身長.夫婦の相関,0.35,0.45);
            Assert.InRange(身長.分散*(1-身長.夫婦の相関),0.95,1.05);
        }
        {
            // 特性どうしの結びつきも、30 世代残る
            var 相関=new double[遺伝.数,遺伝.数];
            相関[1,0]=0.6;
            人工人間.遺伝の決まり 結ぶ=new(相関);
            var 元=Enumerable.Range(0,20_000).Select(番=>結ぶ.始祖(new(1,1,(ulong)番))).ToArray();
            for(var 代=0;代<世代;代++){
                var 前=元;
                元=[..Enumerable.Range(0,前.Length).Select(番=>{
                    乱数 選ぶ=new(1,2,(ulong)(代*100_000+番));
                    return 結ぶ.子(前[選ぶ.整数(前.Length/2)*2],前[選ぶ.整数(前.Length/2)*2+1],new(1,3,(ulong)(代*100_000+番)));
                })];
            }
            Assert.InRange(世代の試し.相関([..元.Select(static 人=>世代の試し.値(人,0))],[..元.Select(static 人=>世代の試し.値(人,1))]),0.56,0.64);
        }
    }

    [Fact]public void 始めの住民(){
        var 人口=共有.作り方.作る(1,200_000);
        var 結果=決まり.始めの住民(人口,1);
        double[]値(IEnumerable<int>番号)=>[..番号.Select(番=>世代の試し.値(結果[番],0))];
        {
            // 家にいる母と子
            int[]子=[..Enumerable.Range(0,人口.人.Length).Where(番=>人口.人[番].母>=0)];
            Assert.True(子.Length>10_000);
            Assert.InRange(世代の試し.相関(値(子),値(子.Select(番=>人口.人[番].母))),0.47,0.53);
        }
        {
            // 親のいない、きょうだいだけの家
            int[]頭=[..Enumerable.Range(0,人口.人.Length-1).Where(番=>人口.人[番].役==役.きょうだい&&人口.人[番+1].役==役.きょうだい&&人口.人[番].世帯==人口.人[番+1].世帯)];
            Assert.True(頭.Length>200);
            Assert.InRange(世代の試し.相関(値(頭),値(頭.Select(static 番=>番+1))),0.5-3.5*0.75/Math.Sqrt(頭.Length),0.5+3.5*0.75/Math.Sqrt(頭.Length));
        }
        {
            // 夫婦は、他人どうし
            int[]夫=[..Enumerable.Range(0,人口.人.Length).Where(番=>人口.人[番].相手>=0&&人口.人[番].性==0)];
            Assert.InRange(世代の試し.相関(値(夫),値(夫.Select(番=>人口.人[番].相手))),-0.03,0.03);
        }
        Assert.Equal(結果,決まり.始めの住民(人口,1));
    }
}
