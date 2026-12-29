namespace 人工人間;

/// <summary>
/// 比べる基準になる、単純な作り方。これに勝てない作り方は意味がない。
/// 世帯は家族の種類と人数の割合から引く。夫と妻の年齢は、別々に引く。学歴、仕事、所得は、性別と年齢だけから引く。住む町は、世帯の数だけから引く。
/// 引いた家族があり得ない年齢の組なら、同じ世帯を引き直す。
/// </summary>
internal sealed class 単純な作り方 {
    private enum 用途:ulong { 世帯の型=1,世帯の中身=2 }

    private const int 引き直しの上限=10_000;
    private readonly 人口の統計 統計;
    private readonly くじ 型;
    private readonly くじ 年齢と性;
    private readonly くじ 高齢;
    private readonly くじ 大人;
    /// <summary>［性］［配偶関係］。1 歳ごと。</summary>
    private readonly くじ[][]年齢のくじ;
    private readonly くじ 未婚の人;
    private readonly くじ ひとりになった親の性;
    /// <summary>［性］［年齢］。結婚しているかどうか。</summary>
    private readonly くじ?[][]配偶のくじ;
    private readonly くじ?[][]学歴のくじ;
    /// <summary>［性］［年齢］［在学か］。</summary>
    private readonly くじ?[][][]働きのくじ;
    private readonly くじ?[][]産業のくじ;
    private readonly くじ?[][]所得のくじ;
    private readonly くじ 町の世帯;
    private readonly くじ 町の人;

    internal 単純な作り方(人口の統計 統計){
        this.統計=統計;
        this.型=new([..統計.人数と種類.SelectMany(static 行=>行)]);
        this.年齢と性=new([..統計.年齢.SelectMany(static 行=>行)]);
        this.高齢=new([..統計.年齢.SelectMany(static 行=>行.Select(static (数,齢)=>切る(数,齢>=65)))]);
        this.大人=new([..統計.年齢.SelectMany(static 行=>行.Select(static (数,齢)=>切る(数,齢>=18)))]);
        double[]配偶の人(int 性,int 種)=>[..統計.年齢[性].Select((数,齢)=>{
            var 区=統計.配偶の区切り.位置(齢);
            if(区<0){ return 切る(数,種==0); }
            var 行=統計.配偶関係[性][区];
            return 切る(数*行[種]/行.Sum(),種==0||あり得ない物.結婚できる(性,齢));
        })];
        this.年齢のくじ=[..Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,4).Select(種=>new くじ(配偶の人(性,種))).ToArray())];
        this.未婚の人=new([..配偶の人(0,0),..配偶の人(1,0)]);
        this.ひとりになった親の性=new([配偶の人(0,2).Sum(),配偶の人(1,2).Sum()]);
        this.配偶のくじ=歳ごと((性,齢)=>[..Enumerable.Range(0,4).Select(種=>配偶の人(性,種)[齢])]);
        this.学歴のくじ=歳ごと((性,齢)=>{
            if(齢<15){ return []; }
            var 行=統計.学歴[性][統計.学歴の区切り.位置(齢)];
            return [..行.Select((数,種)=>切る(数,齢>=あり得ない物.学歴の最低((学歴)種)))];
        });
        this.働きのくじ=[..Enumerable.Range(0,2).Select(在学=>歳ごと((性,齢)=>{
            if(齢<15){ return []; }
            var 行=統計.働き[性][統計.働きの区切り.位置(齢)];
            double[]重み=[..行.Select((数,種)=>切る(数,(種 is (int)人工人間.働き.通学 or (int)人工人間.働き.通学のかたわら仕事)==(在学==1)))];
            // 学校にいる人が表に 1 人もいない年齢では、通学だけとする。
            if(在学==1&&重み.Sum()<=0){ 重み[(int)人工人間.働き.通学]=1; }
            return 重み;
        }))];
        this.産業のくじ=歳ごと((性,齢)=>{
            if(齢<15){ return []; }
            return 統計.産業[性][統計.産業の区切り.位置(齢)];
        });
        this.所得のくじ=歳ごと((性,齢)=>{
            if(齢<15){ return []; }
            return 統計.所得[性][統計.所得の区切り.位置(齢)];
        });
        this.町の世帯=new(統計.町の世帯);
        this.町の人=new(統計.町の人);
    }

    private static double 切る(double 数,bool 残す){
        if(残す){ return 数; }
        return 0;
    }

    private static くじ?[][]歳ごと(Func<int,int,double[]>重み)=>[..Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,人口の統計.最高年齢+1).Select(齢=>{
        var 値=重み(性,齢);
        if(値.Sum()<=0){ return null; }
        return new くじ(値);
    }).ToArray())];

    /// <summary>統計と同じ人数の住民を作る。同じ種からは、いつも同じ住民ができる。</summary>
    internal 人口 作る(ulong 種)=>this.作る(種,this.統計.総人口);

    internal 人口 作る(ulong 種,int 総人口){
        var 施設の人=(int)((long)this.統計.施設の人*総人口/this.統計.総人口);
        List<世帯>世帯=[];
        List<byte>種類=[];
        乱数 型の乱数=new(種,(ulong)用途.世帯の型,0);
        var 始め=0;
        while(始め<総人口-施設の人){
            var 番=this.型.引く(ref 型の乱数);
            var 人数=番/家族の種類.数+1;
            if(人数==7&&型の乱数.整数(1000)<(this.統計.七人以上の平均-7)*1000){ 人数=8; }
            // 最後の世帯は、残りの人数に収まるまで引き直す。
            if(始め+人数>総人口-施設の人){ continue; }
            世帯.Add(new(){ 始め=始め,人数=人数 });
            種類.Add((byte)(番%家族の種類.数));
            始め+=人数;
        }
        var 普通=世帯.Count;
        for(;始め<総人口;始め++){ 世帯.Add(new(){ 始め=始め,人数=1,施設=true }); }
        人口 人口=new(new 人[総人口],[..世帯]);
        // 世帯ごとに別の乱数の列を使うので、並べて作っても結果は同じになる。
        Parallel.For(0,人口.世帯.Length,番号=>{
            乱数 乱数=new(種,(ulong)用途.世帯の中身,(ulong)番号);
            if(番号<普通){
                人口.世帯[番号].町=(short)this.町の世帯.引く(ref 乱数);
                this.家族を作る(人口,番号,種類[番号],ref 乱数);
            }else{
                人口.世帯[番号].町=(short)this.町の人.引く(ref 乱数);
                ref var 人=ref 人口.人[人口.世帯[番号].始め];
                人=this.だれか(役.施設,this.高齢,ref 乱数);
            }
            foreach(ref var 人 in 人口.家族(番号)){
                人.世帯=番号;
                this.仕事を決める(ref 人,ref 乱数);
            }
        });
        return 人口;
    }

    private static 人 新しい人(役 役,int 性,int 年齢)=>new(){ 役=役,性=(byte)性,年齢=(byte)年齢,相手=-1,父=-1,母=-1 };

    /// <summary>性別、年齢を引き、配偶関係を年齢から引く。結婚していて相手が家にいない人は、別居とする。</summary>
    private 人 だれか(役 役,くじ くじ,ref 乱数 乱数){
        var 番=くじ.引く(ref 乱数);
        var 人=新しい人(役,番/(人口の統計.最高年齢+1),番%(人口の統計.最高年齢+1));
        人.配偶=(配偶)this.配偶のくじ[人.性][人.年齢]!.引く(ref 乱数);
        人.別居=人.配偶==人工人間.配偶.有配偶;
        return 人;
    }

    private void 家族を作る(人口 人口,int 番号,int 種類,ref 乱数 乱数){
        for(var 回=0;回<引き直しの上限;回++){
            if(this.家族を引く(人口.家族(番号),人口.世帯[番号].始め,種類,ref 乱数)){ return; }
        }
        throw new InvalidOperationException($"{家族の種類.名[種類]}、{人口.世帯[番号].人数} 人の世帯が作れない");
    }

    /// <summary>1 回引く。あり得ない年齢の組になったら false。</summary>
    private bool 家族を引く(Span<人>家族,int 始め,int 種類,ref 乱数 乱数){
        var 数=0;
        if(種類<=家族の種類.夫婦と子||種類 is >=家族の種類.夫婦と両親 and <=家族の種類.夫婦と子と親とほか){
            家族[数++]=新しい人(役.夫,0,this.年齢のくじ[0][(int)配偶.有配偶].引く(ref 乱数));
            家族[数++]=新しい人(役.妻,1,this.年齢のくじ[1][(int)配偶.有配偶].引く(ref 乱数));
            結ぶ(家族,始め,0,1);
            家族[0].世帯主=true;
            // 1 組の親の人数。親とほかの親族がいる種類では、ひとり親とする。
            var 親=0;
            if(種類 is 家族の種類.夫婦と両親 or 家族の種類.夫婦と子と両親){
                親=2;
            }else if(種類 is 家族の種類.夫婦とひとり親 or 家族の種類.夫婦と子とひとり親 or 家族の種類.夫婦と親とほか or 家族の種類.夫婦と子と親とほか){
                親=1;
            }
            if(親==2){
                家族[数++]=新しい人(役.親,0,this.年齢のくじ[0][(int)配偶.有配偶].引く(ref 乱数));
                家族[数++]=新しい人(役.親,1,this.年齢のくじ[1][(int)配偶.有配偶].引く(ref 乱数));
                結ぶ(家族,始め,2,3);
                家族[0].父=始め+2;
                家族[0].母=始め+3;
            }else if(親==1){
                var 性=this.ひとりになった親の性.引く(ref 乱数);
                家族[数]=新しい人(役.親,性,this.年齢のくじ[性][(int)配偶.死別].引く(ref 乱数));
                家族[数].配偶=配偶.死別;
                if(性==0){
                    家族[0].父=始め+数;
                }else{
                    家族[0].母=始め+数;
                }
                数++;
            }
            var ほか=0;
            if(種類 is >=家族の種類.夫婦とほか and <=家族の種類.夫婦と子と親とほか){ ほか=1; }
            if(種類 is 家族の種類.夫婦とほか or 家族の種類.夫婦と親とほか){ ほか=家族.Length-数; }
            for(;ほか>0;ほか--){ 家族[数++]=this.だれか(役.ほかの親族,this.年齢と性,ref 乱数); }
            while(数<家族.Length){ 家族[数++]=this.子を引く(始め,始め+1,ref 乱数); }
        }else if(種類 is 家族の種類.男親と子 or 家族の種類.女親と子){
            var 性=種類-家族の種類.男親と子;
            var 種=配偶.死別;
            if(乱数.整数(2)==0){ 種=配偶.離別; }
            家族[数]=新しい人(役.ひとり親,性,this.年齢のくじ[性][(int)種].引く(ref 乱数));
            家族[数].配偶=種;
            家族[数++].世帯主=true;
            while(数<家族.Length){
                if(性==0){
                    家族[数++]=this.子を引く(始め,-1,ref 乱数);
                }else{
                    家族[数++]=this.子を引く(-1,始め,ref 乱数);
                }
            }
        }else{
            var 役の名=種類 switch{
                家族の種類.きょうだいのみ=>役.きょうだい,
                家族の種類.非親族を含む=>役.非親族,
                家族の種類.ひとり=>役.ひとり,
                _=>役.ほかの親族,
            };
            家族[数++]=this.だれか(役の名,this.大人,ref 乱数);
            while(数<家族.Length){ 家族[数++]=this.だれか(役の名,this.年齢と性,ref 乱数); }
            家族[0].世帯主=true;
        }
        return あり得る(家族,始め);
    }

    private 人 子を引く(int 父,int 母,ref 乱数 乱数){
        var 番=this.未婚の人.引く(ref 乱数);
        var 人=新しい人(役.子,番/(人口の統計.最高年齢+1),番%(人口の統計.最高年齢+1));
        人.父=父;
        人.母=母;
        return 人;
    }

    private static void 結ぶ(Span<人>家族,int 始め,int 夫,int 妻){
        家族[夫].相手=始め+妻;
        家族[妻].相手=始め+夫;
        家族[夫].配偶=配偶.有配偶;
        家族[妻].配偶=配偶.有配偶;
    }

    private static bool あり得る(ReadOnlySpan<人>家族,int 始め){
        foreach(ref readonly var 人 in 家族){
            if(人.父>=0&&!あり得ない物.親になれる(0,家族[人.父-始め].年齢,人.年齢)||人.母>=0&&!あり得ない物.親になれる(1,家族[人.母-始め].年齢,人.年齢)){ return false; }
        }
        return true;
    }

    private void 仕事を決める(ref 人 人,ref 乱数 乱数){
        人.学歴=学歴.なし;
        人.働き=働き.なし;
        人.産業=人口.産業なし;
        if(人.年齢<15){ return; }
        人.学歴=(学歴)this.学歴のくじ[人.性][人.年齢]!.引く(ref 乱数);
        var 在学=0;
        if(人.学歴==学歴.在学){ 在学=1; }
        人.働き=(働き)this.働きのくじ[在学][人.性][人.年齢]!.引く(ref 乱数);
        if(!人.働く){ return; }
        人.産業=(byte)this.産業のくじ[人.性][人.年齢]!.引く(ref 乱数);
        人.年収=区切りから引く(this.所得のくじ[人.性][人.年齢]!.引く(ref 乱数),ref 乱数);
    }

    /// <summary>区切りの中は、どの額も同じ割合とする。上限のない区切りは、2,500 万円までとする。</summary>
    internal static int 区切りから引く(int 区,ref 乱数 乱数){
        var 下=人口の統計.所得の下限[区];
        var 上=2500;
        if(区+1<人口の統計.所得の数){ 上=人口の統計.所得の下限[区+1]; }
        return 下+乱数.整数(上-下);
    }
}
