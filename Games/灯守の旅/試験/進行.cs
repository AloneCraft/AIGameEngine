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
    /// <summary>言葉の窓をすべて閉じ、出てきた言葉を順に返す。</summary>
    private static List<string> 聞く(進行 進み){
        var 言葉=new List<string>();
        while(進み.表示中 is{}一つ){
            言葉.Add(一つ);
            進み.押す(鍵.決定);
        }
        return 言葉;
    }
    /// <summary>開いているメニューから、名前の順に選んで決める。</summary>
    private static void 選ぶ(進行 進み,params string[] 名){
        foreach(var 一つ in 名){
            var 今の=進み.メニュー列[^1];
            var 先=今の.項目.FindIndex(項目=>項目.名==一つ);
            Assert.True(先>=0,$"{今の.題} に {一つ} がありません。");
            while(今の.位置!=先){進み.押す(鍵.下);}
            進み.押す(鍵.決定);
        }
    }
    /// <summary>洞で戦いを始め、相手を差し替えて、最初の命令を選ぶところまで進める。</summary>
    private static void 戦いを始める(進行 進み,params 敵[] 相手){
        進み.移る(場所.洞,11,15,1);
        for(var 番=0;番<5000&&進み.今!=場面.戦い;番++){進み.着いた(11,14);}
        Assert.Equal(場面.戦い,進み.今);
        進み.相手.Clear();
        進み.相手.AddRange(相手);
        聞く(進み);
    }
    private static 敵 まと(string 名前,int HP,int 攻撃=0,int 守り=0,int 速さ=-100,int 経験=0,bool 主=false)=>new(new(名前,HP,攻撃,守り,速さ,経験,0,0,主),名前);
    /// <summary>最初の一撃で倒れて何もできない相手に勝ち、出てきた言葉を順に返す。</summary>
    private static List<string> 勝つ(進行 進み,int 経験){
        戦いを始める(進み,まと("まと",1,経験:経験));
        while(進み.表示中 is null){進み.押す(鍵.決定);}
        var 言葉=聞く(進み);
        Assert.True(進み.歩ける);
        return 言葉;
    }
    /// <summary>印のついた村の人の前に立って話しかける。</summary>
    private static void 訪ねる(進行 進み,string 印){
        進み.移る(場所.村,1,1,1);
        var 人=進み.地.Events.Single(出来事=>出来事.Tag==印);
        進み.移る(場所.村,人.X,人.Y+1,1);
        進み.押す(鍵.決定);
        聞く(進み);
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
    [Fact]public void 前のマスは_向きと歩数で決まる(){
        var 進み=始めた();
        (int,int) 前(int 向き,int 歩){
            進み.移る(場所.村,10,10,向き);
            return 進み.前(歩);
        }
        Assert.Equal([(10,11),(10,9),(9,10),(11,10)],Enumerable.Range(0,4).Select(向き=>前(向き,1)));
        Assert.Equal([(10,12),(10,8),(8,10),(12,10)],Enumerable.Range(0,4).Select(向き=>前(向き,2)));
        //決めた向きでなければ、今のマス
        Assert.Equal((10,10),前(4,1));
    }
    [Fact]public void 曲は_場面と場所と相手で決まる(){
        var 進み=new 進行(帳());
        Assert.Equal(曲.村,進み.今の曲);
        進み.始める();
        送る(進み);
        Assert.Equal(曲.村,進み.今の曲);
        進み.移る(場所.野,5,5,0);
        Assert.Equal(曲.野,進み.今の曲);
        進み.移る(場所.洞,5,5,0);
        Assert.Equal(曲.洞,進み.今の曲);
        戦いを始める(進み,まと("まと",9));
        Assert.Equal(曲.戦い,進み.今の曲);
        進み.相手.Clear();
        Assert.Equal(曲.戦い,進み.今の曲);
        進み.相手.Add(まと("主",9,主:true));
        Assert.Equal(曲.主,進み.今の曲);
        進み.今=場面.終わり;
        Assert.Equal(曲.終わり,進み.今の曲);
    }
    [Fact]public void 武具屋は_古い装備を半分の値段で引き取り_差を見せる(){
        var 進み=始めた();
        var 剣士=進み.一行[0];
        var (素手,裸)=(剣士.攻撃,剣士.守り);
        項目 見る(string 品){
            選ぶ(進み,品);
            return 進み.メニュー列[^1].項目[0];
        }
        void 買う(string 品){
            選ぶ(進み,品,剣士.名前);
            聞く(進み);
        }
        進み.お金=90;
        訪ねる(進み,"武具屋");
        {
            //何も持っていなければ、品の強さがそのまま差になる。使えない職業は選べない
            Assert.Equal((true,"+8"),(見る("てつのつるぎ").使える,見る_右(進み,0)));
            Assert.Equal((false,"×"),(進み.メニュー列[^1].項目[1].使える,見る_右(進み,1)));
            進み.押す(鍵.戻る);
            買う("てつのつるぎ");
            Assert.Equal((0,0,素手+8),(進み.お金,剣士.武器,剣士.攻撃));
        }
        {
            //同じ品は選べない。引き取りの分を足して、ちょうど足りれば買える
            Assert.Equal((false,"×"),(見る("てつのつるぎ").使える,見る_右(進み,0)));
            進み.押す(鍵.戻る);
            進み.お金=320-45-1;
            Assert.Equal((false,"+10"),(見る("あかがねのつるぎ").使える,見る_右(進み,0)));
            進み.押す(鍵.戻る);
            進み.お金=320-45;
            買う("あかがねのつるぎ");
            Assert.Equal((0,1,素手+18),(進み.お金,剣士.武器,剣士.攻撃));
        }
        {
            //弱い品は、引いた数で見せる
            Assert.Equal((true,"-10"),(見る("てつのつるぎ").使える,見る_右(進み,0)));
            進み.押す(鍵.戻る);
        }
        {
            //よろいは、守りだけが変わる
            進み.お金=40;
            買う("たびびとのふく");
            Assert.Equal((0,6,裸+3,素手+18),(進み.お金,剣士.防具,剣士.守り,剣士.攻撃));
            進み.お金=120-20;
            Assert.Equal((true,"+4"),(見る("かわのよろい").使える,見る_右(進み,0)));
            進み.押す(鍵.戻る);
            買う("かわのよろい");
            Assert.Equal((0,7,裸+7),(進み.お金,剣士.防具,剣士.守り));
        }
        static string 見る_右(進行 進み,int 番)=>進み.メニュー列[^1].項目[番].右;
    }
    [Fact]public void つよさは_装備の名前を見せる(){
        var 進み=始めた();
        List<string> 見る(){
            進み.押す(鍵.戻る);
            選ぶ(進み,"つよさ",進み.一行[0].名前);
            return 聞く(進み);
        }
        Assert.StartsWith("ぶき　なし\nよろい　なし\n",見る()[1]);
        (進み.一行[0].武器,進み.一行[0].防具)=(0,7);
        Assert.StartsWith("ぶき　てつのつるぎ\nよろい　かわのよろい\n",見る()[1]);
    }
    [Fact]public void 歩いているときの回復の呪文は_効く相手がいるときだけ使う(){
        var 進み=始めた();
        var (剣士,癒し手)=(進み.一行[0],進み.一行[2]);
        癒し手.レベル=3;
        癒し手.MP=20;
        List<string> 唱える(params string[] 名){
            進み.押す(鍵.戻る);
            選ぶ(進み,["じゅもん",癒し手.名前,..名]);
            return 聞く(進み);
        }
        癒し手.HP=癒し手.最大HP;
        {
            //だれも傷ついていなければ、MP は減らない
            Assert.Equal(["いま つかっても\nいみが なさそうだ。"],唱える("いやし",剣士.名前));
            Assert.Equal(["いま つかっても\nいみが なさそうだ。"],唱える("いやしのわ"));
            Assert.Equal(20,癒し手.MP);
        }
        {
            //一人に
            剣士.HP=1;
            Assert.Equal([$"{剣士.名前}の HPが\n32 かいふくした。"],唱える("いやし",剣士.名前));
            Assert.Equal((33,17),(剣士.HP,癒し手.MP));
        }
        {
            //全体では、傷ついた者だけに効く。MP は一度だけ減る
            (剣士.HP,進み.一行[3].HP)=(1,1);
            Assert.Equal([$"{剣士.名前}の HPが\n28 かいふくした。",$"{進み.一行[3].名前}の HPが\n25 かいふくした。"],唱える("いやしのわ"));
            Assert.Equal(9,癒し手.MP);
        }
    }
    [Fact]public void 出会う敵は_場所で種類と出会いやすさが違う(){
        var 地図=帳();
        (string[] 種類,double 歩数) 出会う(場所 どこ){
            var (種類,歩数)=(new HashSet<string>(),0);
            const int 回数=1000;
            for(var 番=1;番<=回数;番++){
                var 進み=new 進行(地図);
                進み.始める();
                送る(進み);
                進み.くじ=new((ulong)番);
                進み.移る(どこ,5,5,0);
                for(;進み.今!=場面.戦い;歩数++){進み.着いた(5,5);}
                Assert.InRange(進み.相手.Count,1,3);
                foreach(var 同じ in 進み.相手.GroupBy(一=>一.型)){
                    種類.Add(同じ.Key.名前);
                    //同じ敵が並んだときだけ、出た順に A から付ける
                    string[] 名=[同じ.Key.名前];
                    if(同じ.Count()>1){名=[..Enumerable.Range(0,同じ.Count()).Select(順=>同じ.Key.名前+(char)('A'+順))];}
                    Assert.Equal(名,同じ.Select(一=>一.名前));
                }
            }
            return ([..種類.Order(StringComparer.Ordinal)],(double)歩数/回数);
        }
        var (野,洞)=(出会う(場所.野),出会う(場所.洞));
        Assert.Equal(new[]{表.どろんこ,表.よるねずみ,表.こうもり}.Select(型=>型.名前).Order(StringComparer.Ordinal),野.種類);
        Assert.Equal(new[]{表.こうもり,表.ほねばん,表.いわがめ}.Select(型=>型.名前).Order(StringComparer.Ordinal),洞.種類);
        Assert.InRange(野.歩数,18.5,21.5);
        Assert.InRange(洞.歩数,15.5,18.5);
    }
    [Fact]public void 身を守ると_先に動いて傷が半分になる(){
        var 進み=始めた();
        戦いを始める(進み,まと("まと",9999,攻撃:20,速さ:50));
        foreach(var _ in 進み.一行){選ぶ(進み,"ぼうぎょ");}
        var 言葉=聞く(進み);
        Assert.All(言葉[..4],一つ=>Assert.EndsWith("身を まもった。",一つ));
        Assert.Equal("まとの こうげき！",言葉[4]);
        //守らなければ 17 以上の傷になる
        Assert.InRange(進み.一行.Sum(人=>人.最大HP-人.HP),1,12);
    }
    [Fact]public void 戦いの道具と回復の呪文は_効く相手にだけ効く(){
        var 進み=始めた();
        var (剣士,拳士,癒し手,術師)=(進み.一行[0],進み.一行[1],進み.一行[2],進み.一行[3]);
        癒し手.レベル=3;
        (癒し手.HP,癒し手.MP,剣士.HP)=(癒し手.最大HP,20,1);
        戦いを始める(進み,まと("まと",9999));
        const string 効かない="しかし なにも おきない。";
        {
            //一人に使う。傷がなければ、道具も MP も減って何も起きない
            選ぶ(進み,"ぼうぎょ","どうぐ","やくそう",剣士.名前,"じゅもん","いやし",術師.名前,"どうぐ","やくそう",拳士.名前);
            var 言葉=聞く(進み);
            Assert.Equal(2,言葉.Count(一つ=>一つ==効かない));
            Assert.Single(言葉,$"{剣士.名前}の HPが\n35 かいふくした。");
            Assert.Equal((3,17),(進み.持ち物[0],癒し手.MP));
        }
        {
            //全体に使う。傷ついた者だけに効き、だれもいなければ何も起きない
            foreach(var 人 in 進み.一行){人.HP=人.最大HP;}
            選ぶ(進み,"ぼうぎょ","ぼうぎょ","じゅもん","いやしのわ","ぼうぎょ");
            Assert.Single(聞く(進み),効かない);
            foreach(var 人 in 進み.一行){人.HP=人.最大HP;}
            (剣士.HP,術師.HP)=(1,1);
            選ぶ(進み,"ぼうぎょ","ぼうぎょ","じゅもん","いやしのわ","ぼうぎょ");
            Assert.Equal([$"{剣士.名前}の HPが\n31 かいふくした。",$"{術師.名前}の HPが\n25 かいふくした。"],聞く(進み).Where(一つ=>一つ.Contains("かいふく")));
        }
        {
            //一人に使う呪文が効く場合
            剣士.HP=1;
            癒し手.MP=3;
            選ぶ(進み,"ぼうぎょ","ぼうぎょ","じゅもん","いやし",剣士.名前,"ぼうぎょ");
            Assert.Single(聞く(進み),$"{剣士.名前}の HPが\n35 かいふくした。");
        }
    }
    [Fact]public void 攻撃の呪文は_選んだ一体か_生きている全体に当たる(){
        var 進み=始めた();
        進み.一行[3].レベル=4;
        進み.一行[3].MP=99;
        敵[] 相手=[まと("い",9999),まと("ろ",0),まと("は",9999)];
        戦いを始める(進み,相手);
        選ぶ(進み,"ぼうぎょ","ぼうぎょ","ぼうぎょ","じゅもん","ひのこ","は");
        聞く(進み);
        Assert.Equal((9999,0),(相手[0].HP,相手[1].HP));
        Assert.InRange(9999-相手[2].HP,22+8,22+8+5);
        相手[2].HP=9999;
        選ぶ(進み,"ぼうぎょ","ぼうぎょ","ぼうぎょ","じゅもん","いなずま");
        Assert.Equal(2,聞く(進み).Count(一つ=>一つ.Contains("ダメージ！")));
        Assert.All([相手[0],相手[2]],一=>Assert.InRange(9999-一.HP,30+8,30+8+7));
    }
    [Fact]public void 狙った敵が先に倒れたら_生きている敵を狙い直す(){
        var 進み=始めた();
        敵[] 相手=[まと("い",1),まと("ろ",9999)];
        戦いを始める(進み,相手);
        foreach(var _ in 進み.一行){選ぶ(進み,"たたかう","い");}
        var 言葉=聞く(進み);
        Assert.Single(言葉,一つ=>一つ.EndsWith("いを たおした。"));
        Assert.Equal(3,言葉.Count(一つ=>一つ.StartsWith("ろに\n")&&一つ.EndsWith("の ダメージ！")));
    }
    [Fact]public void 会心の一撃は拳士だけが出し_守りを無視して二倍になる(){
        var 進み=始めた();
        foreach(var 人 in 進み.一行){人.レベル=表.最大レベル;人.HP=人.最大HP;}
        var 相手=まと("まと",9999,守り:100000);
        戦いを始める(進み,相手);
        var 傷=進み.一行.ToDictionary(人=>人.名前,_=>new List<int>());
        for(var 回=0;回<40;回++){
            相手.HP=9999;
            foreach(var 人 in 進み.一行){
                人.HP=人.最大HP;
                選ぶ(進み,"たたかう","まと");
            }
            var 言葉=聞く(進み);
            for(var 番=0;番<言葉.Count;番++){
                if(言葉[番].EndsWith("の こうげき！")&&傷.TryGetValue(言葉[番][..^7],out var 列)){列.Add(int.Parse(言葉[番+1]["まとに\n".Length..^"の ダメージ！".Length]));}
            }
        }
        Assert.All(傷,一人=>Assert.Equal(40,一人.Value.Count));
        var 拳士=進み.一行[1];
        Assert.All(傷.Where(一人=>一人.Key!=拳士.名前).SelectMany(一人=>一人.Value),量=>Assert.InRange(量,1,2));
        var 会心=傷[拳士.名前].Where(量=>量>2).ToArray();
        Assert.InRange(会心.Length,1,39);
        Assert.All(会心,量=>Assert.True(量%2==0&&量>=拳士.攻撃*2,$"{量}"));
    }
    [Fact]public void 主の全体攻撃は全員に当たり_全滅すると宿で目が覚める(){
        var 進み=始めた();
        進み.お金=101;
        戦いを始める(進み,まと("主",9999,攻撃:20,速さ:50,主:true));
        {
            //一人への攻撃と、全員への攻撃の両方が出る。傷の幅は決めた数のとおり
            var (一人,全員)=(0,0);
            for(var 回=0;回<40;回++){
                foreach(var 人 in 進み.一行){人.HP=人.最大HP;}
                進み.相手[0].HP=9999;
                進み.鳴らす.Clear();
                foreach(var _ in 進み.一行){選ぶ(進み,"たたかう","主");}
                var 言葉=聞く(進み);
                var 傷=進み.一行.Select(人=>人.最大HP-人.HP).Where(量=>量>0).ToArray();
                if(言葉[0]=="主は\nくらやみを はきだした！"){
                    全員++;
                    Assert.Equal(4,傷.Length);
                    Assert.All(傷,量=>Assert.InRange(量,14,21));
                    Assert.Contains(効果音.術,進み.鳴らす);
                }else{
                    一人++;
                    Assert.Equal("主の こうげき！",言葉[0]);
                    Assert.InRange(Assert.Single(傷),17,24);
                    Assert.DoesNotContain(効果音.術,進み.鳴らす);
                }
            }
            Assert.True(一人>0&&全員>0);
        }
        {
            //倒れると、その言葉が出る。全員が倒れると、お金が半分になって村へ戻る
            foreach(var 人 in 進み.一行){人.HP=1;}
            var 言葉=new List<string>();
            for(var 回=0;回<100&&進み.今==場面.戦い;回++){
                if(進み.表示中 is null){進み.押す(鍵.決定);}
                言葉.AddRange(聞く(進み));
            }
            Assert.All(進み.一行,人=>Assert.Single(言葉,$"{人.名前}は\nたおれた……。"));
            Assert.Equal((場所.村,50,場面.歩き),(進み.どこ,進み.お金,進み.今));
            Assert.All(進み.一行,人=>Assert.Equal((人.最大HP,人.最大MP),(人.HP,人.MP)));
        }
    }
    [Fact]public void 記録できたかどうかを知らせる(){
        var 進み=始めた();
        進み.保存した(false);
        Assert.Equal(["きろくに しっぱいした。"],聞く(進み));
        Assert.False(進み.続きがある);
        進み.保存した(true);
        Assert.Equal(["旅の きろくを\nかきとめた。"],聞く(進み));
        進み.保存した(false);
        Assert.True(進み.続きがある);
    }
}
