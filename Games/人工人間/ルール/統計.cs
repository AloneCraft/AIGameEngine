using System.Globalization;

namespace 人工人間;

/// <summary>取り込みの道具が書き出した 1 つの表。</summary>
internal sealed class 統計の表 {
    private readonly Dictionary<string,double[]>行=new(StringComparer.Ordinal);
    private readonly string[]列;
    private readonly int 左;

    /// <summary>左にある見出しの列のうち、使う物を名前で指定する。</summary>
    internal 統計の表(string 所,params string[]見出し){
        using var 読=new StreamReader(所);
        this.列=読.ReadLine()!.Split(',');
        var 位置=見出し.Select(名=>Array.IndexOf(this.列,名)).ToArray();
        if(位置.Contains(-1)){ throw new InvalidDataException($"{所}: 見出し {string.Join("、",見出し)} がそろっていない"); }
        this.左=0;
        while(読.ReadLine() is { } 文){
            var 値=文.Split(',');
            if(this.左==0){ this.左=値の始め(this.列,位置); }
            var 鍵=string.Join('|',位置.Select(位=>値[位]));
            var 数=new double[値.Length-this.左];
            for(var 番=0;番<数.Length;番++){
                if(!double.TryParse(値[番+this.左],NumberStyles.Float,CultureInfo.InvariantCulture,out 数[番])){ throw new InvalidDataException($"{所}: {鍵} の {this.列[番+this.左]} が数でない（{値[番+this.左]}）"); }
            }
            if(!this.行.TryAdd(鍵,数)){ throw new InvalidDataException($"{所}: {鍵} が 2 行ある"); }
            this.鍵の列.Add(鍵);
        }
    }

    internal List<string>鍵の列{ get; }=[];

    internal string[]値の列=>this.列[this.左..];

    /// <summary>左の見出しの後で、「総数」が初めて出る列から値が始まる。</summary>
    private static int 値の始め(string[]列,int[]位置){
        for(var 番=位置.Max()+1;番<列.Length;番++){
            if(列[番].EndsWith("総数",StringComparison.Ordinal)){ return 番; }
        }
        throw new InvalidDataException("総数の列がない");
    }

    internal double 値(string 鍵,string 列名){
        var 番=Array.IndexOf(this.列,列名)-this.左;
        if(番<0){ throw new KeyNotFoundException($"列 {列名} がない"); }
        return this.行[鍵][番];
    }

    internal double[]値(string 鍵)=>this.行[鍵];
}

/// <summary>表ごとに違う年齢の区切り。</summary>
internal sealed class 年齢の区切り {
    internal readonly int[]下限;
    internal readonly string[]名;
    private readonly int[]位=new int[人口の統計.最高年齢+1];

    internal 年齢の区切り(IEnumerable<string>見出し){
        this.名=[..見出し.Where(static 名=>名.Contains('歳')&&!名.Contains("再掲")&&!名.Contains("不詳"))];
        this.下限=[..this.名.Select(下限を読む)];
        for(var 齢=0;齢<this.位.Length;齢++){ this.位[齢]=Array.FindLastIndex(this.下限,低=>低<=齢); }
    }

    /// <summary>区切りの外なら -1。</summary>
    internal int 位置(int 年齢)=>this.位[年齢];

    internal int 数=>this.下限.Length;

    private static int 下限を読む(string 名){
        var 文=名[(名.IndexOf('_')+1)..];
        if(文.Contains("未満")){ return 0; }
        return int.Parse(string.Concat(文.TakeWhile(char.IsAsciiDigit)));
    }
}

/// <summary>作り方が使ってよい表だけを読む。取っておいた表は、ここからは見えない。</summary>
internal sealed class 人口の統計 {
    internal const int 最高年齢=100;
    internal const int 産業の数=19;
    internal const int 所得の数=16;
    internal const int 学歴の数=8;
    internal const int 働きの数=8;
    internal static readonly string[]性の名=["1_男","2_女"];
    internal static readonly string[]配偶の名=["1_未婚","2_有配偶","3_死別","4_離別"];
    internal static readonly string[]学歴の列=["2_在学者","3_未就学者","11_（卒業者）小学校","12_（卒業者）中学校","13_（卒業者）高校・旧中","14_（卒業者）短大・高専","15_（卒業者）大学","16_（卒業者）大学院"];
    internal static readonly string[]働きの列=["111_（就業者）主に仕事","112_（就業者）家事のほか仕事","113_（就業者）通学のかたわら仕事","114_（就業者）休業者","12_完全失業者","21_家事","22_通学","23_その他"];
    internal static readonly string[]家族の列=["111_夫婦のみの世帯","112_夫婦と子供から成る世帯","113_男親と子供から成る世帯","114_女親と子供から成る世帯","1201_夫婦と両親から成る世帯","1202_夫婦とひとり親から成る世帯","1203_夫婦，子供と両親から成る世帯","1204_夫婦，子供とひとり親から成る世帯","1205_夫婦と他の親族（親，子供を含まない）から成る世帯","1206_夫婦，子供と他の親族（親を含まない）から成る世帯","1207_夫婦，親と他の親族（子供を含まない）から成る世帯","1208_夫婦，子供，親と他の親族から成る世帯","1209_兄弟姉妹のみから成る世帯","1210_他に分類されない世帯","2_非親族を含む世帯","3_単独世帯"];
    /// <summary>所得の区切りの下限（万円）。最後の区切りには上限がない。</summary>
    internal static readonly int[]所得の下限=[0,50,100,150,200,250,300,400,500,600,700,800,900,1000,1250,1500];

    internal readonly int 総人口;
    internal readonly int 施設の人;
    internal readonly int 世帯の数;
    /// <summary>［性］［1 歳ごと］。年齢の分からない人を、分かっている人の割合で分けてある。</summary>
    internal readonly double[][]年齢;
    /// <summary>［性］［区切り］［配偶関係］。</summary>
    internal readonly double[][][]配偶関係;
    internal readonly 年齢の区切り 配偶の区切り;
    /// <summary>［人数 1〜7 以上］［家族の種類］。</summary>
    internal readonly double[][]人数と種類;
    /// <summary>7 人以上の世帯の平均の人数。</summary>
    internal readonly double 七人以上の平均;
    internal readonly double[][][]働き;
    internal readonly 年齢の区切り 働きの区切り;
    internal readonly double[][][]産業;
    internal readonly 年齢の区切り 産業の区切り;
    internal readonly string[]産業の名;
    internal readonly double[][][]学歴;
    internal readonly 年齢の区切り 学歴の区切り;
    internal readonly double[][][]所得;
    internal readonly 年齢の区切り 所得の区切り;
    /// <summary>［性］［区切り］。働く人のうち未婚の人の割合。2022 年の調査による。</summary>
    internal readonly double[][]未婚で働く割合;
    /// <summary>［性］［区切り］［所得］。未婚で働く人。2022 年の調査の人数のまま。</summary>
    internal readonly double[][][]未婚の所得;
    internal readonly string[]所得の名;
    internal readonly string[]町の名;
    internal readonly double[]町の世帯;
    internal readonly double[]町の人;
    internal readonly 統計の表 世帯主の表;
    internal readonly 統計の表 子の表;
    internal readonly 統計の表 夫婦の表;
    internal readonly 統計の表 世帯の所得の表;
    internal readonly 統計の表 町と年齢の表;
    internal readonly 統計の表 町と家族の表;
    internal readonly string[]町の鍵;

    /// <summary>所得の年は、就業構造基本調査の年。2020 年の人口なら 2022 年、2010 年の人口なら、それより前の年。</summary>
    internal 人口の統計(string 根,string 所得の年="2022"){
        string 所(string 名)=>Path.Combine(根,"一宮市",名+".csv");
        var 一歳=new 統計の表(所("人口_年齢各歳"),"男女");
        this.総人口=(int)一歳.値("0_総数","000_総数");
        var 配偶=new 統計の表(所("年齢と配偶関係"),"男女","配偶関係");
        this.配偶の区切り=new(配偶.値の列);
        this.配偶関係=[..性の名.Select(性=>行列(this.配偶の区切り.数,配偶の名.Length,(区,種)=>配偶.値($"{性}|{配偶の名[種]}",this.配偶の区切り.名[区])))];
        this.年齢=[..性の名.Select((性,番)=>this.年齢をならす(一歳.値(性),番))];

        var 世帯=new 統計の表(所("世帯の人数と家族の種類"),"世帯人員の人数");
        this.世帯の数=(int)世帯.値("0_総数","0_総数");
        var 不詳=this.世帯の数/(this.世帯の数-世帯.値("0_総数","4_世帯の家族類型「不詳」"));
        this.人数と種類=行列(7,家族の種類.数,(人数,種)=>世帯.値(世帯.鍵の列[人数+1],家族の列[種])*不詳);
        var 種類=new 統計の表(所("世帯の種類と人数"),"世帯人員の人数");
        this.施設の人=(int)種類.値("0_総数","2_施設等の世帯");
        var 残り=種類.値("0_総数","1_一般世帯");
        for(var 人数=1;人数<7;人数++){ 残り-=人数*世帯.値(世帯.鍵の列[人数],"0_総数"); }
        this.七人以上の平均=残り/世帯.値(世帯.鍵の列[7],"0_総数");

        var 働=new 統計の表(所("年齢と働いているか"),"男女","年齢");
        this.働きの区切り=new(働.鍵の列.Where(static 鍵=>鍵.StartsWith("1_男",StringComparison.Ordinal)).Select(static 鍵=>鍵[4..]));
        this.働き=this.人に合わせる(this.働きの区切り,働きの数,(性,区,種)=>働.値($"{性の名[性]}|{this.働きの区切り.名[区]}",働きの列[種]),this.人の数);
        var 産=new 統計の表(所("年齢と産業"),"男女","産業");
        this.産業の区切り=new(産.値の列);
        this.産業の名=[..産.鍵の列.Where(static 鍵=>鍵.StartsWith("1_男|",StringComparison.Ordinal)).Select(static 鍵=>鍵[4..]).Where(static 名=>char.IsAsciiLetterUpper(名[0])&&名[1]=='_'&&名[0]!='T')];
        if(this.産業の名.Length!=産業の数){ throw new InvalidDataException($"産業が {this.産業の名.Length} 種類ある"); }
        this.産業=this.人に合わせる(this.産業の区切り,産業の数,(性,区,種)=>産.値($"{性の名[性]}|{this.産業の名[種]}",this.産業の区切り.名[区]),this.働く人の数);
        var 学=new 統計の表(所("年齢と学歴"),"男女","年齢");
        this.学歴の区切り=new(学.鍵の列.Where(static 鍵=>鍵.StartsWith("1_男",StringComparison.Ordinal)).Select(static 鍵=>鍵[4..]));
        this.学歴=this.人に合わせる(this.学歴の区切り,学歴の数,(性,区,種)=>{
            var 鍵=$"{性の名[性]}|{this.学歴の区切り.名[区]}";
            var 値=学.値(鍵,学歴の列[種]);
            // 卒業した学校の分からない人は、卒業した人の中の割合で分ける。
            var 卒=学.値(鍵,"1_卒業者");
            var 分からない=学.値(鍵,"17_（卒業者）不詳");
            if(種>=2&&卒>分からない){ 値*=卒/(卒-分からない); }
            return 値;
        },this.人の数);
        var 得=new 統計の表(所($"年齢と所得_{所得の年}"),"男女","配偶関係","所得（主な仕事からの年間収入・収益）");
        this.所得の区切り=new(得.値の列);
        this.所得の名=[..得.鍵の列.Where(static 鍵=>鍵.StartsWith("1_男|0_総数|",StringComparison.Ordinal)).Select(static 鍵=>鍵["1_男|0_総数|".Length..]).Where(static 名=>!名.EndsWith("総数",StringComparison.Ordinal))];
        if(this.所得の名.Length!=所得の数){ throw new InvalidDataException($"所得の区切りが {this.所得の名.Length} 個ある"); }
        this.所得=this.人に合わせる(this.所得の区切り,所得の数,(性,区,種)=>得.値($"{性の名[性]}|0_総数|{this.所得の名[種]}",this.所得の区切り.名[区]),this.働く人の数);
        this.未婚の所得=[..性の名.Select(性=>行列(this.所得の区切り.数,所得の数,(区,種)=>得.値($"{性}|1_うち未婚|{this.所得の名[種]}",this.所得の区切り.名[区])))];
        this.未婚で働く割合=[..性の名.Select(性=>this.所得の区切り.名.Select(列=>得.値($"{性}|1_うち未婚|00_総数",列)/得.値($"{性}|0_総数|00_総数",列)).ToArray())];

        this.世帯主の表=new(所("世帯主と家族の種類"),"世帯主の男女","世帯主の年齢");
        this.子の表=new(所("夫婦の子の数と末の子"),"子供の有無・数","最年少の子供の年齢");
        this.夫婦の表=new(所("夫婦だけの世帯の年齢の組"),"夫の年齢");
        this.世帯の所得の表=new(所($"世帯の所得と家族の種類_{所得の年}"),"世帯主の年齢","世帯所得");
        this.町と年齢の表=new(所("町と年齢"),"男女","町丁字コード","大字・町名");
        this.町と家族の表=new(所("町と家族の種類"),"世帯員の年齢による世帯の種類","町丁字コード","大字・町名");
        this.町の鍵=[..this.町と年齢の表.鍵の列.Where(static 鍵=>鍵.StartsWith("総数|",StringComparison.Ordinal)&&!鍵.StartsWith("総数|-",StringComparison.Ordinal)).Select(static 鍵=>鍵[3..])];
        this.町の名=[..this.町の鍵.Select(static 鍵=>鍵[(鍵.IndexOf('|')+1)..])];
        this.町の人=[..this.町の鍵.Select(鍵=>this.町と年齢の表.値("総数|"+鍵,"総数"))];
        this.町の世帯=[..this.町の鍵.Select(鍵=>this.町と家族の表.値("総数|"+鍵,"総数"))];
        if(this.町の人.Sum()!=this.総人口||this.町の世帯.Sum()!=this.世帯の数){ throw new InvalidDataException("町の合計が市の合計と合わない"); }
    }

    internal static double[][]行列(int 行,int 列,Func<int,int,double>値)=>[..Enumerable.Range(0,行).Select(行番=>Enumerable.Range(0,列).Select(列番=>値(行番,列番)).ToArray())];

    /// <summary>年齢の分からない人を分ける。15 歳以上は、国が補った 5 歳ごとの数に合わせる。15 歳未満は、性別の合計との差を分ける。</summary>
    private double[]年齢をならす(double[]元,int 性){
        var 結果=new double[最高年齢+1];
        for(var 齢=0;齢<=最高年齢;齢++){ 結果[齢]=元[齢+1]; }
        var 残り=元[0];
        for(var 区=0;区<this.配偶の区切り.数;区++){
            var 補った=this.配偶関係[性][区].Sum();
            残り-=補った;
            var 終わり=最高年齢+1;
            if(区+1<this.配偶の区切り.数){ 終わり=this.配偶の区切り.下限[区+1]; }
            合わせる(結果.AsSpan(this.配偶の区切り.下限[区]..終わり),補った);
        }
        合わせる(結果.AsSpan(0,15),残り);
        return 結果;
    }

    private static void 合わせる(Span<double>値,double 合計){
        var 今=0.0;
        foreach(var 数 in 値){ 今+=数; }
        if(今<=0){ return; }
        foreach(ref var 数 in 値){ 数*=合計/今; }
    }

    internal double 人の数(int 性,int 年齢)=>this.年齢[性][年齢];

    /// <summary>1 歳ごとの働く人。区切りの中では、働く割合が同じと置く。</summary>
    internal double 働く人の数(int 性,int 年齢){
        var 区=this.働きの区切り.位置(年齢);
        if(区<0){ return 0; }
        var 行=this.働き[性][区];
        return this.年齢[性][年齢]*行.AsSpan(0,4).ToArray().Sum()/行.Sum();
    }

    /// <summary>割合は表から取り、合計は 2020 年に補った人数へ合わせる。</summary>
    private double[][][]人に合わせる(年齢の区切り 区切り,int 種類,Func<int,int,int,double>値,Func<int,int,double>人数){
        return [..Enumerable.Range(0,2).Select(性=>{
            var 合計=new double[区切り.数];
            for(var 齢=15;齢<=最高年齢;齢++){ 合計[区切り.位置(齢)]+=人数(性,齢); }
            var 表=行列(区切り.数,種類,(区,種)=>値(性,区,種));
            for(var 区=0;区<区切り.数;区++){ 合わせる(表[区],合計[区]); }
            return 表;
        })];
    }
}
