using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 単純な作り方 {
    [Fact]public void 作る(){
        var 人口=共有.作り方.作る(1);
        {
            // 人数は、統計と 1 人も違わない
            Assert.Equal(380073,人口.人.Length);
            Assert.Equal(6446,人口.世帯.Where(static 世帯=>世帯.施設).Sum(static 世帯=>世帯.人数));
        }
        {
            // あり得ない人、世帯、お金がない
            Assert.Empty(人工人間.あり得ない物.数える(人口,共有.統計.町の名.Length));
        }
        {
            // 同じ種なら同じ住民、違う種なら違う住民になる
            var 同じ=共有.作り方.作る(1);
            Assert.True(人口.人.AsSpan().SequenceEqual(同じ.人,人を比べる.これ));
            Assert.True(人口.世帯.Select(static 世帯=>世帯.町).SequenceEqual(同じ.世帯.Select(static 世帯=>世帯.町)));
            Assert.False(人口.人.AsSpan().SequenceEqual(共有.作り方.作る(2).人,人を比べる.これ));
        }
        {
            // 家族の種類は、人の立場から数え直しても、全部の種類が出る
            var 種類=Enumerable.Range(0,人口.世帯.Length).Select(番=>家族の種類.調べる(人口.家族(番))).ToHashSet();
            Assert.Equal(家族の種類.数+1,種類.Count);
        }
    }

    private sealed class 人を比べる:IEqualityComparer<人> {
        internal static readonly 人を比べる これ=new();
        public bool Equals(人 甲,人 乙)=>甲.Equals(乙);
        public int GetHashCode(人 人)=>人.GetHashCode();
    }
}
