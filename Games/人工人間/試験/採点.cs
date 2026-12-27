using Xunit.Abstractions;
using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 採点(ITestOutputHelper 出力) {
    private static readonly int 町=共有.統計.町の名.Length;
    private static readonly 人口 正しい町=作り物の町.作る(100_000,町);
    /// <summary>作り物の町を数えた値を「統計」とみなす。</summary>
    private static readonly List<目標の表>正しい表=[..共有.使った表.Concat(共有.取っておいた表).Select(static 表=>表 with{ 目標=[..表.数える(正しい町).Select(static 数=>(double)数)] })];

    private static 表の結果 一つ(double[]目標,int[]数,bool 取っておいた=false)=>人工人間.採点.比べる(new("",取っておいた,[..目標.Select(static 値=>$"{値}")],目標,static (_,_)=>{}),数);

    [Fact]public void する(){
        {
            // 正しい町は、全部の線を通る
            var 結果=人工人間.採点.する(正しい町,正しい表,町);
            Assert.True(結果.合格);
            Assert.Empty(結果.あり得ない);
        }
        {
            // 壊さない写しは、元と同じ結果になる
            Assert.True(人工人間.採点.する(正しい町.写す(),正しい表,町).合格);
        }
        {
            // あり得ない人が 1 人いるだけで、不合格になる
            var 人口=正しい町.写す();
            人口.人[Array.FindIndex(人口.人,static 人=>人.年齢>=80)].年収=1;
            Assert.False(人工人間.採点.する(人口,正しい表,町).合格);
        }
    }

    [Fact]public void 比べる(){
        {
            // 1,000 人以上の欄は 1% まで
            Assert.True(一つ([1000,20000],[1010,20200]).合格);
            Assert.False(一つ([1000,20000],[1011,20000]).合格);
            Assert.False(一つ([1000,20000],[1000,19799]).合格);
        }
        {
            // 1,000 人未満の欄は 10 人まで。統計で 0 人の欄も見る
            Assert.True(一つ([999,0],[1009,10]).合格);
            Assert.False(一つ([999,0],[988,0]).合格);
            Assert.False(一つ([999,0],[999,11]).合格);
        }
        {
            // 取っておいた表は、大きい欄の真ん中の値が 10% まで。小さい欄は見ない
            Assert.True(一つ([1000,1000,1000,5],[1100,900,3000,500],true).合格);
            Assert.False(一つ([1000,1000,1000],[1101,800,1000],true).合格);
        }
        {
            // 取っておいた表では、どの欄が外れたかを出さない
            Assert.Equal("",一つ([1000],[3000],true).最も外れた欄);
            Assert.NotEqual("",一つ([1000],[3000]).最も外れた欄);
        }
        {
            // 大きい欄が 1 つもない取っておいた表は、合格にしない
            Assert.False(一つ([5],[5],true).合格);
        }
    }

    /// <summary>作る順の段1から先へ進む条件。用意した壊し方を、全部見つける。</summary>
    [Fact]public void 壊した住民を見つける(){
        foreach(var (名,壊す) in 壊し方.一覧){
            // 千分率。全部、半分、1 割、3%。ひとり親の世帯は「半分にする」を最大とする
            foreach(var 割合 in (int[])[1000,500,100,30]){
                if(割合==1000&&名=="ひとり親の世帯を減らす"){ continue; }
                var 人口=正しい町.写す();
                壊す(人口,new(7,99,(ulong)割合),割合);
                Assert.Equal(正しい町.人.Length,人口.人.Length);
                var 結果=人工人間.採点.する(人口,正しい表,町);
                出力.WriteLine($"{名} {割合/10.0}%: あり得ない物 {結果.あり得ない.Values.Sum()}、外れた表 {string.Join("、",結果.表.Where(static 表=>!表.合格).Select(static 表=>表.名))}");
                Assert.False(結果.合格,$"{名} を {割合/10.0}% 壊しても見つからない");
                // あり得ない人が出るからではなく、数の外れから見つけられる
                Assert.False(結果.使った表は合格,$"{名} を {割合/10.0}% 壊しても、使った表で見つからない");
            }
        }
    }

    /// <summary>子のいる夫婦の年齢の組は、どの統計にもない。その弱い所が、どこで見つかるかを残す。</summary>
    [Fact]public void 子のいる夫婦だけを組み直す(){
        var 人口=正しい町.写す();
        乱数 乱数=new(7,99,0);
        壊し方.夫婦を組み直す(人口,ref 乱数,1000,static 種=>種==家族の種類.夫婦と子);
        var 結果=人工人間.採点.する(人口,正しい表,町);
        出力.WriteLine($"あり得ない物 {結果.あり得ない.Values.Sum()}、外れた表 {string.Join("、",結果.表.Where(static 表=>!表.合格).Select(static 表=>表.名))}");
        Assert.True(結果.表.Single(static 表=>表.名=="夫婦だけの世帯の夫と妻の年齢").合格);
        Assert.True(結果.あり得ない.ContainsKey("母と子の年齢"));
    }

    [Fact]public void 写しの割合(){
        {
            // 規則で作った町は、写しばかりになる
            Assert.True(人工人間.採点.写しの割合(正しい町)>0.99);
        }
        {
            // くじで作った町には、ほとんどない
            Assert.True(人工人間.採点.写しの割合(共有.作り方.作る(1))<0.01);
        }
    }
}
