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

public class 仕事を決める {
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
