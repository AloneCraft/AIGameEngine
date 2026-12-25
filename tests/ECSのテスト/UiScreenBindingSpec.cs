using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
public struct 店の財布 {
    public Entity 自分;
    public LogicalScalar 額,支払った額;
    public bool 買える,看板;
    public int 回数;
}
public struct 店の道具(){
    public string 名前="";
    public int 並び,使った数;
}
public struct 店の会話(){
    public string 文="";
    public bool 話す;
}
/// <summary>届いた知らせの数と、画面が残した診断。</summary>
public struct 店の記録(){
    public string 診断="";
    public int 届いた;
}
internal readonly record struct 店で支払う(Entity 財布,LogicalScalar 額):IEvent;
internal readonly record struct 店の道具を使う(Entity 道具,int 数):IEvent;
internal readonly record struct 店の看板を変える(Entity 財布,bool 値):IEvent;
/// <summary>時期を書かない、普通の受け手。</summary>
internal struct 店の受け手:ISystem {
    public void Update(in 店で支払う 知らせ,ref State State){
        if(!State.World.TryGetComponent(知らせ.財布,out 店の財布 財布)){ return; }
        財布.支払った額=知らせ.額;
        財布.回数++;
        State.World.TrySetComponent(知らせ.財布,財布);
    }
    public void Update(in 店の道具を使う 知らせ,ref State State){
        if(!State.World.TryGetComponent(知らせ.道具,out 店の道具 道具)){ return; }
        道具.使った数+=知らせ.数;
        State.World.TrySetComponent(知らせ.道具,道具);
    }
    public void Update(in 店の看板を変える 知らせ,ref State State){
        if(!State.World.TryGetComponent(知らせ.財布,out 店の財布 財布)){ return; }
        財布.看板=知らせ.値;
        財布.回数++;
        State.World.TrySetComponent(知らせ.財布,財布);
    }
}
[SystemPhase(SystemPhase.FrameInput)]
internal struct 店の記録係:ISystem {
    private int 数;
    public void Update(in 店の看板を変える 知らせ)=>this.数++;
    public void Update(ref 店の記録 記録,UiScreens Screens){
        記録.届いた+=this.数;
        this.数=0;
        記録.診断=string.Join("\n",Screens.Diagnostics);
    }
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenSpawn))]
[RunsBefore(typeof(UiScreenBegin))]
internal struct 店の形:ISystem {
    public void Spawn(ref UiScreen Screen,ref 店の財布 財布){}
    public void Spawn(ref UiScreen Screen,ref 店の財布 財布,ref 店の会話 会話){}
}
/// <summary>画面の値を C# のコンポーネントから読み、押した知らせを C# のイベントとして 1 回だけ届ける。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenBindingSpec {
    private const string Shop="Assets/UI/店.cgeui",ShopLook="Assets/UI/店.cgeuitheme",Talk="Assets/UI/会話.cgeui",Choice="Assets/UI/二択.cgeui";
    private static readonly string EventHash=new('0',64);
    private static readonly UiInput Down=new(){ MoveY=1f },Submit=new(){ Submit=true },Cancel=new(){ Cancel=true };
    /// <summary>フレームの速さを選べる、1 つの World。</summary>
    private sealed class Rig:IDisposable {
        internal State State=new(new World()){ Enabled=true };
        private GeneratedSystemSet Systems;
        private FixedTickScheduler Scheduler=new(60,8);
        private readonly long FrameRate;
        internal Entity Input,Screen,Purse;
        internal Rig(long FrameRate=60,bool IsEmpty=false,bool HasPurse=true,string Path=Shop){
            this.FrameRate=FrameRate;
            this.State.SetSimulationTiming(0,60,SystemPhase.FixedSimulation);
            if(IsEmpty){ return; }
            this.Input=this.State.World.Create(new UiInput(),new UiSignalLog());
            this.Screen=this.State.World.Create(new UiScreen{ Screen=Path,Look=ShopLook,Open=true });
            if(HasPurse){ this.Purse=this.Add(new 店の財布{ 買える=true,額=LogicalScalar.FromRatio(1,3) }); }
        }
        internal Entity Add(店の財布 Value){
            var Result=this.State.World.Create(Value);
            this.State.World.TrySetComponent(Result,Value with { 自分=Result });
            return Result;
        }
        internal Entity Tool(string Name,int Order)=>this.State.World.Create(new 店の道具{ 名前=Name,並び=Order });
        internal void Frame(UiInput?Now=null){
            this.State.World.TrySetComponent(this.Input,Now??new());
            GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Scheduler,1,this.FrameRate);
        }
        internal void Press(params UiInput[]Steps){
            foreach(var Step in Steps){
                this.Frame(Step);
                this.Frame();
            }
        }
        internal UiScreen At=>this.Read<UiScreen>(this.Screen,this.State.World.TryGetComponent(this.Screen,out UiScreen Found),Found);
        internal 店の財布 PurseOf(Entity Entity)=>this.Read<店の財布>(Entity,this.State.World.TryGetComponent(Entity,out 店の財布 Found),Found);
        internal int UsedOf(Entity Entity)=>this.Read<店の道具>(Entity,this.State.World.TryGetComponent(Entity,out 店の道具 Found),Found).使った数;
        private T Read<T>(Entity Entity,bool IsFound,T Value){
            Assert.True(IsFound,Entity.ToString());
            return Value;
        }
        internal byte[]Save()=>this.State.World.CaptureSnapshot(this.State.FixedTick,EventHash);
        internal Rig Load(byte[]Saved){
            var Result=new Rig(this.FrameRate,true){ Input=this.Input,Screen=this.Screen,Purse=this.Purse };
            var Restored=Result.State.World.RestoreSnapshot(Saved);
            Assert.True(Restored.Succeeded,Restored.Error.Message);
            return Result;
        }
        public void Dispose()=>GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);
    }

    /// <summary>止めた画面では固定ティックが進まず、毎秒 144 フレームでは進まないフレームがある。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData(144L),InlineData(60L),InlineData(20L)]
    public void 止めた画面でも押した回数だけ知らせが届く(long FrameRate){
        using var Game=new Rig(FrameRate);
        Game.Frame();
        var Tick=Game.State.FixedTick;
        for(var Count=1;Count<=7;Count++){
            Game.Press(Submit);
            Assert.Equal(Count,Game.PurseOf(Game.Purse).回数);
            //押し続けても、1 回のまま
            Game.Frame(Submit);
            Game.Frame(Submit);
            Game.Frame();
            Assert.Equal(++Count,Game.PurseOf(Game.Purse).回数);
        }
        Assert.Equal(Tick,Game.State.FixedTick);
    }

    /// <summary>止めない画面では、固定ティックが 1 回も進まないフレームも、3 回進むフレームもある。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData(144L,0UL),InlineData(60L,1UL),InlineData(20L,3UL)]
    public void 止めない画面でも押した回数だけ知らせが届く(long FrameRate,ulong Ticks){
        using var Game=new Rig(FrameRate,Path:Talk);
        Game.State.World.Create(new 店の会話{ 文="こんにちは",話す=true });
        Game.Frame();
        var Advanced=new HashSet<ulong>();
        for(var Count=1;Count<=12;Count++){
            var Before=Game.State.FixedTick;
            Game.Frame(Submit);
            Advanced.Add(Game.State.FixedTick-Before);
            Assert.Equal(Count,Game.PurseOf(Game.Purse).回数);
            Game.Frame(Submit);
            Game.Frame();
            Assert.Equal(Count,Game.PurseOf(Game.Purse).回数);
        }
        Assert.Contains(Ticks,Advanced);
    }

    /// <summary>渡す物が決まらない時は、空の知らせを送らず、画面ファイルの場所と理由を残す。</summary>
    [Fact,Trait("Category","Unit")]
    public void 渡す値を読めなければ送らずに理由を残す(){
        using var Game=new Rig(HasPurse:false,Path:Talk);
        var Record=Game.State.World.Create(new 店の記録());
        店の記録 Now(){
            Assert.True(Game.State.World.TryGetComponent(Record,out 店の記録 Found));
            return Found;
        }
        Game.State.World.Create(new 店の会話{ 文="こんにちは",話す=true });
        Game.Frame();
        Assert.Equal((0,""),(Now().届いた,Now().診断));
        Game.Press(Submit);
        Assert.Equal(0,Now().届いた);
        Assert.Contains("会話.cgeui",Now().診断);
        Assert.Contains("\"財布\" に渡す値を読めない",Now().診断);
        Game.Purse=Game.Add(new 店の財布());
        Game.Frame();
        Game.Press(Submit);
        Assert.Equal((1,1),(Now().届いた,Game.PurseOf(Game.Purse).回数));
        Game.Add(new 店の財布());
        Game.Frame();
        Game.Press(Submit);
        Assert.Equal((1,1),(Now().届いた,Game.PurseOf(Game.Purse).回数));
    }

    /// <summary>後ろの画面の選択を、手前の画面の値で動かしてはいけない。</summary>
    [Fact,Trait("Category","Unit")]
    public void 同じ画面を2枚開いてもそれぞれの値で動く(){
        using var Game=new Rig(HasPurse:false);
        Game.State.World.TrySetComponent(Game.Screen,Game.At with { Open=false });
        Entity Show(int Layer,bool CanSayYes){
            var Result=Game.State.World.Create(new UiScreen{ Screen=Choice,Look=ShopLook,Open=true,Layer=Layer },new 店の財布(),new 店の会話{ 話す=CanSayYes });
            Game.State.World.TrySetComponent(Result,new 店の財布{ 自分=Result });
            return Result;
        }
        var Back=Show(1,true);
        var Front=Show(2,false);
        UiScreen Of(Entity Entity){
            Assert.True(Game.State.World.TryGetComponent(Entity,out UiScreen Found));
            return Found;
        }
        for(var Index=0;Index<3;Index++){ Game.Frame(); }
        Assert.Equal(("はい","いいえ"),(Of(Back).Selected,Of(Front).Selected));
        Game.Press(Submit);
        Assert.Equal(((0,false),(1,false)),((Game.PurseOf(Back).回数,Game.PurseOf(Back).看板),(Game.PurseOf(Front).回数,Game.PurseOf(Front).看板)));
        Game.State.World.TrySetComponent(Front,Of(Front) with { Open=false });
        Game.Frame();
        Game.Press(Submit);
        Assert.Equal(((1,true),1),((Game.PurseOf(Back).回数,Game.PurseOf(Back).看板),Game.PurseOf(Front).回数));
    }

    [Fact,Trait("Category","Unit")]
    public void 論理数は桁を落とさずに届く(){
        using var Game=new Rig();
        var Smallest=LogicalScalar.One;
        for(var Index=0;Index<64;Index++){ Smallest/=LogicalScalar.FromInt64(2); }
        LogicalScalar[]Values=[LogicalScalar.Zero,Smallest,-Smallest,LogicalScalar.FromRatio(1,3),LogicalScalar.FromRatio(-1,3),LogicalScalar.FromInt64(1L<<40)+Smallest,LogicalScalar.FromInt64(-(1L<<40))-Smallest,LogicalScalar.FromInt64(long.MaxValue),LogicalScalar.FromInt64(long.MinValue)];
        foreach(var Value in Values){
            Game.State.World.TrySetComponent(Game.Purse,Game.PurseOf(Game.Purse) with { 額=Value });
            Game.Frame();
            Game.Press(Submit);
            Assert.Equal(Value,Game.PurseOf(Game.Purse).支払った額);
        }
        Assert.Equal(Values.Length,Game.PurseOf(Game.Purse).回数);
    }

    [Fact,Trait("Category","Unit")]
    public void 値は画面を持つ物とただ1つの物の順に探す(){
        {
            //1 つも無ければ、使えない
            using var Game=new Rig(HasPurse:false);
            Game.Frame();
            Game.Press(Submit);
            //後からできれば、次のフレームから使える
            Game.Purse=Game.Add(new 店の財布{ 買える=true });
            Game.Frame();
            Game.Press(Submit);
            Assert.Equal(1,Game.PurseOf(Game.Purse).回数);
            //2 つになれば、どちらか決まらないので使えない
            var Other=Game.Add(new 店の財布{ 買える=true });
            Game.Frame();
            Game.Press(Submit);
            Assert.Equal((1,0),(Game.PurseOf(Game.Purse).回数,Game.PurseOf(Other).回数));
        }
        {
            //画面を持つ物に付いていれば、ほかに幾つあってもそれを使う
            using var Game=new Rig();
            Game.State.World.TrySetComponent(Game.Screen,Game.At with { Open=false });
            Game.Screen=Game.State.World.Create(new UiScreen{ Screen=Shop,Look=ShopLook,Open=true },new 店の財布{ 買える=true });
            Game.State.World.TrySetComponent(Game.Screen,Game.PurseOf(Game.Screen) with { 自分=Game.Screen });
            Game.Add(new 店の財布{ 買える=true });
            Game.Frame();
            Game.Press(Submit,Submit);
            Assert.Equal((2,0),(Game.PurseOf(Game.Screen).回数,Game.PurseOf(Game.Purse).回数));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 切り替えは今の値の反対を1回だけ知らせる(){
        using var Game=new Rig();
        Game.Frame();
        Game.Press(new UiInput{ MoveY=-1f });
        Assert.Equal("看板",Game.At.Selected);
        foreach(var Expected in new[]{true,false,true}){
            Game.Press(Submit);
            Assert.Equal(Expected,Game.PurseOf(Game.Purse).看板);
        }
        Assert.Equal(3,Game.PurseOf(Game.Purse).回数);
    }

    [Fact,Trait("Category","Unit")]
    public void 並べ替えても同じ道具を選び消えたら同じ位置の次を選ぶ(){
        using var Game=new Rig();
        var Tools=new[]{Game.Tool("甲",1),Game.Tool("乙",2),Game.Tool("丙",3)};
        Game.Frame();
        Game.Press(Down,Submit,Down);
        Assert.Equal(("荷物","道具の行",Tools[1],1),(Game.At.Path,Game.At.Selected,Game.At.Row,Game.At.SelectedIndex));
        Game.State.World.TrySetComponent(Tools[1],new 店の道具{ 名前="乙",並び=9 });
        Game.Frame();
        Assert.Equal((Tools[1],2),(Game.At.Row,Game.At.SelectedIndex));
        Game.Press(Submit);
        Assert.Equal([0,2,0],Tools.Select(Game.UsedOf));
        Game.State.World.TrySetComponent(Tools[1],new 店の道具{ 名前="乙",並び=2 });
        Game.Frame();
        Game.State.World.Destroy(Tools[1]);
        Game.Frame();
        Game.Frame();
        Assert.Equal((Tools[2],1),(Game.At.Row,Game.At.SelectedIndex));
        Game.State.World.Destroy(Tools[2]);
        Game.Frame();
        Game.Frame();
        Assert.Equal((Tools[0],0),(Game.At.Row,Game.At.SelectedIndex));
        Game.State.World.Destroy(Tools[0]);
        Game.Frame();
        Game.Frame();
        Assert.Equal(("荷物","",(Entity?)null),(Game.At.Path,Game.At.Selected,Game.At.Row));
        //無い物を決定しても、何も届かない
        Game.Press(Submit);
        Assert.Equal(0,Game.PurseOf(Game.Purse).回数);
    }

    /// <summary>正しい答えは、保存せずに続けた時の結果。</summary>
    [Fact,Trait("Category","Unit")]
    public void 行を選んで保存すると別の起動でも同じ道具を使う(){
        using var Source=new Rig();
        var Tools=Enumerable.Range(0,5).Select(Index=>Source.Tool("道具"+Index,10-Index)).ToArray();
        Source.Frame();
        Source.Press(Down,Submit,Down,Down,Down);
        Assert.Equal((Tools[1],3),(Source.At.Row,Source.At.SelectedIndex));
        using var Target=Source.Load(Source.Save());
        Assert.Equal(Source.At,Target.At);
        foreach(var Game in new[]{Source,Target}){
            Game.Frame();
            Game.Press(Submit);
            Assert.Equal([0,2,0,0,0],Tools.Select(Game.UsedOf));
        }
        Assert.Equal(Source.Save(),Target.Save());
        {
            //選んでいた道具を消した所で保存しても、同じ位置の次が選ばれる
            foreach(var Game in new[]{Source,Target}){ Game.State.World.Destroy(Tools[1]); }
            using var Later=Source.Load(Source.Save());
            foreach(var Game in new[]{Source,Target,Later}){
                Game.Frame();
                Game.Frame();
                Assert.Equal((Tools[0],3),(Game.At.Row,Game.At.SelectedIndex));
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 一字ずつ出す途中で保存すると続きから出る(){
        using var Source=new Rig();
        Source.State.World.Create(new 店の会話{ 文="いらっしゃいませ",話す=true });
        for(var Index=0;Index<10;Index++){ Source.Frame(); }
        var Seconds=Source.At.RevealSeconds;
        Assert.InRange(Seconds,0.1f,0.2f);
        using var Target=Source.Load(Source.Save());
        foreach(var Game in new[]{Source,Target}){
            Game.Frame();
            Assert.InRange(Game.At.RevealSeconds,Seconds+0.01f,Seconds+0.02f);
            //出そろう前の決定は、残りを出すだけ
            Game.Press(Submit);
            Assert.Equal(0,Game.PurseOf(Game.Purse).回数);
            Game.Press(Submit);
            Assert.Equal(1,Game.PurseOf(Game.Purse).回数);
        }
        Assert.Equal(Source.At,Target.At);
    }

    /// <summary>会話の画面を開いたままにしておき、話す時だけ字が出るゲーム。</summary>
    [Fact,Trait("Category","Unit")]
    public void 今は押せる物の無い画面は後ろの画面の操作を取らない(){
        using var Game=new Rig();
        var Words=Game.State.World.Create(new 店の会話{ 文="こんにちは" });
        var Front=Game.State.World.Create(new UiScreen{ Screen=Talk,Look=ShopLook,Open=true,Layer=200 });
        Game.Frame();
        Game.Press(Submit);
        Assert.Equal((1,false),(Game.PurseOf(Game.Purse).回数,Game.PurseOf(Game.Purse).看板));
        Game.State.World.TrySetComponent(Words,new 店の会話{ 文="こんにちは",話す=true });
        Game.Frame();
        //後ろの画面にも同じ文が出ているが、受けるのは手前だけ
        Game.Press(Submit);
        Assert.Equal((2,true),(Game.PurseOf(Game.Purse).回数,Game.PurseOf(Game.Purse).看板));
        Assert.True(Game.State.World.TryGetComponent(Front,out UiScreen Shown));
        Assert.Equal("話",Shown.Selected);
        Game.State.World.TrySetComponent(Words,new 店の会話{ 文="こんにちは" });
        Game.Frame();
        Game.Press(Down,Submit);
        Assert.Equal(("荷物",2),(Game.At.Path,Game.PurseOf(Game.Purse).回数));
    }

    /// <summary>動いている世界を前の保存へ戻す。画面の控えは、戻す前の先の状態の物が残っている。</summary>
    [Fact,Trait("Category","Unit")]
    public void 前に保存した所へ巻き戻すと同じ操作で同じ結果になる(){
        using var Game=new Rig();
        var Tools=new[]{Game.Tool("甲",1),Game.Tool("乙",2),Game.Tool("丙",3)};
        Game.State.World.Create(new 店の会話{ 文="いらっしゃいませ",話す=true });
        Game.Frame();
        Game.Press(Submit,Down,Submit,Down);
        var Saved=Game.Save();
        Assert.Equal(("荷物",Tools[1],1),(Game.At.Path,Game.At.Row,Game.At.SelectedIndex));
        // 巻き戻すと、消した物は番号が同じで世代だけが新しくなる。番号と結果で比べる。
        (string,string,int?,int,float,int,string)Now()=>(Game.At.Path,Game.At.Selected,Game.At.Row?.Index,Game.At.SelectedIndex,Game.At.RevealSeconds,Game.PurseOf(Game.Purse).回数,string.Join(",",new[]{Tools[0],Tools[2]}.Select(Game.UsedOf)));
        (string,string,int?,int,float,int,string)?First=null;
        for(var Count=0;Count<3;Count++){
            Game.Press(Submit);
            Assert.Equal([0,2,0],Tools.Select(Game.UsedOf));
            Game.State.World.Destroy(Tools[1]);
            Game.Press(Submit,Cancel,Submit);
            First??=Now();
            Assert.Equal(First,Now());
            var Restored=Game.State.World.RestoreSnapshot(Saved);
            Assert.True(Restored.Succeeded,Restored.Error.Message);
            Game.Frame();
            Assert.Equal(("荷物",Tools[1].Index,1),(Game.At.Path,Game.At.Row?.Index,Game.At.SelectedIndex));
            Tools[1]=Assert.NotNull(Game.At.Row);
            Assert.Equal([0,0,0],Tools.Select(Game.UsedOf));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 押していない時なら控えをいつ捨てても操作の結果が変わらない(){
        UiInput[]Steps=[Down,new(){ MoveY=-1f },Submit,Cancel];
        var Used=0;
        for(var Seed=0;Seed<20;Seed++){
            var Random=new Random(Seed);
            using var Kept=new Rig();
            var Tools=Enumerable.Range(0,4).Select(Index=>Kept.Tool("道具"+Index,Index%2)).ToList();
            Kept.State.World.Create(new 店の会話{ 文="いらっしゃいませ",話す=Seed%2==0 });
            Kept.Frame();
            var Fresh=Kept.Load(Kept.Save());
            Kept.Frame();
            Fresh.Frame();
            try{
                for(var Index=0;Index<30;Index++){
                    var Step=Steps[Random.Next(Steps.Length)];
                    if(Random.Next(10)==0&&Tools.Count>0){
                        var Gone=Tools[Random.Next(Tools.Count)];
                        Tools.Remove(Gone);
                        foreach(var Game in new[]{Kept,Fresh}){ Game.State.World.Destroy(Gone); }
                    }
                    Kept.Press(Step);
                    Fresh.Press(Step);
                    Assert.Equal((Seed,Index,Kept.At),(Seed,Index,Fresh.At));
                    Assert.Equal(Kept.PurseOf(Kept.Purse),Fresh.PurseOf(Fresh.Purse));
                    Assert.Equal(Tools.Select(Kept.UsedOf),Tools.Select(Fresh.UsedOf));
                    var Next=Fresh.Load(Fresh.Save());
                    Fresh.Dispose();
                    Fresh=Next;
                    Kept.Frame();
                    Fresh.Frame();
                }
                Used+=Tools.Sum(Kept.UsedOf);
            }finally{
                Fresh.Dispose();
            }
        }
        //何も起きない操作だけを比べていないか
        Assert.True(Used>10,Used.ToString());
    }

    /// <summary>保存を読んだ時に押したままだったキーは、離すまで数えない。読んだ途端に、選択が動かないように。</summary>
    [Fact,Trait("Category","Unit")]
    public void 押したまま控えを捨てると離すまで数えない(){
        using var Kept=new Rig();
        Kept.Frame();
        for(var Index=0;Index<12;Index++){ Kept.Frame(Down); }
        Assert.Equal("荷物",Kept.At.Selected);
        using var Fresh=Kept.Load(Kept.Save());
        for(var Index=0;Index<20;Index++){
            Kept.Frame(Down);
            Fresh.Frame(Down);
        }
        Assert.Equal(("看板","荷物"),(Kept.At.Selected,Fresh.At.Selected));
        Fresh.Frame();
        Fresh.Frame(Down);
        Assert.Equal("看板",Fresh.At.Selected);
    }
}
