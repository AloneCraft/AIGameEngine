using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 本命の作り方 {
    private static readonly 人工人間.本命の作り方 作り方=new(共有.統計,new(共有.根));

    /// <summary>約 30 秒かかる。使った表だけで確かめ、取っておいた表は開かない。</summary>
    [Fact]public void 作る(){
        var 人口=作り方.作る(1);
        var 結果=人工人間.採点.する(人口,共有.使った表,共有.統計.町の名.Length);
        {
            // あり得ない物も、おとなのいない家も 1 件もなく、使った表の全部の線を通る
            Assert.Empty(結果.あり得ない);
            Assert.DoesNotContain(Enumerable.Range(0,人口.世帯.Length),番号=>!人口.世帯[番号].施設&&!人口.家族(番号).ToArray().Any(static 人=>人.年齢>=18));
            Assert.All(結果.表,static 表=>Assert.True(表.合格,$"{表.名}: {表.最も外れた欄}"));
        }
        {
            // 50 代の男は、結婚している人のほうが、別れた人より働いている
            double 働く割合(配偶 配偶){
                人[]組=[..人口.人.Where(人=>人.性==0&&人.年齢 is >=50 and <60&&人.配偶==配偶)];
                return 組.Count(static 人=>人.働く)/(double)組.Length;
            }
            Assert.InRange(働く割合(配偶.有配偶),0.92,0.98);
            Assert.True(働く割合(配偶.離別)<働く割合(配偶.有配偶)-0.04);
        }
        {
            // 70 歳以上の妻は、夫が働いている時のほうが、ずっと働きやすい（全国の表では、オッズの比が 8.4）
            人[]妻=[..人口.人.Where(static 人=>人.性==1&&人.年齢>=70&&人.相手>=0)];
            double 数(bool 夫,bool 自分)=>妻.Count(人=>人口.人[人.相手].働く==夫&&人.働く==自分);
            Assert.InRange(数(true,true)*数(false,false)/(数(true,false)*数(false,true)),7,10);
        }
        {
            // 働いていない高齢の男は、働いている人より年金が多い。全体の平均は、月 15 万〜20 万円に収まる
            人[]高齢の男=[..人口.人.Where(static 人=>人.性==0&&人.年齢>=65)];
            Assert.True(高齢の男.Where(static 人=>!人.働く).Average(static 人=>人.年金)>高齢の男.Where(static 人=>人.働く).Average(static 人=>人.年金)+30);
            Assert.InRange(高齢の男.Average(static 人=>人.年金),180,240);
        }
        {
            // 40 代で主に仕事をしている女では、小さい子のいるひとり親のほうが、親と同居する妻より所得が多い
            HashSet<int>小さい子=[..人口.人.Where(static 人=>人.役==役.子&&人.年齢<18).Select(static 人=>人.世帯)];
            HashSet<int>親=[..人口.人.Where(static 人=>人.役==役.親).Select(static 人=>人.世帯)];
            人[]女=[..人口.人.Where(static 人=>人.性==1&&人.年齢 is >=40 and <50&&人.働き==働き.主に仕事)];
            var ひとり親=女.Where(人=>人.役==役.ひとり親&&小さい子.Contains(人.世帯)).Average(static 人=>人.年収);
            var 妻=女.Where(人=>人.役==役.妻&&親.Contains(人.世帯)).Average(static 人=>人.年収);
            Assert.True(ひとり親>妻+50,$"{ひとり親:F0} {妻:F0}");
        }
        {
            // 40 代の共働きでは、夫が 1,000 万円以上の妻は、夫が 300 万円台の妻より所得が 2 割以上多い。全国では 1.5 倍である
            人[]妻たち=[..人口.人.Where(static 人=>人.役==役.妻&&人.年齢 is >=40 and <50&&人.働く&&人.相手>=0)];
            double 平均(Func<int,bool>夫の)=>妻たち.Where(人=>人口.人[人.相手].働く&&夫の(人口.人[人.相手].年収)).Average(static 人=>人.年収);
            Assert.True(平均(static 年収=>年収>=1000)>平均(static 年収=>年収 is >=300 and <400)*1.2);
        }
        {
            // 本物の統計を相手にしても、3% だけ壊した住民を見つける
            foreach(var (名,方法) in 人工人間.壊し方.一覧){
                var 壊れた=人口.写す();
                方法(壊れた,new(1,99,0),30);
                var 後=人工人間.採点.する(壊れた,共有.使った表,共有.統計.町の名.Length);
                Assert.False(後.使った表は合格&&後.あり得ない.Count==0,名);
            }
        }
    }

    [Fact]public void 同じ種(){
        {
            // 同じ種なら同じ住民、違う種なら違う住民になる
            var 組=new 人口[3];
            Parallel.For(0,3,番=>組[番]=作り方.作る((ulong)(番/2)+1,1_000_000,1_000_000));
            Assert.True(組[0].人.AsSpan().SequenceEqual(組[1].人,人を比べる.これ));
            Assert.True(組[0].世帯.Select(static 世帯=>世帯.町).SequenceEqual(組[1].世帯.Select(static 世帯=>世帯.町)));
            Assert.False(組[0].人.AsSpan().SequenceEqual(組[2].人,人を比べる.これ));
        }
    }
}

public class 全国の値 {
    [Fact]public void 働く割合(){
        人工人間.全国の値 全国=new(共有.根);
        {
            // 50〜54 歳の男。未婚 80.6%、有配偶 98.0%、死別と離別 90.3%
            var 男=全国.働く割合[0][人工人間.全国の値.働く年齢の区切り(52)];
            Assert.Equal(0.806,男[(int)配偶.未婚],0.01);
            Assert.Equal(0.980,男[(int)配偶.有配偶],0.01);
            Assert.Equal(0.903,男[(int)配偶.離別],0.01);
        }
    }

    [Fact]public void 働き方の近さ(){
        人工人間.全国の値 全国=new(共有.根);
        {
            // 若い夫婦では表の比のまま、50 歳からは年齢の幅の分を除いた比になる
            Assert.Equal(1.527,全国.働き方の近さ[全国.妻の年齢の位置(45)],0.001);
            Assert.Equal(8.447/1.2,全国.働き方の近さ[全国.妻の年齢の位置(80)],0.001);
        }
    }

    [Fact]public void 早い年金の年齢(){
        {
            // 2020 年の世界と、2010 年の世界
            Assert.Equal([63,61],new 人工人間.全国の値(共有.根).早い年金の年齢);
            Assert.Equal([60,60],new 人工人間.全国の値(Path.Combine(共有.根,"2010年"),"2010","2009年度末","2007").早い年金の年齢);
        }
    }
}

public class 仕事を決める {
    [Fact]public void 暮らし方のずれ(){
        {
            // ひとり親は末の子が 18 歳未満の時だけ、子は 35 歳からだけ、夫婦は親と住む時だけずらす
            Assert.Equal(1.3,人工人間.仕事を決める.暮らし方のずれ(役.ひとり親,40,17,false));
            Assert.Equal(0,人工人間.仕事を決める.暮らし方のずれ(役.ひとり親,60,30,false));
            Assert.Equal(0,人工人間.仕事を決める.暮らし方のずれ(役.子,34,34,false));
            Assert.Equal(-0.4,人工人間.仕事を決める.暮らし方のずれ(役.子,35,35,false));
            Assert.Equal(0,人工人間.仕事を決める.暮らし方のずれ(役.夫,40,5,false));
            Assert.Equal(-0.7,人工人間.仕事を決める.暮らし方のずれ(役.妻,40,5,true));
            Assert.Equal(0.1,人工人間.仕事を決める.暮らし方のずれ(役.ひとり,40,255,false));
        }
    }

    [Fact]public void 夫の所得のずれ(){
        {
            // 夫が 500 万円の時を 0 とし、上は 1,250 万円、下は 50 万円で頭打ちになる
            Assert.Equal(0,人工人間.仕事を決める.夫の所得のずれ(500));
            Assert.Equal(0.25,人工人間.仕事を決める.夫の所得のずれ(800),9);
            Assert.Equal(0.625,人工人間.仕事を決める.夫の所得のずれ(3000),9);
            Assert.Equal(-0.375,人工人間.仕事を決める.夫の所得のずれ(0),9);
        }
    }

    [Fact]public void 配る(){
        {
            // 半分の人は 3 枚目の札を受け取れず、残りの半分は 1 枚目を受け取れない。それでも枚数がちょうど合う
            乱数 乱数=new(1,2,3);
            var 札=人工人間.仕事を決める.配る([..Enumerable.Range(0,1000)],[300,300,400],static (番,重み)=>{
                重み[0]=1-番%2;
                重み[1]=1;
                重み[2]=番%2;
            },ref 乱数);
            Assert.Equal([300,300,400],Enumerable.Range(0,3).Select(種=>札.Count(値=>値==種)));
            Assert.All(Enumerable.Range(0,1000),番=>Assert.False(札[番]==2&&番%2==0||札[番]==0&&番%2==1));
        }
    }
}
