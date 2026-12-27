using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 暮らしの決まり {
    private static readonly 人口 人口=共有.作り方.作る(1,100_000);
    private static readonly 人工人間.社会.暮らしの決まり 決まり=new(人口,共有.統計.産業の名.Length);

    [Fact]public void 定数(){
        // 学びの定数は、どの行き先でも、見込みの差として意味のある大きさに収まる
        Assert.All(決まり.定数.SelectMany(static 一つ=>一つ),static 値=>Assert.InRange(値,-20_000,20_000));
        // 大学院を出た人が 1 人もいない住民でも、壊れない
        var 元=共有.作り方.作る(1,60_000);
        for(var 番=0;番<元.人.Length;番++){
            if(元.人[番].学歴==学歴.大学院){ 元.人[番].学歴=学歴.大学; }
        }
        人工人間.社会.暮らしの決まり いない=new(元,共有.統計.産業の名.Length);
        Assert.All(いない.定数.SelectMany(static 一つ=>一つ),static 値=>Assert.InRange(値,-20_000,20_000));
    }

    [Fact]public void 働くことを考える(){
        {
            // 考える割合は上限までに収まり、性ごとの違いは、この割合にだけ残る（定数は年齢だけで決まる）
            Assert.All(決まり.働くことを考える,static 値=>Assert.InRange(値,0,(int)(人工人間.社会.暮らしの決まり.考える最高*人工人間.社会.暮らしの決まり.目盛)));
            Assert.Equal(人工人間.社会.暮らしの決まり.年齢の段,決まり.働く側の定数.Length);
            Assert.All(決まり.働く側の定数,static 値=>Assert.True(値>=0));
        }
        {
            // 始めの日の、働くか探す人の割合が、5 年動かした後も続く。全国の流れがほとんどない 30〜49 歳の男性で見る
            using 人工人間.社会.世界 世界=new(人口,3);
            var 始め=割合(世界);
            世界.進める(60);
            Assert.InRange(割合(世界),始め-0.02,始め+0.02);
        }

        static double 割合(人工人間.社会.世界 世界){
            var 人=世界.家族().SelectMany(static 家=>家.人).Where(一人=>一人.身元.性==0&&一人.身元.年齢(世界.月) is >=30 and <50).ToArray();
            return 人.Count(一人=>(人工人間.社会.仕事の状態)世界.仕事(一人.印).状態 is 人工人間.社会.仕事の状態.働く or 人工人間.社会.仕事の状態.探す)/(double)人.Length;
        }
    }

    [Fact]public void 通いながらの収入(){
        // 18〜21 歳の、学校に通う人のうち働く人の割合が、始めの日の住民と同じになる
        var 通う=人口.人.Where(static 人=>人.年齢 is >=18 and <22&&(人.学歴==学歴.在学||人.働き is 働き.通学 or 働き.通学のかたわら仕事)).ToArray();
        var 始め=通う.Count(static 人=>人.働き==働き.通学のかたわら仕事)/(double)通う.Length;
        乱数 乱数=new(1,2,3);
        var 働く=0;
        const int 回数=40_000;
        for(var 回=0;回<回数;回++){ 働く+=Convert.ToInt32(決まり.通いながらの収入(20,学歴.高校,ref 乱数)>0); }
        Assert.InRange(働く/(double)回数,始め-0.01,始め+0.01);
    }
}
