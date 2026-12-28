using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;

namespace 人工人間.社会;

/// <summary>始まってから変わらない物。統計から決まるので、どの世界でも同じである。</summary>
internal static class 決まり {
    internal static readonly string 統計の根=見つける();
    internal static readonly 人口の統計 統計=new(統計の根);
    internal static readonly 動態の率 率=new(統計の根,統計,始めの年の件数:始めの年の件数(2020));
    internal static readonly 遺伝の決まり 遺伝=遺伝の決まり.無関係;
    private static readonly List<版>版の一覧=[];

    /// <summary>世界を作る時に 1 回だけ登録し、その後は変えない。</summary>
    internal static int 登録(版 版){
        lock(版の一覧){
            版の一覧.Add(版);
            return 版の一覧.Count-1;
        }
    }

    internal static 版 版(int 番){
        lock(版の一覧){ return 版の一覧[番]; }
    }

    /// <summary>1 人の 1 か月に 1 つのくじ。動く順番や、並べる本数に左右されない。</summary>
    internal static 乱数 くじ(ulong 種,ulong 用途,int 番号,int 月)=>new(種,用途,(ulong)番号<<32|(uint)月);

    /// <summary>始めの年の、市の出生と死亡の件数（人口動態調査）。その年の行だけを読む。</summary>
    internal static (int 出生,int 死亡)始めの年の件数(int 年){
        var 行=File.ReadLines(統計の置き場.市の表(統計の根,"年ごとの出生と死亡.csv")).Single(行=>行.StartsWith($"{年},",StringComparison.Ordinal)).Split(',');
        return (int.Parse(行[1],System.Globalization.CultureInfo.InvariantCulture),int.Parse(行[2],System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string 見つける(){
        // 統計庫の「市の一式」で書き出した、ほかの市を使う時に、置き場を書く。
        if(Environment.GetEnvironmentVariable("PEOPLE_STATISTICS") is { Length:>0 } 指定){ return 指定; }
        for(var 所=new DirectoryInfo(AppContext.BaseDirectory);所 is not null;所=所.Parent){
            var 候補=Path.Combine(所.FullName,"統計");
            if(Directory.Exists(Path.Combine(候補,"一宮市"))){ return 候補; }
        }
        throw new DirectoryNotFoundException("統計の置き場が見つからない");
    }
}

/// <summary>1 つの世界の、変わらない決まり。始めの年の統計と、始めの住民から決まる。</summary>
/// <param name="選ぶ">真なら、出会い、結婚、離婚、出生を、選択から起こす（作る順の段 4）。偽なら、出生は率で決め、結婚と離婚は起きない（段 2 の比べる基準）。</param>
internal sealed record 版(int 始めの年,動態の率 率,暮らしの決まり 暮らし,bool 選ぶ){
    internal 筋書き 筋書き{ get; init; }=筋書き.ふつう;
    /// <summary>動的な番号の属性の登録票。足すには、この版を写して登録票を足した新しい版を登録し、市の版を替える。</summary>
    internal IReadOnlyList<属性の登録票> 属性{ get; init; }=[];
    /// <summary>真なら下見の世界。子を持つかの定数を、毎月、率の版の夫婦の出生に近づける。</summary>
    internal bool 合わせる{ get; init; }
    /// <summary>［母の年齢 5 歳ごと］。子を持つかの見込みに足す定数。下見の世界を動かして合わせる（世界の作り方を見る）。</summary>
    internal int[]子を持つ{ get; init; }=new int[7];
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

    internal static 仕事 仕事を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 仕事 値),"仕事");
        return 値;
    }

    internal static 学び 学びを読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 学び 値),"学び");
        return 値;
    }

    internal static 財布 財布を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 財布 値),"財布");
        return 値;
    }

    internal static 価値観 価値観を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 価値観 値),"価値観");
        return 値;
    }

    internal static 好み 好みを読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 好み 値),"好み");
        return 値;
    }

    internal static void 書く(this ref World World,Entity 印,in 交際 値)=>確かめる(World.TrySetComponent(印,値),"交際");

    internal static void 書く(this ref World World,Entity 印,in 財布 値)=>確かめる(World.TrySetComponent(印,値),"財布");

    internal static void 書く(this ref World World,Entity 印,in 仕事 値)=>確かめる(World.TrySetComponent(印,値),"仕事");

    internal static void 書く(this ref World World,Entity 印,in 学び 値)=>確かめる(World.TrySetComponent(印,値),"学び");

    internal static void 書く(this ref World World,Entity 印,in 理由 値)=>確かめる(World.TrySetComponent(印,値),"理由");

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

    internal 世界(人口 人口,ulong 種,bool 選ぶ=false,筋書き? 筋書き=null):this(人口,種,2020,決まり.率,選ぶ,筋書き){}

    /// <summary>下見の世界を動かす月数。</summary>
    internal const int 下見の月数=24;

    internal 世界(人口 人口,ulong 種,int 始めの年,動態の率 率,bool 選ぶ=false,筋書き? 筋書き=null):this(人口,種,始めの年,率,選ぶ,筋書き??筋書き.ふつう,下見の定数(人口,種,始めの年,率,選ぶ,筋書き??筋書き.ふつう),false){}

    /// <summary>
    /// 選ぶ版の、子を持つかの定数を決める。始めの日の形から二分法で決めた値で下見の世界を作り、24 か月動かす。下見の中では、毎月、
    /// 一緒に住む夫婦の妻について「率の版ならこの人たちに生まれる見込みの和」と「選ぶ版で生まれる見込みの和」を比べ、定数を少しずつ動かす。
    /// 始めの日の後に結婚する夫婦は、始めの日の夫婦と、子の数や望みの形が違うため［仮定］。
    /// </summary>
    private static int[]? 下見の定数(人口 人口,ulong 種,int 始めの年,動態の率 率,bool 選ぶ,筋書き 筋書き){
        if(!選ぶ){ return null; }
        using 世界 下見=new(人口,種,始めの年,率,true,筋書き,null,true);
        下見.進める(下見の月数);
        return [..決まり.版(下見.市.版).子を持つ];
    }

    private 世界(人口 人口,ulong 種,int 始めの年,動態の率 率,bool 選ぶ,筋書き 筋書き,int[]? 子を持つ,bool 合わせる){
        this.始めの人数=人口.人.Length;
        this.状態=this.持ち主.CreateState();
        this.状態.Enabled=true;
        ref var World=ref this.状態.World;
        this.家=new Entity[人口.世帯.Length];
        for(var 番=0;番<this.家.Length;番++){
            var 元=人口.世帯[番];
            this.家[番]=World.Create(new 家{ 番号=番,人数=元.人数,町=元.町,施設=元.施設 },new 財布{ 残高=始めの残高(人口,番) });
        }
        var 遺伝=決まり.遺伝.始めの住民(人口,種);
        var 生まれた月=生まれ月を決める(人口,種);
        var 最後の出産=new int[人口.人.Length];
        var 子の数=new int[人口.人.Length];
        Array.Fill(最後の出産,出産.なし);
        for(var 番=0;番<人口.人.Length;番++){
            var 母=人口.人[番].母;
            if(母<0){ continue; }
            最後の出産[母]=Math.Max(最後の出産[母],生まれた月[番]);
            子の数[母]++;
        }
        var 人=new Entity[人口.人.Length];
        var 好み=始めの好み(人口,子の数,最後の出産,率,種);
        var 大学院の見込み=率.在学.見込み(人口);
        for(var 番=0;番<人.Length;番++){
            ref readonly var 元=ref 人口.人[番];
            var 大学院=false;
            if(元.年齢>=在学の決まり.大学院の最低&&在学の決まり.学校にいる(元)){
                乱数 学校のくじ=new(種,用途.始めの学校,(ulong)番);
                大学院=学校のくじ.整数(動態の率.目盛)<大学院の見込み[元.性][在学の決まり.区を決める(元.年齢)];
            }
            var (仕事,学び)=始めの仕事(元,大学院);
            // 作り方は、年金を受け取らない高齢者も作る。暮らしの決まりでは、年金の年齢の人には全員に年金があるとする［仮定］。
            if(元.年齢>=暮らしの決まり.年金の年齢&&仕事.月の年金==0){ 仕事.月の年金=お金の決まり.月の年金(仕事.月の収入); }
            乱数 価値観のくじ=new(種,用途.始めの価値観,(ulong)番);
            人[番]=World.Create(new 身元{ 番号=番,父=元.父,母=元.母,生まれた月=生まれた月[番],性=元.性 },new 暮らし{ 家=this.家[元.世帯],役=(byte)元.役,配偶=(byte)元.配偶,世帯主=元.世帯主,別居=元.別居 },new 出産{ 最後の月=最後の出産[番],子の数=子の数[番] },遺伝[番],仕事,学び,default(理由),好み[番],default(交際),価値観の決まり.始めの値(元.年齢,ref 価値観のくじ));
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
        var 暮らしの数字=new 暮らしの決まり(人口,決まり.統計.産業の名.Length);
        var 席=new int[暮らしの数字.産業の数];
        foreach(ref readonly var 元 in 人口.人.AsSpan()){
            if(元.働く&&元.産業!=人口.産業なし&&元.学歴!=学歴.在学&&元.働き!=働き.通学のかたわら仕事){ 席[元.産業]++; }
        }
        for(var 番=0;番<席.Length;番++){ World.Create(new 産業の席{ 産業=(byte)番,目標=席[番] }); }
        long 残高=0;
        for(var 番=0;番<this.家.Length;番++){ 残高+=World.財布を読む(this.家[番]).残高; }
        // 始めの残高は、市の外から来たとして数え始める。
        this.市の印=World.Create(new 市{ 種=種,人口=人.Length,次の番号=人.Length,最後の記録=記録,始めの年=始めの年,版=決まり.登録(new(始めの年,率,暮らしの数字,選ぶ){ 子を持つ=子を持つ??子を持つを校正する(人口,好み,子の数,最後の出産,率),合わせる=合わせる,筋書き=筋書き }),外=-残高 });
    }

    /// <summary>子のいない妻が、子を望んでいたとみなし始める年齢［仮定。2005 年頃の平均初婚年齢に近い値］。</summary>
    private const int 望み始める年齢=28;

    /// <summary>
    /// 始めの日の好み。夫婦の望む子の数だけは、今いる子の数と、最後の子が生まれてからの月に合うように引き直す（<see cref="結婚の決まり.望みを引き直す"/>）。
    /// 子を望む夫婦に子が生まれる率は、「有配偶の率 × 妻の数 ÷ 子を望む妻の数」なので、望む妻の数を数えては引き直すことを、数回くり返して決める。
    /// </summary>
    private static 好み[]始めの好み(人口 人口,int[]子の数,int[]最後の出産,動態の率 率,ulong 種){
        var 好み=new 好み[人口.人.Length];
        List<int>妻たち=[];
        for(var 番=0;番<好み.Length;番++){
            ref readonly var 人=ref 人口.人[番];
            乱数 くじ=new(種,用途.好み,(ulong)番);
            好み[番]=結婚の決まり.作る(人.性,ref くじ);
            if(人.性==1&&人.相手>=0&&人.年齢 is >=動態の率.産む最低 and <=動態の率.産む最高){ 妻たち.Add(番); }
        }
        // ［母の年齢 5 歳ごと］有配偶の率に掛ける倍率。始めは、全員が子を望んでいるとする。
        double[]倍率=[1,1,1,1,1,1,1];
        for(var 回=0;回<5;回++){
            var (妻の数,望む数)=(new double[7],new double[7]);
            foreach(var 番 in 妻たち){
                ref readonly var 妻=ref 人口.人[番];
                var 待つ月=(妻.年齢-望み始める年齢)*12;
                if(子の数[番]>0){ 待つ月=-最後の出産[番]-動態の率.産む間; }
                var 待った=0.0;
                for(var 前=0;前<待つ月;前++){
                    var 齢=妻.年齢-動態の率.産む最低-前/12;
                    if(齢<0){ break; }
                    待った+=率.有配偶の出生[齢]/12*倍率[齢/5];
                }
                乱数 くじ=new(種,用途.望みの引き直し,(ulong)番);
                (好み[番].子の希望,好み[妻.相手].子の希望)=結婚の決まり.望みを引き直す(子の数[番],待った,ref くじ);
                var 組=(妻.年齢-動態の率.産む最低)/5;
                妻の数[組]++;
                if(Math.Min(好み[番].子の希望,好み[妻.相手].子の希望)>子の数[番]){ 望む数[組]++; }
            }
            for(var 組=0;組<倍率.Length;組++){ 倍率[組]=妻の数[組]/Math.Max(1,望む数[組]); }
        }
        return 好み;
    }

    /// <summary>
    /// 子を持つかの定数を、母の年齢 5 歳ごとに決める。始めの日の、一緒に住む夫婦のうち今月産める妻について、選ぶ割合 × 妊娠しやすさの和が、
    /// 一緒に住む夫婦の妻すべての、率の版の有配偶の出生（1 か月分）の和に等しくなるように、二分法で探す。率の版と同じく、産んだばかりの人の分を、産める人が受け持つ。
    /// </summary>
    private static int[]子を持つを校正する(人口 人口,好み[]好み,int[]子の数,int[]最後の出産,動態の率 率){
        var 結果=new int[7];
        for(var 組=0;組<7;組++){
            List<int>望み=[];
            var 目標=0.0;
            for(var 番=0;番<人口.人.Length;番++){
                ref readonly var 人=ref 人口.人[番];
                if(人.性!=1||人.相手<0||人.年齢<動態の率.産む最低+組*5||人.年齢>=動態の率.産む最低+組*5+5){ continue; }
                目標+=率.有配偶の出生[人.年齢-動態の率.産む最低]/12;
                if(-最後の出産[番]<動態の率.産む間){ continue; }
                望み.Add(Math.Min(好み[番].子の希望,好み[人.相手].子の希望)-子の数[番]);
            }
            if(望み.Count==0){ continue; }
            目標/=望み.Count;
            var (低,高)=(-20*決め方.一,20*決め方.一);
            for(var 回=0;回<40;回++){
                var 中=(低+高)/2;
                // 2 つの候補（持つ、持たない）のうち、持つを選ぶ割合。
                var 平均=望み.Where(static 値=>値>0).Sum(値=>1.0/(1+Math.Pow(2,-(値*決め方.一+中)/(double)決め方.倍になる差)))/望み.Count*産む割合(組);
                if(平均<目標){
                    低=中;
                }else{
                    高=中;
                }
            }
            結果[組]=(低+高)/2;
        }
        return 結果;
    }

    private static double 産む割合(int 組)=>産む人を決める.妊娠しやすさ[組]/(double)動態の率.目盛;

    /// <summary>
    /// 始めの日の、学校と仕事。在学中の人の学校は、15〜17 歳は高校、18〜21 歳は大学とする［仮定］。
    /// 22 歳から上は、大学の最後の年か、大学院のどちらかで、県の統計の割合のくじで決める（<see cref="在学の決まり"/>）。
    /// 学校のかたわらに働く人は、学校にいるとする。
    /// </summary>
    private static (仕事 仕事,学び 学び)始めの仕事(in 人 元,bool 大学院){
        仕事 仕事=new(){ 産業=元.産業,月の年金=元.年金*10_000/12,始めた月=0 };
        学び 学び=new(){ 学歴=(byte)元.学歴 };
        if(元.年齢<15){
            仕事.状態=(byte)仕事の状態.子ども;
            学び.学歴=(byte)学歴.なし;
            return (仕事,学び);
        }
        if(在学の決まり.学校にいる(元)){
            仕事.状態=(byte)仕事の状態.学校;
            仕事.産業=人口.産業なし;
            var (学校,始め,年)=(社会.学校.高校,15,3);
            if(大学院){
                (学校,始め,年)=(社会.学校.大学院,22,2);
                学び.学歴=(byte)学歴.大学;
            }else if(元.年齢>=18){
                (学校,始め,年)=(社会.学校.大学,18,4);
                学び.学歴=(byte)学歴.高校;
            }else{
                学び.学歴=(byte)学歴.中学校;
            }
            学び.学校=(byte)学校;
            // 0 の月は 10 月なので、次の 4 月は 6。
            学び.卒業の月=6+12*Math.Max(0,始め+年-1-元.年齢);
            return (仕事,学び);
        }
        if(元.学歴 is 学歴.未就学 or 学歴.なし){ 学び.学歴=(byte)学歴.中学校; }
        if(元.働く&&元.産業!=人口.産業なし){
            仕事.状態=(byte)仕事の状態.働く;
            仕事.主に仕事=元.働き is 働き.主に仕事 or 働き.休業;
            仕事.月の収入=Math.Max(元.年収,1)*10_000/12;
        }else if(元.働き==働き.失業){
            仕事.状態=(byte)仕事の状態.探す;
        }else{
            仕事.状態=(byte)仕事の状態.家にいる;
        }
        return (仕事,学び);
    }

    /// <summary>始めの日の貯え。世帯主が 25 歳を超えた 5 年ごとに、1 年の手取りの半分ずつ貯まっていたとする［仮定］。</summary>
    private static long 始めの残高(人口 人口,int 番){
        long 年収=0;
        var 主の年齢=0;
        foreach(ref readonly var 人 in 人口.家族(番)){
            年収+=(人.年収+人.年金)*10_000L;
            if(人.世帯主){ 主の年齢=人.年齢; }
        }
        var 手取り=年収*(お金の決まり.千-お金の決まり.仕事の負担)/お金の決まり.千;
        return 手取り*Math.Clamp(主の年齢-25,0,45)/10;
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

    /// <summary>
    /// ECS の状態を保存する。保存した月も一緒に入る。出来事は毎月の初めに消え、月と月の間には持ち越す物がないので、
    /// 出来事のハッシュは、空の中身の SHA-256 とする。
    /// </summary>
    internal byte[] 保存()=>this.World.CaptureSnapshot(this.状態.FixedTick,空の出来事);

    private static readonly string 空の出来事=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(ReadOnlySpan<byte>.Empty));

    /// <summary>
    /// 保存を読み込み、月をその保存の月に合わせる。同じ住民と種と版で作った世界に読み込む（Entity の番号が、保存した時と同じに戻る）。
    /// 版の番号は、この程の中だけで通じる。別の程で読むには、同じ順で版を登録し直す。
    /// </summary>
    internal void 読み込む(byte[]保存){
        var 結果=this.状態.World.RestoreSnapshot(保存);
        if(!結果.Succeeded){ throw new InvalidOperationException($"保存を読めない: {結果.Error.Message}"); }
        if(!EcsSnapshotArtifactCodec.TryRead(保存,World.SnapshotSchemaFingerprint,out var 中身,out var 誤り)){ throw new InvalidOperationException($"保存の月を読めない: {誤り.Message}"); }
        this.状態.SetSimulationTiming(中身!.Tick,this.状態.FixedTickRate,SystemPhase.FixedSimulation);
    }

    /// <summary>ECS の状態のハッシュ。</summary>
    internal string 状態のハッシュ()=>this.World.ComputeStateHash();

    /// <summary>市の版を替える。属性を足す時と、元へ戻す時に使う。</summary>
    internal void 版を替える(int 版){
        var 市=this.市;
        市.版=版;
        this.状態.World.書く(this.市の印,市);
    }

    internal void 進める(int 月数=1){
        for(var 回=0;回<月数;回++){ GeneratedGameLoop.RunBakeTick(ref this.状態,ref this.処理); }
    }

    /// <summary>生きている人を、家ごとに返す。</summary>
    /// <summary>始めの日の家と、その後にできた家の全部。</summary>
    internal IEnumerable<Entity>家の印(){
        foreach(var 印 in this.家){ yield return 印; }
        for(var 印=this.市.最後の新しい家;印!=default;){
            yield return 印;
            if(!this.World.TryGetComponent(印,out 家 家)){ break; }
            印=家.前の家;
        }
    }

    internal IEnumerable<(家 家,List<(Entity 印,身元 身元,暮らし 暮らし,遺伝 遺伝)>人)>家族(){
        foreach(var 印 in this.家の印()){
            if(!this.World.TryGetComponent(印,out 家 家)||家.人数==0){ continue; }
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

    /// <summary>家の財布。家の部品は自分の印を持たないので、先頭の人から家をたどる。</summary>
    internal 財布 財布(in 家 家)=>this.World.財布を読む(this.World.暮らしを読む(家.先頭の人).家);

    internal 仕事 仕事(Entity 人)=>this.World.仕事を読む(人);
    internal 価値観 価値観(Entity 人)=>this.World.価値観を読む(人);

    internal 学び 学び(Entity 人)=>this.World.学びを読む(人);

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
