namespace 人工人間;

/// <summary>全国から借りた表。一宮市の値が見つからない物だけに使う。</summary>
internal sealed class 全国の値 {
    internal readonly int[]末の子の下限;
    /// <summary>末の子の年齢ごとの、母が働く割合。</summary>
    internal readonly double[]母が働く;
    /// <summary>働く母のうち、仕事が主である人の割合。正規の全員と、「その他」の半分と置く。</summary>
    internal readonly double[]母は仕事が主;
    /// <summary>［性］。月額 1 万円ごとの人数。</summary>
    internal readonly double[][]厚生年金;
    /// <summary>［性］。65 歳前の厚生年金が始まる年齢。2020 年は男 63 歳と女 61 歳、2010 年はどちらも 60 歳。</summary>
    internal readonly int[]早い年金の年齢;
    /// <summary>［性］［5 歳ごとの年齢］［配偶関係］。働く人の割合。死別と離別は、同じ値を使う。</summary>
    internal readonly double[][][]働く割合;
    /// <summary>［性］［5 歳ごとの年齢］。配偶関係を問わない、働く人の割合。</summary>
    internal readonly double[][]全員の働く割合;
    /// <summary>夫婦の働き方の表の、妻の年齢の区切り。</summary>
    internal readonly int[]妻の年齢の下限;
    /// <summary>［妻の年齢］。夫が働いている割合。</summary>
    internal readonly double[]夫が働く;
    /// <summary>［妻の年齢］。夫が働いている時の妻の働きやすさが、働いていない時の何倍か（オッズの比）。</summary>
    internal readonly double[]働き方の近さ;
    private const double 年齢の幅の分=1.2;

    internal 全国の値(string 根,string 母の年="2021",string 年金の年="2020年度末",string 働きの年="2022"){
        double[][]読む(string 名)=>[..File.ReadLines(Path.Combine(根,"全国",名+".csv")).Skip(1).Select(static 文=>文.Split(',').Select(static 値=>double.Parse(値,System.Globalization.CultureInfo.InvariantCulture)).ToArray())];
        var 母=読む($"末の子の年齢と母の仕事_{母の年}");
        this.末の子の下限=[..母.Select(static 行=>(int)行[0])];
        this.母が働く=[..母.Select(static 行=>行[1]/(行[1]+行[5]))];
        this.母は仕事が主=[..母.Select(static 行=>(行[2]+行[4]/2)/行[1])];
        var 年金=読む($"厚生年金の月額_{年金の年}");
        this.厚生年金=[[..年金.Select(static 行=>行[1])],[..年金.Select(static 行=>行[2])]];
        this.早い年金の年齢=[63,61];
        if(string.CompareOrdinal(年金の年,"2013")<0){ this.早い年金の年齢=[60,60]; }
        var 働く人=読む($"配偶関係ごとの働く人_{働きの年}").GroupBy(static 行=>(int)行[0]).OrderBy(static 組=>組.Key).Select(static 組=>組.ToArray()).ToArray();
        this.全員の働く割合=[..働く人.Select(static 表=>表.Select(static 行=>(行[3]+行[5]+行[7])/(行[2]+行[4]+行[6])).ToArray())];
        this.働く割合=[..働く人.Select((表,性)=>表.Select((行,区)=>{
            // 人の少ない欄（若い有配偶など）は、全員の割合へ寄せる。
            double 寄せる(int 列)=>(行[列+1]+20000*this.全員の働く割合[性][区])/(行[列]+20000);
            return new[]{ 寄せる(2),寄せる(4),寄せる(6),寄せる(6) };
        }).ToArray())];
        var 夫婦=読む($"妻の年齢と夫婦の働き方_{働きの年}");
        this.妻の年齢の下限=[..夫婦.Select(static 行=>(int)行[0])];
        this.夫が働く=[..夫婦.Select(static 行=>(行[1]+行[2])/(行[1]+行[2]+行[3]+行[4]))];
        this.働き方の近さ=[..夫婦.Select(static 行=>{
            var 比=行[1]*行[4]/(行[2]*行[3]);
            // 50 歳からは、10 歳の幅の中の年齢の違いだけでも、夫婦の働き方は似る。住民を数えて見積もったその分を除く［推定］。
            if(行[0]>=50){ 比/=年齢の幅の分; }
            return 比;
        })];
    }

    internal int 妻の年齢の位置(int 年齢)=>Array.FindLastIndex(this.妻の年齢の下限,低=>低<=年齢);

    internal static int 働く年齢の区切り(int 年齢)=>Math.Clamp(年齢/5-3,0,14);

    internal int 位置(int 末の子)=>Array.FindLastIndex(this.末の子の下限,低=>低<=末の子);
}

/// <summary>
/// 本命の作り方の 3 段目。学歴、働き方、産業、所得を、性別と年齢ごとの市の人数にちょうど合わせて配る。
/// 誰に配るかは、家族、学校、相手の仕事で決まる出やすさで変える。年金は、全国の分布から引く。
/// </summary>
internal sealed class 仕事を決める {
    private readonly 人口の統計 統計;
    private readonly 全国の値 全国;
    private readonly くじ[]厚生年金;
    /// <summary>［性］［5 歳ごとの年齢］［配偶関係］。働く人の割合。</summary>
    private readonly double[][][]働く割合;
    /// <summary>［性］［所得の表の年齢の区切り］。未婚で働く人の、所得の区切りの平均の位置。</summary>
    private readonly double[][]未婚の所得;

    internal 仕事を決める(人口の統計 統計,全国の値 全国){
        this.統計=統計;
        this.全国=全国;
        this.厚生年金=[..全国.厚生年金.Select(static 行=>new くじ(行))];
        this.働く割合=[..Enumerable.Range(0,2).Select(性=>人口の統計.行列(15,4,(区,種)=>this.割合(性,区,種)))];
        this.未婚の所得=[..Enumerable.Range(0,2).Select(性=>Enumerable.Range(0,統計.所得の区切り.数).Select(区=>平均の位置(統計.未婚の所得[性][区])).ToArray())];
    }

    /// <summary>市の同じ年齢の人の働く割合を、全国の表の、配偶関係ごとの働きやすさの比（オッズの比）で動かす。</summary>
    private double 割合(int 性,int 区,int 種){
        var (人,働く人)=(0.0,0.0);
        for(var 齢=15+区*5;齢<=人口の統計.最高年齢&&(区==14||齢<20+区*5);齢++){
            人+=this.統計.人の数(性,齢);
            働く人+=this.統計.働く人の数(性,齢);
        }
        var 市=Math.Clamp(働く人/人,0.002,0.998);
        var 比=オッズ(市)*オッズ(this.全国.働く割合[性][区][種])/オッズ(this.全国.全員の働く割合[性][区]);
        return Math.Clamp(比/(1+比),0.002,0.995);
    }

    private static double オッズ(double 割合)=>割合/(1-割合);

    private static double 平均の位置(double[]行){
        var (和,合計)=(0.0,0.0);
        for(var 番=0;番<行.Length;番++){
            和+=番*行[番];
            合計+=行[番];
        }
        if(合計<=0){ return -1; }
        return 和/合計;
    }

    internal void する(人口 人口,ulong 種){
        乱数 乱数=new(種,12,0);
        var 末の子=末の子の年齢(人口);
        var 親と住む=親と住む世帯(人口);
        var 人=人口.人;
        for(var 番=0;番<人.Length;番++){
            人[番].学歴=学歴.なし;
            人[番].働き=働き.なし;
            人[番].産業=人口.産業なし;
        }
        // 相手に合わせて決める物があるので、男を先に決める。
        for(var 性=0;性<2;性++){
            var 今の性=性;
            foreach(var (区,組) in 分ける(人,性,this.統計.学歴の区切り)){
                var 札=配る(組,this.学歴の枚数(性,区),(番,重み)=>学歴の重み(人,番,重み),ref 乱数);
                for(var 位=0;位<組.Length;位++){ 人[組[位]].学歴=(学歴)札[位]; }
            }
            foreach(var (区,組) in 分ける(人,性,this.統計.働きの区切り)){
                var 札=配る(組,this.統計.働き[性][区],(番,重み)=>this.働きの重み(人,番,末の子[人[番].世帯],重み),ref 乱数);
                for(var 位=0;位<組.Length;位++){ 人[組[位]].働き=(働き)札[位]; }
            }
            foreach(var (区,全員) in 分ける(人,性,this.統計.産業の区切り)){
                int[]組=[..全員.Where(番=>人[番].働く)];
                var 札=配る(組,this.統計.産業[性][区],(番,重み)=>this.産業の重み(人[番],重み),ref 乱数);
                for(var 位=0;位<組.Length;位++){ 人[組[位]].産業=(byte)札[位]; }
            }
            foreach(var (区,全員) in 分ける(人,性,this.統計.所得の区切り)){
                int[]組=[..全員.Where(番=>人[番].働く)];
                this.所得を配る(人,組,今の性,区,末の子,親と住む,ref 乱数);
            }
        }
        for(var 番=0;番<人.Length;番++){ this.年金を決める(ref 人[番],ref 乱数); }
    }

    /// <summary>通学する人の表が、学校にいる人の表より多い年齢では、学校にいる人を 2 つの表の真ん中の数にする。</summary>
    private double[]学歴の枚数(int 性,int 区){
        double[]数=[..this.統計.学歴[性][区]];
        var 働きの区=Array.IndexOf(this.統計.働きの区切り.下限,this.統計.学歴の区切り.下限[区]);
        if(働きの区<0||this.統計.働きの区切り.数-1==働きの区){ return 数; }
        var 通う=this.統計.働き[性][働きの区][(int)働き.通学]+this.統計.働き[性][働きの区][(int)働き.通学のかたわら仕事];
        if(通う>数[(int)学歴.在学]){ 数[(int)学歴.在学]=(数[(int)学歴.在学]+通う)/2; }
        return 数;
    }

    /// <summary>世帯ごとの、最も若い「子」の年齢。いなければ 255。</summary>
    private static byte[]末の子の年齢(人口 人口){
        var 結果=new byte[人口.世帯.Length];
        Array.Fill(結果,(byte)255);
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(人.役==役.子){ 結果[人.世帯]=Math.Min(結果[人.世帯],人.年齢); }
        }
        return 結果;
    }

    private static List<(int 区,int[]組)>分ける(人[]人,int 性,年齢の区切り 区切り){
        var 組=new List<int>[区切り.数];
        for(var 区=0;区<組.Length;区++){ 組[区]=[]; }
        for(var 番=0;番<人.Length;番++){
            if(人[番].性==性&&人[番].年齢>=15){ 組[区切り.位置(人[番].年齢)].Add(番); }
        }
        return [..組.Select(static (並び,区)=>(区,並び.ToArray())).Where(static 組=>組.Item2.Length>0)];
    }

    /// <summary>
    /// 札を、枚数を目標に合わせて配る。1 人ずつの出やすさを保ったまま、札ごとの倍率を枚数が合うまで直し、
    /// 引いた後の小さなずれは、札を替えても無理の少ない人から直す。
    /// </summary>
    internal static int[]配る(int[]組,double[]目標,Action<int,double[]>重みを書く,ref 乱数 乱数){
        var 種類=目標.Length;
        var 枚数=世帯を合わせる.割り振る(目標,組.Length);
        var 重み=new double[組.Length][];
        for(var 位=0;位<組.Length;位++){
            重み[位]=new double[種類];
            重みを書く(組[位],重み[位]);
            for(var 札=0;札<種類;札++){
                if(枚数[札]==0){ 重み[位][札]=0; }
            }
        }
        var 倍率=new double[種類];
        Array.Fill(倍率,1.0);
        for(var 回=0;回<60;回++){
            var 和=new double[種類];
            foreach(var 行 in 重み){
                var 合計=0.0;
                for(var 札=0;札<種類;札++){ 合計+=行[札]*倍率[札]; }
                if(合計<=0){ continue; }
                for(var 札=0;札<種類;札++){ 和[札]+=行[札]*倍率[札]/合計; }
            }
            for(var 札=0;札<種類;札++){
                if(和[札]>0){ 倍率[札]=Math.Clamp(倍率[札]*枚数[札]/和[札],1e-9,1e9); }
            }
        }
        var 結果=new int[組.Length];
        var 余り=new int[種類];
        for(var 札=0;札<種類;札++){ 余り[札]=-枚数[札]; }
        for(var 位=0;位<組.Length;位++){
            var 合計=0.0;
            for(var 札=0;札<種類;札++){
                重み[位][札]*=倍率[札];
                合計+=重み[位][札];
            }
            var 目=乱数.整数(1_000_000_000)/1e9*合計;
            var 選ぶ=-1;
            for(var 札=0;札<種類;札++){
                if(重み[位][札]<=0){ continue; }
                選ぶ=札;
                目-=重み[位][札];
                if(目<0){ break; }
            }
            if(選ぶ<0){ throw new InvalidOperationException("配れる札のない人がいる"); }
            結果[位]=選ぶ;
            余り[選ぶ]++;
        }
        for(var 回=0;回<組.Length*20;回++){
            if(!余り.Any(static 数=>数<0)){ break; }
            // どうしても合わない札が 1 つあっても、ほかの札は直せるように、順番に見る。
            var 足りない=回%種類;
            if(余り[足りない]>=0){ continue; }
            var (最も,良さ)=(-1,0.0);
            var つなぎ=-1;
            for(var 候補=0;候補<40;候補++){
                var 位=乱数.整数(組.Length);
                var 今=結果[位];
                if(今==足りない||重み[位][足りない]<=0){ continue; }
                if(余り[今]<=0){
                    つなぎ=位;
                    continue;
                }
                var 比=重み[位][足りない]/重み[位][今];
                if(比>良さ){ (最も,良さ)=(位,比); }
            }
            // 余った札の人が直接は替われないこともある。その時は、間に別の札の人を 1 人はさむ。
            if(最も<0&&乱数.整数(4)==0){ 最も=つなぎ; }
            if(最も<0){ continue; }
            余り[結果[最も]]--;
            余り[足りない]++;
            結果[最も]=足りない;
        }
        return 結果;
    }

    private static void 学歴の重み(人[]全員,int 番,double[]重み){
        ref readonly var 人=ref 全員[番];
        for(var 種=0;種<重み.Length;種++){
            重み[種]=0;
            if(人.年齢>=あり得ない物.学歴の最低((学歴)種)){ 重み[種]=1; }
        }
        var 在学=人.年齢 switch{ <=17=>40,18=>4,19=>2,20=>1.6,21=>1.5,22=>0.6,23=>0.25,24=>0.15,_=>0.05 };
        if(人.配偶!=配偶.未婚){ 在学*=0.02; }
        重み[(int)学歴.在学]=在学;
        if(人.相手<0||全員[人.相手].学歴<学歴.小学校||全員[人.相手].学歴==学歴.なし){ return; }
        // 夫婦の学歴は近いことが多い［仮定］。
        for(var 種=(int)学歴.小学校;種<重み.Length;種++){
            var 離れ=Math.Abs(種-(int)全員[人.相手].学歴);
            if(離れ==0){
                重み[種]*=2;
            }else if(離れ==1){
                重み[種]*=1.3;
            }
        }
    }

    private void 働きの重み(人[]全員,int 番,int 末の子,double[]重み){
        ref readonly var 人=ref 全員[番];
        Array.Clear(重み);
        if(人.学歴==学歴.在学){
            // 学校にいる人のほとんどは通学だが、ほかの答えもわずかにある。
            Array.Fill(重み,0.02);
            重み[(int)働き.通学]=1;
            重み[(int)働き.通学のかたわら仕事]=1;
            return;
        }
        var 働く=this.働く割合[人.性][全国の値.働く年齢の区切り(人.年齢)][(int)人.配偶];
        var 仕事が主=0.98;
        var 家事=0.1;
        var 休業=0.02;
        if(人.性==1){
            仕事が主=0.93;
            家事=0.35;
            if(人.配偶!=配偶.未婚){
                仕事が主=0.55;
                家事=0.85;
            }
        }
        var 幼い子=末の子<18;
        if(人.役==役.妻&&幼い子){
            var 位=this.全国.位置(末の子);
            働く=this.全国.母が働く[位];
            仕事が主=this.全国.母は仕事が主[位];
            家事=0.97;
            if(末の子<=1){ 休業=0.3; }
        }else if(人.役==役.ひとり親&&幼い子){
            働く=0.86;
            仕事が主=0.85;
        }else if(人.役==役.夫&&幼い子){
            働く=Math.Max(働く,0.98);
        }else if(人.役==役.妻&&人.年齢<50){
            働く=0.78;
        }
        // 次の倍率は、市の値が見つからないので置いた［仮定］。
        var 倍=1.0;
        if(人.役==役.施設){
            倍=0.05;
        }else if(人.役==役.ひとり&&人.性==0){
            倍=1.4;
        }else if(人.役==役.子&&人.年齢>=25){
            倍=0.8;
        }
        if(人.性==1&&人.相手>=0){
            // 夫が働く時と働かない時の差を、表の比に合わせる。両方を合わせた妻全体の働きやすさは、おおよそ変えない。
            var 位=this.全国.妻の年齢の位置(人.年齢);
            var 夫が働く=this.全国.夫が働く[位];
            if(全員[人.相手].働く){
                倍*=Math.Pow(this.全国.働き方の近さ[位],1-夫が働く);
            }else{
                倍/=Math.Pow(this.全国.働き方の近さ[位],夫が働く);
            }
        }
        var 比=働く/(1-働く)*倍;
        働く=比/(1+比);
        重み[(int)働き.主に仕事]=働く*仕事が主*(1-休業);
        重み[(int)働き.家事のほか仕事]=働く*(1-仕事が主)*(1-休業);
        重み[(int)働き.休業]=働く*休業;
        重み[(int)働き.失業]=(1-働く)*0.1*(1-家事/2);
        重み[(int)働き.家事]=(1-働く)*家事;
        重み[(int)働き.その他]=(1-働く)*(1-家事);
    }

    private void 産業の重み(人 人,double[]重み){
        for(var 種=0;種<重み.Length;種++){
            重み[種]=1;
            var 字=this.統計.産業の名[種][0];
            // 学校と産業のつながりは、向きだけを置いた［仮定］。
            if(人.学歴 is 学歴.大学 or 学歴.大学院){
                if(字 is 'G' or 'J' or 'L' or 'O'){
                    重み[種]=2.5;
                }else if(字 is 'D' or 'E' or 'H'){
                    重み[種]=0.6;
                }
            }else if(人.学歴==学歴.在学&&(字 is 'I' or 'M')){
                重み[種]=3;
            }
        }
    }

    /// <summary>
    /// 同じ性別と年齢で働く人の中の、所得の順位のずれ。だれと暮らしているかで決まる。
    /// 世帯主の年齢ごとに、家族の種類の間の所得の順位が、愛知県と全国（2022 年）に近づくように置いた［推定］。
    /// 所得の水準は借りず、市の人数のままにする。
    /// </summary>
    internal static double 暮らし方のずれ(役 役,int 年齢,int 末の子,bool 親と住む){
        return 役 switch{
            役.ひとり=>0.3,
            役.子 when 年齢>=35=>-0.4,
            役.ひとり親 when 末の子<18=>1.3,
            役.夫 or 役.妻 when 親と住む=>-0.7,
            _=>0
        };
    }

    /// <summary>世帯ごとの、夫婦やひとり親の親が一緒に住んでいるか。</summary>
    private static bool[]親と住む世帯(人口 人口){
        var 結果=new bool[人口.世帯.Length];
        foreach(ref readonly var 人 in 人口.人.AsSpan()){
            if(人.役==役.親){ 結果[人.世帯]=true; }
        }
        return 結果;
    }

    /// <summary>所得の高そうな順に並べ、市の人数のとおりに区切りを割り当てる。だれと暮らしているかで順位を変え、未婚の人の並びは、市の未婚の人の所得に合うまでずらす。</summary>
    private void 所得を配る(人[]全員,int[]組,int 性,int 区,byte[]末の子,bool[]親と住む,ref 乱数 乱数){
        if(組.Length==0){ return; }
        var 枚数=世帯を合わせる.割り振る(this.統計.所得[性][区],組.Length);
        var 点=new double[組.Length];
        for(var 位=0;位<組.Length;位++){
            ref readonly var 人=ref 全員[組[位]];
            var 仕事=人.働き switch{ 働き.家事のほか仕事=>-2.2,働き.通学のかたわら仕事=>-3.0,働き.休業=>-0.3,_=>0 };
            var 学=人.学歴 switch{ 学歴.小学校=>-0.5,学歴.中学校=>-0.4,学歴.短大高専=>0.2,学歴.大学=>0.6,学歴.大学院=>1.0,_=>0 };
            // 4 つの一様な乱数の和で、つりがね形のばらつきを作る。標準偏差は 0.9。
            var ばらつき=0.0;
            for(var 回=0;回<4;回++){ ばらつき+=乱数.整数(1_000_000)/1e6-0.5; }
            点[位]=仕事+学+暮らし方のずれ(人.役,人.年齢,末の子[人.世帯],親と住む[人.世帯])+ばらつき*0.9*1.7320508;
        }
        var 札=new int[組.Length];
        var 順=new int[組.Length];
        void 割り当てる(double ずれ){
            var 並べる=new double[組.Length];
            for(var 位=0;位<組.Length;位++){
                順[位]=位;
                並べる[位]=点[位];
                if(全員[組[位]].配偶==配偶.未婚){ 並べる[位]+=ずれ; }
            }
            Array.Sort(並べる,順);
            var 次=0;
            for(var 種=0;種<枚数.Length;種++){
                for(var 番=0;番<枚数[種];番++){ 札[順[次++]]=種; }
            }
        }
        var (低,高)=(-1.5,1.5);
        for(var 回=0;回<12;回++){
            var 中=(低+高)/2;
            割り当てる(中);
            var (和,数)=(0.0,0);
            for(var 位=0;位<組.Length;位++){
                if(全員[組[位]].配偶!=配偶.未婚){ continue; }
                和+=札[位];
                数++;
            }
            if(数<30||this.未婚の所得[性][区]<0){
                割り当てる(-0.3);
                break;
            }
            if(和/数<this.未婚の所得[性][区]){
                低=中;
            }else{
                高=中;
            }
        }
        for(var 位=0;位<組.Length;位++){ 全員[組[位]].年収=単純な作り方.区切りから引く(札[位],ref 乱数); }
    }

    /// <summary>
    /// 厚生年金を受け取る人の割合（%）。［性］［働いていれば 1］。働く高齢者には自営業や農家が多いので、低くする。
    /// 全体では男 8 割、女 3 割になる。差の大きさは、夫婦の働き方ごとの世帯の所得（愛知県と全国、2022 年）に近づくように置いた［推定］。
    /// </summary>
    private static readonly int[][]厚生年金を持つ=[[97,50],[33,20]];

    /// <summary>
    /// 働いていない高齢者の、企業年金、個人年金、家賃、利子などの 1 年の額（万円）。年金に足して持つ。夫婦では、夫の側に足す。
    /// 高齢者世帯の平均は、仕送りと企業年金などが 28.8 万円、財産の収入が 22.9 万円である（国民生活基礎調査 2021 年）。散らばり方は置いた［推定］。
    /// </summary>
    private const int ほかの収入を持つ割合=40,ほかの収入の平均=80;

    /// <summary>公的年金。国民年金だけの人の額、遺族の上乗せは、おおよその値を置いた［仮定］。</summary>
    private void 年金を決める(ref 人 人,ref 乱数 乱数){
        人.年金=0;
        var 働くか=0;
        if(人.働く){ 働くか=1; }
        var 持つ=乱数.整数(100)<厚生年金を持つ[人.性][働くか];
        if(人.年齢<65){
            // 65 歳前の、報酬に比例する分だけの年金。始まる年齢は、生まれた年で決まる。
            if(持つ&&人.年齢>=this.全国.早い年金の年齢[人.性]){ 人.年金=(9-4*人.性)*12; }
            return;
        }
        // 十分の一万円を単位にした月額。
        int 月額;
        if(持つ){
            月額=this.厚生年金[人.性].引く(ref 乱数)*10+乱数.整数(10);
        }else{
            月額=36+乱数.整数(31);
        }
        if(人.性==1&&人.配偶==配偶.死別&&乱数.整数(100)<80){ 月額=Math.Max(月額,100+乱数.整数(50)); }
        人.年金=月額*12/10;
        if(!人.働く&&(人.性==0||人.相手<0)&&乱数.整数(100)<ほかの収入を持つ割合){
            人.年金+=(int)(-ほかの収入の平均*Math.Log((乱数.整数(1_000_000)+1)/1e6));
        }
    }
}

/// <summary>本命の作り方。世帯の形、町、仕事の順に決める。</summary>
internal sealed class 本命の作り方(人口の統計 統計,全国の値 全国) {
    internal const int 世帯の回数=40_000_000,町の回数=20_000_000;
    private readonly 世帯を合わせる 世帯=new(統計);
    private readonly 町を合わせる 町=new(統計);
    private readonly 仕事を決める 仕事=new(統計,全国);

    /// <summary>統計と同じ人数の住民を作る。同じ種からは、いつも同じ住民ができる。</summary>
    internal 人口 作る(ulong 種)=>this.作る(種,世帯の回数,町の回数);

    internal 人口 作る(ulong 種,int 世帯を動かす,int 町を動かす){
        var 人口=this.世帯.作る(種,世帯を動かす);
        this.町.する(人口,種,町を動かす);
        this.仕事.する(人口,種);
        return 人口;
    }
}
