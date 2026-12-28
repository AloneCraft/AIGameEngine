namespace 人工人間;

/// <summary>統計の表から、採点に使う目標を作る。</summary>
internal static class 目標 {
    internal static readonly string[]子の数=["1_子供なし","21_子供が1人","22_子供が2人","23_子供が3人","24_子供が4人以上"];
    internal static readonly string[]末の子=["1_0歳","2_1～2歳","3_3～5歳","4_6～8歳","5_9～11歳","6_12～14歳","7_15～17歳","8_18歳以上"];
    /// <summary>夫婦の働き方の表だけは、18 歳以上が 2 つに分かれている。</summary>
    private static readonly string[]働き方の末の子=[..末の子[..7],"8_18～19歳","9_20歳以上"];
    private static readonly string[]夫婦の世帯=["1_夫婦のいる核家族世帯","2_夫婦のいるその他の世帯（同居の親あり）","3_夫婦のいるその他の世帯（同居の親なし）"];
    private static readonly string[]夫婦の年齢=["1_60歳未満","2_60～64歳","3_65～69歳","4_70～74歳","5_75～79歳","6_80～84歳","7_85歳以上"];
    private static readonly string[]町の家族=["うち夫婦のみの世帯","うち夫婦と子供から成る世帯","ひとり親と子","核家族以外の世帯","非親族を含む世帯","単独世帯"];

    private static string[]名を組む(params string[][]軸){
        IEnumerable<string>名=[""];
        foreach(var 一つ in 軸){ 名=名.SelectMany(前=>一つ.Select(後=>(前+" "+後).Trim())); }
        return [..名];
    }

    internal static 年齢の区切り 世帯主の区切り(人口の統計 統計)=>new(統計.世帯主の表.鍵の列.Where(static 鍵=>鍵.StartsWith("1_男|",StringComparison.Ordinal)).Select(static 鍵=>鍵[4..]));

    internal static int 末の子の区切り(int 年齢){
        return 年齢 switch{ 0=>0,<=2=>1,<=5=>2,<=8=>3,<=11=>4,<=14=>5,<=17=>6,_=>7 };
    }

    internal static int 夫婦の年齢の区切り(int 年齢)=>Math.Clamp((年齢-55)/5,0,6);

    /// <summary>夫婦と、その子の数と末の子の年齢。夫婦のいない世帯なら false。</summary>
    private static bool 夫婦を調べる(ReadOnlySpan<人>家族,out int 夫,out int 妻,out int 子,out int 末){
        (夫,妻,子,末)=(-1,-1,0,int.MaxValue);
        for(var 番=0;番<家族.Length;番++){
            switch(家族[番].役){
                case 役.夫:夫=番;break;
                case 役.妻:妻=番;break;
                case 役.子:
                    子++;
                    末=Math.Min(末,家族[番].年齢);
                    break;
            }
        }
        return 夫>=0&&妻>=0;
    }

    internal static List<目標の表>使った表(人口の統計 統計){
        string[]性=["男","女"];
        var 年齢の数=人口の統計.最高年齢+1;
        var 種類=家族の種類.数;
        List<目標の表>表=[
            new("人と世帯の合計",false,["人","施設の人","世帯"],[統計.総人口,統計.施設の人,統計.世帯の数],static (人口,数)=>{
                数[0]=人口.人.Length;
                foreach(ref readonly var 世帯 in 人口.世帯.AsSpan()){
                    if(世帯.施設){
                        数[1]+=世帯.人数;
                    }else{
                        数[2]++;
                    }
                }
            }),
            new("性別と年齢（1歳ごと）",false,名を組む(性,[..Enumerable.Range(0,年齢の数).Select(static 齢=>$"{齢}歳")]),[..統計.年齢.SelectMany(static 行=>行)],(人口,数)=>{
                foreach(ref readonly var 人 in 人口.人.AsSpan()){ 数[人.性*年齢の数+人.年齢]++; }
            }),
            人の表("年齢と配偶関係",統計.配偶の区切り,["未婚","有配偶","死別","離別"],統計.配偶関係,static 人=>(int)人.配偶),
            人の表("年齢と働いているか",統計.働きの区切り,人口の統計.働きの列,統計.働き,static 人=>(int)人.働き),
            人の表("年齢と産業",統計.産業の区切り,統計.産業の名,統計.産業,static 人=>働く人だけ(人,人.産業)),
            人の表("年齢と学歴",統計.学歴の区切り,人口の統計.学歴の列,統計.学歴,static 人=>(int)人.学歴),
            人の表("年齢と所得",統計.所得の区切り,統計.所得の名,統計.所得,static 人=>働く人だけ(人,採点.所得の区切り(人.年収))),
            new("世帯の人数と家族の種類",false,名を組む(["1人","2人","3人","4人","5人","6人","7人以上"],家族の種類.名),[..統計.人数と種類.SelectMany(static 行=>行)],(人口,数)=>{
                for(var 番=0;番<人口.世帯.Length;番++){
                    var 種=家族の種類.調べる(人口.家族(番));
                    if(種>=0){ 数[(Math.Min(人口.世帯[番].人数,7)-1)*種類+種]++; }
                }
            }),
        ];

        var 主の区切り=世帯主の区切り(統計);
        List<double>主の目標=[];
        for(var 性番=0;性番<2;性番++){
            var 名=人口の統計.性の名[性番];
            var 総数=統計.世帯主の表.値($"{名}|00_総数","0_総数");
            var 種類の不詳=総数/(総数-統計.世帯主の表.値($"{名}|00_総数","4_世帯の家族類型「不詳」"));
            for(var 区=0;区<主の区切り.数;区++){
                foreach(var 列 in 人口の統計.家族の列){
                    var 全部=統計.世帯主の表.値($"{名}|00_総数",列);
                    var 分かる=全部-統計.世帯主の表.値($"{名}|17_年齢「不詳」",列);
                    主の目標.Add(割る(統計.世帯主の表.値($"{名}|{主の区切り.名[区]}",列)*全部,分かる)*種類の不詳);
                }
            }
        }
        表.Add(new("世帯主の年齢と家族の種類",false,名を組む(性,主の区切り.名,家族の種類.名),[..主の目標],(人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                var 種=家族の種類.調べる(家族);
                if(種<0){ continue; }
                foreach(ref readonly var 人 in 家族){
                    if(人.世帯主){ 数[(人.性*主の区切り.数+主の区切り.位置(人.年齢))*種類+種]++; }
                }
            }
        }));

        // 子のいない夫婦は、末の子の年齢がないので先頭にまとめる。
        List<string>子の欄=[..夫婦の世帯.Select(static 列=>"子なし "+列),..名を組む(子の数[1..],末の子,夫婦の世帯)];
        List<double>子の目標=[..夫婦の世帯.Select(列=>統計.子の表.値("1_子供なし|0_総数",列))];
        子の目標.AddRange(子の数[1..].SelectMany(子=>末の子.SelectMany(末=>夫婦の世帯.Select(列=>統計.子の表.値($"{子}|{末}",列)))));
        表.Add(new("夫婦の子の数と末の子の年齢",false,[..子の欄],[..子の目標],static (人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                if(!夫婦を調べる(家族,out _,out _,out var 子,out var 末)){ continue; }
                var 形=0;
                foreach(ref readonly var 人 in 家族){
                    if(人.役==役.親){
                        形=1;
                    }else if(形==0&&人.役 is not (役.夫 or 役.妻 or 役.子)){
                        形=2;
                    }
                }
                if(子==0){
                    数[形]++;
                }else{
                    数[3+((Math.Min(子,4)-1)*8+末の子の区切り(末))*3+形]++;
                }
            }
        }));
        表.Add(new("夫婦だけの世帯の夫と妻の年齢",false,名を組む(夫婦の年齢,夫婦の年齢),[..夫婦の年齢.SelectMany(夫=>夫婦の年齢.Select(妻=>統計.夫婦の表.値(夫,妻)))],static (人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                if(家族の種類.調べる(家族)!=家族の種類.夫婦のみ){ continue; }
                夫婦を調べる(家族,out var 夫,out var 妻,out _,out _);
                数[夫婦の年齢の区切り(家族[夫].年齢)*7+夫婦の年齢の区切り(家族[妻].年齢)]++;
            }
        }));

        年齢の区切り 町の区切り=new(統計.町と年齢の表.値の列);
        List<double>町の目標=[];
        foreach(var 鍵 in 統計.町の鍵){
            foreach(var 名 in 性){
                var 総数=統計.町と年齢の表.値($"{名}|{鍵}","総数");
                var 分かる=総数-統計.町と年齢の表.値($"{名}|{鍵}","年齢「不詳」");
                町の目標.AddRange(町の区切り.名.Select(列=>割る(統計.町と年齢の表.値($"{名}|{鍵}",列)*総数,分かる)));
            }
        }
        表.Add(new("町ごとの性別と年齢",false,名を組む(統計.町の名,性,町の区切り.名),[..町の目標],(人口,数)=>{
            foreach(ref readonly var 人 in 人口.人.AsSpan()){ 数[(人口.世帯[人.世帯].町*2+人.性)*町の区切り.数+町の区切り.位置(人.年齢)]++; }
        }));
        List<double>町の家族の目標=[];
        foreach(var 鍵 in 統計.町の鍵){
            double 値(string 列)=>統計.町と家族の表.値("総数|"+鍵,列);
            var 総数=値("総数");
            var 直し=割る(総数,総数-値("世帯の家族類型「不詳」"));
            double[]行=[値(町の家族[0]),値(町の家族[1]),値("核家族世帯")-値(町の家族[0])-値(町の家族[1]),値(町の家族[3]),値(町の家族[4]),値(町の家族[5])];
            町の家族の目標.AddRange(行.Select(数=>数*直し));
        }
        表.Add(new("町ごとの家族の種類",false,名を組む(統計.町の名,町の家族),[..町の家族の目標],static (人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 種=家族の種類.調べる(人口.家族(番));
                if(種<0){ continue; }
                var 位=種 switch{ 家族の種類.夫婦のみ=>0,家族の種類.夫婦と子=>1,<=家族の種類.女親と子=>2,<=家族の種類.ほかの親族のみ=>3,家族の種類.非親族を含む=>4,_=>5 };
                数[人口.世帯[番].町*6+位]++;
            }
        }));
        return 表;
    }

    private static int 働く人だけ(人 人,int 値){
        if(人.働く){ return 値; }
        return -1;
    }

    private static double 割る(double 上,double 下){
        if(下<=0){ return 0; }
        return 上/下;
    }

    private static 目標の表 人の表(string 名,年齢の区切り 区切り,string[]種類,double[][][]値,Func<人,int>読む)=>new(名,false,名を組む(["男","女"],区切り.名,種類),[..値.SelectMany(static 性=>性.SelectMany(static 行=>行))],(人口,数)=>{
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            var 区=区切り.位置(人.年齢);
            if(区<0||人.年齢<15){ continue; }
            var 種=読む(人);
            if(種>=0){ 数[(人.性*区切り.数+区)*種類.Length+種]++; }
        }
    });

    /// <summary>
    /// 取っておく表の場所。環境変数 STATISTICS_VAULT に、リポジトリの外の保管場所を渡す。
    /// </summary>
    internal static string 取っておく所(string 根,string 名){
        if(取っておく置き場(根) is not { } 置き場){ throw new DirectoryNotFoundException("取っておく表がない。環境変数 STATISTICS_VAULT に、リポジトリの外の保管場所を書く"); }
        return Path.Combine(置き場,名+".csv");
    }

    /// <summary>取っておく表のフォルダー。保管場所が分からなければ null。中は開かない。</summary>
    internal static string?取っておく置き場(string 根){
        var 保管=Environment.GetEnvironmentVariable("STATISTICS_VAULT");
        if(!string.IsNullOrEmpty(保管)&&Directory.Exists(Path.Combine(保管,"取っておく"))){ return Path.Combine(保管,"取っておく"); }
        var 元=Path.Combine(根,"取っておく");
        // 表を移した後に空のフォルダーだけが残ることがあるので、中に表がある時だけ使う。
        if(Directory.Exists(元)&&Directory.EnumerateFiles(元,"*.csv").Any()){ return 元; }
        return null;
    }

    /// <summary>
    /// 作り方に使わず、採点だけが読む表。欄の中身は表示しない。ここを見て作り方を直したら、「使った表」へ移し、別の表を取っておく。
    /// </summary>
    internal static List<目標の表>取っておいた表(string 根,人口の統計 統計){
        string 所(string 名)=>取っておく所(根,名);
        string[]性=["男","女"];
        var 種類=家族の種類.数;
        string[]配偶の種類=["未婚","有配偶","死別","離別"];
        var 全員=new 統計の表(所("家族の種類と年齢_全員"),"男女","年齢");
        var 配偶ごと=配偶の種類.Select(名=>new 統計の表(所("家族の種類と年齢_"+名),"男女","年齢")).ToArray();
        年齢の区切り 区切り=new(配偶ごと[0].鍵の列.Where(static 鍵=>鍵.StartsWith("1_男|",StringComparison.Ordinal)).Select(static 鍵=>鍵[4..]));
        var 家族の目標=new double[2*区切り.数*4*種類];
        for(var 性番=0;性番<2;性番++){
            var 名=人口の統計.性の名[性番];
            for(var 種=0;種<種類;種++){
                var 列=人口の統計.家族の列[種];
                // 年齢の分からない人は、同じ性別と家族の種類の中で、分かっている人の割合で分ける。
                var 合計=全員.値($"{名}|00_総数",列);
                var 年齢の直し=割る(合計,合計-全員.値($"{名}|22_年齢「不詳」",列));
                for(var 区=0;区<区切り.数;区++){
                    var 鍵=$"{名}|{区切り.名[区]}";
                    double[]数=[..配偶ごと.Select(表=>表.値(鍵,列))];
                    // 配偶関係の分からない人も、同じ性別、年齢、家族の種類の中で分ける。
                    var 直し=割る(全員.値(鍵,列),数.Sum())*年齢の直し;
                    for(var 配=0;配<4;配++){ 家族の目標[((性番*区切り.数+区)*4+配)*種類+種]=数[配]*直し; }
                }
            }
        }
        List<目標の表>表=[
            new("配偶関係と家族の種類",true,名を組む(性,区切り.名,配偶の種類,家族の種類.名),家族の目標,(人口,数)=>{
                for(var 番=0;番<人口.世帯.Length;番++){
                    var 家族=人口.家族(番);
                    var 種=家族の種類.調べる(家族);
                    if(種<0){ continue; }
                    foreach(ref readonly var 人 in 家族){
                        var 区=区切り.位置(人.年齢);
                        if(人.年齢>=15&&区>=0){ 数[((人.性*区切り.数+区)*4+(int)人.配偶)*種類+種]++; }
                    }
                }
            }),
        ];

        // 仕事の分からない夫婦は、同じ子の数と年齢の中で、分かっている夫婦の割合で分ける。
        var 仕事=new 統計の表(所("夫婦の働き方"),"夫の労働力状態","子供の有無・数","最年少の子供の年齢");
        string[]働くか=["1_就業者","2_非就業者"];
        string[]子の欄=["1_子供なし|0_総数",..new[]{ "21_子供が1人","22_子供が2人","23_子供が3人以上" }.SelectMany(static 子=>働き方の末の子.Select(末=>$"{子}|{末}"))];
        List<double>仕事の目標=[];
        foreach(var 子 in 子の欄){
            double[]数=[..働くか.SelectMany(夫=>働くか.Select(妻=>仕事.値($"{夫}|{子}",妻)))];
            var 直し=割る(仕事.値($"0_総数|{子}","0_総数"),数.Sum());
            仕事の目標.AddRange(数.Select(値=>値*直し));
        }
        表.Add(new("夫婦の働き方",true,名を組む(子の欄,["夫が働く","夫が働かない"],["妻が働く","妻が働かない"]),[..仕事の目標],static (人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                if(!夫婦を調べる(家族,out var 夫,out var 妻,out var 子,out var 末)){ continue; }
                var 欄=0;
                if(子>0){
                    欄=1+(Math.Min(子,3)-1)*9+末の子の区切り(末);
                    if(末>=20){ 欄++; }
                }
                var 位=欄*4;
                if(!家族[夫].働く){ 位+=2; }
                if(!家族[妻].働く){ 位++; }
                数[位]++;
            }
        }));
        return 表;
    }

    /// <summary>一度は取っておいたが、外れの理由を調べるために中身を見た表。見本の調査なので、使った表の線は当てはめない。</summary>
    internal static 目標の表 世帯の所得の表(人口の統計 統計){
        // 2022 年の見本の調査なので、割合だけを使い、2020 年の世帯の数に合わせる。
        var 所得=統計.世帯の所得の表;
        string[]所得の区切り=[..所得.鍵の列.Where(static 鍵=>鍵.StartsWith("0_総数|",StringComparison.Ordinal)).Select(static 鍵=>鍵[5..]).Where(static 名=>名!="00_総数")];
        int[]下限=[0,100,200,300,400,500,600,700,800,900,1000,1250,1500,2000];
        if(所得の区切り.Length!=下限.Length){ throw new InvalidDataException($"世帯の所得の区切りが {所得の区切り.Length} 個ある"); }
        string[]列の名=["11_うち夫婦のみの世帯","12_うち夫婦と親から成る世帯","13_うち夫婦と子供から成る世帯","14_うち夫婦、子供と親から成る世帯"];
        List<double>所得の目標=[];
        foreach(var 名 in 所得の区切り){
            double 値(string 列)=>所得.値("0_総数|"+名,列);
            所得の目標.AddRange(列の名.Select(値));
            所得の目標.Add(Math.Max(0,値("1_一般世帯")-列の名.Sum(値)));
            所得の目標.Add(値("2_単身世帯"));
        }
        var 倍=統計.世帯の数/所得の目標.Sum();
        return new("世帯の所得と家族の種類",false,名を組む(所得の区切り,["夫婦のみ","夫婦と親","夫婦と子","夫婦と子と親","そのほか","ひとり"]),[..所得の目標.Select(値=>値*倍)],(人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                var 種=家族の種類.調べる(家族);
                if(種<0){ continue; }
                var 合計=0;
                foreach(ref readonly var 人 in 家族){ 合計+=人.年収+人.年金; }
                var 列=種 switch{ 家族の種類.夫婦のみ=>0,家族の種類.夫婦と両親 or 家族の種類.夫婦とひとり親=>1,家族の種類.夫婦と子=>2,家族の種類.夫婦と子と両親 or 家族の種類.夫婦と子とひとり親=>3,家族の種類.ひとり=>5,_=>4 };
                数[Array.FindLastIndex(下限,低=>低<=合計)*6+列]++;
            }
        });
    }

    /// <summary>
    /// 家族の種類と世帯の所得。住宅・土地統計調査（2023 年か 2018 年）による。どちらも中身を見て、作り方を直すのに使った。
    /// 所得の聞き方と年が就業構造基本調査と違うので、全国の 2 つの調査の比で直してから比べる。
    /// 直し方は、一宮市の行を開く前に決め、愛知県の行で確かめた（直した後の外れの真ん中は、2023 年が 3.0%、2018 年が 4.7%）。
    /// </summary>
    internal static 目標の表 住宅の調査の表(string 根,人口の統計 統計,int 年){
        var 元=new 統計の表(統計の置き場.市の表(根,$"世帯の所得と家族の種類_住宅{年}.csv"),"家族類型");
        var 全国の行=File.ReadLines(Path.Combine(根,"全国","世帯の所得の調査の違い.csv")).Select(static 文=>文.Split(',')).ToArray();
        var 年の列=Array.FindIndex(全国の行[0],名=>名=="住宅・土地統計調査_"+年);
        var 全国=全国の行[1..];
        string[]種の名=["夫婦のみ","夫婦と子","そのほか","ひとり"];
        string[]所得=[..全国.Take(6).Select(static 行=>行[1])];
        // 年によって、列の番号の桁が違う。
        string[]列=[..new[]{ "1_300万円未満","2_300～500万円未満","3_500～700万円未満","4_700～1000万円未満","5_1000～1500万円未満","6_1500万円以上" }.Select(名=>元.値の列.Single(列=>列.TrimStart('0')==名))];
        double[]行(string 頭){
            var 鍵=元.鍵の列.Single(鍵=>鍵.StartsWith(頭,StringComparison.Ordinal));
            return [..列.Select(名=>元.値(鍵,名))];
        }
        double[][]数=[行("111_"),行("112_"),行("0_"),行("3_")];
        for(var 組=0;組<列.Length;組++){ 数[2][組]-=数[0][組]+数[1][組]+数[3][組]; }
        // 2020 年の世帯の数は、国勢調査による。
        var 世帯=new double[4];
        foreach(var 並び in 統計.人数と種類){
            for(var 種=0;種<並び.Length;種++){ 世帯[住宅の調査の種(種)]+=並び[種]; }
        }
        List<double>目標=[];
        for(var 種=0;種<4;種++){
            var 今=種;
            double 全国の割合(int 番,int 列番)=>double.Parse(全国[今*6+番][列番],System.Globalization.CultureInfo.InvariantCulture);
            double[]直した=[..Enumerable.Range(0,6).Select(番=>数[今][番]*全国の割合(番,2)/全国の割合(番,年の列))];
            目標.AddRange(直した.Select(値=>値*世帯[今]/直した.Sum()));
        }
        return new($"家族の種類と世帯の所得（住宅の調査{年}年）",false,名を組む(種の名,所得),[..目標],static (人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                var 種=家族の種類.調べる(家族);
                if(種<0){ continue; }
                var 合計=0;
                foreach(ref readonly var 人 in 家族){ 合計+=人.年収+人.年金; }
                数[住宅の調査の種(種)*6+合計 switch{ <300=>0,<500=>1,<700=>2,<1000=>3,<1500=>4,_=>5 }]++;
            }
        });
    }

    /// <summary>
    /// 1 人暮らしかどうかと世帯の所得。2017 年の就業構造基本調査による。作り方に使わず、欄の中身は表示しない。
    /// 2022 年との違いを、全国の 2 つの年の比で直してから比べる。
    /// 直し方と所得の区切りは、一宮市の行を開く前に決め、愛知県の行で確かめた（直した後の外れの真ん中は 3.7%）。
    /// </summary>
    internal static 目標の表 取っておいた2017年の表(string 根,人口の統計 統計){
        統計の表 元=new(統計の置き場.市の表(根,"世帯の所得と一人暮らし_2017.csv"),"世帯所得");
        var 全国=File.ReadLines(Path.Combine(根,"全国","一人暮らしかどうかと世帯の所得.csv")).Skip(1).Select(static 文=>文.Split(',')).ToArray();
        double 全国の値(int 番,int 列)=>double.Parse(全国[番][列],System.Globalization.CultureInfo.InvariantCulture);
        var 段=元.鍵の列.Where(static 鍵=>!鍵.StartsWith("00_",StringComparison.Ordinal)).ToArray();
        // 14 段の所得を 6 つにまとめる。
        int[]まとめ=[0,0,0,1,1,2,2,3,3,3,4,4,5,5];
        if(段.Length!=まとめ.Length){ throw new InvalidDataException($"世帯の所得の区切りが {段.Length} 個ある"); }
        var ひとり=統計.人数と種類.Sum(static 並び=>並び[家族の種類.ひとり]);
        double[]世帯=[統計.人数と種類.Sum(static 並び=>並び.Sum())-ひとり,ひとり];
        string[]列=["1_一般世帯","2_単身世帯"];
        List<double>目標=[];
        for(var 種=0;種<2;種++){
            var 数=new double[6];
            for(var 番=0;番<段.Length;番++){ 数[まとめ[番]]+=元.値(段[番],列[種]); }
            for(var 番=0;番<6;番++){ 数[番]*=全国の値(種*6+番,3)/全国の値(種*6+番,2); }
            目標.AddRange(数.Select(値=>値*世帯[種]/数.Sum()));
        }
        return new("1人暮らしかどうかと世帯の所得（2017年）",true,名を組む(["2人以上","ひとり"],[..全国.Take(6).Select(static 行=>行[1])]),[..目標],static (人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                var 種=家族の種類.調べる(家族);
                if(種<0){ continue; }
                var 合計=0;
                foreach(ref readonly var 人 in 家族){ 合計+=人.年収+人.年金; }
                var 行=0;
                if(種==家族の種類.ひとり){ 行=6; }
                数[行+合計 switch{ <300=>0,<500=>1,<700=>2,<1000=>3,<1500=>4,_=>5 }]++;
            }
        });
    }

    private static int 住宅の調査の種(int 種)=>種 switch{ 家族の種類.夫婦のみ=>0,家族の種類.夫婦と子=>1,家族の種類.ひとり=>3,_=>2 };

    /// <summary>
    /// 妻の年齢、世帯の所得、夫婦が働いているか。作り方に使わず、欄の中身は表示しない。
    /// 見本の揺れを小さくするため、中を見る前に、所得を 4 つにまとめ、家族の種類は足し合わせると決めた。
    /// </summary>
    internal static 目標の表 取っておいた見本の表(string 根){
        var 元=new 統計の表(取っておく所(根,"妻の年齢と世帯の所得と働き方_2022"),"妻の年齢","世帯の家族類型・６歳未満の子供の有無","世帯所得");
        string[]妻の年齢=["1_30歳未満","2_30～39歳","3_40～49歳","4_50～59歳","5_60～69歳","6_70歳以上"];
        string[]所得=["300万円未満","300～599万円","600～999万円","1000万円以上"];
        string[]働き方=["1_夫婦ともに有業","2_夫が有業で妻が無業","3_夫が無業で妻が有業","4_夫婦ともに無業"];
        var 目標=new double[妻の年齢.Length*所得.Length*働き方.Length];
        foreach(var 鍵 in 元.鍵の列){
            var 分けた=鍵.Split('|');
            var 妻=Array.IndexOf(妻の年齢,分けた[0]);
            var 位=int.Parse(分けた[2][..2]);
            if(妻<0||分けた[1]!="0_総数"||位==0){ continue; }
            var 組=位 switch{ <=3=>0,<=6=>1,<=10=>2,_=>3 };
            for(var 働=0;働<働き方.Length;働++){ 目標[(妻*所得.Length+組)*働き方.Length+働]+=元.値(鍵,働き方[働]); }
        }
        // この表に入る 4 つの家族の種類の、2020 年の世帯の数に合わせる。
        const double 夫婦の世帯=31070+46456+563+1966+2220+3993;
        var 倍=夫婦の世帯/目標.Sum();
        return new("妻の年齢、世帯の所得、夫婦の働き方",true,名を組む(妻の年齢,所得,働き方),[..目標.Select(値=>値*倍)],(人口,数)=>{
            for(var 番=0;番<人口.世帯.Length;番++){
                var 家族=人口.家族(番);
                if(家族の種類.調べる(家族) is not (家族の種類.夫婦のみ or 家族の種類.夫婦と子 or (>=家族の種類.夫婦と両親 and <=家族の種類.夫婦と子とひとり親))){ continue; }
                夫婦を調べる(家族,out var 夫,out var 妻,out _,out _);
                var 合計=0;
                foreach(ref readonly var 人 in 家族){ 合計+=人.年収+人.年金; }
                var 組=合計 switch{ <300=>0,<600=>1,<1000=>2,_=>3 };
                var 働=0;
                if(!家族[夫].働く){ 働+=2; }
                if(!家族[妻].働く){ 働++; }
                数[(Math.Clamp(家族[妻].年齢/10-2,0,5)*所得.Length+組)*働き方.Length+働]++;
            }
        });
    }
}
