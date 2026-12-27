using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;

namespace 人工人間.社会;

/// <summary>始まってから変わらない物。統計から決まるので、どの世界でも同じである。</summary>
internal static class 決まり {
    internal static readonly string 統計の根=見つける();
    internal static readonly 人口の統計 統計=new(統計の根);
    internal static readonly 動態の率 率=new(統計の根,統計);
    internal static readonly 遺伝の決まり 遺伝=遺伝の決まり.無関係;

    /// <summary>1 人の 1 か月に 1 つのくじ。動く順番や、並べる本数に左右されない。</summary>
    internal static 乱数 くじ(ulong 種,ulong 用途,int 番号,int 月)=>new(種,用途,(ulong)番号<<32|(uint)月);

    private static string 見つける(){
        for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
            var 候補=Path.Combine(所.FullName,"統計");
            if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
        }
        throw new DirectoryNotFoundException("統計の置き場が見つからない");
    }
}

/// <summary>必ずあるはずの部品を読み書きする。なければ、つながりが壊れている。</summary>
internal static class 読み書き {
    internal static 身元 身元を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 身元 値),"身元");
        return 値;
    }

    internal static 暮らし 暮らしを読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 暮らし 値),"暮らし");
        return 値;
    }

    internal static 遺伝 遺伝を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 遺伝 値),"遺伝");
        return 値;
    }

    internal static 家 家を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 家 値),"家");
        return 値;
    }

    internal static 市 市を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 市 値),"市");
        return 値;
    }

    internal static 故人 故人を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 故人 値),"故人");
        return 値;
    }

    internal static 月の記録 月の記録を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 月の記録 値),"月の記録");
        return 値;
    }

    internal static void 書く(this ref World World,Entity 印,in 暮らし 値)=>確かめる(World.TrySetComponent(印,値),"暮らし");

    internal static void 書く(this ref World World,Entity 印,in 家 値)=>確かめる(World.TrySetComponent(印,値),"家");

    internal static void 書く(this ref World World,Entity 印,in 市 値)=>確かめる(World.TrySetComponent(印,値),"市");

    internal static void 書く(this ref World World,Entity 印,in 月の記録 値)=>確かめる(World.TrySetComponent(印,値),"月の記録");

    private static void 確かめる(bool あった,string 名){
        if(!あった){ throw new InvalidOperationException($"{名} がない"); }
    }
}

/// <summary>作った住民を入れた World と、生成されたループ。</summary>
internal sealed class 世界:IDisposable {
    private readonly WorldOwner 持ち主=new();
    private State 状態;
    private GeneratedSystemSet 処理;
    private readonly Entity[]家;
    private readonly Entity 市の印;
    internal ref World World=>ref this.状態.World;
    /// <summary>次に動かす月。</summary>
    internal int 月=>(int)this.状態.FixedTick;
    internal int 始めの人数{ get; }
    internal 市 市=>this.World.市を読む(this.市の印);

    internal 世界(人口 人口,ulong 種){
        this.始めの人数=人口.人.Length;
        this.状態=this.持ち主.CreateState();
        this.状態.Enabled=true;
        ref var World=ref this.状態.World;
        this.家=new Entity[人口.世帯.Length];
        for(var 番=0;番<this.家.Length;番++){
            var 元=人口.世帯[番];
            this.家[番]=World.Create(new 家{ 番号=番,人数=元.人数,町=元.町,施設=元.施設 });
        }
        var 遺伝=決まり.遺伝.始めの住民(人口,種);
        var 生まれた月=生まれ月を決める(人口,種);
        var 最後の出産=new int[人口.人.Length];
        Array.Fill(最後の出産,出産.なし);
        for(var 番=0;番<人口.人.Length;番++){
            var 母=人口.人[番].母;
            if(母>=0){ 最後の出産[母]=Math.Max(最後の出産[母],生まれた月[番]); }
        }
        var 人=new Entity[人口.人.Length];
        for(var 番=0;番<人.Length;番++){
            ref readonly var 元=ref 人口.人[番];
            人[番]=World.Create(new 身元{ 番号=番,父=元.父,母=元.母,生まれた月=生まれた月[番],性=元.性 },new 暮らし{ 家=this.家[元.世帯],役=(byte)元.役,配偶=(byte)元.配偶,世帯主=元.世帯主,別居=元.別居 },new 出産{ 最後の月=最後の出産[番] },遺伝[番]);
        }
        // 相手と、次の人は、全員を作った後でつなぐ。
        for(var 番=0;番<人.Length;番++){
            ref readonly var 元=ref 人口.人[番];
            var 暮らし=World.暮らしを読む(人[番]);
            if(元.相手>=0){ 暮らし.相手=人[元.相手]; }
            if(番+1<人.Length&&人口.人[番+1].世帯==元.世帯){ 暮らし.次の人=人[番+1]; }
            World.書く(人[番],暮らし);
        }
        for(var 番=0;番<this.家.Length;番++){ World.書く(this.家[番],World.家を読む(this.家[番]) with{ 先頭の人=人[人口.世帯[番].始め] }); }
        var 記録=World.Create(new 月の記録{ 人口=人.Length });
        this.市の印=World.Create(new 市{ 種=種,人口=人.Length,次の番号=人.Length,最後の記録=記録 });
    }

    /// <summary>
    /// 始めの日の年齢に合う月から引く。生まれ月ごとの数は、どの月も同じと置く。同じ母の子は、9 か月以上空ける。
    /// </summary>
    private static int[]生まれ月を決める(人口 人口,ulong 種){
        var 月=new int[人口.人.Length];
        for(var 番=0;番<月.Length;番++){
            乱数 乱数=new(種,用途.生まれ月,(ulong)番);
            ref readonly var 人=ref 人口.人[番];
            // 10 月 1 日に 0 歳なら、2019 年 10 月から 2020 年 9 月までに生まれた。
            月[番]=-人.年齢*12-1-乱数.整数(12);
            if(人.母<0){ continue; }
            for(var 回=0;回<20&&近い(番);回++){ 月[番]=-人.年齢*12-1-乱数.整数(12); }
        }
        return 月;
        bool 近い(int 番){
            for(var 前=番-1;前>=0&&人口.人[前].世帯==人口.人[番].世帯;前--){
                if(人口.人[前].母==人口.人[番].母&&月[前]!=月[番]&&Math.Abs(月[前]-月[番])<9){ return true; }
            }
            return false;
        }
    }

    internal void 進める(int 月数=1){
        for(var 回=0;回<月数;回++){ GeneratedGameLoop.RunBakeTick(ref this.状態,ref this.処理); }
    }

    /// <summary>生きている人を、家ごとに返す。</summary>
    internal IEnumerable<(家 家,List<(Entity 印,身元 身元,暮らし 暮らし,遺伝 遺伝)>人)>家族(){
        foreach(var 印 in this.家){
            if(!this.World.TryGetComponent(印,out 家 家)){ continue; }
            List<(Entity,身元,暮らし,遺伝)>人=[];
            for(var 次=家.先頭の人;次!=default;){
                var 暮らし=this.World.暮らしを読む(次);
                人.Add((次,this.World.身元を読む(次),暮らし,this.World.遺伝を読む(次)));
                if(人.Count>家.人数){ throw new InvalidOperationException($"家 {家.番号} の人のつながりが長すぎる"); }
                次=暮らし.次の人;
            }
            yield return (家,人);
        }
    }

    /// <summary>終わった月の記録を、古い順に返す。</summary>
    internal List<月の記録>記録(){
        List<月の記録>並び=[];
        // 先頭は、まだ始まっていない月の分。
        for(var 印=this.World.月の記録を読む(this.市.最後の記録).前;印!=default;){
            並び.Add(this.World.月の記録を読む(印));
            印=並び[^1].前;
        }
        並び.Reverse();
        return 並び;
    }

    internal List<故人>故人たち(){
        List<故人>並び=[];
        for(var 印=this.市.最後の故人;印!=default;){
            並び.Add(this.World.故人を読む(印));
            印=並び[^1].前;
        }
        return 並び;
    }

    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.状態,ref this.処理);
        this.持ち主.Dispose();
    }
}
