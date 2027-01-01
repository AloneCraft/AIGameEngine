using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Simulation;

namespace 人工人間.社会;

/// <summary>
/// 学ぶ、働く、お金を、家ごとに進める。1 か月の流れは、数える → 家ごとに決めて払う → 席に応募した人を雇う、の順。
/// 互いの途中の決定は見ず、求人の数は前の月の値を使う。1 本で動かすので、家を回る順番で結果は変わらない（くじは人と月から決まる）。
/// </summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(亡くなる人を決める))]
internal struct 暮らしを決める:ISystem {
    private readonly record struct 応募した人(Entity 人,int 番号,int くじ);

    private Entity 市の印;
    private 市 市;
    private 月の記録 記録;
    private 筋書き? 筋書き;
    private 暮らしの決まり? 決まり;
    /// <summary>［産業］。今月の、人手の合計が始めの日と同じ時の席。</summary>
    private int[]? 席の目標;
    private int[]? 今の数;
    private int[]? 考える;
    private List<応募した人>[]? 応募;
    private List<(Entity 印,身元 身元,暮らし 暮らし,仕事 仕事,学び 学び)>? 家族;

    public void Update(Entity 自分,in 市 市,ref State State){
        this.市の印=自分;
        this.市=市;
        this.決まり=社会.決まり.版(市.版).暮らし;
        this.筋書き=社会.決まり.版(市.版).筋書き;
        var 率=社会.決まり.版(市.版).率;
        var 月=(int)State.FixedTick;
        this.考える=this.決まり.働くことを考える(率.働く見込みの動き(月),率.働く見込みの動き(月+12));
        this.席の目標=this.決まり.産業ごとの席(月);
        this.今の数??=new int[this.決まり.産業の数];
        Array.Clear(this.今の数);
        if(this.応募 is null){ this.応募=[..Enumerable.Range(0,this.決まり.産業の数).Select(static _=>new List<応募した人>())]; }
        foreach(var 一つ in this.応募){ 一つ.Clear(); }
        this.家族??=[];
        this.記録=State.World.月の記録を読む(市.最後の記録);
    }

    public void Update(Entity 印,in 家 家,ref 財布 財布,ref State State){
        var 月=(int)State.FixedTick;
        var 四月=月%12==6;
        this.家族!.Clear();
        if(家.人数==0){ return; }
        long 世帯の収入=0;
        var 小さい子=false;
        var 産んだ人=-1;
        var 子=0;
        for(var 次=家.先頭の人;次!=default;){
            var 暮らし=State.World.暮らしを読む(次);
            var 身元=State.World.身元を読む(次);
            var 仕事=State.World.仕事を読む(次);
            this.家族.Add((次,身元,暮らし,仕事,State.World.学びを読む(次)));
            世帯の収入+=仕事.月の収入+仕事.月の年金;
            小さい子|=身元.年齢(月)<6;
            if(暮らし.役==(byte)役.子){ 子++; }
            // 始めの日にもういた 0 歳の子の母は、始めの日の働き方に含まれている。
            if(身元.生まれた月>=0&&身元.生まれた月==月-1){ 産んだ人=身元.母; }
            次=暮らし.次の人;
        }
        var 手取り=世帯の収入*(お金の決まり.千-お金の決まり.仕事の負担)/お金の決まり.千;
        var 家族の学歴=0;
        foreach(var 一人 in this.家族){
            if((役)一人.暮らし.役 is 役.夫 or 役.妻 or 役.ひとり親){ 家族の学歴=Math.Max(家族の学歴,お金の決まり.学歴の段((学歴)一人.学び.学歴)); }
        }
        for(var 番=0;番<this.家族.Count;番++){
            var (人,身元,暮らし,仕事,学び)=this.家族[番];
            var 年齢=身元.年齢(月);
            var 前=仕事;
            var 理由=default(理由);
            if(四月){
                this.学ぶ(人,身元,年齢,月,ref 仕事,ref 学び,手取り/this.家族.Count,家族の学歴,ref 理由);
                if(仕事.状態==(byte)仕事の状態.学校){
                    var 通いのくじ=くじ(身元,月,用途.通いながら働く);
                    仕事.月の収入=this.決まり!.通いながらの収入(年齢,(学歴)学び.学歴,ref 通いのくじ);
                }
            }
            if(年齢>=暮らしの決まり.年金の年齢&&仕事.月の年金==0){
                var 最後=仕事.最後の収入;
                if(仕事.状態==(byte)仕事の状態.働く){ 最後=仕事.月の収入; }
                仕事.月の年金=お金の決まり.月の年金(最後);
            }else if(年齢==暮らしの決まり.年金の年齢&&身元.年齢(月-1)<年齢){
                // 65 歳前から受け取っていたのは、報酬に比例する分だけである。基礎の部分は 65 歳から始まる。
                仕事.月の年金+=お金の決まり.基礎年金/12;
            }
            var 世話=小さい子&&暮らしの決まり.世話をする人((役)暮らし.役,仕事.月の収入,相手の収入(暮らし));
            var 差=暮らしの決まり.働く見込み(年齢,手取り,this.家族.Count,仕事.月の年金>0,世話)+this.決まり!.働く側の定数[お金の決まり.年齢の段(年齢)];
            if(世話){
                // 世話をする人が働くかには、伝統の値と、保育の使いやすさ（筋書き）が効く。性別には掛けない［Society の制約］。
                差-=State.World.価値観を読む(人).伝統/2+this.筋書き!.保育の重さ-決め方.一;
            }
            this.働く(身元,年齢,月,差,世話&&身元.番号==産んだ人,子<=1,ref 仕事,ref 理由);
            if(仕事.状態==(byte)仕事の状態.働く){ this.今の数![仕事.産業]++; }
            if(仕事.状態==(byte)仕事の状態.探す){ this.応募する(人,身元,年齢,月,学び,仕事); }
            if(前.状態==(byte)仕事の状態.働く&&仕事.状態!=(byte)仕事の状態.働く){
                仕事.最後の収入=前.月の収入;
                仕事.月の収入=0;
                this.記録.辞めた++;
            }
            this.数える(仕事);
            if(小さい子&&暮らし.役==(byte)役.妻&&暮らし.相手!=default){
                this.記録.小さい子の母++;
                if(仕事.状態==(byte)仕事の状態.働く){ this.記録.働く小さい子の母++; }
            }
            State.World.書く(人,仕事);
            State.World.書く(人,学び);
            if(理由.何!=(byte)決定.なし){ State.World.書く(人,理由); }
        }
        this.払う(ref 財布);
    }

    private readonly long 相手の収入(in 暮らし 暮らし){
        if(暮らし.相手==default){ return long.MaxValue; }
        foreach(var 一人 in this.家族!){
            if(一人.印==暮らし.相手){ return 一人.仕事.月の収入; }
        }
        return long.MaxValue;
    }

    /// <summary>4 月に、学校を出る人と、次に進む人を決める。</summary>
    private void 学ぶ(Entity 人,in 身元 身元,int 年齢,int 月,ref 仕事 仕事,ref 学び 学び,long 一人あたり,int 家族の学歴,ref 理由 理由){
        if(仕事.状態==(byte)仕事の状態.子ども){
            if(年齢<15){ return; }
            this.選ぶ学校(0,身元,月,ref 仕事,ref 学び,一人あたり,家族の学歴,ref 理由);
            return;
        }
        if(仕事.状態!=(byte)仕事の状態.学校||学び.卒業の月>月){ return; }
        switch((学校)学び.学校){
            case 学校.高校:
                学び.学歴=(byte)学歴.高校;
                this.選ぶ学校(1,身元,月,ref 仕事,ref 学び,一人あたり,家族の学歴,ref 理由);
                break;
            case 学校.大学:
                学び.学歴=(byte)学歴.大学;
                this.選ぶ学校(2,身元,月,ref 仕事,ref 学び,一人あたり,家族の学歴,ref 理由);
                break;
            case 学校.短大:
                学び.学歴=(byte)学歴.短大高専;
                this.学校を出る(月,ref 仕事,ref 学び);
                break;
            default:
                学び.学歴=(byte)学歴.大学院;
                this.学校を出る(月,ref 仕事,ref 学び);
                break;
        }
    }

    private void 選ぶ学校(int 決定,in 身元 身元,int 月,ref 仕事 仕事,ref 学び 学び,long 一人あたり,int 家族の学歴,ref 理由 理由){
        var 行き先=暮らしの決まり.学びの行き先[決定];
        Span<int>見込み=stackalloc int[行き先.Length];
        Span<bool>できる=stackalloc bool[行き先.Length];
        for(var 候補=0;候補<行き先.Length;候補++){
            見込み[候補]=this.決まり!.学ぶ見込み(決定,候補,一人あたり,家族の学歴);
            できる[候補]=true;
        }
        var 乱数=くじ(身元,月,用途.学ぶ);
        var 選んだ=決め方.選ぶ(見込み,できる,ref 乱数,out 理由);
        理由.何=(byte)((int)人工人間.決定.中学の後+決定);
        理由.月=月;
        // 最後の候補は、学校を出て働くこと。
        var 学校=暮らしの決まり.学校の番(行き先[選んだ]);
        if(選んだ==行き先.Length-1){
            if(決定==0){ 学び.学歴=(byte)学歴.中学校; }
            this.学校を出る(月,ref 仕事,ref 学び);
            return;
        }
        仕事.状態=(byte)仕事の状態.学校;
        仕事.始めた月=月;
        学び.学校=(byte)(学校+1);
        学び.卒業の月=月+12*暮らしの決まり.学ぶ年[学校];
    }

    private void 学校を出る(int 月,ref 仕事 仕事,ref 学び 学び){
        学び.学校=(byte)社会.学校.なし;
        仕事.状態=(byte)仕事の状態.探す;
        仕事.月の収入=0;
        仕事.始めた月=月;
    }

    /// <summary>働く人、探す人、家にいる人が、それぞれ気づいた時に考える。</summary>
    private void 働く(in 身元 身元,int 年齢,int 月,int 差,bool 出産の後,bool 初めて,ref 仕事 仕事,ref 理由 理由){
        if(仕事.状態 is (byte)仕事の状態.子ども or (byte)仕事の状態.学校){ return; }
        var 段=お金の決まり.年齢の段(年齢);
        var 乱数=くじ(身元,月,用途.働く);
        var 気づく=乱数.整数(暮らしの決まり.目盛);
        var 状態=(仕事の状態)仕事.状態;
        if(年齢>暮らしの決まり.働く最高){
            if(状態!=仕事の状態.家にいる){ this.変える(ref 仕事,仕事の状態.家にいる,月); }
            return;
        }
        Span<bool>できる=[true,true];
        Span<int>見込み=[差,0];
        決定 何=決定.なし;
        if(出産の後&&状態 is 仕事の状態.働く or 仕事の状態.探す){
            乱数=くじ(身元,月,用途.出産の後の仕事);
            見込み[0]=this.決まり!.続ける見込み(差,年齢,初めて);
            何=決定.出産の後の仕事;
        }else if(状態==仕事の状態.働く){
            var 定年=仕事.主に仕事&&(年齢==暮らしの決まり.定年||年齢==暮らしの決まり.年金の年齢)&&身元.年齢(月-1)<年齢;
            if(定年){
                何=決定.定年;
            }else if(気づく<暮らしの決まり.仕事が終わる[段]){
                何=決定.仕事が終わる;
            }
        }else if(状態==仕事の状態.探す){
            if(月-仕事.始めた月>=暮らしの決まり.考え直す月&&(月-仕事.始めた月)%暮らしの決まり.考え直す月==0){ 何=決定.探し続けるか; }
        }else if(気づく<this.考える![身元.性*お金の決まり.年齢の区切り+段]){
            何=決定.働き始めるか;
        }
        if(何==決定.なし){ return; }
        // 今のままでいる候補に、変えたがらなさを足す。定年と探し続けるかは「働く側」、働き始めるかは「家にいる側」が今のまま。
        if(何 is 決定.定年 or 決定.探し続けるか){ 見込み[0]+=暮らしの決まり.変えたがらなさ; }
        if(何==決定.働き始めるか){ 見込み[1]+=暮らしの決まり.変えたがらなさ; }
        var 選んだ=決め方.選ぶ(見込み,できる,ref 乱数,out 理由);
        理由.何=(byte)何;
        理由.月=月;
        switch(何){
            case 決定.定年 when 選んだ==0:
                仕事.月の収入=(int)((long)仕事.月の収入*暮らしの決まり.定年の後/お金の決まり.千);
                break;
            case 決定.定年 or 決定.探し続けるか or 決定.出産の後の仕事 when 選んだ==1:
                this.変える(ref 仕事,仕事の状態.家にいる,月);
                break;
            case 決定.仕事が終わる:
                if(選んだ==0){
                    this.変える(ref 仕事,仕事の状態.探す,月);
                }else{
                    this.変える(ref 仕事,仕事の状態.家にいる,月);
                }
                break;
            case 決定.働き始めるか when 選んだ==0:
                this.変える(ref 仕事,仕事の状態.探す,月);
                break;
        }
    }

    private void 変える(ref 仕事 仕事,仕事の状態 状態,int 月){
        仕事.状態=(byte)状態;
        仕事.始めた月=月;
    }

    /// <summary>探す人は、どの産業に応募するかを、収入の見込みと、前の仕事との近さで選ぶ。</summary>
    private void 応募する(Entity 人,in 身元 身元,int 年齢,int 月,in 学び 学び,in 仕事 仕事){
        var 数=this.決まり!.産業の数;
        Span<int>見込み=stackalloc int[決め方.最多];
        Span<bool>できる=stackalloc bool[決め方.最多];
        見込み=見込み[..Math.Min(数,決め方.最多)];
        できる=できる[..見込み.Length];
        var 段=お金の決まり.学歴の段((学歴)学び.学歴);
        // 候補は、前の産業と、収入の見込みの高い順の数個。全部の産業を比べない。
        var 始め=(身元.番号+月)%数;
        for(var 番=0;番<見込み.Length;番++){
            var 産業=(始め+番)%数;
            if(番==0&&仕事.産業<数){ 産業=仕事.産業; }
            見込み[番]=(int)Math.Round(this.決まり.お金.対数(年齢,段,true,産業)*決め方.一);
            if(産業==仕事.産業){ 見込み[番]+=決め方.一; }
            できる[番]=true;
        }
        var 乱数=くじ(身元,月,用途.応募);
        var 選んだ=決め方.選ぶ(見込み,できる,ref 乱数,out _);
        var 先=(始め+選んだ)%数;
        if(選んだ==0&&仕事.産業<数){ 先=仕事.産業; }
        this.応募![先].Add(new(人,身元.番号,乱数.整数(int.MaxValue)));
    }

    private void 数える(in 仕事 仕事){
        switch((仕事の状態)仕事.状態){
            case 仕事の状態.働く:
                this.記録.働く++;
                break;
            case 仕事の状態.探す:
                this.記録.探す++;
                break;
            case 仕事の状態.家にいる:
                this.記録.家にいる++;
                break;
            case 仕事の状態.学校:
                this.記録.学校++;
                break;
        }
    }

    /// <summary>収入、年金、税、使ったお金を、家と会社と市の外の間で動かす。だれかの支払いは、必ずだれかの受け取りになる。</summary>
    private void 払う(ref 財布 財布){
        long 収入=0;
        long 年金=0;
        foreach(var 一人 in this.家族!){
            収入+=一人.仕事.月の収入;
            年金+=一人.仕事.月の年金;
        }
        var 税=収入*お金の決まり.仕事の負担/お金の決まり.千+年金*お金の決まり.年金の負担/お金の決まり.千;
        var 手取り=収入+年金-税;
        var 使う=お金の決まり.使う額(手取り,this.家族.Count);
        財布.残高+=手取り-使う;
        if(財布.残高<0){
            // 足りない分は借りる。借りた額も、市の外から入ったお金として数える。
            財布.借り入れ-=財布.残高;
            財布.残高=0;
        }else if(財布.借り入れ>0){
            var 返す=Math.Min(財布.借り入れ,財布.残高);
            財布.借り入れ-=返す;
            財布.残高-=返す;
        }
        var 市の中=使う*お金の決まり.市の中で使う割合/お金の決まり.千;
        this.市.会社+=市の中-収入;
        this.市.外+=税-年金+(使う-市の中);
        this.記録.仕事の収入+=収入;
        this.記録.年金+=年金;
        this.記録.税と保険+=税;
        this.記録.使った+=使う;
    }

    /// <summary>席の空きに、応募した人をくじの順に入れる。会社のまとまりの残高は、市の外への売り上げで 0 に戻す［仮定］。</summary>
    public void Update(ref 産業の席 席,ref State State){
        var 月=(int)State.FixedTick;
        席.目標=this.席の目標![席.産業];
        var 並び=this.応募![席.産業];
        並び.Sort(static (甲,乙)=>{
            var 比べ=甲.くじ.CompareTo(乙.くじ);
            if(比べ!=0){ return 比べ; }
            return 甲.番号.CompareTo(乙.番号);
        });
        var 空き=Math.Min(this.決まり!.席の数(席.目標,this.記録.働く+this.記録.探す)-this.今の数![席.産業],並び.Count);
        var 雇った=0;
        for(var 番=0;番<並び.Count&&雇った<空き;番++){
            var 人=並び[番].人;
            var 仕事=State.World.仕事を読む(人);
            var 身元=State.World.身元を読む(人);
            if(仕事.前科){
                var 断るくじ=くじ(身元,月,用途.前科の不採用);
                if(断るくじ.整数(1000)<犯罪の決まり.不採用の割合){ continue; }
            }
            雇った++;
            var 学び=State.World.学びを読む(人);
            var 年齢=身元.年齢(月);
            var 乱数=くじ(身元,月,用途.収入);
            仕事.状態=(byte)仕事の状態.働く;
            仕事.産業=席.産業;
            仕事.始めた月=月;
            var 雇われ方のくじ=くじ(身元,月,用途.雇われ方);
            仕事.主に仕事=this.決まり.主に働く(身元.性,年齢,ref 雇われ方のくじ);
            仕事.月の収入=犯罪の決まり.雇った時の収入(this.決まり.お金.月の収入(年齢,お金の決まり.学歴の段((学歴)学び.学歴),仕事.主に仕事,席.産業,ref 乱数),仕事.前科);
            State.World.書く(人,仕事);
            this.記録.探す--;
            this.記録.働く++;
            this.記録.雇われた++;
        }
    }

    public void Update(ref 市 市,ref State State){
        // 会社のまとまりの不足は、市の外への売り上げで埋める。
        this.市.外+=this.市.会社;
        this.市.会社=0;
        市.会社=this.市.会社;
        市.外=this.市.外;
        State.World.書く(市.最後の記録,this.記録);
    }

    private readonly 乱数 くじ(in 身元 身元,int 月,ulong 何)=>社会.決まり.くじ(this.市.種,何,身元.番号,月);
}
