using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>
/// 毎月、だれが犯罪をし、捕まるかを決める。始めの月の件数が市の傾向に合うようにし、その後は、人の収入、年齢、性質、まわりが変われば件数も変わる。
/// 起訴された大人は前科がつき、仕事を失うことがある。その後の就職の不利は、仕事を決める処理が扱う。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(施設に入る人を決める))]
internal struct 犯罪をするか決める:ISystem {
    /// <summary>まわりの影響に数える、過去の月数。</summary>
    private const int 覚えている月数=12;
    private Entity 市の印;
    private 市 市;
    private 版? 版;
    private double 基準;
    /// <summary>毎月作り直すので、月をまたいで残る状態ではない。</summary>
    private HashSet<int>?した人;
    private Dictionary<Entity,(double 収入,int 人数,bool 犯罪)>?家;
    private Dictionary<int,(int 人数,int 犯罪)>?町;
    private (int 人数,int 犯罪)全体;

    public void Update(Entity 自分,in 市 市,in State State){
        this.市の印=自分;
        this.市=市;
        this.版=決まり.版(市.版);
        this.基準=0;
        this.全体=default;
        (this.した人??=[]).Clear();
        (this.家??=[]).Clear();
        (this.町??=[]).Clear();
        if(!this.有効()){ return; }
        var 月=(int)State.FixedTick;
        for(var 印=市.最後の犯罪;印!=default;){
            var 記録=State.World.犯罪を読む(印);
            if(記録.月<月-覚えている月数){ break; }
            this.した人.Add(記録.番号);
            印=記録.前;
        }
    }

    private readonly bool 有効()=>!this.版!.合わせる&&this.版.率.犯罪の傾向 is not null;

    public void Update(in 身元 身元,in 暮らし 暮らし,in 仕事 仕事,in State State){
        if(!this.有効()){ return; }
        var 町=State.World.家を読む(暮らし.家).町;
        var した=this.した人!.Contains(身元.番号);
        var 家=this.家!.GetValueOrDefault(暮らし.家);
        this.家![暮らし.家]=(家.収入+(仕事.月の収入+(double)仕事.月の年金)*12/10_000,家.人数+1,家.犯罪||した);
        var 数=this.町!.GetValueOrDefault(町);
        var 足す=0;
        if(した){ 足す=1; }
        this.町![町]=(数.人数+1,数.犯罪+足す);
        this.全体=(this.全体.人数+1,this.全体.犯罪+足す);
    }

    private readonly double しやすさ(in 身元 身元,in 暮らし 暮らし,in 遺伝 遺伝,int 月,in State State){
        var 家=this.家![暮らし.家];
        var 町=this.町![State.World.家を読む(暮らし.家).町];
        var 多さ=0.0;
        if(this.全体.犯罪>0){ 多さ=Math.Clamp((町.犯罪/(double)町.人数)/(this.全体.犯罪/(double)this.全体.人数)-1,-1,1); }
        // 本人がしたことは、家族の影響には数えない。
        var 家族=家.犯罪&&!this.した人!.Contains(身元.番号);
        const double 単位=遺伝の決まりの単位;
        return 犯罪の決まり.しやすさ(new(家.収入/家.人数,身元.年齢(月),遺伝.知能/単位,遺伝.衝動性/単位,遺伝.動機の強さ/単位,家族,多さ,0),this.版!.率.検挙率);
    }

    private const double 遺伝の決まりの単位=人工人間.遺伝.単位;

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,in 遺伝 遺伝,in State State){
        if(!this.有効()||this.市.犯罪の基準>0){ return; }
        this.基準+=this.しやすさ(身元,暮らし,遺伝,(int)State.FixedTick,State);
    }

    public void Update(in 身元 身元,in 暮らし 暮らし,in 遺伝 遺伝,ref 仕事 仕事,in State State){
        if(!this.有効()){ return; }
        if(this.市.犯罪の基準<=0){ this.市.犯罪の基準=this.基準; }
        var 月=(int)State.FixedTick;
        var 率=this.版!.率;
        var 傾向=率.犯罪の傾向!.Value;
        // 市の件数を、この世界の人数の比に縮め、始めの日より前の傾きで動かす。
        var 件数=傾向.件数*this.版.始めの人数/率.総人口/12*動態の率.出生の伸び(傾向.流れ,月);
        var 見込み=件数*this.しやすさ(身元,暮らし,遺伝,月,State)/this.市.犯罪の基準;
        var 乱数=決まり.くじ(this.市.種,用途.犯罪,身元.番号,月);
        if(乱数.整数(動態の率.目盛)>=(int)(Math.Min(1,見込み)*動態の率.目盛)){ return; }
        var 検挙=乱数.整数(動態の率.目盛)<(int)(率.検挙率*動態の率.目盛);
        var 起訴=検挙&&身元.年齢(月)>=犯罪の決まり.前科がつく年齢&&乱数.整数(1000)<犯罪の決まり.起訴の割合;
        var 解雇=起訴&&仕事.状態==(byte)仕事の状態.働く&&乱数.整数(1000)<犯罪の決まり.解雇の割合;
        this.市.最後の犯罪=State.World.CreateDeferred(new 犯罪の記録{ 番号=身元.番号,月=月,検挙=検挙,起訴=起訴,解雇=解雇,前=this.市.最後の犯罪 });
        var 記録=State.World.月の記録を読む(this.市.最後の記録);
        記録.犯罪++;
        if(検挙){ 記録.検挙++; }
        if(起訴){
            記録.起訴++;
            仕事.前科=true;
        }
        if(解雇){
            仕事.状態=(byte)仕事の状態.探す;
            仕事.最後の収入=仕事.月の収入;
            仕事.月の収入=0;
            仕事.始めた月=月;
            記録.解雇++;
            記録.辞めた++;
            記録.働く--;
            記録.探す++;
        }
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }
}
