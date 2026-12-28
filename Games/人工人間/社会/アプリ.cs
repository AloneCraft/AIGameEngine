using System.Globalization;

namespace 人工人間.社会;

/// <summary>アプリの使われ方の動かし方。</summary>
internal enum アプリの動き:byte {
    /// <summary>1 人ずつが、知って、使い始め、続けるか、やめるかを選ぶ。</summary>
    広まる,
    /// <summary>使う人の割合を、始めの日のまま保つ。</summary>
    止める,
}

/// <summary>広まり方の強さ。2010 年の世界を動かし、2020 年までの調査だけに合わせた値（Marriage_Lv2 の「アプリの広まり」）。</summary>
/// <param name="広告">周りに使う人がいなくても、1 か月に使うかを考える割合（100 万分の 1）。</param>
/// <param name="口コミ">周りの 1,000 人に 1 人が使うか、アプリで結婚しているごとに、足す割合（100 万分の 1）。</param>
/// <param name="慣れ">周りの 1,000 人に 1 人がアプリで結婚しているごとに、ためらいが減る大きさ。ためらいは 0 より下がらない。</param>
/// <param name="会う数">アプリで、1 か月にやり取りする相手の数。ほかの場より候補が多い［仮定、Marriage］。</param>
internal sealed record アプリの効き(int 広告,int 口コミ,int 慣れ,int 会う数) {
    internal static readonly アプリの効き 合わせた値=new(30_000,800,110,50);
}

/// <summary>始めの日の、性と 5 歳ごとの、相手のいない人のうちアプリを使う割合と、夫婦のうちアプリで出会った割合。</summary>
/// <param name="段ごと">［性］［年齢の組］［始めやすさの段］の、使う割合と、使っていない人のうち使ったことがある割合。</param>
internal sealed record アプリの始め(double[][]使う,double[][]夫婦,(double 使う,double 使った)[][][]段ごと) {
    internal const string 名="2020年10月のアプリ.csv",段の名="2020年10月のアプリ_始めやすさ.csv";

    /// <summary>2020 年の値は、2010 年の世界を動かした結果を使う。使えるようになる前に始まる世界では、だれも使っていない。</summary>
    internal static アプリの始め 読む(int 始めの年){
        double[][]表()=>[new double[アプリの決まり.組の数],new double[アプリの決まり.組の数]];
        アプリの始め 結果=new(表(),表(),[..Enumerable.Range(0,2).Select(static _=>Enumerable.Range(0,アプリの決まり.組の数).Select(static _=>new (double,double)[アプリの決まり.段の数]).ToArray())]);
        if(始めの年<結婚の決まり.使える年(場.アプリ)){ return 結果; }
        foreach(var 行 in File.ReadLines(Path.Combine(決まり.統計の根,"作った値",$"{始めの年}年10月のアプリ.csv")).Skip(1).Select(static 行=>行.Split(','))){
            var (性,組)=(int.Parse(行[0],CultureInfo.InvariantCulture),int.Parse(行[1],CultureInfo.InvariantCulture)/5-アプリの決まり.始めの組);
            結果.使う[性][組]=double.Parse(行[2],CultureInfo.InvariantCulture);
            結果.夫婦[性][組]=double.Parse(行[3],CultureInfo.InvariantCulture);
        }
        foreach(var 行 in File.ReadLines(Path.Combine(決まり.統計の根,"作った値",$"{始めの年}年10月のアプリ_始めやすさ.csv")).Skip(1).Select(static 行=>行.Split(','))){
            結果.段ごと[int.Parse(行[0],CultureInfo.InvariantCulture)][int.Parse(行[1],CultureInfo.InvariantCulture)/5-アプリの決まり.始めの組][int.Parse(行[2],CultureInfo.InvariantCulture)]=(double.Parse(行[3],CultureInfo.InvariantCulture),double.Parse(行[4],CultureInfo.InvariantCulture));
        }
        return 結果;
    }
}

/// <summary>その月の、性と 5 歳ごとの人数。ECS の状態から毎月数え直す。</summary>
internal sealed class アプリの周り {
    internal readonly int[][]全員=表(),相手なし=表(),使う=表(),アプリの夫婦=表();
    /// <summary>20〜59 歳の、一度も結婚していない人。</summary>
    internal int 未婚;
    /// <summary>20〜49 歳で、結婚も交際もしていなくて、交際を望む人と、そのうちアプリを使ったことがある人。</summary>
    internal int 恋人なし,経験;

    private static int[][]表()=>[new int[アプリの決まり.組の数],new int[アプリの決まり.組の数]];

    internal void 消す(){
        foreach(var 一つ in (int[][][])[this.全員,this.相手なし,this.使う,this.アプリの夫婦]){ Array.Clear(一つ[0]);Array.Clear(一つ[1]); }
        (this.未婚,this.恋人なし,this.経験)=(0,0,0);
    }

    internal void 足す(int 性,int 年齢,bool 有配偶,bool 未婚,bool 交際中,in 好み 好み){
        var 組=アプリの決まり.組(年齢);
        this.全員[性][組]++;
        if(未婚&&年齢>=20){ this.未婚++; }
        if(有配偶){
            if(好み.出会った場==(byte)場.アプリ+1){ this.アプリの夫婦[性][組]++; }
        }else{
            this.相手なし[性][組]++;
            if(!交際中&&年齢 is >=20 and <50&&好み.結婚願望>=アプリの決まり.交際を望む){
                this.恋人なし++;
                if((好み.使う場&アプリの決まり.経験の印)!=0){ this.経験++; }
            }
            if(アプリの決まり.使っている(好み)){ this.使う[性][組]++; }
        }
    }

    private static double 千分の(int 数,int 全体)=>1000.0*数/Math.Max(1,全体);

    /// <summary>同じ年ごろの 1,000 人のうち、アプリを使うか、アプリで結婚した人。</summary>
    internal double 見聞き(int 組)=>千分の(this.使う[0][組]+this.使う[1][組]+this.アプリの夫婦[0][組]+this.アプリの夫婦[1][組],this.全員[0][組]+this.全員[1][組]);
    internal double 結婚した人(int 組)=>千分の(this.アプリの夫婦[0][組]+this.アプリの夫婦[1][組],this.全員[0][組]+this.全員[1][組]);

    /// <summary>年ごろの近い、使っている異性の数。人口 10 万人あたり。</summary>
    internal double 候補(int 性,int 組,int 人口){
        var 和=0;
        for(var 隣=Math.Max(0,組-1);隣<=Math.Min(アプリの決まり.組の数-1,組+1);隣++){ 和+=this.使う[1-性][隣]; }
        return 和*100_000.0/Math.Max(1,人口);
    }
}

/// <summary>
/// アプリを知り、使い始め、続けるか、やめるか。使う割合は年ごとに与えず、1 人ずつの選択から出す［要求］。
/// 数字は、広まり方の強さ（アプリの効き）のほかは、置いた値である［仮定］。
/// </summary>
internal static class アプリの決まり {
    internal const int 始めの組=結婚の決まり.最低/5,組の数=結婚の決まり.最高/5-始めの組+1;
    /// <summary>使うことへのためらいの、真ん中と散らばり（1,000 を 1）［仮定］。</summary>
    internal const int ためらいの中心=1000,ためらいの幅=500;
    /// <summary>やめる見込みの始めの値と、会えない 1 か月ごとに増える値、増えるのが止まる月［仮定］。費用と手間を表す。</summary>
    internal const int やめる見込み=0,会えない月の重さ=50,会えない月の上限=24;
    /// <summary>条件に合う相手を探して、1 回に見る人の数［仮定］。</summary>
    internal const int 見る数=20;

    /// <summary>
    /// 結婚したい強さがこの値から上の人を、交際を望む人と数える［推定］。交際相手のいない未婚者のうち、交際を望む人が約 56% になる値。
    /// 2015 年の出生動向基本調査で、交際相手のいない人は男 69.8%、女 59.1%、そのうち交際を望まない人は全体の 30.2%、25.9%。調査と比べる時の数え方だけに使う。
    /// </summary>
    internal const int 交際を望む=660;

    /// <summary>使う場の組のうち、アプリを使ったことがあるかを表すビット。</summary>
    internal const byte 経験の印=1<<7;

    internal static int 組(int 年齢)=>年齢/5-始めの組;
    internal static bool 使っている(in 好み 好み)=>(好み.使う場&1<<(int)場.アプリ)!=0;

    /// <summary>使うことへのためらい。1 人ずつ、番号だけから決まり、変わらない。</summary>
    internal static int ためらい(ulong 種,int 番号){
        乱数 くじ=new(種,用途.ためらい,(ulong)番号);
        var 和=0;
        for(var 回=0;回<4;回++){ 和+=くじ.整数(1001); }
        return ためらいの中心+(和-2000)*ためらいの幅/577;
    }

    /// <summary>候補が多いほど、会える見込みが上がる。増え方はだんだん小さくなる。</summary>
    internal static int 会える(double 候補)=>(int)Math.Min(500,Math.Round(100*Math.Log2(1+候補/10)));

    /// <summary>今月、使うかを考えるきっかけがある割合（10 億分の 1）。</summary>
    internal static int 知る(double 見聞き,アプリの効き 効き)=>(int)Math.Min(1_000_000_000,1000*(効き.広告+効き.口コミ*見聞き));

    /// <summary>
    /// 使い始めるか。くじは 1 人に 1 つだけで、月が替わっても引き直さない［推奨］。同じ状況で何度考えても、同じ人は同じ答えになる。
    /// 毎月引き直した前の版では、ためらいの強い人までいつかは始め、使ったことがある人が増え続けた。
    /// 前に使ってやめた人は、会えなかったことを覚えていて、候補の多さを見込みに入れない［推奨］。
    /// </summary>
    internal static bool 始める(int 結婚願望,int ためらい,double 結婚した人,double 候補,bool 前にやめた,アプリの効き 効き,ulong 種,int 番号){
        var 乱数=決まり.くじ(種,用途.使うかの答え,番号,0);
        if(前にやめた){ 候補=0; }
        Span<int>見込み=[暮らしの決まり.変えたがらなさ,結婚願望-Math.Max(0,ためらい-(int)(効き.慣れ*結婚した人))+会える(候補)];
        Span<bool>できる=[true,true];
        return 決め方.選ぶ(見込み,できる,ref 乱数,out _)==1;
    }

    /// <summary>
    /// 1 人ずつの始めやすさ。ためらいが残っている間は、周りの人と候補から足す値との和が 0 以上なら、始める。始めるの選び方を、同じくじのまま解いた値。
    /// </summary>
    internal static int 始めやすさ(int 結婚願望,ulong 種,int 番号){
        const int 目盛=1<<30;
        var 乱数=決まり.くじ(種,用途.使うかの答え,番号,0);
        return 結婚願望-ためらい(種,番号)-暮らしの決まり.変えたがらなさ+決め方.割合になる差((乱数.整数(目盛)+0.5)/目盛);
    }

    /// <summary>始めやすさを、250 ごとに分けた段。0 が最も始めやすい人（0 以上）、6 が −1,250 より下の人。</summary>
    internal const int 段の数=7;
    internal static int 段(int 始めやすさ)=>Math.Clamp((249-始めやすさ)/250,0,段の数-1);

    internal static bool やめる(int 会えない月,double 候補,ref 乱数 乱数){
        Span<int>見込み=[暮らしの決まり.変えたがらなさ+会える(候補),やめる見込み+会えない月の重さ*Math.Clamp(会えない月,0,会えない月の上限)];
        Span<bool>できる=[true,true];
        return 決め方.選ぶ(見込み,できる,ref 乱数,out _)==1;
    }

    /// <summary>使う人の割合を保つために、使っていない人が今月始める割合（10 億分の 1）。</summary>
    internal static int 保つ割合(double 目標,int 使う,int 相手なし){
        if(使う>=相手なし){ return 0; }
        return (int)(1e9*Math.Clamp((目標*相手なし-使う)/(相手なし-使う),0,1));
    }

    /// <summary>始めの日の、使っている場と、夫婦の出会った場。夫婦は、2 人が同じ場になるように、番号の小さい方のくじを使う。</summary>
    internal static 好み 始めの日(好み 好み,in 人 人,int 番号,アプリの始め 始め,ulong 種){
        if(人.年齢 is <結婚の決まり.最低 or >結婚の決まり.最高){ return 好み; }
        var 組=アプリの決まり.組(人.年齢);
        if(人.配偶==配偶.有配偶){
            if(人.相手<0){ return 好み; }
            乱数 二人=new(種,用途.始めのアプリ,(ulong)Math.Min(番号,人.相手));
            if(二人.整数(1_000_000_000)<1e9*始め.夫婦[人.性][組]){ 好み.出会った場=(byte)場.アプリ+1; }
            return 好み;
        }
        乱数 くじ=new(種,用途.始めのアプリ,(ulong)番号);
        var (使う,使った)=始め.段ごと[人.性][組][段(始めやすさ(好み.結婚願望,種,番号))];
        if(くじ.整数(1_000_000_000)<1e9*使う){
            好み.使う場|=1<<(int)場.アプリ|経験の印;
            好み.会えない始め=-くじ.整数(12);
        }else if(くじ.整数(1_000_000_000)<1e9*使った){
            好み.使う場|=経験の印;
        }
        return 好み;
    }
}
