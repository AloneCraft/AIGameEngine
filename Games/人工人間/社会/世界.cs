using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using System.Globalization;

namespace 人工人間.社会;

/// <summary>始まってから変わらない物。統計から決まるので、どの世界でも同じである。</summary>
internal static class 決まり {
    internal static readonly string 統計の根=見つける();
    internal static readonly 人口の統計 統計=new(統計の根);
    internal static readonly 動態の率 率=new(統計の根,統計);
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
    internal int 始めの人数{ get; init; }
    internal 筋書き 筋書き{ get; init; }=筋書き.ふつう;
    internal アプリの始め アプリの始め{ get; init; }=アプリの始め.読む(始めの年);
    /// <summary>動的な番号の属性の登録票。足すには、この版を写して登録票を足した新しい版を登録し、市の版を替える。</summary>
    internal IReadOnlyList<属性の登録票> 属性{ get; init; }=[];
    /// <summary>真なら下見の世界。子を持つかの定数を、毎月、率の版の夫婦の出生に近づける。</summary>
    internal bool 合わせる{ get; init; }
    /// <summary>夫婦が、1 か月のうちに関係を考え直す割合（10 億分の 1）。結婚の決まり.考え直す割合 で決める。</summary>
    internal int[][]考え直す{ get; init; }=[[0,0]];
    /// <summary>
    /// 下見の世界で、子を持つかの定数を合わせる時に、率の版の見込みに掛ける倍率。始めの年に実際に生まれた数 ÷ 始めの日の女性に率を掛けた 1 年の数。
    /// 率は始めの日より数年前の期間の値なので、始めの日の出生の水準とずれる。そのずれを、年齢の形は率のまま、水準だけ直す［推奨］。
    /// </summary>
    internal double 出生の倍率{ get; init; }=1;
    /// <summary>妻 1 人あたりの出生が、1 年に動く大きさ（自然対数）。動態の率.出生の傾向 で決める。下見の世界では使わない。</summary>
    internal double 出生の流れ{ get; init; }
    /// <summary>相手のない人 1 人あたりの結婚が、1 年に動く大きさ（自然対数）。年齢の形の流れに足す。下見の世界では使わない。</summary>
    internal double 結婚の傾き{ get; init; }
    /// <summary>夫婦 1 組あたりの離婚が、1 年に動く大きさ（自然対数）。下見の世界では使わない。</summary>
    internal double 離婚の傾き{ get; init; }
    /// <summary>［母の年齢 5 歳ごと］。子を持つかの見込みに足す定数。下見の世界を動かして合わせる（世界の作り方を見る）。</summary>
    internal int[]子を持つ{ get; init; }=new int[7];
    /// <summary>親の家を出るかの定数。年齢の組ごと（独立の決まりを見る）。</summary>
    internal int[]独立{ get; init; }=new int[独立の決まり.組の数];
    /// <summary>1 か月に親の家を出る割合。1 回目の下見で測り、2 回目の下見で定数を合わせる目標にする。</summary>
    internal double[]独立の割合{ get; init; }=new double[独立の決まり.組の数];
    /// <summary>始めの日の、1 人で暮らす人の割合。</summary>
    internal double[]独立の目標{ get; init; }=new double[独立の決まり.組の数];
    /// <summary>［性］［年齢］。1 か月の純移動の率（10 億分の 1）。家族ごと移っても年齢の形が保たれるように、割り戻した値（移動の割り戻しを見る）。</summary>
    internal int[][]純移動{ get; init; }=率.純移動;
    /// <summary>離婚して家を出る人が、親の家に戻る割合。年代の組ごと（親の家の決まりを見る）。</summary>
    internal double[]戻る割合{ get; init; }=new double[親の家の決まり.組の数];
    /// <summary>1 回目の下見の世界だけが持つ。</summary>
    internal 出る速さの数え? 独立を数える{ get; init; }
    /// <summary>家に相手のいない高齢の人が、1 か月に施設に入る割合。1 回目の下見で測る。年齢の組は、施設の決まりを見る。</summary>
    internal double[]施設の割合{ get; init; }=new double[施設の決まり.組の数];
    /// <summary>始めの日の、施設に住む人の割合。</summary>
    internal double[]施設の目標{ get; init; }=new double[施設の決まり.組の数];
    internal 出る速さの数え? 施設を数える{ get; init; }
    /// <summary>［結婚した年齢 × 結婚からの年数］。子のない夫婦が、子を持つかの見込みに足す定数。子のある夫婦は、上の「子を持つ」を使う。</summary>
    internal int[]第一子{ get; init; }=new int[動態の率.結婚の年齢の数*動態の率.結婚の年数の数];
    /// <summary>結婚へ進むかの定数も合わせる。1 回目の下見だけで真。</summary>
    internal bool 結婚を合わせる{ get; init; }
    /// <summary>始めの日に続いている交際の形。1 回目の下見では、まだない。</summary>
    internal 始めの交際? 始めの交際{ get; init; }
    /// <summary>［種類］［5 歳ごとの節］。交際中の人が結婚へ進む見込みに足す定数。下見の世界を動かして合わせる（結婚の決まり.節の数を見る）。</summary>
    internal int[][]結婚の定数{ get; init; }=結婚の決まり.始めの定数();
    /// <summary>［種類］［年齢］。相手のいない人が 1 か月に結婚する割合の目標。結婚の決まり.目標 で決める。</summary>
    internal double[][]結婚の目標{ get; init; }=[];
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

    internal static 出産 出産を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 出産 値),"出産");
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

    internal static 犯罪の記録 犯罪を読む(this in World World,Entity 印){
        確かめる(World.TryGetComponent(印,out 犯罪の記録 値),"犯罪の記録");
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

    internal static void 書く(this ref World World,Entity 印,in 好み 値)=>確かめる(World.TrySetComponent(印,値),"好み");

    internal static void 書く(this ref World World,Entity 印,in 交際 値)=>確かめる(World.TrySetComponent(印,値),"交際");

    internal static void 書く(this ref World World,Entity 印,in 出産 値)=>確かめる(World.TrySetComponent(印,値),"出産");

    internal static void 書く(this ref World World,Entity 印,in 財布 値)=>確かめる(World.TrySetComponent(印,値),"財布");

    internal static void 書く(this ref World World,Entity 印,in 仕事 値)=>確かめる(World.TrySetComponent(印,値),"仕事");

    internal static void 書く(this ref World World,Entity 印,in 学び 値)=>確かめる(World.TrySetComponent(印,値),"学び");

    internal static void 書く(this ref World World,Entity 印,in 理由 値)=>確かめる(World.TrySetComponent(印,値),"理由");

    internal static void 書く(this ref World World,Entity 印,in 遺伝 値)=>確かめる(World.TrySetComponent(印,値),"遺伝");

    internal static void 書く(this ref World World,Entity 印,in 身元 値)=>確かめる(World.TrySetComponent(印,値),"身元");

    internal static void 書く(this ref World World,Entity 印,in 暮らし 値)=>確かめる(World.TrySetComponent(印,値),"暮らし");

    internal static void 書く(this ref World World,Entity 印,in 家 値)=>確かめる(World.TrySetComponent(印,値),"家");

    internal static void 書く(this ref World World,Entity 印,in 市 値)=>確かめる(World.TrySetComponent(印,値),"市");

    internal static void 書く(this ref World World,Entity 印,in 月の記録 値)=>確かめる(World.TrySetComponent(印,値),"月の記録");

    private static void 確かめる(bool あった,string 名){
        if(!あった){ throw new InvalidOperationException($"{名} がない"); }
    }
}

/// <summary>
/// 夫婦の望む子の数の分布。下見の世界の終わりに数え、始めの日の夫婦の望みを、似た夫婦（妻の年齢、子の数、最後に産んでからの年数が近い。子がなければ、結婚からの年数）の分布から引く［推奨］。
/// 望みを今いる子の数と関係なく引くと、もう望みがかなったはずの夫婦も子を望む形で始まり、出生が最初の数年に寄って、後の年に減り続けた［実測］。
/// </summary>
internal sealed class 夫婦の望みの表 {
    private const int 望みの数=10;
    private readonly Dictionary<(int 年齢,int 子,int 間),int[]>組=[];

    private static (int,int,int)鍵(int 妻の年齢,int 子の数,int 産んでから){
        var 間=4;
        if(産んでから<12){
            間=1;
        }else if(産んでから<36){
            間=2;
        }else if(産んでから<72){
            間=3;
        }
        return (Math.Min(妻の年齢,50)/5,Math.Min(子の数,4),間);
    }

    /// <summary>年数を数え始める月。子がいれば最後に産んだ月、いなければ結婚した月。</summary>
    internal static int 数え始め(in 出産 出産){
        if(出産.子の数==0){ return 出産.結婚した月; }
        return 出産.最後の月;
    }

    internal void 足す(int 妻の年齢,int 子の数,int 産んでから,int 夫の望み,int 妻の望み){
        var 鍵=夫婦の望みの表.鍵(妻の年齢,子の数,産んでから);
        if(!this.組.TryGetValue(鍵,out var 数)){
            数=new int[望みの数*望みの数];
            this.組[鍵]=数;
        }
        数[夫の望み*望みの数+妻の望み]++;
    }

    /// <summary>1 人ずつの望み。夫婦でない人と、似た夫婦が下見にいなかった人は -1。</summary>
    internal int[]引く(人口 人口,出産[]始めの出産,ulong 種){
        var 結果=new int[人口.人.Length];
        Array.Fill(結果,-1);
        for(var 番=0;番<結果.Length;番++){
            ref readonly var 妻=ref 人口.人[番];
            if(妻.性!=1||妻.相手<0||!this.組.TryGetValue(鍵(妻.年齢,始めの出産[番].子の数,-数え始め(始めの出産[番])),out var 数)){ continue; }
            乱数 くじ=new(種,用途.始めの望み,(ulong)番);
            var 残り=くじ.整数(数.Sum());
            var 選んだ=0;
            while(残り>=数[選んだ]){ 残り-=数[選んだ++]; }
            結果[妻.相手]=選んだ/望みの数;
            結果[番]=選んだ%望みの数;
        }
        return 結果;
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
    internal const int 下見の月数=60;
    /// <summary>2 回目の下見で、出生が落ち着くまで待つ月数と、その後に定数を平均する月数［仮定］。</summary>
    private const int 落ち着く月数=12,平均する月数=12;

    internal 世界(人口 人口,ulong 種,int 始めの年,動態の率 率,bool 選ぶ=false,筋書き? 筋書き=null):this(人口,種,始めの年,率,選ぶ,筋書き??筋書き.ふつう,下見の定数(人口,種,始めの年,率,選ぶ,筋書き??筋書き.ふつう),false){}

    /// <summary>下見の世界で合わせた定数。</summary>
    private sealed record 合わせた定数(int[]? 子を持つ,int[]? 第一子,int[][]結婚,夫婦の望みの表 望み,double[]独立の割合,int[]? 独立,double[]施設の割合,始めの交際 交際);

    /// <summary>
    /// 選ぶ版の下見。同じ住民で下見の世界を作り、下見の月数だけ動かして、本番で使う 2 つの物を決める。
    /// 1 つは、結婚へ進むかの定数。毎月、相手のいない人が結婚する見込みを、目標の割合へ近づける（結婚の決まり.目標を見る）。
    /// もう 1 つは、夫婦の望む子の数の分布（夫婦の望みの表を見る）。下見の中では、出生が率から離れないように、子を持つかの定数も毎月動かす。
    /// その分布から引いた望みで、もう一度、始めの日から短く動かし、子を持つかの定数を決める。始めの日の形だけで決めると、
    /// 産んだばかりの人が増える最初の数か月の間に、出生が約 1 割下がったため［実測］。
    /// </summary>
    private static 合わせた定数? 下見の定数(人口 人口,ulong 種,int 始めの年,動態の率 率,bool 選ぶ,筋書き 筋書き){
        if(!選ぶ){ return null; }
        using 世界 下見=new(人口,種,始めの年,率,true,筋書き,null,true);
        下見.進める(下見の月数);
        var 版=決まり.版(下見.市.版);
        合わせた定数 途中=new(null,null,[..版.結婚の定数.Select(static 一つ=>(int[])[..一つ])],下見.望みを数える(),版.独立を数える!.割合,null,版.施設を数える!.割合,下見.交際を数える());
        using 世界 二回目=new(人口,種,始めの年,率,true,筋書き,途中,true);
        二回目.進める(落ち着く月数);
        var 和=new double[版.子を持つ.Length];
        var 第一子の和=new double[版.第一子.Length];
        var 独立の和=new double[版.独立.Length];
        for(var 月=0;月<平均する月数;月++){
            二回目.進める();
            var 今=決まり.版(二回目.市.版);
            for(var 組=0;組<和.Length;組++){ 和[組]+=今.子を持つ[組]; }
            for(var 欄=0;欄<第一子の和.Length;欄++){ 第一子の和[欄]+=今.第一子[欄]; }
            for(var 組=0;組<独立の和.Length;組++){ 独立の和[組]+=今.独立[組]; }
        }
        return 途中 with{ 子を持つ=平均(和),第一子=平均(第一子の和),独立=平均(独立の和) };

        static int[]平均(double[]和)=>[..和.Select(static 値=>(int)Math.Round(値/平均する月数))];
    }

    /// <summary>今続いている交際の、長さと満足と数。</summary>
    private 始めの交際 交際を数える(){
        始めの交際 結果=new();
        var 相手のない人=0;
        foreach(var (_,人) in this.家族()){
            foreach(var (印,身元,暮らし,_) in 人){
                var 年齢=身元.年齢(this.月);
                if(年齢 is <結婚の決まり.最低 or >結婚の決まり.最高||暮らし.配偶==(byte)配偶.有配偶){ continue; }
                相手のない人++;
                if(身元.性==0&&this.World.TryGetComponent(印,out 交際 交際)&&this.World.TryGetComponent(交際.関係,out 関係 関係)){ 結果.足す(年齢,this.月-関係.始めた月,関係.満足); }
            }
        }
        結果.割合を決める(相手のない人);
        return 結果;
    }

    /// <summary>一緒に住む夫婦の、夫と妻の望む子の数を、妻の年齢、子の数、最後に産んでからの年数ごとに数える。</summary>
    private 夫婦の望みの表 望みを数える(){
        夫婦の望みの表 表=new();
        foreach(var (_,人) in this.家族()){
            foreach(var (印,身元,暮らし,_) in 人){
                if(身元.性!=1||暮らし.相手==default){ continue; }
                var 出産=this.World.出産を読む(印);
                表.足す(身元.年齢(this.月),出産.子の数,this.月-夫婦の望みの表.数え始め(出産),this.World.好みを読む(暮らし.相手).子の希望,this.World.好みを読む(印).子の希望);
            }
        }
        return 表;
    }

    private 世界(人口 人口,ulong 種,int 始めの年,動態の率 率,bool 選ぶ,筋書き 筋書き,合わせた定数? 定数,bool 合わせる){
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
        var 始めの出産=始めの出産を作る(人口,生まれた月,率,種);
        var 望み=定数?.望み.引く(人口,始めの出産,種);
        var アプリ=アプリの始め.読む(始めの年);
        var 大学院の見込み=率.在学.見込み(人口);
        var 人=new Entity[人口.人.Length];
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
            乱数 好みのくじ=new(種,用途.好み,(ulong)番);
            var 好み=結婚の決まり.作る(元.性,ref 好みのくじ);
            if(望み is not null&&望み[番]>=0){ 好み.子の希望=(byte)望み[番]; }
            好み=アプリの決まり.始めの日(好み,元,番,アプリ,種);
            乱数 価値観のくじ=new(種,用途.始めの価値観,(ulong)番);
            人[番]=World.Create(new 身元{ 番号=番,父=元.父,母=元.母,生まれた月=生まれた月[番],性=元.性 },new 暮らし{ 家=this.家[元.世帯],役=(byte)元.役,配偶=(byte)元.配偶,世帯主=元.世帯主,別居=元.別居 },始めの出産[番],遺伝[番],仕事,学び,default(理由),好み,default(交際),価値観の決まり.始めの値(元.年齢,ref 価値観のくじ));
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
        var 結婚の目標=結婚の決まり.目標(人口,率,(率.結婚の傾向?.件数??始めの年の数("年ごとの結婚と離婚.csv",始めの年))*人口.人.Length/率.総人口,始めの年);
        double[][]? 起きる結婚=null;
        if(選ぶ){ 起きる結婚=結婚の目標; }
        var 暮らしの数字=new 暮らしの決まり(人口,決まり.統計.産業の名.Length,起きる結婚,率.産業の流れ);
        for(var 番=0;番<暮らしの数字.産業の数;番++){ World.Create(new 産業の席{ 産業=(byte)番,目標=暮らしの数字.始めの席[番] }); }
        long 残高=0;
        for(var 番=0;番<this.家.Length;番++){ 残高+=World.財布を読む(this.家[番]).残高; }
        var 倍率=出生の倍率(人口,率,始めの年);
        var (持つ定数,第一子の定数)=(定数?.子を持つ,定数?.第一子);
        if(持つ定数 is null||第一子の定数 is null){ (持つ定数,第一子の定数)=子を持つを校正する(人口,始めの出産,望み,率,倍率,種); }
        出る速さの数え? 独立の数え=null;
        出る速さの数え? 施設の数え=null;
        if(合わせる&&定数 is null){ (独立の数え,施設の数え)=(new(独立の決まり.組の数),new(施設の決まり.組の数)); }
        // 始めの残高は、市の外から来たとして数え始める。
        this.市の印=World.Create(new 市{ 種=種,人口=人.Length,次の番号=人.Length,最後の記録=記録,始めの年=始めの年,版=決まり.登録(new(始めの年,率,暮らしの数字,選ぶ){ 始めの人数=人.Length,アプリの始め=アプリ,始めの交際=定数?.交際,子を持つ=持つ定数,第一子=第一子の定数,結婚の定数=定数?.結婚??結婚の決まり.始めの定数(),結婚を合わせる=合わせる&&定数 is null,独立=定数?.独立??[..Enumerable.Repeat(-8*決め方.倍になる差,独立の決まり.組の数)],独立の割合=定数?.独立の割合??new double[独立の決まり.組の数],独立の目標=独立の決まり.目標(人口),戻る割合=親の家の決まり.割合(人口),純移動=移動の割り戻し.率(人口,率.純移動,率.移動の差),独立を数える=独立の数え,施設の割合=定数?.施設の割合??new double[施設の決まり.組の数],施設の目標=施設の決まり.目標(人口),施設を数える=施設の数え,結婚の目標=結婚の目標,出生の倍率=倍率,出生の流れ=率.出生の傾向?.流れ??0,結婚の傾き=率.結婚の傾向?.流れ??0,離婚の傾き=率.離婚の傾向?.流れ??0,考え直す=結婚の決まり.考え直す割合(人口,(率.離婚の傾向?.件数??始めの年の数("年ごとの結婚と離婚.csv",始めの年,2))*人口.人.Length/率.総人口,率.離婚の年齢,率.離婚の子の有無),合わせる=合わせる,筋書き=筋書き }),外=-残高 });
    }

    /// <summary>始めの日の、それぞれの人が最後に産んだ月と、子の数と、結婚した月。月はどれも、始めの日より前なので負になる。結婚した月は、子のない妻だけに引く。</summary>
    private static 出産[]始めの出産を作る(人口 人口,int[]生まれた月,動態の率 率,ulong 種){
        var 結果=new 出産[人口.人.Length];
        Array.Fill(結果,new(){ 最後の月=出産.なし });
        for(var 番=0;番<結果.Length;番++){
            var 母=人口.人[番].母;
            if(母<0){ continue; }
            結果[母].最後の月=Math.Max(結果[母].最後の月,生まれた月[番]);
            結果[母].子の数++;
        }
        for(var 番=0;番<結果.Length;番++){
            ref readonly var 妻=ref 人口.人[番];
            if(妻.性!=1||妻.相手<0||結果[番].子の数>0){ continue; }
            乱数 くじ=new(種,用途.始めの結婚,(ulong)番);
            結果[番].結婚した月=-率.始めの結婚の月数(妻.年齢,ref くじ);
        }
        return 結果;
    }

    /// <summary>
    /// 始めの年より前の 5 年の傾きを始めの日まで伸ばした、一宮市の 1 年の出生の数に、始めの日の住民の 1 年の見込みが合うように、一緒に住む夫婦の率に掛ける倍率。
    /// 夫婦でない人と、別々に住む夫婦の分は先に引く（選ぶ版で実際に産む形と同じに数える）。
    /// 始めの年の件数は使わない。始めの日（10 月 1 日）には 1 年分がそろわないためである［推奨］。住民が市の全員でない時は、実際の数も人数の比で縮めるか延ばす。
    /// </summary>
    internal static double 出生の倍率(人口 人口,動態の率 率,int 始めの年){
        var 数=(率.出生の傾向?.件数??始めの年の数("年ごとの出生と死亡.csv",始めの年))*人口.人.Length/率.総人口;
        var (夫婦,ほか)=(0.0,0.0);
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            var 番=人.年齢-動態の率.産む最低;
            if(人.性!=1||番 is <0 or >=動態の率.産む幅){ continue; }
            if(人.相手>=0){
                夫婦+=率.有配偶の出生[番];
            }else if(人.配偶==配偶.有配偶){
                ほか+=率.有配偶の出生[番];
            }else{
                ほか+=率.出生[番]*産む人を決める.夫婦でない人の割合;
            }
        }
        if(夫婦<=0){ return 1; }
        return Math.Max(0.1,(数-ほか)/夫婦);
    }

    /// <summary>年ごとの表の、始めの年の値。列は、年の次を 1 とする。その年がなければ、水準を合わせないまま動くのを防ぐため、止める。</summary>
    internal static double 始めの年の数(string 名,int 始めの年,int 列=1){
        var 行=File.ReadLines(統計の置き場.市の表(決まり.統計の根,名)).Skip(1).Select(static 行=>行.Split(',')).FirstOrDefault(行=>行[0]==始めの年.ToString(CultureInfo.InvariantCulture))??throw new InvalidDataException($"{名} に {始めの年} 年がない");
        return double.Parse(行[列],CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 子を持つかの定数の、始めの値を決める。始めの日の、一緒に住む夫婦のうち今月産める妻について、選ぶ割合 × 妊娠しやすさの和が目標に等しくなるように、二分法で探す。
    /// 子のない夫婦は、結婚した年齢と結婚からの年数ごとに、全国の第 1 子の割合を目標にする。
    /// 子のある夫婦は、母の年齢 5 歳ごとに、率の版の有配偶の出生（1 か月分）の和から、第 1 子の分を引いた残りを目標にする。率の版と同じく、産んだばかりの人の分を、産める人が受け持つ。
    /// </summary>
    private static (int[]子を持つ,int[]第一子)子を持つを校正する(人口 人口,出産[]始めの出産,int[]? 引いた望み,動態の率 率,double 倍率,ulong 種){
        var 子のある目標=new double[7];
        var 第一子の目標=new double[率.第一子.Length];
        // それぞれの組の、まだ子を望む妻の見込みと、授かりやすさ。
        List<(int 見込み,double 授かる)>[]子のある妻=[..子のある目標.Select(static _=>new List<(int,double)>())];
        List<(int 見込み,double 授かる)>[]子のない妻=[..第一子の目標.Select(static _=>new List<(int,double)>())];
        var 引く分=new double[7];
        for(var 番=0;番<人口.人.Length;番++){
            ref readonly var 人=ref 人口.人[番];
            var 齢=人.年齢-動態の率.産む最低;
            var 出産=始めの出産[番];
            if(人.性!=1||人.相手<0||齢 is <0 or >=動態の率.産む幅){ continue; }
            var 組=齢/5;
            子のある目標[組]+=率.有配偶の出生[齢]/12*倍率;
            var 並び=子のある妻[組];
            if(出産.子の数==0){
                var 欄=動態の率.第一子の欄(人.年齢+出産.結婚した月/12,-出産.結婚した月);
                第一子の目標[欄]+=率.第一子[欄];
                引く分[組]+=率.第一子[欄];
                並び=子のない妻[欄];
            }
            if(-出産.最後の月<動態の率.産む間){ continue; }
            乱数 自分=new(種,用途.好み,(ulong)番);
            乱数 相手=new(種,用途.好み,(ulong)人.相手);
            var (妻の望み,夫の望み)=(結婚の決まり.作る(1,ref 自分).子の希望,結婚の決まり.作る(0,ref 相手).子の希望);
            if(引いた望み is not null&&引いた望み[番]>=0){ (妻の望み,夫の望み)=((byte)引いた望み[番],(byte)引いた望み[人.相手]); }
            var まだ=結婚の決まり.夫婦の望み(妻の望み,夫の望み)-出産.子の数;
            if(まだ<=0){ continue; }
            乱数 妻の値=new(種,用途.始めの価値観,(ulong)番);
            乱数 夫の値=new(種,用途.始めの価値観,(ulong)人.相手);
            並び.Add((まだ*決め方.一+(価値観の決まり.始めの値(人.年齢,ref 妻の値).家族+価値観の決まり.始めの値(人口.人[人.相手].年齢,ref 夫の値).家族)/4,産む割合(組)));
        }
        for(var 組=0;組<7;組++){ 子のある目標[組]=産む人を決める.二人目からの目標(子のある目標[組],引く分[組]); }
        return ([..子のある妻.Zip(子のある目標,探す)],[..子のない妻.Zip(第一子の目標,探す)]);

        static int 探す(List<(int 見込み,double 授かる)>妻,double 目標){
            if(妻.Count==0){ return 0; }
            var (低,高)=(-産む人を決める.定数の最高,産む人を決める.定数の最高);
            for(var 回=0;回<40;回++){
                var 中=(低+高)/2;
                // 2 つの候補（持つ、持たない）のうち、持つを選ぶ割合。
                if(妻.Sum(一人=>一人.授かる/(1+Math.Pow(2,-(一人.見込み+中)/(double)決め方.倍になる差)))<目標){
                    低=中;
                }else{
                    高=中;
                }
            }
            return (低+高)/2;
        }
    }

    private static double 産む割合(int 組)=>産む人を決める.妊娠しやすさ[組]/(double)動態の率.目盛;

    /// <summary>
    /// 始めの日の、学校と仕事。在学中の人の学校は、15〜17 歳は高校、18〜21 歳は大学とする［仮定］。
    /// 22 歳から上は、大学の最後の年か、大学院のどちらかで、県の統計の割合のくじで決める（<see cref="在学の決まり"/>）。
    /// 学校のかたわらに働く人は、学校にいて、収入のある人とする。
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
            if(元.働き==働き.通学のかたわら仕事){ 仕事.月の収入=Math.Max(元.年収,1)*10_000/12; }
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

    internal List<犯罪の記録>犯罪たち(){
        List<犯罪の記録>並び=[];
        for(var 印=this.市.最後の犯罪;印!=default;){
            並び.Add(this.World.犯罪を読む(印));
            印=並び[^1].前;
        }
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
