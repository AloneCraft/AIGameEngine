using 人工人間;
using 人工人間.試験の道具;

namespace 試験;

public class あり得ない物 {
    private const int 町=223;

    [Fact]public void 数える(){
        {
            // 作り物の町には 1 件もない
            Assert.Empty(人工人間.あり得ない物.数える(作り物の町.作る(2000,町),町));
        }
        // 1 か所だけ壊すと、その種類が見つかる
        見つける("年齢に合わない学歴",static (ref 人 人)=>人.役==役.子&&人.年齢==16,static (ref 人 人)=>人.学歴=学歴.大学);
        見つける("学校にいないのに通学",static (ref 人 人)=>人.年齢==16,static (ref 人 人)=>人.学歴=学歴.中学校);
        見つける("15歳未満の仕事か学歴",static (ref 人 人)=>人.年齢<10,static (ref 人 人)=>人.働き=働き.主に仕事);
        見つける("働かない人の仕事の収入",static (ref 人 人)=>人.年齢>=70,static (ref 人 人)=>人.年収=300);
        見つける("仕事と産業が合わない",static (ref 人 人)=>人.働く,static (ref 人 人)=>人.産業=人口.産業なし);
        見つける("結婚しているのに相手がいない",static (ref 人 人)=>人.役==役.ひとり,static (ref 人 人)=>人.配偶=配偶.有配偶);
        見つける("夫婦が互いを指していない",static (ref 人 人)=>人.役==役.妻,static (ref 人 人)=>人.相手++);
        見つける("夫婦の性別か配偶関係が合わない",static (ref 人 人)=>人.役==役.妻,static (ref 人 人)=>人.性=0);
        見つける("結婚できない年齢で結婚している",static (ref 人 人)=>人.役==役.妻,static (ref 人 人)=>人.年齢=15);
        見つける("母と子の年齢",static (ref 人 人)=>人.役==役.ひとり親&&人.年齢>=50,static (ref 人 人)=>人.年齢=20);
        見つける("父と子の年齢",static (ref 人 人)=>人.父>=0,static (ref 人 人)=>人.年齢=100);
        見つける("親のいない「子」",static (ref 人 人)=>人.役==役.子,static (ref 人 人)=>(人.父,人.母)=(-1,-1));
        見つける("別居の印が合わない",static (ref 人 人)=>人.役==役.子,static (ref 人 人)=>人.別居=true);
        見つける("世帯主が 1 人でない",static (ref 人 人)=>人.世帯主,static (ref 人 人)=>人.世帯主=false);
        見つける("人が別の世帯を指している",static (ref 人 人)=>人.世帯==5,static (ref 人 人)=>人.世帯=6);
        {
            // 町のない世帯
            var 人口=作り物の町.作る(2000,町);
            人口.世帯[3].町=町;
            Assert.Equal(1,人工人間.あり得ない物.数える(人口,町)["町がない"]);
        }
    }

    private delegate bool 選ぶ(ref 人 人);
    private delegate void 変える(ref 人 人);

    private static void 見つける(string 名,選ぶ 選ぶ,変える 変える){
        var 人口=作り物の町.作る(2000,町);
        for(var 番=0;番<人口.人.Length;番++){
            if(選ぶ(ref 人口.人[番])){
                変える(ref 人口.人[番]);
                Assert.Contains(名,人工人間.あり得ない物.数える(人口,町).Keys);
                return;
            }
        }
        Assert.Fail($"{名} を試す人がいない");
    }
}
