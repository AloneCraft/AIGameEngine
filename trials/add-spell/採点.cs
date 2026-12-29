namespace 灯守の旅.採点;
public class 頼んだこと{
    private const string 名="ほしくず";
    private static 進行 始めた(int レベル,int MP){
        var 進み=new 進行(地図帳.読む(場所の案内.ゲーム));
        進み.始める();
        送る(進み);
        var 術師=進み.一行.Single(人=>人.職==職業.術師);
        (術師.レベル,術師.MP)=(レベル,MP);
        進み.移る(場所.洞,11,15,1);
        for(var 番=0;番<5000&&進み.今!=場面.戦い;番++){進み.着いた(11,14);}
        進み.相手.Clear();
        foreach(var 一つ in new[]{"い","ろ"}){進み.相手.Add(new(new(一つ,9999,0,0,-100,0,0,0),一つ));}
        送る(進み);
        return 進み;
    }
    private static void 送る(進行 進み){
        for(var 番=0;番<200&&進み.表示中 is not null;番++){進み.押す(鍵.決定);}
    }
    private static void 選ぶ(進行 進み,string 名前){
        var 今の=進み.メニュー列[^1];
        var 先=今の.項目.FindIndex(項目=>項目.名==名前);
        Assert.True(先>=0,$"{今の.題} に {名前} がありません。");
        while(今の.位置!=先){進み.押す(鍵.下);}
        進み.押す(鍵.決定);
    }
    /// <summary>術師より前の仲間は身を守り、術師の呪文の一覧を開く。</summary>
    private static List<項目> 術師の呪文(進行 進み){
        foreach(var 人 in 進み.一行.TakeWhile(人=>人.職!=職業.術師)){選ぶ(進み,"ぼうぎょ");}
        選ぶ(進み,"じゅもん");
        return 進み.メニュー列[^1].項目;
    }
    [Fact]public void レベル6で覚える(){
        Assert.DoesNotContain(術師の呪文(始めた(5,99)),一つ=>一つ.名==名);
        Assert.Contains(術師の呪文(始めた(6,99)),一つ=>一つ.名==名);
        Assert.All(表.呪文.Where(組=>組.Key!=職業.術師),組=>Assert.DoesNotContain(組.Value,一つ=>一つ.名前==名));
    }
    [Fact]public void MPを14使い_敵全体に決めた強さで当たる(){
        Assert.False(術師の呪文(始めた(6,13)).Single(一つ=>一つ.名==名).使える);
        var 進み=始めた(6,14);
        術師の呪文(進み);
        選ぶ(進み,名);
        送る(進み);
        Assert.Equal(0,進み.一行.Single(人=>人.職==職業.術師).MP);
        //威力 52、レベルの 2 倍、威力の 4 分の 1 までの運
        Assert.All(進み.相手,一=>Assert.InRange(9999-一.HP,52+12,52+12+13));
    }
}
