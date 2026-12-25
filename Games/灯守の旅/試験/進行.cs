using CSharpGameEngine.Maps;
namespace 灯守の旅.試験;
public class 進行の試験 {
    private static 地図帳 帳(){
        var 場所=new DirectoryInfo(AppContext.BaseDirectory);
        while(場所 is not null&&!File.Exists(Path.Combine(場所.FullName,"灯守の旅.csproj"))){ 場所=場所.Parent; }
        return 地図帳.読む(場所!.FullName);
    }
    private static 進行 始めた(){
        var 進み=new 進行(帳());
        進み.始める();
        送る(進み);
        return 進み;
    }
    /// <summary>言葉の窓をすべて閉じる。</summary>
    private static void 送る(進行 進み){
        for(var 番=0;番<200&&進み.表示中 is not null;番++){ 進み.押す(鍵.決定); }
        Assert.Null(進み.表示中);
    }
    /// <summary>戦いになったら、先頭の命令を選び続けて終わらせる。</summary>
    private static void 戦い抜く(進行 進み){
        for(var 番=0;番<5000&&進み.今==場面.戦い;番++){ 進み.押す(鍵.決定); }
        Assert.NotEqual(場面.戦い,進み.今);
        if(進み.今==場面.歩き){ 送る(進み); }
    }
    /// <summary>戦いの相手を、最初の一撃で倒れて何もできない「まと」に替えて勝つ。出てきた言葉を順に返す。</summary>
    private static List<string> 勝つ(進行 進み,int 経験){
        進み.移る(場所.洞,11,15,1);
        for(var 番=0;番<5000&&進み.今!=場面.戦い;番++){進み.着いた(11,14);}
        Assert.Equal(場面.戦い,進み.今);
        進み.相手.Clear();
        進み.相手.Add(new(new("まと",1,0,0,-100,経験,0,0),"まと"));
        var 言葉=new List<string>();
        for(var 番=0;番<200&&進み.今==場面.戦い;番++){
            if(進み.表示中 is{}一つ){言葉.Add(一つ);}
            進み.押す(鍵.決定);
        }
        Assert.True(進み.歩ける);
        return 言葉;
    }
    private static void 強くする(進行 進み){
        foreach(var 人 in 進み.一行){
            人.レベル=表.最大レベル;
            人.HP=人.最大HP;
            人.MP=人.最大MP;
        }
    }
    /// <summary>出入口を踏まずに、<paramref name="目的"/> のマスへ歩く道を探して歩く。</summary>
    private static void 歩く(進行 進み,int 横,int 縦){
        var どこ=進み.どこ;
        for(var 回=0;回<1000;回++){
            if(進み.どこ!=どこ||(進み.X,進み.Y)==(横,縦)){ return; }
            var 道=道順(進み,横,縦);
            Assert.True(道 is not null,$"{進み.どこ} の ({進み.X},{進み.Y}) から ({横},{縦}) へ行けません。");
            Assert.True(進み.一歩(道.Value));
            戦い抜く(進み);
        }
        Assert.Fail("着きません。");
    }
    private static GridDirection?道順(進行 進み,int 横,int 縦){
        var 地=進み.地;
        var 最初=new Dictionary<(int,int),GridDirection>();
        var 列=new Queue<(int X,int Y)>();
        列.Enqueue((進み.X,進み.Y));
        while(列.Count>0){
            var 今=列.Dequeue();
            foreach(var 方 in Enum.GetValues<GridDirection>()){
                var 次=GridWalk.Next(今.X,今.Y,方);
                if(次==(進み.X,進み.Y)||最初.ContainsKey(次)||!地.Contains(次.X,次.Y)){ continue; }
                var 出来事=地.EventAt(次.X,次.Y);
                var 消えた=出来事 is not null&&進み.差し替え.TryGetValue(出来事.Id,out var 絵)&&絵=='\0';
                if(!消えた&&地.IsBlocked(次.X,次.Y,進み.帳.タイル)){ continue; }
                if(出来事 is{ Kind:TileMapEventKind.Exit }&&次!=(横,縦)){ continue; }
                最初[次]=今==(進み.X,進み.Y)?方:最初[今];
                if(次==(横,縦)){ return 最初[次]; }
                列.Enqueue(次);
            }
        }
        return null;
    }
    private static void 向いて調べる(進行 進み,GridDirection 方){
        進み.向き=(int)方;
        進み.押す(鍵.決定);
    }
    [Fact]public void はじめから_主を倒して_朝になる(){
        var 進み=始めた();
        //町の人と話す
        歩く(進み,19,13);
        向いて調べる(進み,GridDirection.Up);
        Assert.StartsWith("長老",進み.表示中);
        送る(進み);
        //町を出る
        歩く(進み,11,20);
        Assert.Equal(場所.野,進み.どこ);
        強くする(進み);
        //野を渡って洞へ
        歩く(進み,20,2);
        Assert.Equal(場所.洞,進み.どこ);
        //宝箱
        var 金=進み.お金;
        歩く(進み,2,5);
        向いて調べる(進み,GridDirection.Left);
        送る(進み);
        Assert.Equal(金+150,進み.お金);
        Assert.Equal('c',進み.差し替え["箱西"]);
        //主
        歩く(進み,11,4);
        向いて調べる(進み,GridDirection.Up);
        for(var 番=0;番<3000&&進み.今!=場面.終わり;番++){
            強くする(進み);
            進み.押す(鍵.決定);
        }
        Assert.Equal(場面.終わり,進み.今);
        Assert.True(進み.主を倒した);
    }
    [Fact]public void 箱は一度だけ開き_洞の箱と出口まで行ける(){
        var 進み=始めた();
        強くする(進み);
        進み.移る(場所.洞,11,15,1);
        foreach(var (横,縦,方) in new[]{ (20,5,GridDirection.Right),(12,12,GridDirection.Left) }){
            歩く(進み,横,縦);
            向いて調べる(進み,方);
            送る(進み);
        }
        Assert.Equal(2,進み.開けた箱.Count);
        var 金=進み.お金;
        向いて調べる(進み,GridDirection.Left);
        Assert.Null(進み.表示中);
        Assert.Equal(金,進み.お金);
        歩く(進み,11,16);
        Assert.Equal(場所.野,進み.どこ);
    }
    [Fact]public void 店で買って_宿で休み_記録を読み直せる(){
        var 進み=始めた();
        //道具屋で、台越しに話して 1 つ買う
        歩く(進み,4,7);
        向いて調べる(進み,GridDirection.Up);
        送る(進み);
        var (金,数)=(進み.お金,進み.持ち物[0]);
        進み.押す(鍵.決定);
        Assert.Equal(数+1,進み.持ち物[0]);
        Assert.True(進み.お金<金);
        進み.押す(鍵.戻る);
        //宿
        進み.一行[0].HP=1;
        歩く(進み,4,16);
        向いて調べる(進み,GridDirection.Up);
        送る(進み);
        進み.押す(鍵.決定);
        送る(進み);
        Assert.Equal(進み.一行[0].最大HP,進み.一行[0].HP);
        //記録
        var 中身=進み.書き出す();
        var 別=new 進行(帳());
        Assert.True(別.読み込む(中身));
        Assert.Equal((進み.どこ,進み.X,進み.Y,進み.お金),(別.どこ,別.X,別.Y,別.お金));
        Assert.Equal(中身,別.書き出す());
        Assert.False(別.読み込む([1,2,3]));
        Assert.Equal(中身,別.書き出す());
    }
    /// <summary>表の数を調整したら、ここの数もいっしょに直す。</summary>
    [Fact]public void 必要経験は_決めた表のとおり(){
        Assert.Equal([0,20,60,120,200],Enumerable.Range(1,5).Select(表.必要経験));
        Assert.Equal(3800,表.必要経験(表.最大レベル));
    }
    /// <summary>表の数を調整したら、ここの数もいっしょに直す。</summary>
    [Fact]public void 能力は_決めた表のとおり(){
        {
            //最初と最大のレベル。並びは HP、MP、力、守り、速さ
            Assert.Equal((42,0,11,6,6),表.能力(職業.剣士,1));
            Assert.Equal((213,0,68,44,25),表.能力(職業.剣士,表.最大レベル));
            Assert.Equal((36,0,12,3,10),表.能力(職業.拳士,1));
            Assert.Equal((188,0,69,22,48),表.能力(職業.拳士,表.最大レベル));
            Assert.Equal((30,14,6,4,8),表.能力(職業.癒し手,1));
            Assert.Equal((144,109,25,23,27),表.能力(職業.癒し手,表.最大レベル));
            Assert.Equal((26,18,4,3,7),表.能力(職業.術師,1));
            Assert.Equal((121,132,23,22,26),表.能力(職業.術師,表.最大レベル));
        }
        {
            //途中のレベルで、下がる能力がない
            foreach(var 職 in 表.並び){
                for(var レベル=2;レベル<=表.最大レベル;レベル++){
                    var (前,後)=(表.能力(職,レベル-1),表.能力(職,レベル));
                    Assert.True(後.HP>=前.HP&&後.MP>=前.MP&&後.力>=前.力&&後.守り>=前.守り&&後.速さ>=前.速さ,$"{職} のレベル {レベル} で、能力が下がります。");
                }
            }
        }
    }
    [Fact]public void 経験が足りたときに_レベルが上がる(){
        var 進み=始めた();
        var (剣士,癒し手)=(進み.一行[0],進み.一行[2]);
        (剣士.HP,癒し手.MP)=(5,3);
        var (前HP,前MP)=(剣士.最大HP,癒し手.最大MP);
        {
            //1 足りなければ上がらない
            var 言葉=勝つ(進み,表.必要経験(2)-1);
            Assert.All(進み.一行,人=>Assert.Equal((1,表.必要経験(2)-1),(人.レベル,人.経験)));
            Assert.Equal((5,3),(剣士.HP,癒し手.MP));
            Assert.DoesNotContain(言葉,一つ=>一つ.Contains("なった"));
        }
        {
            //ちょうど足りると 1 だけ上がる。受けた傷と使った MP は残り、増えた分だけ足される
            var 言葉=勝つ(進み,1);
            Assert.All(進み.一行,人=>Assert.Equal((2,表.必要経験(2)),(人.レベル,人.経験)));
            Assert.True(剣士.最大HP>前HP&&癒し手.最大MP>前MP);
            Assert.Equal((5+剣士.最大HP-前HP,3+癒し手.最大MP-前MP),(剣士.HP,癒し手.MP));
            Assert.Equal(進み.一行.Select(人=>$"{人.名前}は\nレベル 2に なった！"),言葉.Where(一つ=>一つ.Contains("レベル")));
        }
    }
    [Fact]public void 一度に何段も上がり_途中の呪文も覚える(){
        var 進み=始めた();
        var 言葉=勝つ(進み,表.必要経験(4));
        Assert.All(進み.一行,人=>Assert.Equal((4,人.最大HP,人.最大MP),(人.レベル,人.HP,人.MP)));
        Assert.Equal(進み.一行.SelectMany(人=>表.呪文[人.職].Where(技=>技.習得レベル is >1 and <=4).Select(技=>$"{人.名前}は\n{技.名前}を おぼえた！").Append($"{人.名前}は\nレベル 4に なった！")),
            言葉.Where(一つ=>一つ.Contains("おぼえた")||一つ.Contains("レベル")));
        Assert.Contains(言葉,一つ=>一つ.Contains("おぼえた"));
    }
    [Fact]public void 倒れた仲間は経験を受け取らず_最大レベルより上がらない(){
        var 進み=始めた();
        var (倒れた,極めた)=(進み.一行[1],進み.一行[3]);
        倒れた.HP=0;
        (極めた.レベル,極めた.経験)=(表.最大レベル,表.必要経験(表.最大レベル));
        勝つ(進み,表.必要経験(表.最大レベル+1));
        Assert.Equal((1,0,0),(倒れた.レベル,倒れた.経験,倒れた.HP));
        Assert.Equal(表.最大レベル,極めた.レベル);
        Assert.Equal(表.最大レベル,進み.一行[0].レベル);
    }
}
