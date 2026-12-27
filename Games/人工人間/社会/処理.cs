using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>その月に産む人を決める。まず女性の数を年齢ごとに数え、次に見込みを計算し、最後に 1 人ずつくじを引く。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 産む人を決める:ISystem {
    private struct 数 {
        internal int 女;
        internal int 有配偶;
        internal (int 有配偶でない,int 有配偶)産める;
        internal (int 有配偶でない,int 有配偶)見込み;
    }

    private ulong 種;
    /// <summary>毎月 0 から数え直すので、月をまたいで残る状態ではない。</summary>
    private 数[]?年齢ごと;

    public void Update(in 市 市){
        this.種=市.種;
        this.年齢ごと??=new 数[動態の率.産む幅];
        Array.Clear(this.年齢ごと);
    }

    public void Update(in 身元 身元,in 暮らし 暮らし,in 出産 出産,in State State){
        if(!産む年齢(身元,(int)State.FixedTick,out var 番)){ return; }
        ref var 組=ref this.年齢ごと![番];
        var 間=(int)State.FixedTick-出産.最後の月>=動態の率.産む間;
        組.女++;
        if(暮らし.配偶==(byte)配偶.有配偶){
            組.有配偶++;
            if(間){ 組.産める.有配偶++; }
        }else if(間){
            組.産める.有配偶でない++;
        }
    }

    public void Update(in 市 市,in State State){
        for(var 番=0;番<this.年齢ごと!.Length;番++){
            ref var 組=ref this.年齢ごと[番];
            組.見込み=決まり.率.産む見込み(番,組.女,組.有配偶,組.産める);
        }
    }

    public void Update(Entity 人,ref 出産 出産,in 身元 身元,in 暮らし 暮らし,in EventWriter<生まれる> 知らせ,in State State){
        var 月=(int)State.FixedTick;
        if(!産む年齢(身元,月,out var 番)||月-出産.最後の月<動態の率.産む間){ return; }
        var 見込み=this.年齢ごと![番].見込み.有配偶でない;
        if(暮らし.配偶==(byte)配偶.有配偶){ 見込み=this.年齢ごと[番].見込み.有配偶; }
        if(決まり.くじ(this.種,用途.出産,身元.番号,月).整数(動態の率.目盛)>=見込み){ return; }
        出産.最後の月=月;
        知らせ.Send(new(人));
    }

    private static bool 産む年齢(in 身元 身元,int 月,out int 番){
        番=身元.年齢(月)-動態の率.産む最低;
        return 身元.性==1&&番 is >=0 and <動態の率.産む幅;
    }
}

/// <summary>その月に亡くなる人を、年齢と性別の率で決める。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(産む人を決める))]
internal struct 亡くなる人を決める:ISystem {
    private ulong 種;

    public void Update(in 市 市)=>this.種=市.種;

    public void Update(Entity 人,in 身元 身元,in EventWriter<亡くなる> 知らせ,in State State){
        var 月=(int)State.FixedTick;
        var 見込み=決まり.率.死亡[身元.性][Math.Min(身元.年齢(月),動態の率.死亡の最高)];
        if(決まり.くじ(this.種,用途.死亡,身元.番号,月).整数(動態の率.目盛)<見込み){ 知らせ.Send(new(人)); }
    }
}

/// <summary>子を作り、母の家に入れる。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(亡くなる人を決める))]
internal struct 生まれる人を家に入れる:ISystem {
    private Entity 市の印;
    private 市 市;

    public void Update(Entity 自分,in 市 市){
        this.市の印=自分;
        this.市=市;
    }

    public void Update(in 生まれる 知らせ,ref State State){
        var 月=(int)State.FixedTick;
        var 母=State.World.身元を読む(知らせ.母);
        var 母の暮らし=State.World.暮らしを読む(知らせ.母);
        var 家=State.World.家を読む(母の暮らし.家);
        身元 子=new(){ 番号=this.市.次の番号++,父=-1,母=母.番号,生まれた月=月 };
        // 生まれる子は、男の方が少し多い（女 100 人に男 105 人）。
        if(決まり.くじ(this.市.種,用途.子の性別,子.番号,月).整数(205)>=105){ 子.性=1; }
        遺伝 父の遺伝;
        if(母の暮らし.相手!=default){
            子.父=State.World.身元を読む(母の暮らし.相手).番号;
            父の遺伝=State.World.遺伝を読む(母の暮らし.相手);
        }else{
            父の遺伝=決まり.遺伝.いない親(this.市.種,母.番号);
        }
        暮らし 子の暮らし=new(){ 家=母の暮らし.家,次の人=家.先頭の人,配偶=(byte)配偶.未婚,役=(byte)子の役((役)母の暮らし.役) };
        var 遺伝=決まり.遺伝.子(父の遺伝,State.World.遺伝を読む(知らせ.母),new(this.市.種,用途.子の遺伝,(ulong)子.番号));
        家.先頭の人=State.World.CreateDeferred(子,子の暮らし,new 出産{ 最後の月=出産.なし },遺伝);
        家.人数++;
        State.World.書く(母の暮らし.家,家);
        if(母の暮らし.役==(byte)役.ひとり){
            母の暮らし.役=(byte)役.ひとり親;
            State.World.書く(知らせ.母,母の暮らし);
        }
        if(!State.World.TryGetComponent(this.市.最後の記録,out 月の記録 記録)||記録.月!=月){ throw new InvalidOperationException("今月の記録がない"); }
        this.市.人口++;
        記録.出生++;
        記録.人口=this.市.人口;
        if(母の暮らし.配偶!=(byte)配偶.有配偶){ 記録.有配偶でない母の出生++; }
        if(子.父<0){ 記録.父の分からない出生++; }
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
    }

    private static 役 子の役(役 母){
        return 母 switch{
            役.妻 or 役.ひとり親 or 役.ひとり=>役.子,
            役.非親族=>役.非親族,
            役.施設=>役.施設,
            _=>役.ほかの親族,
        };
    }
}

/// <summary>
/// 亡くなった人を家から外し、家系の記録を残す。生まれた子が World に入った後で動くように、次の区切りに置く。
/// </summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct 亡くなった人を家から外す:ISystem {
    private readonly record struct 同居(Entity 印,身元 身元,暮らし 暮らし);

    private Entity 市の印;
    private 市 市;
    private List<同居>?残り;

    public void Update(Entity 自分,in 市 市){
        this.市の印=自分;
        this.市=市;
        this.残り??=[];
    }

    public void Update(in 亡くなる 知らせ,ref State State){
        var 月=(int)State.FixedTick;
        var 身元=State.World.身元を読む(知らせ.人);
        var 暮らし=State.World.暮らしを読む(知らせ.人);
        var 家=State.World.家を読む(暮らし.家);
        this.残り!.Clear();
        for(var 印=家.先頭の人;印!=default;){
            var 一人=State.World.暮らしを読む(印);
            if(印!=知らせ.人){ this.残り.Add(new(印,State.World.身元を読む(印),一人)); }
            印=一人.次の人;
        }
        家.人数--;
        if(this.残り.Count!=家.人数){ throw new InvalidOperationException($"家 {家.番号} の人数が合わない"); }
        if(家.人数==0){
            State.World.DestroyDeferred(暮らし.家,ref State);
        }else{
            this.家を整える(身元,暮らし,ref 家,月);
            家.先頭の人=this.残り[0].印;
            for(var 番=0;番<this.残り.Count;番++){
                var 一人=this.残り[番].暮らし;
                一人.次の人=default;
                if(番+1<this.残り.Count){ 一人.次の人=this.残り[番+1].印; }
                State.World.書く(this.残り[番].印,一人);
            }
            State.World.書く(暮らし.家,家);
        }
        if(!State.World.TryGetComponent(this.市.最後の記録,out 月の記録 記録)||記録.月!=月){ throw new InvalidOperationException("今月の記録がない"); }
        this.市.人口--;
        this.市.最後の故人=State.World.CreateDeferred(new 故人{ 身元=身元,亡くなった月=月,前=this.市.最後の故人 });
        記録.死亡++;
        記録.人口=this.市.人口;
        State.World.書く(this.市.最後の記録,記録);
        State.World.書く(this.市の印,this.市);
        State.World.DestroyDeferred(知らせ.人,ref State);
    }

    /// <summary>残った人の、配偶関係、世帯主、立場を決め直す。</summary>
    private void 家を整える(in 身元 故人,in 暮らし 前,ref 家 家,int 月){
        var 相手=-1;
        var 最年長=0;
        for(var 番=0;番<this.残り!.Count;番++){
            var 一人=this.残り[番];
            if(一人.印==前.相手){ 相手=番; }
            if(一人.身元.生まれた月<this.残り[最年長].身元.生まれた月){ 最年長=番; }
        }
        if(相手>=0){ this.変える(相手,static 値=>値 with{ 相手=default,配偶=(byte)配偶.死別 }); }
        if(!家.施設&&this.残り[最年長].身元.年齢(月)<18){
            // 引き取る親族は、まだ住民の中から探せない。
            家.施設=true;
            this.市.子だけになった家++;
            this.全員の役(役.施設);
            for(var 番=0;番<this.残り.Count;番++){ this.変える(番,static 値=>値 with{ 世帯主=false }); }
            return;
        }
        if(家.施設){ return; }
        if(前.世帯主){
            var 次=最年長;
            if(相手>=0){ 次=相手; }
            this.変える(次,static 値=>値 with{ 世帯主=true });
        }
        if(this.残り.Count==1){
            this.全員の役(役.ひとり);
            return;
        }
        var 立場=(役)前.役;
        if(立場 is 役.夫 or 役.妻){
            this.夫婦の片方がいなくなった(相手);
        }else if(立場==役.ひとり親){
            // 子だけが残った家は、きょうだいの家になる。
            for(var 番=0;番<this.残り.Count;番++){
                if(this.残り[番].暮らし.役==(byte)役.子){ this.変える(番,static 値=>値 with{ 役=(byte)役.きょうだい }); }
            }
        }else if(this.残り.Count(static 一人=>一人.暮らし.役==(byte)役.子)==0){
            // 子が先に亡くなり、ひとり親とほかの人が残った家。
            for(var 番=0;番<this.残り.Count;番++){
                if(this.残り[番].暮らし.役==(byte)役.ひとり親){ this.変える(番,static 値=>値 with{ 役=(byte)役.ほかの親族 }); }
            }
        }
    }

    private void 夫婦の片方がいなくなった(int 相手){
        if(相手<0){ throw new InvalidOperationException("夫か妻なのに、相手が家にいない"); }
        // 同居の親が夫婦でそろっていれば、親の夫婦が家の中心になる。
        var 親=this.残り!.FindIndex(static 一人=>一人.暮らし.役==(byte)役.親&&一人.暮らし.相手!=default);
        if(親>=0){
            var 親の印=this.残り[親].暮らし.相手;
            var 親の相手=this.残り.FindIndex(一人=>一人.印==親の印);
            var (甲,乙)=(this.残り[親].身元,this.残り[親の相手].身元);
            for(var 番=0;番<this.残り.Count;番++){
                var 一人=this.残り[番];
                var 次=(役)一人.暮らし.役;
                if(番==親||番==親の相手){
                    次=(役)((int)役.夫+一人.身元.性);
                }else if(次==役.非親族){
                    次=役.非親族;
                }else if(甲.番号==一人.身元.父||甲.番号==一人.身元.母||乙.番号==一人.身元.父||乙.番号==一人.身元.母){
                    次=役.子;
                }else{
                    次=役.ほかの親族;
                }
                this.変える(番,値=>値 with{ 役=(byte)次 });
            }
            return;
        }
        var 子がいる=this.残り.Exists(static 一人=>一人.暮らし.役==(byte)役.子);
        var ひとり親=this.残り.FindIndex(static 一人=>一人.暮らし.役==(byte)役.親);
        if(!子がいる&&ひとり親>=0&&(this.残り[相手].身元.父==this.残り[ひとり親].身元.番号||this.残り[相手].身元.母==this.残り[ひとり親].身元.番号)){
            // 残った人が、実の親と 2 人で暮らす形になる。
            this.変える(相手,static 値=>値 with{ 役=(byte)役.子 });
            this.変える(ひとり親,static 値=>値 with{ 役=(byte)役.ひとり親 });
            return;
        }
        var 残った人の役=役.ほかの親族;
        if(子がいる){ 残った人の役=役.ひとり親; }
        this.変える(相手,値=>値 with{ 役=(byte)残った人の役 });
    }

    private void 全員の役(役 役){
        for(var 番=0;番<this.残り!.Count;番++){ this.変える(番,値=>値 with{ 役=(byte)役 }); }
    }

    private void 変える(int 番,Func<暮らし,暮らし>直す)=>this.残り![番]=this.残り[番] with{ 暮らし=直す(this.残り[番].暮らし) };
}

/// <summary>次の月の記録を先に作っておく。出生も死亡もない月も、記録に残る。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct 次の月の記録を作る:ISystem {
    public void Update(ref 市 市,ref State State){
        市.最後の記録=State.World.CreateDeferred(new 月の記録{ 月=(int)State.FixedTick+1,人口=市.人口,前=市.最後の記録 });
    }
}

/// <summary>使う部品の組を宣言する。</summary>
internal struct 住民の形:ISystem {
    public void Spawn(ref 身元 身元,ref 暮らし 暮らし,ref 出産 出産,ref 遺伝 遺伝){}
    public void Spawn(ref 家 家){}
    public void Spawn(ref 市 市){}
    public void Spawn(ref 故人 故人){}
    public void Spawn(ref 月の記録 記録){}
}
