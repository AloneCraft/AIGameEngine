using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>
/// 何を大事にするか。13 個の値を 1 人ずつ持つ。どれも -1,000 から 1,000 で、0 がふつう［Values のデータ構造］。
/// 価値観は行動を直接決めない。決め方の候補の見込みに、重みとして足すだけにする。
/// 今、行動に効かせているのは、伝統（子の世話をする人が働くか）と家族（結婚へ進むか、子を持つか）だけ。ほかは持つだけで、効かせる先ができた時に使う。
/// </summary>
public struct 価値観 {
    public short 個人;
    public short 家族;
    public short 地域;
    public short 社会全体;
    public short 自由;
    public short 伝統;
    public short 地位;
    public short 安定;
    public short 将来;
    public short 危険;
    public short 他者への信頼;
    public short 制度への信頼;
    public short 合わせやすさ;
}

/// <summary>外から渡す筋書き。制度の変化は、人が変えるのではなく、外から渡す形から始める［Society］。</summary>
/// <param name="保育の重さ">子の世話をする人が、働くのをやめる側へ寄る強さ（1,000 を 1）。保育が使いにくい筋書きでは大きくする。</param>
/// <param name="影響">偽なら、価値観は動かない（影響を全部切ると平均が動かない、を確かめる）。</param>
/// <param name="寿命">年ごとの、全国の男と女の平均寿命。渡した年だけ、死亡率をこれに合わせて上げ下げする（感染症の流行など）。渡さなければ、始めの日より前の流れが続く。</param>
/// <param name="アプリ">アプリの使われ方の動かし方。</param>
/// <param name="効き">アプリの広まり方の強さ。渡さなければ、合わせた値を使う。</param>
/// <param name="感染症">2020 年 4 月から 2022 年 3 月まで、アプリと相談所のほかの場で、会えなくなる割合（千分の）。</param>
internal sealed record 筋書き(int 保育の重さ=1000,bool 影響=true,IReadOnlyDictionary<int,double[]>? 寿命=null,アプリの動き アプリ=アプリの動き.広まる,アプリの効き? 効き=null,int 感染症=0) {
    internal static readonly 筋書き ふつう=new();

    internal アプリの効き アプリの効き=>this.効き??人工人間.社会.アプリの効き.合わせた値;

    /// <summary>その月に、人と直接会う場で会えなくなる割合（千分の）。月 0 は、始めの年の 10 月。</summary>
    internal int 会えない割合(int 始めの年,int 月){
        var 通し=始めの年*12+9+月;
        if(通し<2020*12+3||通し>=2022*12+3){ return 0; }
        return this.感染症;
    }

    /// <summary>実際に起きた全国の平均寿命を渡す筋書き。始めの日より後の値なので、予測の採点には使わず、外れの理由を調べる時だけ使う。</summary>
    internal static 筋書き 実際の寿命()=>new(寿命:File.ReadLines(Path.Combine(決まり.統計の根,"筋書き","全国の平均寿命.csv")).Skip(1).Select(static 行=>行.Split(',')).ToDictionary(static 行=>int.Parse(行[0],System.Globalization.CultureInfo.InvariantCulture),static 行=>(double[])[double.Parse(行[1],System.Globalization.CultureInfo.InvariantCulture),double.Parse(行[2],System.Globalization.CultureInfo.InvariantCulture)]));
}

internal static class 価値観の決まり {
    internal const int 最高=1000;
    /// <summary>家の中の行い、住む町、市全体の重み（千分の）［仮定］。</summary>
    internal const int 家の重み=500,町の重み=350,市の重み=150;
    /// <summary>自分の値との差がこれより大きく、自由を重く見る人は、近づかずに遠ざかる［Culture の推奨：離れる力］。</summary>
    internal const int 離れる差=1200,離れる自由=300;
    /// <summary>1 年の揺れの幅（動きやすさを掛ける前）［仮定］。全員が同じ値に集まらないようにする。</summary>
    internal const int 揺れ=200;

    /// <summary>1 年に、目標との差のうち動く割合（千分の）。若いほど動きやすく、大人も少し動く［Values の推奨］。0〜2 歳はまだ形がない。</summary>
    internal static int 動きやすさ(int 年齢){
        if(年齢<3){ return 0; }
        if(年齢<20){ return 300; }
        if(年齢<30){ return 100; }
        return 30;
    }

    /// <summary>始めの日の値。年上ほど、伝統と家族を少し重く見る分布から引く［仮定。世論調査の年齢の差の向きだけを使い、大きさは置いた値］。</summary>
    internal static 価値観 始めの値(int 年齢,ref 乱数 乱数){
        short 引く(ref 乱数 乱数,int 中心){
            var 和=0;
            for(var 回=0;回<4;回++){ 和+=乱数.整数(1001); }
            return (short)Math.Clamp(中心+(和-2000)*300/577,-最高,最高);
        }
        return new(){
            個人=引く(ref 乱数,0),家族=引く(ref 乱数,(年齢-45)*4),地域=引く(ref 乱数,0),社会全体=引く(ref 乱数,0),自由=引く(ref 乱数,0),
            伝統=引く(ref 乱数,(年齢-45)*8),地位=引く(ref 乱数,0),安定=引く(ref 乱数,0),将来=引く(ref 乱数,0),危険=引く(ref 乱数,0),
            他者への信頼=引く(ref 乱数,0),制度への信頼=引く(ref 乱数,0),合わせやすさ=引く(ref 乱数,0),
        };
    }

    /// <summary>生まれた子の値。気質（自由、合わせやすさ）だけを持ち、ほかはまだ形がない。親の値は写さない［Culture の制約］。</summary>
    internal static 価値観 生まれた子(ref 乱数 乱数){
        var 値=始めの値(45,ref 乱数);
        return new(){ 自由=値.自由,合わせやすさ=値.合わせやすさ };
    }

    /// <summary>
    /// 1 つの値を、目標へ動かす。差が大きく自由を重く見る人は遠ざかる。合わせやすい人ほど大きく近づく。最後に揺れを足す。
    /// </summary>
    internal static short 動かす(int 今,int 目標,int 年齢,in 価値観 人,ref 乱数 乱数){
        var 動き=動きやすさ(年齢);
        if(動き==0){ return (short)今; }
        var 差=目標-今;
        double 次;
        if(Math.Abs(差)>離れる差&&人.自由>離れる自由){
            次=今-動き/1000.0*0.3*差;
        }else{
            次=今+動き/1000.0*差*(0.5+人.合わせやすさ/2000.0);
        }
        次+=動き/1000.0*(乱数.整数(2*揺れ+1)-揺れ);
        return (short)Math.Clamp((int)Math.Round(次),-最高,最高);
    }
}

/// <summary>
/// 年に 1 回（4 月）、見える行いから規範を数え、1 人ずつの価値観を動かす［Values、Culture、Society］。
/// 見える行いは 2 つ。小さい子（6 歳未満）のいる夫婦が、片働きか共働きか（伝統）。30〜44 歳が、結婚しているか（家族）。
/// 規範は、家ごと、町ごと、市全体で数える。同じ月の中で、個人と社会が互いに読まないように、規範を数え終えてから人を動かす。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(出会いと交際))]
internal struct 価値観を動かす:ISystem {
    private readonly record struct 行い(int 伝統の和,int 伝統の数,int 家族の和,int 家族の数);

    private ulong 種;
    private bool 動く;
    private Dictionary<Entity,行い>? 家;
    private Dictionary<int,行い>? 町;
    private 行い 市全体;
    private Entity 市の印;
    private (double 伝統,double 伝統の二乗,double 家族,double 家族の二乗,int 数) 集計;

    public void Update(Entity 印,in 市 市,in State State){
        this.種=市.種;
        this.市の印=印;
        this.動く=(int)State.FixedTick%12==6;
        this.家??=[];
        this.町??=[];
        this.家.Clear();
        this.町.Clear();
        this.市全体=default;
        this.集計=default;
    }

    /// <summary>家ごとの行いを数え、町と市全体へ足す。</summary>
    public void Update(Entity 印,in 家 家,ref State State){
        if(!this.動く||家.人数==0||家.施設){ return; }
        var 月=(int)State.FixedTick;
        var (伝統,伝統の数,家族,家族の数)=(0,0,0,0);
        var 小さい子=false;
        for(var 次=家.先頭の人;次!=default;){
            var 暮らし=State.World.暮らしを読む(次);
            var 年齢=State.World.身元を読む(次).年齢(月);
            小さい子|=年齢<6;
            if(年齢 is >=30 and <45){
                if(暮らし.配偶==(byte)配偶.有配偶){
                    家族+=価値観の決まり.最高;
                }else{
                    家族-=価値観の決まり.最高;
                }
                家族の数++;
            }
            次=暮らし.次の人;
        }
        if(小さい子){
            for(var 次=家.先頭の人;次!=default;){
                var 暮らし=State.World.暮らしを読む(次);
                if(暮らし.相手!=default&&暮らし.役==(byte)役.妻){
                    var 働く=State.World.仕事を読む(次).状態==(byte)仕事の状態.働く;
                    var 相手が働く=State.World.仕事を読む(暮らし.相手).状態==(byte)仕事の状態.働く;
                    if(働く&&相手が働く){
                        伝統-=価値観の決まり.最高;
                        伝統の数++;
                    }else if(働く!=相手が働く){
                        伝統+=価値観の決まり.最高;
                        伝統の数++;
                    }
                }
                次=暮らし.次の人;
            }
        }
        行い 一つ=new(伝統,伝統の数,家族,家族の数);
        this.家![印]=一つ;
        this.町!.TryGetValue(家.町,out var 前);
        this.町[家.町]=new(前.伝統の和+伝統,前.伝統の数+伝統の数,前.家族の和+家族,前.家族の数+家族の数);
        this.市全体=new(this.市全体.伝統の和+伝統,this.市全体.伝統の数+伝統の数,this.市全体.家族の和+家族,this.市全体.家族の数+家族の数);
    }

    /// <summary>1 人ずつ、家と町と市の規範を混ぜた目標へ動かす。</summary>
    public void Update(in 身元 身元,in 暮らし 暮らし,ref 価値観 値,in State State){
        if(!this.動く){ return; }
        var 月=(int)State.FixedTick;
        var 年齢=身元.年齢(月);
        if(決まり.版(State.World.市を読む(this.市の印).版).筋書き.影響){
            var 家の行い=default(行い);
            this.家!.TryGetValue(暮らし.家,out 家の行い);
            var 家の値=State.World.家を読む(暮らし.家);
            var 町の行い=default(行い);
            this.町!.TryGetValue(家の値.町,out 町の行い);
            var 乱数=決まり.くじ(this.種,用途.価値観,身元.番号,月);
            var 伝統=目標(家の行い.伝統の和,家の行い.伝統の数,町の行い.伝統の和,町の行い.伝統の数,this.市全体.伝統の和,this.市全体.伝統の数);
            var 家族=目標(家の行い.家族の和,家の行い.家族の数,町の行い.家族の和,町の行い.家族の数,this.市全体.家族の和,this.市全体.家族の数);
            if(伝統 is int 伝統の目標){ 値.伝統=価値観の決まり.動かす(値.伝統,伝統の目標,年齢,値,ref 乱数); }
            if(家族 is int 家族の目標){ 値.家族=価値観の決まり.動かす(値.家族,家族の目標,年齢,値,ref 乱数); }
        }
        if(年齢>=15){
            this.集計.伝統+=値.伝統;
            this.集計.伝統の二乗+=(double)値.伝統*値.伝統;
            this.集計.家族+=値.家族;
            this.集計.家族の二乗+=(double)値.家族*値.家族;
            this.集計.数++;
        }
    }

    /// <summary>家、町、市の平均を重みで混ぜる。見える行いのない所は、重みから外す。どこにも行いがなければ動かさない。</summary>
    private static int? 目標(int 家の和,int 家の数,int 町の和,int 町の数,int 市の和,int 市の数){
        var (和,重み)=(0.0,0);
        if(家の数>0){
            和+=価値観の決まり.家の重み*(double)家の和/家の数;
            重み+=価値観の決まり.家の重み;
        }
        if(町の数>0){
            和+=価値観の決まり.町の重み*(double)町の和/町の数;
            重み+=価値観の決まり.町の重み;
        }
        if(市の数>0){
            和+=価値観の決まり.市の重み*(double)市の和/市の数;
            重み+=価値観の決まり.市の重み;
        }
        if(重み==0){ return null; }
        return (int)Math.Round(和/重み);
    }

    /// <summary>15 歳以上の平均と散らばり（標準偏差）を、今月の記録に書く。</summary>
    public void Update(in 市 市,ref State State){
        if(!this.動く||this.集計.数==0){ return; }
        var 記録=State.World.月の記録を読む(市.最後の記録);
        var 数=(double)this.集計.数;
        記録.伝統の平均=(int)Math.Round(this.集計.伝統/数);
        記録.伝統の散らばり=(int)Math.Round(Math.Sqrt(Math.Max(0,this.集計.伝統の二乗/数-Math.Pow(this.集計.伝統/数,2))));
        記録.家族の平均=(int)Math.Round(this.集計.家族/数);
        記録.家族の散らばり=(int)Math.Round(Math.Sqrt(Math.Max(0,this.集計.家族の二乗/数-Math.Pow(this.集計.家族/数,2))));
        State.World.書く(市.最後の記録,記録);
    }
}
