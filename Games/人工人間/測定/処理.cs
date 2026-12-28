using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.測定;

/// <summary>人が自分の行だけを読み書きする。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 給料を受け取る:ISystem {
    public void Update(ref 財布 財布,in 仕事 仕事)=>財布.円+=仕事.年収*10000L/12;
}

/// <summary>くじを引いて、自分の行を変える。くじは、人の番号と月から決まる。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(給料を受け取る))]
internal struct 望みが動く:ISystem {
    public void Update(ref 望み 望み,in 素性 素性,in State State){
        乱数 乱数=new(1,(ulong)素性.番号,(ulong)State.FixedTick);
        望み.甲=動かす(望み.甲,ref 乱数);
        望み.乙=動かす(望み.乙,ref 乱数);
        望み.丙=動かす(望み.丙,ref 乱数);
        望み.丁=動かす(望み.丁,ref 乱数);
        望み.戊=動かす(望み.戊,ref 乱数);
        望み.己=動かす(望み.己,ref 乱数);
        望み.庚=動かす(望み.庚,ref 乱数);
        望み.辛=動かす(望み.辛,ref 乱数);
    }

    private static short 動かす(short 値,ref 乱数 乱数)=>(short)(値*9/10+乱数.整数(100));
}

/// <summary>離れた場所にある、自分の家と相手を読む。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(望みが動く))]
internal struct 家賃を払う:ISystem {
    public void Update(ref 財布 財布,in 続柄 続柄,in State State){
        if(State.World.TryGetComponent(続柄.家,out 家 家)){ 財布.円-=家.家賃; }
        if(続柄.相手!=default&&State.World.TryGetComponent(続柄.相手,out 仕事 相手の仕事)&&相手の仕事.年収>0){ 財布.円-=1000; }
    }
}

/// <summary>毎月、約 1,000 人に 1 人が亡くなる。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(家賃を払う))]
internal struct 亡くなる:ISystem {
    public void Update(Entity 人,in 素性 素性,in 続柄 続柄,in EventWriter<亡くなった> 知らせ,in State State){
        乱数 乱数=new(2,(ulong)素性.番号,(ulong)State.FixedTick);
        if(乱数.整数(1000)==0){ 知らせ.Send(new(人,続柄.家,素性.番号)); }
    }
}

[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(亡くなる))]
internal struct 入れ替わる:ISystem {
    public void Update(in 亡くなった 亡くなった,ref State State){
        State.World.DestroyDeferred(亡くなった.人,ref State);
        State.World.CreateDeferred(new 素性{ 番号=亡くなった.番号^0x40000000,生まれた月=(int)State.FixedTick },new 続柄{ 家=亡くなった.家 },new 仕事(),new 財布(),new 望み());
    }
}

/// <summary>使う部品の組を宣言する。</summary>
internal struct 住民の形:ISystem {
    public void Spawn(ref 素性 素性,ref 続柄 続柄,ref 仕事 仕事,ref 財布 財布,ref 望み 望み){}
    public void Spawn(ref 家 家){}
}
