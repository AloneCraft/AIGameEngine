namespace 人工人間;

/// <summary>
/// 仕事の収入の式と、お金の出入りの決まり。式の係数は、始めの日の住民（統計に合わせて作った人）から計算する。
/// 性別は式に入れない［要求、Behavior の制約］。男女の差は、働き方、学歴、産業、年齢の違いから生まれる。
/// 金額は、円を単位とする整数で持つ。
/// </summary>
internal sealed class お金の決まり {
    internal const int 年齢の区切り=12;
    internal const int 学歴の数=5;
    /// <summary>税と社会保険料の割合。仕事の収入から 20%、年金から 10% と置く［仮定］。</summary>
    internal const int 仕事の負担=200,年金の負担=100,千=1000;
    /// <summary>1 人が暮らすのに、最低いる 1 か月の額。世帯の人数の平方根に比例させる［仮定］。</summary>
    internal const int 最低の暮らし=100_000;
    /// <summary>最低の暮らしを超えた分のうち、使う割合［仮定］。</summary>
    internal const int 使う割合=700;
    /// <summary>年金の基礎の部分（年額）。2010 年度の老齢基礎年金の満額に近い値［仮定］。</summary>
    internal const int 基礎年金=790_000;
    /// <summary>働いた最後の年収のうち、年金になる割合［仮定］。</summary>
    internal const int 厚生の割合=250;
    /// <summary>市の中の会社が受け取る、使ったお金の割合。残りは市の外へ出る［仮定］。</summary>
    internal const int 市の中で使う割合=500;

    /// <summary>［特徴］。年収（円）の対数の式の係数。</summary>
    private readonly double[]係数;
    /// <summary>式で説明できない、1 人ずつの散らばり（対数の標準偏差）。</summary>
    internal readonly double 散らばり;
    internal readonly int 産業の数;

    internal お金の決まり(人口 人口,int 産業の数){
        this.産業の数=産業の数;
        var 数=this.特徴の数;
        var 左=new double[数,数];
        var 右=new double[数];
        Span<int>番=stackalloc int[4];
        var 人数=0;
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(!人.働く||人.年収<=0||人.産業==人口.産業なし){ continue; }
            this.特徴(人.年齢,学歴の段(人.学歴),人.働き==働き.主に仕事,人.産業,番);
            var 値=Math.Log(人.年収*10_000.0);
            foreach(var 甲 in 番){
                右[甲]+=値;
                foreach(var 乙 in 番){ 左[甲,乙]+=1; }
            }
            人数++;
        }
        // 人の少ない欄が暴れないように、少しだけ 0 へ寄せる。
        for(var 甲=1;甲<数;甲++){ 左[甲,甲]+=20; }
        this.係数=解く(左,右);
        var 二乗=0.0;
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(!人.働く||人.年収<=0||人.産業==人口.産業なし){ continue; }
            var 差=Math.Log(人.年収*10_000.0)-this.対数(人.年齢,学歴の段(人.学歴),人.働き==働き.主に仕事,人.産業);
            二乗+=差*差;
        }
        this.散らばり=Math.Sqrt(二乗/Math.Max(1,人数));
    }

    private int 特徴の数=>1+年齢の区切り+学歴の数+1+this.産業の数;

    /// <summary>中学まで、高校、短大と高専、大学、大学院。在学中と不明は高校とする［仮定］。</summary>
    internal static int 学歴の段(学歴 学歴){
        return 学歴 switch{
            学歴.小学校 or 学歴.中学校=>0,
            学歴.短大高専=>2,
            学歴.大学=>3,
            学歴.大学院=>4,
            _=>1,
        };
    }

    internal static int 年齢の段(int 年齢)=>Math.Clamp((年齢-15)/5,0,年齢の区切り-1);

    private void 特徴(int 年齢,int 学歴,bool 主に仕事,int 産業,Span<int>番){
        番[0]=0;
        番[1]=1+年齢の段(年齢);
        番[2]=1+年齢の区切り+学歴;
        番[3]=1+年齢の区切り+学歴の数+1+Math.Min(産業,this.産業の数-1);
        if(!主に仕事){ 番[3]=1+年齢の区切り+学歴の数; }
    }

    /// <summary>年収の対数。主に仕事でない人（家事や学校のかたわらに働く人）は、産業の代わりに、その印を使う。</summary>
    internal double 対数(int 年齢,int 学歴,bool 主に仕事,int 産業){
        Span<int>番=stackalloc int[4];
        this.特徴(年齢,学歴,主に仕事,産業,番);
        var 値=0.0;
        foreach(var 一つ in 番){ 値+=this.係数[一つ]; }
        return 値;
    }

    /// <summary>新しく雇われた人の 1 か月の収入。式の値に、1 人ずつの散らばりを掛ける。</summary>
    internal int 月の収入(int 年齢,int 学歴,bool 主に仕事,int 産業,ref 乱数 乱数){
        // 正規分布に近い散らばりを、一様なくじ 4 つの和で作る。
        var 和=0;
        for(var 回=0;回<4;回++){ 和+=乱数.整数(1<<16); }
        var 標準=(和-2.0*(1<<16))/(1<<16)*Math.Sqrt(3);
        return (int)Math.Round(Math.Exp(this.対数(年齢,学歴,主に仕事,産業)+this.散らばり*標準)/12);
    }

    /// <summary>1 つ上の年齢の段へ移る時の、収入の伸び（1,000 を 1 とする）。毎年 4 月に、5 分の 1 ずつ上げる。</summary>
    internal int 毎年の伸び(int 年齢,int 学歴,bool 主に仕事,int 産業){
        var 段=年齢の段(年齢);
        if(段+1>=年齢の区切り){ return 千; }
        var 差=this.対数(年齢+5,学歴,主に仕事,産業)-this.対数(年齢,学歴,主に仕事,産業);
        return (int)Math.Round(Math.Exp(差/5)*千);
    }

    /// <summary>新しく年金を受け取り始める人の 1 か月の年金。</summary>
    internal static int 月の年金(int 最後の月の収入)=>(基礎年金+(int)((long)最後の月の収入*12*厚生の割合/千))/12;

    /// <summary>世帯が 1 か月に使う額。手取りから決める。</summary>
    internal static long 使う額(long 手取り,int 人数){
        var 最低=(long)(最低の暮らし*Math.Sqrt(人数));
        if(手取り<=最低){ return 最低; }
        return 最低+(手取り-最低)*使う割合/千;
    }

    private static double[]解く(double[,]左,double[]右){
        var 数=右.Length;
        var 行列=(double[,])左.Clone();
        var 答=(double[])右.Clone();
        for(var 列=0;列<数;列++){
            var 軸=列;
            for(var 行=列+1;行<数;行++){
                if(Math.Abs(行列[行,列])>Math.Abs(行列[軸,列])){ 軸=行; }
            }
            for(var 番=0;番<数;番++){ (行列[列,番],行列[軸,番])=(行列[軸,番],行列[列,番]); }
            (答[列],答[軸])=(答[軸],答[列]);
            for(var 行=0;行<数;行++){
                if(行==列||行列[行,列]==0){ continue; }
                var 倍=行列[行,列]/行列[列,列];
                for(var 番=列;番<数;番++){ 行列[行,番]-=倍*行列[列,番]; }
                答[行]-=倍*答[列];
            }
        }
        for(var 行=0;行<数;行++){ 答[行]/=行列[行,行]; }
        return 答;
    }
}
