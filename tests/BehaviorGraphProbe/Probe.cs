using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace BehaviorGraphProbe;
/// <summary>
/// C# で書いた Behavior Graph が、書いたとおりの行動を、書いたとおりのティックに選ぶことを確かめる。正しい答えは、決まりから手で求めて書いてある。
/// 引数が無ければ全部を行い、合わない数を終了コードにする。組の名前とファイルを渡すと、数だけをそのファイルに書く。
/// </summary>
internal static partial class Probe {
    private static readonly (string Group,string Name,Action<Session> Body)[]Cases=[
        ("flow","順番に行う",FlowSequence),
        ("flow","上から試す",FlowSelector),
        ("flow","同時に行う",FlowParallel),
        ("wrap","待つ",WrapWait),
        ("wrap","繰り返す",WrapRepeat),
        ("wrap","結果を逆にする",WrapInvert),
        ("wrap","間を空ける",WrapCooldown),
        ("wrap","時間切れ",WrapTimeout),
        ("react","優先の高い枝へ移る",ReactLower),
        ("react","失敗した枝を、毎ティック試し直さない",ReactOnce),
        ("react","条件が崩れたら、やめる",ReactSelf),
        ("react","やめない設定",ReactNone),
        ("react","やめる時は、中も全部やめる",ReactDeep),
        ("react","同じ行動へ移っても、始めからになる",ReactSame),
        ("values","条件の式",ValuesConditions),
        ("values","値を書き、行動へ渡す",ValuesSet),
        ("values","行動の部品の値を残す",ValuesKept),
        ("values","消えた相手",ValuesGone),
        ("values","同じグラフの別の物",ValuesApart),
        ("game","別のグラフを呼ぶ",GameInner),
        ("game","ノードの名前と番号",GameNames),
        ("game","止める",GamePaused),
        ("game","動いている途中で付ける",GameAttached),
        ("game","メモリを確保しない",GameMemory),
        ("game","見回り、見つけたら追い、見失ったら戻る",GamePatrol),
        ("game","シーンに置く",GameScene),
        ("game","大勢でも、1 人の時と同じに動く",GameCrowd),
    ];
    private static int Main(string[]Arguments){
        var Passed=0;
        var Failed=0;
        foreach(var (Group,Name,Body) in Cases){
            if(Arguments.Length>0&&Arguments[0]!=Group){ continue; }
            using var Session=new Session();
            try{
                Body(Session);
                Passed++;
                Console.WriteLine($"ok   {Group}：{Name}");
            }catch(Exception Failure){
                Failed++;
                Console.WriteLine($"FAIL {Group}：{Name}：{Failure.Message}");
            }
        }
        if(Arguments.Length<2){ return Failed; }
        File.WriteAllText(Arguments[1],"{\"measures\":{\"passed\":"+Passed+",\"failed\":"+Failed+"}}");
        return 0;
    }
    private delegate void Edit<T>(ref T Value);
    /// <summary>グラフで動く 1 つの物。</summary>
    private sealed class Actor(Session Session,Entity Entity,Func<Session,Entity,BehaviorResult>ReadResult) {
        internal readonly Entity Entity=Entity;
        private 記録 Before;
        internal BehaviorResult Result=>ReadResult(Session,this.Entity);
        internal 値 Values{ get{ Assert(Session.World.TryGetComponent(this.Entity,out 値 Value),"物がない");return Value; } }
        internal void Set(Edit<値>Body){
            var Value=this.Values;
            Body(ref Value);
            Session.World.TrySetComponent(this.Entity,in Value);
        }
        internal void Distance(int Value)=>this.Set((ref 値 V)=>V.距離=Value);
        /// <summary>行動の System の代わりに、終わったことを知らせる。</summary>
        internal void Finish(char Action,bool Success=true){
            var Result=Success?BehaviorResult.Success:BehaviorResult.Failure;
            if(Action=='甲'){ Session.World.TryGetComponent(this.Entity,out 甲 Value);Value.Result=Result;Session.World.TrySetComponent(this.Entity,in Value); }
            if(Action=='乙'){ Session.World.TryGetComponent(this.Entity,out 乙 Value);Value.Result=Result;Session.World.TrySetComponent(this.Entity,in Value); }
            if(Action=='丙'){ Session.World.TryGetComponent(this.Entity,out 丙 Value);Value.Result=Result;Session.World.TrySetComponent(this.Entity,in Value); }
        }
        /// <summary>このティックの行動。始めたら +、やめさせられたら - が付く。始まりのノードが終わったら、○か×が付く。</summary>
        internal string Look(){
            Assert(Session.World.TryGetComponent(this.Entity,out 記録 Now),"物がない");
            List<string>Parts=[];
            Add('甲',EcsComponentType.甲,this.Before.甲,Now.甲);
            Add('乙',EcsComponentType.乙,this.Before.乙,Now.乙);
            Add('丙',EcsComponentType.丙,this.Before.丙,Now.丙);
            this.Before=Now;
            if(this.Result!=BehaviorResult.Running){ Parts.Add(this.Result==BehaviorResult.Success?"○":"×"); }
            return string.Join(" ",Parts);
            void Add(char Name,EcsComponentType Component,数え Old,数え New){
                var Doing=Session.World.IsComponentEnabled(this.Entity,Component);
                Assert(New.動き-Old.動き==(Doing?1:0),$"{Name} の System が、行っている時だけ 1 回動くはずが、{New.動き-Old.動き} 回動いた");
                Assert(New.始め-Old.始め is 0 or 1&&New.やめ-Old.やめ is 0 or 1,Name+" の知らせが 1 回でない");
                Assert(Doing||New.始め==Old.始め,Name+" を始めたのに、行っていない");
                if(New.やめ!=Old.やめ){ Parts.Add("-"+Name); }
                if(Doing){ Parts.Add((New.始め!=Old.始め?"+":"")+Name); }
            }
        }
        /// <summary>1 ティックずつ進め、書いたとおりかを調べる。</summary>
        internal void Expect(params string[]Lines){
            for(var Index=0;Index<Lines.Length;Index++){
                Session.Frame();
                var Line=this.Look();
                Assert(Line==Lines[Index],$"{Index+1} つ目のティックが「{Lines[Index]}」のはずが「{Line}」");
            }
        }
        internal void ExpectFor(int Ticks,string Line)=>this.Expect([.. Enumerable.Repeat(Line,Ticks)]);
    }
    private static void FlowSequence(Session Session){
        var Actor=Stand(Session,new 順番());
        Actor.Expect("+甲","甲");
        // 行っていない行動の知らせは、何も変えない。
        Actor.Finish('乙');
        Actor.Expect("甲");
        Actor.Finish('甲');
        Actor.Expect("+乙","乙");
        Actor.Finish('乙');
        // 終わった次のティックに、始めから行う。
        Actor.Expect("○","+甲");
        // 失敗したら、残りは行わない。
        Actor.Finish('甲',false);
        Actor.Expect("×","+甲");
    }
    private static void FlowSelector(Session Session){
        var Actor=Stand(Session,new 選択());
        Actor.Expect("+甲");
        Actor.Finish('甲',false);
        Actor.Expect("+乙");
        Actor.Finish('乙',false);
        Actor.Expect("×","+甲");
        Actor.Finish('甲');
        Actor.Expect("○","+甲");
    }
    private static void FlowParallel(Session Session){
        {
            var Actor=Stand(Session,new 同時());
            Actor.Expect("+甲 +乙 +丙");
            Actor.Finish('乙');
            Actor.Expect("甲 丙");
            Actor.Finish('甲');
            Actor.Finish('丙');
            Actor.Expect("○","+甲 +乙 +丙");
            Actor.Finish('丙',false);
            Actor.Expect("-甲 -乙 ×","+甲 +乙 +丙");
        }
        {
            var Actor=Stand(Session,new 早い者勝ち());
            Actor.Expect("+甲 +乙 +丙");
            Actor.Finish('甲',false);
            Actor.Expect("乙 丙");
            Actor.Finish('乙');
            Actor.Expect("-丙 ○","+甲 +乙 +丙");
            foreach(var Name in "甲乙丙"){ Actor.Finish(Name,false); }
            Actor.Expect("×");
        }
    }
    private static void WrapWait(Session Session){
        // 60 ティック毎秒なので、0.1 秒は 6 ティック。
        var Actor=Stand(Session,new 待つ());
        Actor.Expect("+甲");
        Actor.Finish('甲');
        Actor.ExpectFor(6,"");
        Actor.Expect("+乙");
        // 値に書いた秒は、待ち始めた時に決まる。0 秒なら待たない。
        Actor=Stand(Session,new 値だけ待つ(),new(){ 間=LogicalScalar.FromRatio(1,20) });
        Actor.Expect("");
        Actor.Set((ref 値 V)=>V.間=0);
        Actor.ExpectFor(2,"");
        Actor.Expect("+甲");
        Actor.Finish('甲');
        Actor.Expect("○","+甲");
    }
    private static void WrapRepeat(Session Session){
        var Actor=Stand(Session,new 三回());
        Actor.Expect("+甲");
        foreach(var Success in (bool[])[true,false]){
            Actor.Finish('甲',Success);
            // 1 回終わったティックは休み、次のティックに始める。
            Actor.Expect("","+甲");
        }
        Actor.Finish('甲');
        Actor.Expect("○","+甲");
        Actor=Stand(Session,new 成功するまで());
        Actor.Expect("+甲");
        for(var Time=0;Time<5;Time++){
            Actor.Finish('甲',false);
            Actor.Expect("","+甲");
        }
        Actor.Finish('甲');
        Actor.Expect("○","+甲");
        // 回数のうちに望む結果にならなければ、失敗。
        Actor=Stand(Session,new 二回のうちに失敗());
        Actor.Expect("+甲");
        Actor.Finish('甲');
        Actor.Expect("","+甲");
        Actor.Finish('甲');
        Actor.Expect("×","+甲");
        Actor.Finish('甲',false);
        Actor.Expect("○");
        // すぐ終わる子を繰り返しても、1 ティックに 1 回だけ進む。
        Actor=Stand(Session,new すぐ終わる子());
        Actor.Expect("","","","+甲","甲");
        Assert(Actor.Values.数==4,"回数が違う："+Actor.Values.数);
    }
    private static void WrapInvert(Session Session){
        var Actor=Stand(Session,new 逆());
        Actor.Expect("+甲","甲");
        Actor.Finish('甲');
        Actor.Expect("×","+甲");
        Actor.Finish('甲',false);
        Actor.Expect("○");
    }
    private static void WrapCooldown(Session Session){
        var Actor=Stand(Session,new 休む());
        Actor.Expect("+甲","甲");
        Actor.Finish('甲');
        // 甲が終わったティックから数えて 6 ティックは、乙へ回る。
        for(var Time=0;Time<3;Time++){
            Actor.Expect("○","+乙");
            Actor.Finish('乙');
        }
        Actor.Expect("○","+甲");
        // 失敗で終わっても、間を空ける。
        Actor.Finish('甲',false);
        Actor.Expect("+乙");
    }
    private static void WrapTimeout(Session Session){
        var Actor=Stand(Session,new 時間切れ());
        Actor.Expect("+甲");
        Actor.ExpectFor(5,"甲");
        Actor.Expect("-甲 ×","+甲","甲");
        Actor.Finish('甲');
        Actor.Expect("○","+甲");
        // 時間いっぱいで終わったら、間に合っている。
        Actor.ExpectFor(5,"甲");
        Actor.Finish('甲');
        Actor.Expect("○");
    }
    private static void ReactLower(Session Session){
        var Far=new 値{ 距離=10 };
        foreach(var Make in (Func<Actor>[])[()=>Stand(Session,new 守る(),Far),()=>Stand(Session,new 守る両方(),Far),()=>Stand(Session,new 守る下だけ(),Far)]){
            var Actor=Make();
            Actor.Expect("+乙");
            Actor.Finish('乙');
            Actor.Expect("+丙","丙");
            Actor.Distance(4);
            Actor.Expect("+甲 -丙","甲");
            Actor.Finish('甲');
            Actor.Expect("○");
            Actor.Distance(6);
            Actor.Expect("+乙");
        }
    }
    private static void ReactOnce(Session Session){
        var Actor=Stand(Session,new 守る(),new(){ 距離=4 });
        Actor.Expect("+甲");
        Actor.Finish('甲',false);
        // 条件は合ったままだが、失敗した枝へは戻らない。
        Actor.Expect("+乙","乙","乙");
        // 一度崩れて、また合ったら、もう一度試す。
        Actor.Distance(6);
        Actor.Expect("乙");
        Actor.Distance(4);
        Actor.Expect("+甲 -乙");
    }
    private static void ReactSelf(Session Session){
        var Near=new 値{ 距離=4 };
        foreach(var Make in (Func<Actor>[])[()=>Stand(Session,new 守る(),Near),()=>Stand(Session,new 守る自分だけ(),Near)]){
            var Actor=Make();
            Actor.Expect("+甲","甲");
            Actor.Distance(5);
            Actor.Expect("-甲 +乙","乙");
        }
        {
            // Self だけなら、優先の高い枝へ自分から移らない。
            var Actor=Stand(Session,new 守る自分だけ(),new(){ 距離=10 });
            Actor.Expect("+乙");
            Actor.Distance(4);
            Actor.Expect("乙","乙");
        }
        {
            // 終わった知らせとやめるのが同じティックなら、やめる方が先になる。
            var Actor=Stand(Session,new 守る(),Near);
            Actor.Expect("+甲");
            Actor.Finish('甲');
            Actor.Distance(5);
            Actor.Expect("-甲 +乙");
        }
    }
    private static void ReactNone(Session Session){
        foreach(var Make in (Func<値,Actor>[])[Values=>Stand(Session,new 守るやめない(),Values),Values=>Stand(Session,new 守る下だけ(),Values)]){
            var Actor=Make(new(){ 距離=4 });
            Actor.Expect("+甲");
            Actor.Distance(6);
            Actor.Expect("甲","甲");
        }
        var Kept=Stand(Session,new 守るやめない(),new(){ 距離=10 });
        Kept.Expect("+乙");
        Kept.Distance(4);
        Kept.Expect("乙","乙");
    }
    private static void ReactDeep(Session Session){
        var Actor=Stand(Session,new 深い所まで());
        Actor.Expect("+甲 +乙");
        Actor.Finish('乙');
        Actor.Expect("甲 +丙");
        Actor.Set((ref 値 V)=>V.怖い=true);
        Actor.Expect("-甲 -丙","","");
        Actor.Set((ref 値 V)=>V.怖い=false);
        // やめた枝は、途中からでなく始めから行う。
        Actor.Expect("+甲 +乙");
    }
    private static void ReactSame(Session Session){
        var Actor=Stand(Session,new 同じ行動へ移る());
        Actor.Expect("+甲","甲");
        Actor.Set((ref 値 V)=>V.怖い=true);
        Actor.Expect("-甲 +甲","甲");
        Actor.Set((ref 値 V)=>V.怖い=false);
        Actor.Expect("-甲 +甲","甲");
    }
    private static void ValuesConditions(Session Session){
        var Friend=Session.World.Create(new Transform());
        var Right=new 値{ 距離=2.5f,限り=3,旗=true,数=4,色=色.赤,箱=new(){ 深さ=9 },家=new(1,2.5f,-3),友=Friend };
        Stand(Session,new 条件の式(),Right).Expect("+甲");
        // 1 つでも違えば、進まない。
        foreach(var Break in (Edit<値>[])[(ref 値 V)=>V.距離=2,(ref 値 V)=>V.限り=1,(ref 値 V)=>V.旗=false,(ref 値 V)=>V.数=7,(ref 値 V)=>V.色=色.白,(ref 値 V)=>V.箱.深さ=8,(ref 値 V)=>V.家=new(1,2,-3),(ref 値 V)=>V.友=default]){
            var Wrong=Right;
            Break(ref Wrong);
            Stand(Session,new 条件の式(),Wrong).Expect("×","×");
        }
    }
    private static void ValuesSet(Session Session){
        var Friend=Session.World.Create(new Transform());
        var Entity=Session.World.Create(new 書いて行く(),new BehaviorGraphRuntime<書いて行く>(),new 値{ 友=Friend },new 行く{ 動いた=50,Result=BehaviorResult.Failure });
        Session.Frame();
        var Half=LogicalScalar.FromRatio(15,2);
        Assert(Session.World.TryGetComponent(Entity,out 値 Values)&&Values.数==7&&Values.距離==Half&&Values.旗&&Values.家==new Logical.Vector3(Half,2,3),"書いた値が違う");
        Assert(Session.World.TryGetComponent(Entity,out 行く Go)&&Go.速さ==Half&&Go.先==Values.家&&Go.誰==Friend&&Go.段==7&&Go.急ぐ&&Go.Result==BehaviorResult.Running&&Go.動いた==1,"渡した値が違う");
        // 渡すのは始める時だけ。行っている間に System が書いた値は残る。
        Session.Frames(4);
        Assert(Session.World.TryGetComponent(Entity,out Go)&&Go.動いた==5,"行っている間に、値を書き直した："+Go.動いた);
    }
    private static void ValuesKept(Session Session){
        var Entity=Session.World.Create(new そのまま行く(),new BehaviorGraphRuntime<そのまま行く>(),new 値(),new 行く{ 速さ=3,段=2,Result=BehaviorResult.Success });
        for(var Time=1;Time<=3;Time++){
            // 前の結果は、始める時に消える。
            Session.Frames(2);
            Assert(Session.World.TryGetComponent(Entity,out 行く Go)&&Go.速さ==3&&Go.段==2&&Go.動いた==2*Time&&Go.Result==BehaviorResult.Running,"値が残らないか、前の結果で終わった："+Go.動いた);
            Go.Result=BehaviorResult.Success;
            Session.World.TrySetComponent(Entity,in Go);
            Session.Frame();
            Assert(!Session.World.IsComponentEnabled(Entity,EcsComponentType.行く),"終わっても有効のまま");
        }
    }
    private static void ValuesGone(Session Session){
        var Friend=Session.World.Create(new Transform());
        var Actor=Stand(Session,new 話す(),new(){ 友=Friend });
        Actor.Expect("+甲","甲");
        Session.World.Destroy(Friend);
        Actor.Expect("-甲 +乙","乙");
        // 同じ番号を使い回した新しい物を、前の相手と間違えない。
        Session.World.Create(new Transform());
        Actor.Expect("乙");
    }
    private static void ValuesApart(Session Session){
        var Near=Stand(Session,new 守る(),new(){ 距離=4 });
        var Far=Stand(Session,new 守る(),new(){ 距離=10 });
        Session.Frame();
        Assert(Near.Look()=="+甲"&&Far.Look()=="+乙","ほかの物の値が混ざった");
        Far.Finish('乙');
        Session.Frame();
        Assert(Near.Look()=="甲"&&Far.Look()=="+丙","ほかの物の進み具合が混ざった");
    }
    private static void GameInner(Session Session){
        var Actor=Stand(Session,new 外のグラフ());
        Actor.Expect("+乙","乙");
        Actor.Finish('乙');
        Actor.Expect("+甲");
        Assert(Actor.Values.数==10,"中のグラフが書いた値が違う");
        Actor.Finish('甲');
        Actor.Expect("○","+乙");
        // 同じグラフを 2 か所から呼べる。
        Actor=Stand(Session,new 二度呼ぶ());
        Actor.Expect("+乙");
        Actor.Finish('乙');
        Actor.Expect("+乙");
        Assert(Actor.Values.数==10,"1 度目の中のグラフが書いた値が違う");
        Actor.Finish('乙');
        Actor.Expect("○");
        Assert(Actor.Values.数==20,"2 度目の中のグラフが書いた値が違う");
    }
    private static string[]NamesOf<TGraph>()where TGraph:struct,IBehaviorGraph=>TGraph.NodeNames.ToArray();
    private static void GameNames(Session Session){
        var Names=NamesOf<外のグラフ>();
        Assert(Names.Order(StringComparer.Ordinal).SequenceEqual(((string[])["Root","呼ぶ","呼ぶ/Root","呼ぶ/い","呼ぶ/足す","あ"]).Order(StringComparer.Ordinal)),"名前が違う："+string.Join(" ",Names));
        var Actor=Stand(Session,new 外のグラフ());
        Session.Frame();
        Check("Root","呼ぶ","呼ぶ/Root","呼ぶ/い");
        Actor.Finish('乙');
        Session.Frame();
        Check("Root","あ");
        void Check(params string[]Running){
            Assert(Session.World.TryGetComponent(Actor.Entity,out BehaviorGraphRuntime<外のグラフ> Runtime),"物がない");
            var Now=Names.Where((_,Index)=>Runtime.IsRunning(Index)).ToHashSet();
            Assert(Now.SetEquals(Running),"動いているノードが違う："+string.Join(" ",Now));
        }
    }
    private static void GamePaused(Session Session){
        var Actor=Stand(Session,new 値だけ待つ(),new(){ 間=LogicalScalar.FromRatio(1,10) });
        Actor.ExpectFor(4,"");
        Turn(false);
        Actor.ExpectFor(20,"");
        Turn(true);
        Actor.ExpectFor(2,"");
        Actor.Expect("+甲","甲");
        // 止めている間は行動も休み、途中から続ける。やめさせられた知らせも、始めた知らせも無い。
        Turn(false);
        Actor.ExpectFor(3,"");
        Turn(true);
        Actor.Expect("甲");
        Turn(false);
        Actor.Expect("");
        Actor.Finish('甲');
        Turn(true);
        Actor.Expect("○");
        void Turn(bool On)=>Session.World.SetComponentEnabled(Actor.Entity,EcsComponentType.値だけ待つ,On);
    }
    private static void GameAttached(Session Session){
        var Entity=Session.World.Create(new 値(),new 記録());
        Session.Frames(3);
        Session.World.MoveArchetype(Entity,new 順番(),new BehaviorGraphRuntime<順番>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録(),ref Session.Now);
        Session.Frames(2);
        Assert(Session.World.TryGetComponent(Entity,out 記録 Record)&&Record is { 甲:{ 始め:1,動き:>0 },乙:{ 始め:0,動き:0 },丙:{ 始め:0,動き:0 } },"始める前の行動が動いた");
        Assert(Session.World.IsComponentEnabled(Entity,EcsComponentType.甲)&&!Session.World.IsComponentEnabled(Entity,EcsComponentType.乙),"行っていない行動が有効");
    }
    private static void GameMemory(Session Session){
        var Actor=Stand(Session,new 休まない());
        Session.Frames(300);
        Assert(Actor.Values.数>50,"動いていない："+Actor.Values.数);
        using var Empty=new Session();
        Empty.Frames(300);
        var Usual=Cost(Empty);
        var Ours=Cost(Session);
        Assert(Ours<=Usual,$"300 ティックで {Ours} バイト。グラフが無い時は {Usual} バイト");
        static long Cost(Session Session){
            var Before=GC.GetAllocatedBytesForCurrentThread();
            Session.Frames(300);
            return GC.GetAllocatedBytesForCurrentThread()-Before;
        }
    }
    private static void GamePatrol(Session Session){
        var Thief=Session.World.Create(new Transform { Position=new(100,0,0) });
        var Guard=Session.World.Create(new 見張り(),new BehaviorGraphRuntime<見張り>(),new Transform(),new 視界 { 泥棒=Thief },new 歩く(),new 追う());
        LogicalScalar Where(){ Assert(Session.World.TryGetComponent(Guard,out Transform Place),"見張りがいない");return Place.Position.R; }
        bool Walks()=>Session.World.IsComponentEnabled(Guard,EcsComponentType.歩く);
        bool Chases()=>Session.World.IsComponentEnabled(Guard,EcsComponentType.追う);
        var East=false;
        var West=false;
        for(var Tick=0;Tick<600;Tick++){
            Session.Frame();
            East|=Where()==LogicalScalar.FromInt64(4);
            West|=East&&Where()==LogicalScalar.FromInt64(-4);
            Assert(!Chases(),"遠い相手を追った");
        }
        Assert(East&&West,"東と西を見回らない");
        // 近くに来たら追いつく。
        Session.World.TrySetComponent(Thief,new Transform { Position=new(Where()+LogicalScalar.FromInt64(3),0,0) });
        Session.Frames(2);
        Assert(Chases()&&!Walks(),"見つけても追わない");
        Session.Frames(70);
        Assert(Session.World.TryGetComponent(Thief,out Transform There)&&Where()==There.Position.R,"追いつかない");
        // 見失ったら、見回りに戻る。
        Session.World.TrySetComponent(Thief,new Transform { Position=new(100,0,0) });
        Session.Frames(3);
        Assert(Walks()&&!Chases(),"見失っても戻らない");
        Session.World.TrySetComponent(Thief,new Transform { Position=new(Where()+LogicalScalar.FromInt64(3),0,0) });
        Session.Frames(5);
        Assert(Chases(),"もう一度見つけても追わない");
        Session.World.Destroy(Thief);
        Session.Frames(3);
        Assert(Walks()&&!Chases(),"消えた相手を追い続けた");
    }
    private static void GameScene(Session Session){
        Scenes.Post.Instantiate(ref Session.World);
        List<Entity>Guards=[];
        for(var Index=0;Index<64;Index++){
            for(var Generation=0U;Generation<4;Generation++){
                var Entity=new Entity(Index,Generation);
                if(Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<見張り> _)){ Guards.Add(Entity); }
            }
        }
        Assert(Guards.Count==1,"進み具合の部品が、自動で付かない："+Guards.Count);
        Session.Frames(130);
        Assert(Session.World.TryGetComponent(Guards[0],out Transform Place)&&Place.Position.R==LogicalScalar.FromInt64(4),"東まで歩かない");
    }
    private static void GameCrowd(Session Session){
        static string[]Play(Session Session,int Count,int First){
            var Actors=Enumerable.Range(First,Count).Select(Seed=>Stand(Session,new 大勢(),new(){ 距離=10,間=LogicalScalar.FromRatio(1+Seed%9,60) })).ToArray();
            var Lines=new System.Text.StringBuilder[Count];
            for(var Index=0;Index<Count;Index++){ Lines[Index]=new(); }
            for(var Tick=0;Tick<120;Tick++){
                for(var Index=0;Index<Count;Index++){
                    var Seed=Index+First;
                    if(Tick%(11+Seed%7)==5){ Actors[Index].Distance((Tick+Seed)%10); }
                    if(Tick%(13+Seed%5)==7){ Actors[Index].Finish(Seed%2==0?'甲':'乙',Seed%3!=0); }
                }
                Session.Frame();
                for(var Index=0;Index<Count;Index++){ Lines[Index].Append(Actors[Index].Look()).Append('/'); }
            }
            return [.. Lines.Select(static Line=>Line.ToString())];
        }
        var All=Play(Session,2000,0);
        Assert(All.Count(static Line=>Line.Contains("+甲",StringComparison.Ordinal))>1000&&All.Count(static Line=>Line.Contains("-乙",StringComparison.Ordinal))>200,"動きが少ない");
        foreach(var Index in (int[])[0,7,1023,1024,1999]){
            using var Alone=new Session();
            Assert(Play(Alone,1,Index)[0]==All[Index],$"{Index} 人目の動きが、1 人の時と違う");
        }
    }
    private static void Assert(bool Condition,string Message){ if(!Condition){ throw new InvalidOperationException(Message); } }
    private sealed class Session:IDisposable {
        private readonly EngineHost Host=new();
        private State State;
        private GeneratedSystemSet Systems;
        private FixedTickScheduler Ticks;
        internal Session(){
            this.State=this.Host.CreateState();
            this.Ticks=this.Host.FixedTicks;
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal ref World World=>ref this.Host.World;
        internal ref State Now=>ref this.State;
        internal void Frames(int Count){
            for(var Index=0;Index<Count;Index++){ this.Frame(); }
        }
        /// <summary>1 ティックの長さのフレームを 1 つ進める。</summary>
        internal void Frame()=>GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Ticks,1000L,1000L*this.State.FixedTickRate,this.Host);
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
