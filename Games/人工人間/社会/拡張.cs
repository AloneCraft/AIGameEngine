using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>
/// 動的な番号の属性の、1 人分の値。1 つの値を 1 つの Entity にするので、属性を足しても部品の形は変わらず、古い保存もそのまま読める［Extension の段 2］。
/// </summary>
public struct 属性の値 {
    public Entity 人;
    public int 番号;
    public int 値;
    /// <summary>前の状態から作れなかった値。0 で埋めずに、不明と記す［Extension の制約］。</summary>
    public bool 不明;
}

/// <summary>
/// モデルの登録票。属性の作り方は、年齢の段ごとの割合（千分の）としてデータで書く。再ビルドは要らない。
/// 発動の月より前は何もしないので、その月より前の結果は、足す前と完全に同じになる。引退の月に値を全部消して、元へ戻す。
/// </summary>
/// <param name="年齢の下限">年齢の段の下限。昇順。最初の段より若い人は 0（持てない）とする。</param>
/// <param name="割合">段ごとに、値が 1 になる割合（千分の）。</param>
/// <param name="施設は不明">真なら、施設に住む人の値は作れないので不明とする。</param>
internal sealed record 属性の登録票(int 番号,string 名前,string 根拠,int 発動の月,int 引退の月,int[]年齢の下限,int[]割合,bool 施設は不明);

/// <summary>発動の月に値を作り、引退の月に値を消す。亡くなった人や市を出た人の値も消す。登録票のない版では、毎月すぐに終わる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 属性を動かす:ISystem {
    private ulong 種;
    private IReadOnlyList<属性の登録票>? 作る;
    private IReadOnlyList<属性の登録票>? 全部;
    private (int 値,int 不明) 数;

    public void Update(Entity 市の印,in 市 市,in State State){
        this.種=市.種;
        var 月=(int)State.FixedTick;
        this.全部=決まり.版(市.版).属性;
        this.作る=[..this.全部.Where(票=>票.発動の月==月)];
        this.数=default;
    }

    public void Update(Entity 人,in 身元 身元,in 暮らし 暮らし,ref State State){
        if(this.作る!.Count==0){ return; }
        var 月=(int)State.FixedTick;
        var 年齢=身元.年齢(月);
        var 施設=State.World.家を読む(暮らし.家).施設;
        foreach(var 票 in this.作る){
            属性の値 値=new(){ 人=人,番号=票.番号 };
            if(票.施設は不明&&施設){
                値.不明=true;
            }else{
                var 段=Array.FindLastIndex(票.年齢の下限,下限=>下限<=年齢);
                if(段>=0&&決まり.くじ(this.種,用途.属性+(ulong)票.番号,身元.番号,月).整数(1000)<票.割合[段]){ 値.値=1; }
            }
            State.World.CreateDeferred(値);
        }
    }

    public void Update(Entity 印,in 属性の値 値,ref State State){
        var 月=(int)State.FixedTick;
        var 番号=値.番号;
        var 票=this.全部!.FirstOrDefault(票=>票.番号==番号);
        var 引退=票 is null||月>=票.引退の月;
        if(引退||!State.World.TryGetComponent(値.人,out 身元 _)){
            State.World.DestroyDeferred(印,ref State);
            return;
        }
        this.数.値++;
        if(値.不明){ this.数.不明++; }
    }

    public void Update(in 市 市,ref State State){
        if(this.数.値==0){ return; }
        var 記録=State.World.月の記録を読む(市.最後の記録);
        記録.属性の値=this.数.値;
        記録.属性の不明=this.数.不明;
        State.World.書く(市.最後の記録,記録);
    }
}
