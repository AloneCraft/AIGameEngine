namespace 人工人間;

/// <summary>
/// 本命の作り方の 1 段目。家族の種類と人数を表どおりに置き、年齢、性別、配偶関係、世帯主を少しずつ動かして、表に合わせる。
/// 動かすかどうかは、「表からの外れ」と「その家族らしさ」の和で決める。計算は整数だけで行うので、同じ種からは同じ住民ができる。
/// </summary>
internal sealed class 世帯を合わせる {
    private const int 歳=人口の統計.最高年齢+1;
    /// <summary>らしさ（自然対数）を整数で持つ時の目盛。</summary>
    private const int 目盛=1024;
    private const long ない=-(1L<<40);
    private const int 差の幅=120;
    private readonly 人口の統計 統計;
    private readonly 年齢の区切り 主の区切り;
    private readonly double[]目標の数;
    private readonly int 配偶の始め;
    private readonly int 主の始め;
    private readonly int 子の始め;
    private readonly int 夫婦の始め;
    /// <summary>［夫の年齢−妻の年齢］。</summary>
    private readonly long[]夫婦の差;
    /// <summary>［親の性］［子の年齢］［親子の年齢の差］。</summary>
    private readonly long[][][]親子の差;
    private readonly long[]きょうだいの差;
    private readonly long[]ほかの親族の差;
    private readonly long[]二人だけの差;
    private readonly long[]非親族の差;
    /// <summary>［役］［性］［年齢］［配偶関係］。</summary>
    private readonly long[][][][]配偶のらしさ;
    private readonly long[][]施設のらしさ;
    private readonly long[]受け入れ;
    private readonly (int 種類,int 人数,int 数)[]型;
    private readonly くじ[]世帯主のくじ;

    internal 世帯を合わせる(人口の統計 統計){
        this.統計=統計;
        this.主の区切り=目標.世帯主の区切り(統計);
        var 表=目標.使った表(統計).ToDictionary(static 表=>表.名,static 表=>表.目標);
        string[]使う=["性別と年齢（1歳ごと）","年齢と配偶関係","世帯主の年齢と家族の種類","夫婦の子の数と末の子の年齢","夫婦だけの世帯の夫と妻の年齢"];
        this.目標の数=[..使う.SelectMany(名=>表[名])];
        this.配偶の始め=表[使う[0]].Length;
        this.主の始め=this.配偶の始め+表[使う[1]].Length;
        this.子の始め=this.主の始め+表[使う[2]].Length;
        this.夫婦の始め=this.子の始め+表[使う[3]].Length;

        this.夫婦の差=差の表(static 差=>0.8*山(差,2,3)+0.2*山(差,4,7));
        this.きょうだいの差=差の表(static 差=>差 switch{ <0=>0,0=>0.01,1=>0.12,_=>0.35*山(差,2.5,1.6)*4+0.05*山(差,6,3) });
        this.ほかの親族の差=差の表(static 差=>0.75*山(差,56,7)+0.25*山(差,0,6));
        this.二人だけの差=差の表(static 差=>0.5*山(Math.Abs(差),28,6)+0.5*山(Math.Abs(差),56,8));
        this.非親族の差=差の表(static 差=>0.8*山(差,1,5)+0.2*山(差,0,20));
        this.親子の差=[..Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,歳).Select(子=>差の表(差=>{
            if(差<0||!あり得ない物.親になれる(性,差,0)){ return 0; }
            // 父は、母より平均で 2.5 歳上と置く。
            return 山(差,母の平均(2020-子)+(1-性)*2.5,4.8+(1-性)*0.7);
        })).ToArray())];
        this.配偶のらしさ=[..Enum.GetValues<役>().Select(役=>Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,歳).Select(齢=>this.配偶の割合(役,性,齢)).ToArray()).ToArray())];
        this.施設のらしさ=[..Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,歳).Select(齢=>{
            var 高齢=山(齢,82+性*5,7);
            var 若い=0.0;
            if(齢 is >=18 and <70){ 若い=1/52.0; }
            return 対数((0.35+0.3*性)*高齢+0.05*若い+0.0002);
        }).ToArray())];
        this.受け入れ=[..Enumerable.Range(0,4096).Select(static 番=>(long)Math.Round(-Math.Log((番+0.5)/4096)*目盛))];
        this.型=this.型の数();
        var 主=表[使う[2]];
        this.世帯主のくじ=[..Enumerable.Range(0,家族の種類.数).Select(種=>new くじ([..Enumerable.Range(0,主.Length/家族の種類.数).Select(行=>主[行*家族の種類.数+種])]))];
    }

    /// <summary>すべての出生をならした、母の年齢の全国の平均。おおよその値を置いた［仮定］。</summary>
    private static double 母の平均(int 年){
        (int 年,double 齢)[]点=[(1920,29.5),(1950,28.7),(1960,27.6),(1975,27.4),(1985,28.6),(1995,29.1),(2005,30.4),(2015,31.8),(2020,32.0)];
        for(var 番=1;番<点.Length;番++){
            if(年<=点[番].年){ return 点[番-1].齢+(点[番].齢-点[番-1].齢)*(年-点[番-1].年)/(点[番].年-点[番-1].年); }
        }
        return 点[^1].齢;
    }

    private static double 山(double 値,double 真ん中,double 幅){
        var 離れ=(値-真ん中)/幅;
        return Math.Exp(-離れ*離れ/2)/(幅*2.5066);
    }

    private static long 対数(double 重み){
        if(重み<=0){ return ない; }
        return (long)Math.Round(Math.Max(Math.Log(重み),-40)*目盛);
    }

    /// <summary>差が −差の幅 から +差の幅 までの表。</summary>
    private static long[]差の表(Func<int,double>重み)=>[..Enumerable.Range(-差の幅,差の幅*2+1).Select(差=>対数(重み(差)))];

    /// <summary>
    /// 相手が家にいない人の配偶関係。性別と年齢ごとの市の人数に、家の中の立場ごとの出やすさを掛ける。
    /// 立場ごとの出やすさは、市の値が見つからないので置いた［仮定］。取っておいた表は見ていない。
    /// </summary>
    private double 配偶の重み(役 役,int 性,int 齢,配偶 種){
        if(種!=配偶.未婚&&!あり得ない物.結婚できる(性,齢)){ return 0; }
        var 区=this.統計.配偶の区切り.位置(齢);
        if(区<0){ return 1; }
        var 市=this.統計.配偶関係[性][区][(int)種]+0.1;
        if(種==配偶.有配偶){ 市*=0.06; }
        double[]立場=役 switch{
            役.ひとり親=>[0.05,1.5,1.5,3],
            役.子=>[1,0.12,0.1,0.6],
            役.親=>[0,0.3,2,0.7],
            役.きょうだい=>[1,0.1,0.3,0.6],
            役.非親族=>[1,0.3,0.5,2],
            役.ほかの親族=>[1,0.4,1.2,1],
            役.施設=>[1,1.5,1.2,0.8],
            _=>[1,1,1,1],
        };
        // 単身で赴任した夫と離れて暮らす妻は、子と暮らすことが多い。
        if(種==配偶.有配偶&&性==1&&齢<65){
            if(役==役.ひとり親){
                市*=1.7;
            }else if(役==役.ひとり){
                市*=0.5;
            }
        }
        return 市*立場[(int)種];
    }

    /// <summary>4 つの合計を 1 にする。合計をそろえないと、人の多い年齢ばかりが選ばれる。</summary>
    private long[]配偶の割合(役 役,int 性,int 齢){
        double[]重み=[..Enumerable.Range(0,4).Select(種=>this.配偶の重み(役,性,齢,(配偶)種))];
        var 合計=重み.Sum();
        if(合計<=0){ return [ない,ない,ない,ない]; }
        return [..重み.Select(値=>対数(値/合計))];
    }

    /// <summary>家族の種類と人数の表を、整数の世帯の数へ直す。</summary>
    private (int,int,int)[]型の数(){
        var 目標=this.統計.人数と種類.SelectMany(static 行=>行).ToArray();
        var 数=割り振る(目標,this.統計.世帯の数);
        return [..数.Select(static (数,番)=>(番%家族の種類.数,番/家族の種類.数+1,数)).Where(static 組=>組.数>0)];
    }

    /// <summary>割合を保ったまま、合計がちょうど合う整数にする。端数の大きい順に 1 を足す。</summary>
    internal static int[]割り振る(double[]重み,int 合計){
        var 全部=重み.Sum();
        var 結果=new int[重み.Length];
        if(全部<=0){ return 結果; }
        double[]正確=[..重み.Select(値=>値/全部*合計)];
        for(var 番=0;番<結果.Length;番++){ 結果[番]=(int)Math.Floor(正確[番]); }
        var 残り=合計-結果.Sum();
        foreach(var 番 in Enumerable.Range(0,結果.Length).OrderByDescending(番=>正確[番]-結果[番]).ThenBy(static 番=>番).Take(残り)){ 結果[番]++; }
        return 結果;
    }

    private static 人 新しい人(役 役,int 性,int 年齢,int 番号)=>new(){ 役=役,性=(byte)性,年齢=(byte)Math.Clamp(年齢,0,人口の統計.最高年齢),世帯=番号,相手=-1,父=-1,母=-1 };

    /// <param name="回数">動かしてみる回数。</param>
    internal 人口 作る(ulong 種,int 回数){
        乱数 乱数=new(種,10,0);
        var 普通の人=this.統計.総人口-this.統計.施設の人;
        List<(int 種類,int 人数)>並び=[];
        foreach(var (種類,人数,数) in this.型){
            for(var 番=0;番<数;番++){ 並び.Add((種類,人数)); }
        }
        // 7 人以上の世帯に、残りの人を 1 人ずつ足す。子が 4 人以上の夫婦の数を超えないよう、ほかの親族のいる世帯から先に足す。
        var 余り=普通の人-並び.Sum(static 組=>組.人数);
        static int 足す順(int 種類)=>種類 switch{ 家族の種類.夫婦と子とほか or 家族の種類.夫婦と子と親とほか or 家族の種類.ほかの親族のみ or 家族の種類.夫婦と親とほか=>0,家族の種類.夫婦と子と両親=>2,_=>1 };
        var 大きい=Enumerable.Range(0,並び.Count).Where(番=>並び[番].人数==7).OrderBy(番=>足す順(並び[番].種類)).ToArray();
        if(余り<0||余り>0&&大きい.Length==0){ throw new InvalidDataException($"世帯の人数の合計が {-余り} 人多い"); }
        for(var 番=0;番<余り;番++){
            var 所=大きい[番%大きい.Length];
            並び[所]=(並び[所].種類,並び[所].人数+1);
        }
        var 世帯=new 世帯[並び.Count+this.統計.施設の人];
        var 種類の列=new int[世帯.Length];
        var 妻の親=new bool[世帯.Length];
        人口 人口=new(new 人[this.統計.総人口],世帯);
        var 始め=0;
        // 非親族のいる世帯のうち、夫婦もいる世帯の数。子のない夫婦と、子のいる夫婦。
        var (子なし,子あり)=(34,53);
        for(var 番号=0;番号<世帯.Length;番号++){
            if(番号>=並び.Count){
                世帯[番号]=new(){ 始め=始め,人数=1,施設=true };
                種類の列[番号]=-1;
                var 性=乱数.整数(3);
                人口.人[始め]=新しい人(役.施設,Math.Min(性,1),75+乱数.整数(20),番号);
                始め++;
                continue;
            }
            var (種類,人数)=並び[番号];
            世帯[番号]=new(){ 始め=始め,人数=人数 };
            種類の列[番号]=種類;
            妻の親[番号]=乱数.整数(5)==0;
            var 夫婦もいる=false;
            if(種類==家族の種類.非親族を含む&&人数==3&&子なし>0){
                子なし--;
                夫婦もいる=true;
            }else if(種類==家族の種類.非親族を含む&&人数>3&&子あり>0){
                子あり--;
                夫婦もいる=true;
            }
            var できた=false;
            for(var 回=0;回<100_000&&!できた;回++){
                this.置く(人口.家族(番号),始め,番号,種類,夫婦もいる,ref 乱数);
                できた=this.らしさ(人口.家族(番号),種類,妻の親[番号])>ない/2;
            }
            if(!できた){ throw new InvalidOperationException($"{家族の種類.名[種類]}、{人数} 人の世帯が作れない"); }
            始め+=人数;
        }
        this.動かす(人口,種類の列,妻の親,回数,ref 乱数);
        for(var 番号=0;番号<並び.Count;番号++){ 親を結ぶ(人口.家族(番号),世帯[番号].始め,種類の列[番号],妻の親[番号]); }
        foreach(ref var 人 in 人口.人.AsSpan()){ 人.別居=人.配偶==配偶.有配偶&&人.相手<0; }
        return 人口;
    }

    /// <summary>世帯主の年齢を表から引き、残りの人を、そこからおおよその差で置く。</summary>
    private void 置く(Span<人>家族,int 始め,int 番号,int 種類,bool 夫婦もいる,ref 乱数 乱数){
        var 番=this.世帯主のくじ[種類].引く(ref 乱数);
        var 主の性=番/this.主の区切り.数;
        var 主=this.主の区切り.下限[番%this.主の区切り.数]+乱数.整数(5);
        // おとなのいない家は作らない。世帯主の表は 5 歳ごとなので、15〜19 歳の世帯主は 18 歳以上から置き、動かす間に表へ合わせる。
        if(主<18){ 主=18; }
        var 数=0;
        if(夫婦もいる||種類<=家族の種類.夫婦と子||種類 is >=家族の種類.夫婦と両親 and <=家族の種類.夫婦と子と親とほか){
            var 夫=主;
            if(主の性==1){ 夫=主+乱数.整数(5); }
            // 高齢の世帯主は、同居の親であることが多い。
            if(種類 is >=家族の種類.夫婦と両親 and <=家族の種類.夫婦と子とひとり親&&主>=70){ 夫-=24+乱数.整数(8); }
            var 妻=夫-乱数.整数(6)+1;
            家族[数++]=新しい人(役.夫,0,夫,番号);
            家族[数++]=新しい人(役.妻,1,妻,番号);
            結ぶ(家族,始め,0,1);
            if(種類 is 家族の種類.夫婦と両親 or 家族の種類.夫婦と子と両親){
                家族[数++]=新しい人(役.親,0,夫+26+乱数.整数(8),番号);
                家族[数++]=新しい人(役.親,1,夫+22+乱数.整数(8),番号);
                結ぶ(家族,始め,2,3);
            }else if(種類 is 家族の種類.夫婦とひとり親 or 家族の種類.夫婦と子とひとり親 or 家族の種類.夫婦と親とほか or 家族の種類.夫婦と子と親とほか){
                家族[数]=新しい人(役.親,Math.Min(乱数.整数(5),1),夫+22+乱数.整数(8),番号);
                家族[数++].配偶=配偶.死別;
            }
            var ほか=0;
            var ほかの役=役.ほかの親族;
            if(種類 is 家族の種類.夫婦と子とほか or 家族の種類.夫婦と子と親とほか){ ほか=1; }
            if(種類 is 家族の種類.夫婦とほか or 家族の種類.夫婦と親とほか){ ほか=家族.Length-数; }
            if(夫婦もいる){
                ほか=1;
                ほかの役=役.非親族;
            }
            for(;ほか>0;ほか--){
                var 齢=妻-50-乱数.整数(12);
                if(齢<0){ 齢=妻-5+乱数.整数(10); }
                家族[数++]=新しい人(ほかの役,乱数.整数(2),齢,番号);
            }
            while(数<家族.Length){ 家族[数++]=新しい人(役.子,乱数.整数(2),妻-20-乱数.整数(18),番号); }
        }else if(種類 is 家族の種類.男親と子 or 家族の種類.女親と子){
            var 性=種類-家族の種類.男親と子;
            // 世帯主が親と違う性なら、世帯主は子である。
            if(主の性!=性){ 主+=24+乱数.整数(8); }
            家族[数]=新しい人(役.ひとり親,性,主,番号);
            家族[数++].配偶=配偶.離別;
            while(数<家族.Length){ 家族[数++]=新しい人(役.子,乱数.整数(2),主-20-乱数.整数(18),番号); }
        }else{
            var 役の名=種類 switch{
                家族の種類.きょうだいのみ=>役.きょうだい,
                家族の種類.非親族を含む=>役.非親族,
                家族の種類.ひとり=>役.ひとり,
                _=>役.ほかの親族,
            };
            家族[数++]=新しい人(役の名,主の性,主,番号);
            while(数<家族.Length){
                var 齢=主-4+乱数.整数(9);
                if(種類==家族の種類.ほかの親族のみ){
                    齢=主-24-乱数.整数(8);
                    if(数>=2){ 齢=家族[1].年齢-24-乱数.整数(10); }
                }
                家族[数++]=新しい人(役の名,乱数.整数(2),齢,番号);
            }
        }
        // 引いた世帯主に、性別と年齢が最も近い人を世帯主にする。
        var 最も=(離れ:int.MaxValue,番:0);
        for(var 位=0;位<家族.Length;位++){
            var 離れ=Math.Abs(家族[位].年齢-主)+Math.Abs(家族[位].性-主の性)*200;
            if(家族[位].年齢>=15&&離れ<最も.離れ){ 最も=(離れ,位); }
        }
        家族[最も.番].世帯主=true;
    }

    private static void 結ぶ(Span<人>家族,int 始め,int 夫,int 妻){
        家族[夫].相手=始め+妻;
        家族[妻].相手=始め+夫;
        家族[夫].配偶=配偶.有配偶;
        家族[妻].配偶=配偶.有配偶;
    }

    private static void 親を結ぶ(Span<人>家族,int 始め,int 種類,bool 妻の親){
        void 親にする(Span<人>全員,int 子,int 親){
            if(全員[親].性==0){
                全員[子].父=始め+親;
            }else{
                全員[子].母=始め+親;
            }
        }
        for(var 番=0;番<家族.Length;番++){
            if(家族[番].役==役.子){
                for(var 親=0;親<家族.Length;親++){
                    if(家族[親].役 is 役.夫 or 役.妻 or 役.ひとり親){ 親にする(家族,番,親); }
                }
            }else if(家族[番].役==役.親){
                var 子=0;
                if(妻の親){ 子=1; }
                親にする(家族,子,番);
            }else if(種類==家族の種類.ほかの親族のみ&&家族.Length>2&&番>0){
                親にする(家族,番,Math.Min(番-1,1));
            }
        }
    }

    /// <summary>その家族がどれくらいありそうか。あり得ない年齢の組なら、とても小さい値。</summary>
    private long らしさ(ReadOnlySpan<人>家族,int 種類,bool 妻の親){
        if(種類<0){ return this.施設のらしさ[家族[0].性][家族[0].年齢]+this.配偶のらしさ[(int)役.施設][家族[0].性][家族[0].年齢][(int)家族[0].配偶]; }
        long 和=0;
        Span<int>子の年齢=stackalloc int[家族.Length];
        var (子,夫,妻,ひとり親)=(0,-1,-1,-1);
        var おとな=false;
        for(var 番=0;番<家族.Length;番++){
            ref readonly var 人=ref 家族[番];
            おとな|=人.年齢>=18;
            if(人.相手<0){
                和+=this.配偶のらしさ[(int)人.役][人.性][人.年齢][(int)人.配偶];
            }else if(!あり得ない物.結婚できる(人.性,人.年齢)){
                return ない;
            }
            if(人.世帯主){
                if(人.年齢<15){ return ない; }
                和-=人.役 switch{ 役.妻=>3*目盛,役.親=>1*目盛,役.子=>5*目盛/2,_=>0 };
            }
            switch(人.役){
                case 役.夫:夫=番;break;
                case 役.妻:妻=番;break;
                case 役.ひとり親:ひとり親=番;break;
                case 役.子:子の年齢[子++]=人.年齢;break;
            }
        }
        if(!おとな){ return ない; }
        if(夫>=0){ 和+=this.夫婦の差[家族[夫].年齢-家族[妻].年齢+差の幅]; }
        子の年齢=子の年齢[..子];
        子の年齢.Sort();
        for(var 番=0;番<子;番++){
            if(番>0){ 和+=this.きょうだいの差[子の年齢[番]-子の年齢[番-1]+差の幅]; }
            if(妻>=0){
                和+=this.親子(1,家族[妻].年齢,子の年齢[番]);
                if(!あり得ない物.親になれる(0,家族[夫].年齢,子の年齢[番])){ return ない; }
            }else{
                和+=this.親子(家族[ひとり親].性,家族[ひとり親].年齢,子の年齢[番]);
            }
        }
        var 前の親=-1;
        for(var 番=0;番<家族.Length;番++){
            ref readonly var 人=ref 家族[番];
            if(人.役==役.親){
                var 本人=家族[夫].年齢;
                if(妻の親){ 本人=家族[妻].年齢; }
                和+=this.親子(人.性,人.年齢,本人);
                if(前の親>=0){ 和+=this.夫婦の差[家族[前の親].年齢-人.年齢+差の幅]; }
                前の親=番;
            }else if(人.役==役.ほかの親族&&妻>=0){
                和+=this.ほかの親族の差[家族[妻].年齢-人.年齢+差の幅];
                // 孫がいるなら、その親にあたる年齢の子もいるのが自然である。
                if(人.年齢<20&&子>0&&子の年齢[子-1]<人.年齢+18){ 和-=3*目盛; }
            }
        }
        if(種類==家族の種類.ほかの親族のみ){
            if(家族.Length==2){ return 和+this.二人だけの差[家族[0].年齢-家族[1].年齢+差の幅]; }
            for(var 番=1;番<家族.Length;番++){
                var 親=Math.Min(番-1,1);
                和+=this.親子(家族[親].性,家族[親].年齢,家族[番].年齢);
            }
        }else if(種類==家族の種類.きょうだいのみ){
            for(var 番=1;番<家族.Length;番++){ 和+=this.きょうだいの差[Math.Abs(家族[番].年齢-家族[0].年齢)+差の幅]; }
        }else if(種類==家族の種類.非親族を含む&&夫<0){
            for(var 番=1;番<家族.Length;番++){
                if(家族[番].年齢<15){ 和-=2*目盛; }
            }
            和+=this.非親族の差[家族[0].年齢-家族[1].年齢+差の幅];
            if(家族[0].性==家族[1].性){ 和-=17*目盛/10; }
        }
        return 和;
    }

    private long 親子(int 性,int 親,int 子)=>this.親子の差[性][子][親-子+差の幅];

    /// <summary>この世帯が入る表の欄を並べる。</summary>
    private int 欄(ReadOnlySpan<人>家族,int 種類,Span<int>先){
        var 数=0;
        var (夫,妻,子,末,形)=(-1,-1,0,int.MaxValue,0);
        for(var 番=0;番<家族.Length;番++){
            ref readonly var 人=ref 家族[番];
            先[数++]=人.性*歳+人.年齢;
            if(人.年齢>=15){ 先[数++]=this.配偶の始め+(人.性*this.統計.配偶の区切り.数+this.統計.配偶の区切り.位置(人.年齢))*4+(int)人.配偶; }
            if(種類<0){ continue; }
            if(人.世帯主){ 先[数++]=this.主の始め+(人.性*this.主の区切り.数+this.主の区切り.位置(人.年齢))*家族の種類.数+種類; }
            switch(人.役){
                case 役.夫:夫=番;break;
                case 役.妻:妻=番;break;
                case 役.子:
                    子++;
                    末=Math.Min(末,人.年齢);
                    break;
                case 役.親:形=1;break;
                default:
                    if(形==0){ 形=2; }
                    break;
            }
        }
        if(夫<0){ return 数; }
        if(子==0){
            先[数++]=this.子の始め+形;
        }else{
            先[数++]=this.子の始め+3+((Math.Min(子,4)-1)*8+目標.末の子の区切り(末))*3+形;
        }
        if(種類==家族の種類.夫婦のみ){ 先[数++]=this.夫婦の始め+目標.夫婦の年齢の区切り(家族[夫].年齢)*7+目標.夫婦の年齢の区切り(家族[妻].年齢); }
        return 数;
    }

    private void 動かす(人口 人口,int[]種類の列,bool[]妻の親,int 回数,ref 乱数 乱数){
        外れ 外れ=new(this.目標の数);
        Span<int>前の欄=stackalloc int[64];
        Span<int>後の欄=stackalloc int[64];
        Span<人>控え=new 人[32];
        for(var 番号=0;番号<人口.世帯.Length;番号++){
            var 数=this.欄(人口.家族(番号),種類の列[番号],前の欄);
            foreach(var 所 in 前の欄[..数]){ 外れ.足す(所); }
        }
        const int 段=40;
        for(var 段番=0;段番<段;段番++){
            // 初めは家族らしさを優先し、だんだん表に合わせる力を強くする。
            外れ.強さ(Math.Min(150,2*Math.Pow(1.18,段番)));
            for(var 回=0;回<回数/段;回++){
                var 位=乱数.整数(人口.人.Length);
                var 番号=人口.人[位].世帯;
                var 種類=種類の列[番号];
                var 家族=人口.家族(番号);
                家族.CopyTo(控え);
                if(!this.試す(家族,位-人口.世帯[番号].始め,種類,ref 乱数)){
                    控え[..家族.Length].CopyTo(家族);
                    continue;
                }
                var 今=this.らしさ(家族,種類,妻の親[番号]);
                if(今<=ない/2){
                    控え[..家族.Length].CopyTo(家族);
                    continue;
                }
                var 変化=this.らしさ(控え[..家族.Length],種類,妻の親[番号])-今;
                var 前の数=this.欄(控え[..家族.Length],種類,前の欄);
                var 後の数=this.欄(家族,種類,後の欄);
                foreach(var 所 in 前の欄[..前の数]){ 変化+=外れ.引く(所); }
                foreach(var 所 in 後の欄[..後の数]){ 変化+=外れ.足す(所); }
                if(変化<=this.受け入れ[乱数.整数(4096)]){ continue; }
                foreach(var 所 in 後の欄[..後の数]){ 外れ.引く(所); }
                foreach(var 所 in 前の欄[..前の数]){ 外れ.足す(所); }
                控え[..家族.Length].CopyTo(家族);
            }
        }
    }

    /// <summary>1 つだけ変えてみる。変える所がなければ false。</summary>
    private bool 試す(Span<人>家族,int 番,int 種類,ref 乱数 乱数){
        ref var 人=ref 家族[番];
        var 目=乱数.整数(100);
        if(目<62){
            var 幅=5;
            if(人.役 is 役.ひとり or 役.施設){ 幅=30; }
            var 差=1+乱数.整数(幅);
            if(乱数.整数(2)==0){ 差=-差; }
            if(目<45){ return ずらす(ref 人,差); }
            foreach(ref var 一人 in 家族){
                if(!ずらす(ref 一人,差)){ return false; }
            }
            return true;
        }
        if(目<76){
            if(人.相手>=0){ return false; }
            人.配偶=(配偶)(((int)人.配偶+1+乱数.整数(3))%4);
            return true;
        }
        if(目<87){
            if(人.相手>=0||人.役==役.ひとり親){ return false; }
            人.性^=1;
            return true;
        }
        if(目<94){
            if(種類<0||人.世帯主){ return false; }
            foreach(ref var 一人 in 家族){ 一人.世帯主=false; }
            人.世帯主=true;
            return true;
        }
        if(種類 is not (家族の種類.夫婦と子とほか or 家族の種類.夫婦と子と親とほか)||人.役 is not (役.子 or 役.ほかの親族)){ return false; }
        var 前=人.役;
        var 残る=0;
        foreach(ref readonly var 一人 in 家族){
            if(一人.役==前){ 残る++; }
        }
        if(残る<2){ return false; }
        人.役=役.子;
        if(前==役.子){ 人.役=役.ほかの親族; }
        return true;
    }

    private static bool ずらす(ref 人 人,int 差){
        var 齢=人.年齢+差;
        if(齢 is <0 or >人口の統計.最高年齢){ return false; }
        人.年齢=(byte)齢;
        return true;
    }
}

/// <summary>表の欄ごとの、目標からの外れ。合格の線を 1 とした外れの 2 乗を足す。計算は整数で行う。</summary>
internal sealed class 外れ {
    private const int 細かさ=16;
    /// <summary>今の数−目標。1 人を 細かさ とする。</summary>
    private readonly long[]差;
    private readonly double[]線;
    private readonly long[]重み;

    internal 外れ(double[]目標){
        this.差=[..目標.Select(static 値=>-(long)Math.Round(値*細かさ))];
        this.線=[..目標.Select(static 値=>Math.Max(表の結果.小さい欄の線,値*表の結果.使った表の線))];
        this.重み=new long[目標.Length];
        this.強さ(1);
    }

    internal void 強さ(double 力){
        for(var 番=0;番<this.重み.Length;番++){ this.重み[番]=(long)Math.Round(力*2/(this.線[番]*this.線[番])*(1<<20)); }
    }

    /// <summary>1 人（1 世帯）増やし、外れの増え方を返す。</summary>
    internal long 足す(int 欄){
        var 前=this.差[欄];
        this.差[欄]=前+細かさ;
        return this.重み[欄]*(2*細かさ*前+細かさ*細かさ)>>20;
    }

    internal long 引く(int 欄){
        var 前=this.差[欄];
        this.差[欄]=前-細かさ;
        return this.重み[欄]*(-2*細かさ*前+細かさ*細かさ)>>20;
    }
}
