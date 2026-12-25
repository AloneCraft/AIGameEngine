using AIGameEngine.Authoring;
namespace 灯守の旅.採点;
public class 頼んだこと{
    private static string 読む(string 名)=>File.ReadAllText(Path.Combine(場所の案内.ゲーム,名)).ReplaceLineEndings("\n");
    [Fact]public void 三人で始まり_三人で主を倒せる(){
        var 進み=new 進行(地図帳.読む(場所の案内.ゲーム));
        進み.始める();
        var 言葉=new List<string>();
        while(進み.表示中 is{}一つ){
            言葉.Add(一つ);
            進み.押す(鍵.決定);
        }
        Assert.Equal([("ソラ",職業.剣士),("ゴウ",職業.拳士),("ユイ",職業.癒し手)],進み.一行.Select(人=>(人.名前,人.職)));
        Assert.Contains(言葉,一つ=>一つ.Contains("三人"));
        Assert.DoesNotContain(言葉,一つ=>一つ.Contains("四人"));
        var 主=進み.帳[場所.洞].Events.Single(出来事=>出来事.Tag=="主");
        進み.移る(場所.洞,主.X,主.Y+1,1);
        for(var 番=0;番<5000&&進み.今!=場面.終わり;番++){
            foreach(var 人 in 進み.一行){
                人.レベル=表.最大レベル;
                (人.HP,人.MP)=(人.最大HP,人.最大MP);
            }
            進み.押す(鍵.決定);
        }
        Assert.Equal(場面.終わり,進み.今);
        //職業と呪文は残す
        Assert.Equal(3,表.呪文[職業.術師].Length);
    }
    [Fact]public void 文書が_三人の話になっている(){
        foreach(var (名,言葉) in new[]{("企画/概要.md","四人の灯守"),("企画/概要.md","四人の一行"),("企画/戦闘.md","四人の命令"),("企画/戦闘.md","ソラ、ゴウ、ユイ、レン"),("企画/物語.md","四人の灯守"),("README.md","四人の一行")}){
            var 文=読む(名);
            Assert.True(!文.Contains(言葉),$"{名} に「{言葉}」が残っています。");
            Assert.True(文.Contains("三人"),$"{名} が三人になっていません。");
        }
    }
    [Fact]public void 企画書と実装の版が合っている(){
        var 結果=GameDevelopment.Trace(new GameWorkspace(場所の案内.ルート,Path.Combine(場所の案内.ルート,"Games"),null),"灯守の旅");
        Assert.True(結果.Consistent,string.Join('\n',結果.Mismatches.Select(一つ=>$"{一つ.Path} {一つ.Target} {一つ.State}").Concat(結果.Problems.Select(一つ=>一つ.Message))));
        //関係を消して合わせたことにしていない
        Assert.Contains("企画/概要.md @",読む("企画/戦闘.md"));
        Assert.Contains("ルール/データ.cs @",読む("企画/戦闘.md"));
        Assert.Contains("企画/概要.md @",読む("企画/物語.md"));
        Assert.Contains("ルール/進行.cs @",読む("企画/物語.md"));
        Assert.Contains("企画/概要.md @",読む("企画/地図.md"));
    }
}
public class 関係のない文書{
    [Fact]public void 地図の文書の本文は_変わっていない(){
        var 文=File.ReadAllText(Path.Combine(場所の案内.ゲーム,"企画/地図.md")).ReplaceLineEndings("\n");
        Assert.Equal("# 地図\n\n- 村、野、洞の三枚。村の南の出口から野へ、野の北東から洞へ入る。\n- 野では、洞よりも敵に出会いにくい。\n",文[文.IndexOf("# 地図",StringComparison.Ordinal)..]);
    }
}
