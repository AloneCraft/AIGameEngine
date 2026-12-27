using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class 動態の率 {
    private static readonly 人工人間.動態の率 率=new(共有.根,共有.統計);

    [Fact]public void 死力(){
        {
            // 1 歳ごと、1 か月ごとに直しても、一宮市の 2015 年の平均余命に戻る
            Assert.InRange(人工人間.動態の率.平均余命(率.死力[0],0),80.8,81.0);
            Assert.InRange(人工人間.動態の率.平均余命(率.死力[1],0),87.0,87.2);
            Assert.InRange(人工人間.動態の率.平均余命(率.死力[0],65),19.3,19.5);
            Assert.InRange(人工人間.動態の率.平均余命(率.死力[1],95),3.75,3.85);
        }
        {
            // 80〜84 歳の 5 年で亡くなる割合も、表と同じ
            Assert.Equal(0.29111,1-Math.Exp(-率.死力[0][80..85].Sum()),6);
        }
    }

    [Fact]public void 結婚(){
        // 2015 年の全国の表の、30 歳の未婚の男の初婚率と、18〜59 歳の結婚の割合
        var 行=File.ReadLines(Path.Combine(共有.根,"全国","年齢ごとの結婚_2015.csv")).Single(static 行=>行.StartsWith("男,30,",StringComparison.Ordinal)).Split(',');
        Assert.Equal(double.Parse(行[3])/double.Parse(行[5]),率.結婚[0][30],9);
        Assert.All(率.結婚の年齢の中,static 値=>Assert.InRange(値,0.95,1));
        // 40 歳の死別か離別した女の再婚率は、表の 38〜42 歳の、結婚から初婚を引いた数を、無配偶から未婚を引いた数で割った値
        double[][]近い=[..File.ReadLines(Path.Combine(共有.根,"全国","年齢ごとの結婚_2015.csv")).Skip(1).Select(static 行=>行.Split(',')).Where(static 行=>行[0]=="女"&&int.Parse(行[1]) is >=38 and <=42).Select(static 行=>(double[])[..行.Skip(2).Select(double.Parse)])];
        Assert.Equal(5,近い.Length);
        Assert.Equal(近い.Sum(static 値=>値[0]-値[1])/近い.Sum(static 値=>値[2]-値[3]),率.結婚[3][40],9);
    }

    [Fact]public void 出生(){
        // 1 人の女性が一生に産む数。表の合計特殊出生率は 1.50
        Assert.InRange(率.出生.Sum(),1.495,1.505);
        Assert.Equal(92.9*5/1000,率.出生[10..15].Sum(),6);
        Assert.True(率.出生.Min()>0);
    }

    [Fact]public void 死力の改善(){
        // 60 歳より上では、男女とも、1 年に 0.5〜4% ずつ下がる。悪くなっている年齢も 0 より下にはしない
        for(var 性=0;性<2;性++){
            Assert.All(率.死力の改善[性][60..85],static 値=>Assert.InRange(値,0.005,0.04));
            Assert.All(率.死力の改善[性],static 値=>Assert.True(値>=0));
        }
    }

    [Fact]public void 死亡見込み(){
        {
            // 生命表の年から下がり続けるので、始めの日には表の値より低く、10 年後はもっと低い
            Assert.True(率.死亡見込み(2020,0)[0][75]<率.死亡[0][75]);
            Assert.True(率.死亡見込み(2020,120)[0][75]<率.死亡見込み(2020,0)[0][75]);
        }
        {
            // 下がる割合は、たった年数と改善の割合で決まる
            var 比=率.死亡見込み(2020,120)[1][80]/(double)率.死亡見込み(2020,0)[1][80];
            Assert.InRange(比,Math.Exp(-10*率.死力の改善[1][80])-0.002,Math.Exp(-10*率.死力の改善[1][80])+0.002);
        }
        {
            // 決めた年数の後は止まる
            Assert.Equal(率.死亡見込み(2020,12*人工人間.動態の率.改善が続く年),率.死亡見込み(2020,1200));
        }
        {
            // 平均寿命の筋書きは、渡した年だけに効く。寿命が短い年ほど、亡くなる見込みが高い
            Dictionary<int,double[]>短い=new(){ [2022]=[80,86] };
            Dictionary<int,double[]>長い=new(){ [2022]=[83,89] };
            Assert.Equal(率.死亡見込み(2020,3),率.死亡見込み(2020,3,短い));
            // 0 の月は 2020 年 10 月なので、2022 年 1 月は 15
            Assert.True(率.死亡見込み(2020,15,短い)[1][85]>率.死亡見込み(2020,15)[1][85]);
            Assert.True(率.死亡見込み(2020,15,長い)[1][85]<率.死亡見込み(2020,15)[1][85]);
        }
    }

    [Fact]public void 産む見込み(){
        const int 番=15;
        {
            // 夫婦が十分いる時も、少ない時も、合計は「女性の数×率」になる
            foreach(var 有配偶 in (int[])[900,300,0]){
                var 産める=(1000-有配偶,有配偶-有配偶/10);
                var (ない,ある)=率.産む見込み(番,1000,有配偶,産める);
                Assert.Equal(率.出生[番]/12*1000,(ない*(double)産める.Item1+ある*(double)産める.Item2)/人工人間.動態の率.目盛,4);
            }
        }
        {
            // 有配偶の人 1 人の率は、夫婦が減っても上がらない
            var 多い=率.産む見込み(番,1000,400,(600,400)).有配偶;
            var 少ない=率.産む見込み(番,1000,100,(900,100)).有配偶;
            Assert.InRange(少ない-多い,-1,1);
        }
    }
    [Fact]public void 第一子(){
        // 24 歳までに結婚した人は 1 年目が一番多く、30 歳からは 2 年目が一番多い。どちらも、その後は減る
        double 値(int 年齢,int 年目)=>率.第一子[人工人間.動態の率.第一子の欄(年齢,年目*12)];
        Assert.True(値(22,1)>値(22,2)&&値(22,2)>値(22,5));
        Assert.True(値(32,2)>値(32,1)&&値(32,2)>値(32,9));
        // 35〜39 歳で結婚した人は、25〜29 歳で結婚した人より、1 年目に産む割合が高い
        Assert.True(値(37,1)>値(27,1));
    }

    [Fact]public void 第一子の欄(){
        Assert.Equal(0,人工人間.動態の率.第一子の欄(19,1));
        Assert.Equal(0,人工人間.動態の率.第一子の欄(24,12));
        Assert.Equal(1,人工人間.動態の率.第一子の欄(24,13));
        Assert.Equal(率.第一子.Length-1,人工人間.動態の率.第一子の欄(48,1000));
    }

    [Fact]public void 始めの結婚の月数(){
        // 子のない妻は、年齢が上なほど、結婚から長くたっている。18 歳より前には結婚していない
        double 平均(int 年齢){
            乱数 乱数=new(1,2,3);
            var 和=0.0;
            for(var 回=0;回<5000;回++){
                var 月=率.始めの結婚の月数(年齢,ref 乱数);
                Assert.InRange(月,1,Math.Max(12,(年齢-17)*12));
                和+=月;
            }
            return 和/5000;
        }
        Assert.True(平均(25)<平均(35)&&平均(35)<平均(50));
        Assert.InRange(平均(70),1,(70-17)*12);
    }

    [Fact]public void 出生の流れ(){
        // 妻 1 人あたりの出生は、2015 年から 2020 年の 5 年で、年に約 1% 下がった
        var 流れ=率.出生の流れ(2020,2599);
        Assert.InRange(流れ,-0.02,-0.005);
        // 始めの年の出生が 1 割多ければ、5 年で割った分だけ流れも大きい
        Assert.Equal(流れ+Math.Log(1.1)/5,率.出生の流れ(2020,2599*1.1),9);
    }

    [Fact]public void 出生の伸び(){
        Assert.Equal(1,人工人間.動態の率.出生の伸び(-0.01,0));
        Assert.Equal(Math.Exp(-0.1),人工人間.動態の率.出生の伸び(-0.01,120),12);
        // 20 年で止まる
        Assert.Equal(人工人間.動態の率.出生の伸び(-0.01,240),人工人間.動態の率.出生の伸び(-0.01,1200));
    }

    [Fact]public void 産業の流れ(){
        // 2015 年から 2020 年に、医療と福祉の割合は増え、製造業の割合は減った
        double 流れ(char 字)=>率.産業の流れ[Array.FindIndex(共有.統計.産業の名,名=>名[0]==字)];
        Assert.Equal(共有.統計.産業の名.Length,率.産業の流れ.Length);
        Assert.InRange(流れ('P'),0.005,0.02);
        Assert.InRange(流れ('E'),-0.02,-0.002);
    }

    [Fact]public void 働く見込みの動き(){
        var 十年=率.働く見込みの動き(120);
        {
            // 始めの日は 0。24 歳までは動かない
            Assert.All(率.働く見込みの動き(0),static 段ごと=>Assert.All(段ごと,static 値=>Assert.Equal(0,値)));
            Assert.All(十年,static 段ごと=>Assert.Equal([0,0],段ごと[..2]));
        }
        {
            // 全国の 30〜34 歳の女性は、2015 年の 71.2% から 2020 年の 77.8% へ上がった。同じ流れが 10 年続く。
            // このうち、有配偶が 366 万人中 228 万人から 60.2% へ減った分は、住民の結婚の動きで別に表れるので引く
            var 五年=Math.Log2(77.8/22.2)-Math.Log2(71.2/28.8);
            var 結婚の分=五年*2*人工人間.決め方.倍になる差-十年[1][3];
            var 未婚など=(260-138)/(366.0-228);
            var 重ね直す=0.602*138/228+(1-0.602)*未婚など;
            var 見込む=(Math.Log2(重ね直す/(1-重ね直す))-Math.Log2(260.0/366/(1-260.0/366)))*2*人工人間.決め方.倍になる差;
            Assert.True(見込む>0);
            Assert.InRange(結婚の分,見込む-2,見込む+2);
        }
        {
            // 20 年で止まる
            Assert.Equal(率.働く見込みの動き(12*人工人間.動態の率.改善が続く年),率.働く見込みの動き(1200));
        }
    }

    [Fact]public void 届け出に合わせる(){
        var 所=Path.Combine(共有.根,"一宮市","届け出の純移動_2015-2019.csv");
        double[][]五年=[[..Enumerable.Repeat(0.1,18)],[..Enumerable.Repeat(-0.1,18)]];
        人工人間.動態の率.届け出に合わせる(五年,所);
        string[][]行=[..File.ReadLines(所).Skip(1).Select(static 行=>行.Split(','))];
        {
            // 5 歳からの合計は、届け出と同じになる。男女の差のような形は、元のまま残る
            var 合計=行.Where(static 値=>値[1]!="0").Sum(値=>double.Parse(値[2])*五年[Convert.ToInt32(値[0]=="女")][int.Parse(値[1])/5]);
            Assert.Equal(行.Where(static 値=>値[1]!="0").Sum(static 値=>double.Parse(値[3])),合計,6);
            Assert.Equal(0.2,五年[0][5]-五年[1][5],9);
        }
        {
            // 0〜4 歳は届け出の値。85 歳からは変えない
            Assert.Equal(253.0/7431*2,五年[0][0],9);
            Assert.Equal(0.1,五年[0][17]);
        }
        {
            // 届け出の表がなければ、何も変えない
            double[][]元=[[..Enumerable.Repeat(0.1,18)],[..Enumerable.Repeat(0.1,18)]];
            人工人間.動態の率.届け出に合わせる(元,所+".ない");
            Assert.All(元.SelectMany(static 値=>値),static 値=>Assert.Equal(0.1,値));
        }
    }

    [Fact]public void 純移動の中(){
        double[]五年=[..Enumerable.Range(0,18).Select(static 番=>番*0.01)];
        {
            // 0〜4 歳の値は 2 歳まで、ほかの組の値は、その組の始めの年齢で、表と同じ
            Assert.Equal(0,人工人間.動態の率.純移動の中(五年,2),9);
            Assert.Equal(0.01,人工人間.動態の率.純移動の中(五年,5),9);
            Assert.Equal(0.04,人工人間.動態の率.純移動の中(五年,20),9);
        }
        {
            // 間は直線
            Assert.Equal(0.045,人工人間.動態の率.純移動の中(五年,22.5),9);
            Assert.Equal(0.005,人工人間.動態の率.純移動の中(五年,3.5),9);
        }
    }
}
