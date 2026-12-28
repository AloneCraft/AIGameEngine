using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 人口の統計 {
    [Fact]public void 合計(){
        var 統計=共有.統計;
        {
            // 市の合計。町の合計が合わなければ、読み込みの時点で止まる。
            Assert.Equal(380073,統計.総人口);
            Assert.Equal(151843,統計.世帯の数);
            Assert.Equal(6446,統計.施設の人);
            Assert.Equal(223,統計.町の名.Length);
        }
        {
            // 年齢の分からない人を分けても、性別の合計は変わらない。
            Assert.Equal(184934,統計.年齢[0].Sum(),3);
            Assert.Equal(195139,統計.年齢[1].Sum(),3);
        }
    }

    /// <summary>採点の目標は、直した後も合計が市の値と合う。読み違えた列や、二重に数えた行を見つける。</summary>
    [Fact]public void 目標の合計(){
        var 統計=共有.統計;
        double 計(string 名)=>共有.使った表.Single(表=>表.名==名).目標.Sum();
        var 大人=統計.年齢.Sum(static 行=>行[15..].Sum());
        var 働く人=Enumerable.Range(0,2).Sum(性=>Enumerable.Range(15,86).Sum(齢=>統計.働く人の数(性,齢)));
        {
            // 人を数える表
            Assert.Equal(380073,計("性別と年齢（1歳ごと）"),2);
            Assert.Equal(380073,計("町ごとの性別と年齢"),0);
            Assert.Equal(大人,計("年齢と配偶関係"),2);
            Assert.Equal(大人,計("年齢と働いているか"),2);
            Assert.Equal(大人,計("年齢と学歴"),2);
        }
        {
            // 働く人を数える表
            Assert.Equal(働く人,計("年齢と産業"),2);
            Assert.Equal(働く人,計("年齢と所得"),2);
        }
        {
            // 世帯を数える表。15 歳未満の世帯主など、年齢の直しで動く分は 1 世帯未満
            Assert.Equal(151843,計("世帯の人数と家族の種類"),0);
            Assert.InRange(計("世帯主の年齢と家族の種類"),151842,151844);
            Assert.InRange(計("町ごとの家族の種類"),151838,151848);
            Assert.Equal(31070,計("夫婦だけの世帯の夫と妻の年齢"),0);
            Assert.InRange(計("夫婦の子の数と末の子の年齢"),88722*0.999,88722);
        }
        {
            // 見本の調査の表
            Assert.Equal(151843,目標.世帯の所得の表(統計).目標.Sum(),0);
            // 住宅の調査の表は、家族の種類ごとの世帯の数を、国勢調査に合わせてある
            foreach(var 年 in new[]{ 2023,2018 }){
                var 住宅=目標.住宅の調査の表(共有.根,共有.統計,年);
                Assert.False(住宅.取っておいた);
                Assert.Equal(24,住宅.目標.Length);
                Assert.Equal(共有.統計.世帯の数,住宅.目標.Sum(),0);
                Assert.All(住宅.目標,static 値=>Assert.True(値>0));
            }
            // 2017 年の表も、1 人暮らしとそのほかの世帯の数を、国勢調査に合わせてある。欄の中身は確かめない
            var 前の表=目標.取っておいた2017年の表(共有.根,共有.統計);
            Assert.True(前の表.取っておいた);
            Assert.Equal(12,前の表.目標.Length);
            Assert.Equal(共有.統計.世帯の数,前の表.目標.Sum(),0);
            Assert.All(前の表.目標,static 値=>Assert.True(値>=0));
        }
    }

    /// <summary>取っておいた表。合計だけを見て、欄の中身は出さない。</summary>
    [取っておいた表の試験]public void 取っておいた表の合計(){
        double 計(string 名)=>共有.取っておいた表.Single(表=>表.名==名).目標.Sum();
        var 大人=共有.統計.年齢.Sum(static 行=>行[15..].Sum());
        Assert.InRange(計("夫婦の働き方"),88722*0.999,88722*1.001);
        Assert.Equal(31070+46456+563+1966+2220+3993,目標.取っておいた見本の表(共有.根).目標.Sum(),0);
        Assert.InRange(計("配偶関係と家族の種類"),大人-6446*1.05,大人-6446*0.8);
    }
}
