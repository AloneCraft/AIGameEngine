namespace 人工人間;

/// <summary>世帯の中での立場。家族の種類は、保存せず、この組み合わせから数える。</summary>
internal enum 役:byte { 夫,妻,ひとり親,子,親,ほかの親族,きょうだい,非親族,ひとり,施設 }

internal enum 配偶:byte { 未婚,有配偶,死別,離別 }

internal enum 学歴:byte { 在学,未就学,小学校,中学校,高校,短大高専,大学,大学院,なし=255 }

internal enum 働き:byte { 主に仕事,家事のほか仕事,通学のかたわら仕事,休業,失業,家事,通学,その他,なし=255 }

internal struct 人 {
    internal int 世帯;
    /// <summary>いない、または市の外にいる相手は -1。</summary>
    internal int 相手;
    internal int 父;
    internal int 母;
    /// <summary>1 年の仕事の収入（万円）。</summary>
    internal int 年収;
    /// <summary>1 年の公的年金（万円）。働いていない高齢者では、企業年金や家賃などの収入も含む。</summary>
    internal int 年金;
    internal 役 役;
    /// <summary>0 が男、1 が女。</summary>
    internal byte 性;
    internal byte 年齢;
    internal 配偶 配偶;
    internal 学歴 学歴;
    internal 働き 働き;
    /// <summary>統計の大分類の順。働いていなければ 255。</summary>
    internal byte 産業;
    internal bool 世帯主;
    /// <summary>結婚しているが、相手と別に暮らしている。</summary>
    internal bool 別居;
    internal readonly bool 働く=>this.働き<=働き.休業;
}

internal struct 世帯 {
    internal int 始め;
    internal int 人数;
    internal short 町;
    internal bool 施設;
}

/// <summary>作った住民の全員。同じ世帯の人は続けて並ぶ。</summary>
internal sealed class 人口(人[]人,世帯[]世帯) {
    internal const byte 産業なし=255;
    internal readonly 人[]人=人;
    internal readonly 世帯[]世帯=世帯;

    internal Span<人>家族(int 番号)=>this.人.AsSpan(this.世帯[番号].始め,this.世帯[番号].人数);

    internal 人口 写す()=>new((人[])this.人.Clone(),(世帯[])this.世帯.Clone());
}

/// <summary>世帯の家族の種類。順番は国勢調査の分類と同じ。</summary>
internal static class 家族の種類 {
    internal const int 夫婦のみ=0,夫婦と子=1,男親と子=2,女親と子=3,夫婦と両親=4,夫婦とひとり親=5,夫婦と子と両親=6,夫婦と子とひとり親=7;
    internal const int 夫婦とほか=8,夫婦と子とほか=9,夫婦と親とほか=10,夫婦と子と親とほか=11,きょうだいのみ=12,ほかの親族のみ=13,非親族を含む=14,ひとり=15;
    internal const int 数=16;
    internal static readonly string[]名=["夫婦のみ","夫婦と子","男親と子","女親と子","夫婦と両親","夫婦とひとり親","夫婦と子と両親","夫婦と子とひとり親","夫婦とほかの親族","夫婦と子とほかの親族","夫婦と親とほかの親族","夫婦と子と親とほかの親族","きょうだいのみ","ほかの親族のみ","非親族を含む","ひとり"];

    internal static int 調べる(ReadOnlySpan<人>家族){
        Span<int>数=stackalloc int[10];
        foreach(ref readonly var 人 in 家族){ 数[(int)人.役]++; }
        if(数[(int)役.施設]>0){ return -1; }
        if(数[(int)役.非親族]>0){ return 非親族を含む; }
        if(家族.Length==1){ return ひとり; }
        var 子=数[(int)役.子]>0;
        var 親=数[(int)役.親];
        var ほか=数[(int)役.ほかの親族]+数[(int)役.きょうだい]>0;
        if(数[(int)役.夫]==1&&数[(int)役.妻]==1){
            // 上から「子なし」「子あり」。左から、同居の親が 0 人、1 人、2 人以上。
            ReadOnlySpan<int>親族だけ=[夫婦のみ,夫婦とひとり親,夫婦と両親,夫婦と子,夫婦と子とひとり親,夫婦と子と両親];
            ReadOnlySpan<int>ほかもいる=[夫婦とほか,夫婦と親とほか,夫婦と親とほか,夫婦と子とほか,夫婦と子と親とほか,夫婦と子と親とほか];
            var 位=Math.Min(親,2);
            if(子){ 位+=3; }
            if(ほか){ return ほかもいる[位]; }
            return 親族だけ[位];
        }
        if(数[(int)役.ひとり親]==1&&子&&!ほか&&親==0){
            foreach(ref readonly var 人 in 家族){
                if(人.役==役.ひとり親){ return 男親と子+人.性; }
            }
        }
        if(数[(int)役.きょうだい]==家族.Length){ return きょうだいのみ; }
        return ほかの親族のみ;
    }
}
