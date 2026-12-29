using System.Globalization;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>
/// どの市、どの年でも、人口を男女と年齢 3 区分で答えるための材料を作る。元の値がない所は、県や全国の人口と、近い年の割合から埋める。
/// 埋めた値には段を付け、幅は、分かっている年を隠して当てた時の外れから決める。
/// </summary>
internal static class 必ず答える {
    private const int 始め=1920;
    /// <summary>1920 年から 2020 年までの国勢調査の回数。</summary>
    private const int 調査の数=21;
    /// <summary>その先、国連の見通しがある 2100 年までの、5 年ごとの節も足した数。</summary>
    private const int 節の数=37;
    /// <summary>男の 3 区分、女の 3 区分。</summary>
    private const int 欄=6;
    /// <summary>10 年の流れを、昔や先へ伸ばす時の弱まり方。1 年ごとに 10 分の 1 ずつ弱まる。隠して当てる試しで選んだ。</summary>
    private const double 弱まる年数=10;
    private const double 流れの下=0.6;
    private const double 流れの上=1.7;

    private static int 年番(int 年)=>(年-始め)/5;
    private static int 年(int 番)=>始め+番*5;

    /// <summary>市か県か国。人口と中身は、5 年ごとの節に並ぶ。</summary>
    internal sealed class 地域(string コード,string 親,string 名){
        internal readonly string コード=コード;
        internal readonly string 親=親;
        internal readonly string 名=名;
        internal readonly double[]人口=[..Enumerable.Repeat(double.NaN,節の数)];
        internal readonly double[][]中身=[..Enumerable.Range(0,節の数).Select(static _=>new double[欄])];
        internal readonly string[]段=new string[節の数];
        internal readonly string[]方法=new string[節の数];
        /// <summary>人口を、分かっている値から何年離れて当てたか。0 は、数えた値か、その足し算。</summary>
        internal readonly int[]離れ=new int[節の数];
        /// <summary>当時の市の範囲の人口。0 は、分からない。</summary>
        internal readonly double[]当時の市=new double[節の数];
        internal bool 確か(int 番)=>番<調査の数&&this.離れ[番]==0;
        internal void 印(int 番,string 段,string 方法,int 離れ){ (this.段[番],this.方法[番],this.離れ[番])=(段,方法,離れ); }
    }

    /// <summary>基の年の割合に、隣の 10 年の流れを弱めながら掛ける。</summary>
    internal static double 伸ばす(double 基,double 隣,int 離れ){
        if(基<=0||隣<=0){ return 基; }
        return 基*Math.Pow(Math.Clamp(基/隣,流れの下,流れの上),1-Math.Exp(-離れ/弱まる年数));
    }

    /// <summary>
    /// 親の人口の中の割合を伸ばして、人口を当てる。和は親の人口にそろえる。
    /// 組に抜けがある時（隠した市がある県）は、割合の和を基の年と同じに保つ。
    /// </summary>
    internal static double[]人口を当てる(IReadOnlyList<地域>組,地域 親,int 基,int 隣,double 親の先,int 離れ,bool 抜けがある){
        var 割合=組.Select(一つ=>伸ばす(一つ.人口[基]/親.人口[基],一つ.人口[隣]/親.人口[隣],離れ)).ToArray();
        var 直し=親の先/割合.Sum();
        if(抜けがある){ 直し*=組.Sum(一つ=>一つ.人口[基])/親.人口[基]; }
        return [..割合.Select(割=>割*直し)];
    }

    /// <summary>
    /// 親の年の中身に、基の年の「親との違い」を掛け、行の和（人口）と列の和（親の中身）にそろえる。
    /// 隠した市がある県では、列の和にはそろえない。
    /// </summary>
    internal static double[][]中身を当てる(IReadOnlyList<地域>組,地域 親,int 基,int 先,IReadOnlyList<double>行の和,bool 列もそろえる){
        var 表=組.Select(一つ=>{
            var 出=new double[欄];
            var 計=一つ.中身[基].Sum();
            for(var 列=0;列<欄;列++){
                var 違い=1.0;
                if(計>0){ 違い=一つ.中身[基][列]/計/(親.中身[基][列]/親.中身[基].Sum()); }
                出[列]=違い*親.中身[先][列];
            }
            return 出;
        }).ToArray();
        double[]?列の和=null;
        if(列もそろえる){ 列の和=親.中身[先]; }
        そろえる(表,行の和,列の和);
        return 表;
    }

    /// <summary>行の和と列の和に合うまで、交互にそろえる。最後は必ず行にそろえる。</summary>
    internal static void そろえる(double[][]表,IReadOnlyList<double>行の和,double[]?列の和){
        for(var 回=0;回<60;回++){
            if(列の和 is not null){
                for(var 列=0;列<列の和.Length;列++){
                    var 今=表.Sum(行=>行[列]);
                    if(今<=0){ continue; }
                    foreach(var 行 in 表){ 行[列]*=列の和[列]/今; }
                }
            }
            var 外れ=0.0;
            for(var 番=0;番<表.Length;番++){
                var 今=表[番].Sum();
                if(今<=0){ continue; }
                外れ=Math.Max(外れ,Math.Abs(行の和[番]/今-1));
                合計に合わせる(表[番],行の和[番]);
            }
            if(外れ<1e-6||列の和 is null){ break; }
        }
    }

    private static void 合計に合わせる(double[]中身,double 合計){
        var 今=中身.Sum();
        if(今<=0){ return; }
        for(var 列=0;列<中身.Length;列++){ 中身[列]*=合計/今; }
    }

    private static double 数(string 文)=>double.Parse(文,CultureInfo.InvariantCulture);
    private static int 整数(string 文)=>int.Parse(文,CultureInfo.InvariantCulture);

    private static int 欄の番号(string 性,string 区分){
        if(性 is not ("男" or "女")){ throw new InvalidDataException($"性の書き方が分からない: {性}"); }
        var 番=整数(区分);
        if(性=="女"){ 番+=3; }
        return 番;
    }

    internal static void 作る(DuckDBConnection 線,string 大きな市の表,string 明治の町の表){
        庫.実行(線,全国の庫.読む("必ず答える.sql"));
        var 封印した県=庫.文の列(線,"select distinct 地域コード from 長い年.使う where 隠した市がある").ToHashSet();
        地域 国=new("00000","","日本");
        var 県たち=庫.行(線,"select コード,名前 from 地域.市区町村 where 段='都道府県' order by 1").Select(static 行=>new 地域(行[0],"00000",行[1])).ToArray();
        var 市たち=庫.行(線,"select 地域コード,県,地域名 from 必ず.市の名簿 order by 1").Select(static 行=>new 地域(行[0],行[1],行[2])).ToArray();
        var 引く=県たち.Concat(市たち).Append(国).ToDictionary(static 一つ=>一つ.コード);
        var 組=市たち.GroupBy(static 一つ=>一つ.親).Select(組=>(県:引く[組.Key],市:組.ToArray(),封印:封印した県.Contains(組.Key))).ToArray();
        foreach(var 行 in 庫.行(線,"select 地域コード,年,性,区分,値 from 必ず.中身の材料")){ 引く[行[0]].中身[年番(整数(行[1]))][欄の番号(行[2],行[3])]=数(行[4]); }
        県と国を並べる(線,県たち,国);
        昔の大きな市(大きな市の表,市たち);
        昔の町(明治の町の表,市たち);
        市の人口を読む(線,引く,組);
        foreach(var (県,市,封印) in 組){
            戦前の市(県,市,封印);
            for(var 番=0;番<年番(1980);番++){ 移す(市,中身を当てる(市,県,年番(1980),番,[..市.Select(一つ=>一つ.人口[番])],!封印),番); }
        }
        先の見通し(国,県たち,組);
        書く(線,引く.Values);
        幅を測る(線,国,県たち,組);
        国の系列.作る(線);
        庫.実行(線,全国の庫.読む("必ず答える_節.sql"));
    }

    private static void 移す(IReadOnlyList<地域>組,double[][]表,int 番){
        for(var 位=0;位<組.Count;位++){ 表[位].CopyTo(組[位].中身[番],0); }
    }

    private static void 県と国を並べる(DuckDBConnection 線,地域[]県たち,地域 国){
        var 引く=県たち.ToDictionary(static 一つ=>一つ.コード);
        foreach(var 行 in 庫.行(線,"select 地域コード,年,値 from 必ず.県の人口の材料")){ 引く[行[0]].人口[年番(整数(行[1]))]=数(行[2]); }
        var 戦後すぐ=年番(1945);
        foreach(var 県 in 県たち){
            for(var 番=0;番<調査の数;番++){ 県.印(番,"元の値","国勢調査",0); }
            // 1945 年は数え年なので、中身は 1940 年と 1950 年の割合の間を取る。
            var 前=県.中身[戦後すぐ-1];
            var 後=県.中身[戦後すぐ+1];
            for(var 列=0;列<欄;列++){ 県.中身[戦後すぐ][列]=前[列]/前.Sum()+後[列]/後.Sum(); }
            合計に合わせる(県.中身[戦後すぐ],県.人口[戦後すぐ]);
            県.印(戦後すぐ,"元の値","1945 年の人口調査",0);
            if(県.コード=="46000"){ 県.印(年番(1950),"元の値","国勢調査。奄美群島は、まだ日本に戻っていなかったので入っていない",0); }
        }
        for(var 番=0;番<調査の数;番++){
            国.人口[番]=県たち.Sum(県=>県.人口[番]);
            for(var 列=0;列<欄;列++){ 国.中身[番][列]=県たち.Sum(県=>県.中身[番][列]); }
            国.印(番,"足し算","県の合計",0);
        }
        // 2020 年より先は、国連の見通しの動きだけを借り、2020 年の国勢調査の値からつなぐ。
        var 今=調査の数-1;
        var 見通し=庫.行(線,"select 年,性,区分,値 from 必ず.国連の日本").ToDictionary(static 行=>(年番(整数(行[0])),欄の番号(行[1],行[2])),static 行=>数(行[3]));
        for(var 番=調査の数;番<節の数;番++){
            for(var 列=0;列<欄;列++){ 国.中身[番][列]=国.中身[今][列]*見通し[(番,列)]/見通し[(今,列)]; }
            国.人口[番]=国.中身[番].Sum();
            国.印(番,"見通し","2020 年の国勢調査に、国連の中位の見通しの動きを掛けた",年(番)-2020);
        }
    }

    private static void 市の人口を読む(DuckDBConnection 線,Dictionary<string,地域>引く,(地域 県,地域[]市,bool 封印)[]組たち){
        var 封印=組たち.ToDictionary(static 組=>組.県.コード,static 組=>組.封印);
        // 1 つの行は、ある年の、昔の 1 つの市町村。値が空なら、紙から読めなかった町。新しい年から順に埋める。
        var 材料=庫.行(線,"select 年,地域コード,県,昔のコード,値,行き先の数,推定か,県の外か from 必ず.市の人口の材料 order by 1 desc,2,4");
        Dictionary<(string 町,int 番),double>町の値=[];
        // 当時の市に当たる町。番号が変わった市（堺市など）もあるので、1970 年に一番人口の多い町とする。
        var 中心=材料.Where(static 行=>行[0]=="1970"&&行[4].Length>0).GroupBy(static 行=>行[1]).ToDictionary(static 組=>組.Key,static 組=>組.MaxBy(static 行=>数(行[4]))![3]);
        foreach(var 組 in 材料.GroupBy(static 行=>(年:整数(行[0]),県:行[2]))){
            var 番=年番(組.Key.年);
            var 県=引く[組.Key.県];
            foreach(var 行 in 組.Where(static 行=>行[4].Length>0)){ 町の値[(行[3],番)]=数(行[4]); }
            var 読めない=組.Where(static 行=>行[4].Length==0).ToArray();
            foreach(var 行 in 読めない){ 町の値[(行[3],番)]=町を当てる(行[3],行[1],番,県); }
            // 読めない町の分を、県の人口から分かっている町を引いた残りにそろえる。隠した市がある県では引かず、当てたままにする。
            var 中=読めない.Where(static 行=>行[7]!="True").ToArray();
            if(中.Length>0&&!封印[県.コード]){
                var 残り=県.人口[番]-組.Where(static 行=>行[4].Length>0&&行[7]!="True").Sum(static 行=>数(行[4])/数(行[5]));
                HashSet<string>止めた=[];
                for(var 回=0;回<20;回++){
                    var 動かす=中.Where(行=>!止めた.Contains(行[3])).ToArray();
                    var 掛ける=(残り-中.Where(行=>止めた.Contains(行[3])).Sum(行=>町の値[(行[3],番)]/数(行[5])))/動かす.Sum(行=>町の値[(行[3],番)]/数(行[5]));
                    if(掛ける is not (>0.4 and <2.5)){ break; }
                    foreach(var 町 in 動かす.Select(static 行=>行[3]).Distinct()){ 町の値[(町,番)]*=掛ける; }
                    // 当時の市の人口を下回った市は、その人口で止め、ほかの町でそろえ直す。
                    var 足りない=動かす.Where(行=>中心.GetValueOrDefault(行[1])==行[3]&&町の値[(行[3],番)]<引く[行[1]].当時の市[番]).ToArray();
                    if(足りない.Length==0){ break; }
                    foreach(var 行 in 足りない){
                        町の値[(行[3],番)]=引く[行[1]].当時の市[番];
                        止めた.Add(行[3]);
                    }
                }
            }
            foreach(var 市の行 in 組.GroupBy(static 行=>行[1])){
                var 欠け=市の行.Any(static 行=>行[4].Length==0);
                var 分かれた=市の行.Any(static 行=>行[5]!="1");
                var 推定=市の行.Any(static 行=>行[6]=="True");
                var 和=市の行.Sum(行=>町の値[(行[3],番)]/数(行[5]));
                var 市=引く[市の行.Key];
                市.人口[番]=和;
                var (段,方法,離れ)=(欠け,推定,分かれた,市の行.Count()) switch{
                    (true,_,_,_)=>("近い材料","紙の表で読めない町があり、県の人口と、すぐ後の年の割合と流れから埋めた",Math.Max(5,1965-組.Key.年)),
                    (_,true,_,_)=>("近い材料","紙の表から読み、境界の違いを比で直したか、並び順で町を決めた",5),
                    (_,_,true,_)=>("近い材料","2 つに分かれた村の人口を、半分ずつにした",5),
                    (_,_,_,1)=>("元の値","国勢調査",0),
                    _=>("足し算","合併する前の市町村の合計",0),
                };
                市.印(番,段,方法,離れ);
            }
        }
        // 読めない町の人口を、5 年後の県の中の割合と流れから当てる。1950 年の、当時の市の人口が残っている市は、その値との真ん中を取る。
        double 町を当てる(string 町,string 市のコード,int 番,地域 県){
            if(!町の値.TryGetValue((町,番+1),out var 後)){ return 0; }
            var 割合=後/県.人口[番+1];
            var 隣=割合;
            if(町の値.TryGetValue((町,番+3),out var 遠い)){
                隣=遠い/県.人口[番+3];
            }else if(町の値.TryGetValue((町,番+2),out var 近い)&&近い>0){
                // 5 年の流れしか分からない時は、10 年分に直す。
                隣=割合*Math.Pow(近い/県.人口[番+2]/割合,2);
            }
            var 値=伸ばす(割合,隣,5)*県.人口[番];
            var 当時=引く[市のコード].当時の市[番];
            if(当時>0&&中心.GetValueOrDefault(市のコード)==町){ 値=Math.Sqrt(Math.Max(値,当時)*当時); }
            return 値;
        }
        // 県ごとまるごと材料がない年（沖縄県の 1960 年まで）は、すぐ後の年の割合を使う。
        foreach(var (県,市たち,_) in 組たち){
            for(var 番=調査の数-2;番>=年番(1950);番--){
                foreach(var 市 in 市たち.Where(市=>double.IsNaN(市.人口[番]))){
                    市.人口[番]=市.人口[番+1]/県.人口[番+1]*県.人口[番];
                    市.印(番,"近い材料","県の人口に、すぐ後の国勢調査の割合を掛けた",市.離れ[番+1]+5);
                }
            }
        }
    }

    private static void 昔の大きな市(string 所,地域[]市たち){
        表 元=new(所);
        var 名で=市たち.ToLookup(static 一つ=>一つ.名);
        foreach(var 行 in 元.行){
            if(名で[元.値(行,"市")].ToArray() is not [var 一つ]){ continue; }
            foreach(var 年 in new[]{ 1920,1930,1940,1950 }){
                if(元.値(行,年.ToString(CultureInfo.InvariantCulture)) is { Length:>0 } 文){ 一つ.当時の市[年番(年)]=数(文); }
            }
        }
    }

    /// <summary>1920 年の国勢調査の、当時の町の人口。大きな市の表に 1920 年の値がない市にだけ使う。</summary>
    private static void 昔の町(string 所,地域[]市たち){
        表 元=new(所);
        var コードで=市たち.ToDictionary(static 一つ=>一つ.コード);
        var 番=年番(1920);
        foreach(var 行 in 元.行){
            if(元.値(行,"年")!="1920"||!コードで.TryGetValue(元.値(行,"地域コード"),out var 市)||市.当時の市[番]>0){ continue; }
            市.当時の市[番]=数(元.値(行,"人"));
        }
    }

    /// <summary>今の市の範囲が、当時の市と同じ割合で動いたと見た時の人口。</summary>
    private static double 当時の市から(地域 市,int 番)=>市.当時の市[番]*市.人口[年番(1950)]/市.当時の市[年番(1950)];

    /// <summary>
    /// 1920 年から 1945 年まで。県の人口に、1950 年の割合と流れから出した割合を掛ける。
    /// 当時の市の人口が残っている市は、2 つの当て方の真ん中を取る。割合だけの当て方は多すぎ、当時の市だけの当て方は少なすぎることが多い。
    /// 1920 年の町の人口だけが分かる市は、当てた値がそれを下回る時に、その人口まで上げる。
    /// </summary>
    private static void 戦前の市(地域 県,地域[]市たち,bool 封印){
        var 基=年番(1950);
        Dictionary<地域,Dictionary<int,double>>比=[];
        double[]当てる(int 番)=>人口を当てる(市たち,県,基,年番(1960),県.人口[番],1950-年(番),封印);
        foreach(var 番 in new[]{ 年番(1920),年番(1930),年番(1940) }){
            var 値=当てる(番);
            for(var 位=0;位<市たち.Length;位++){
                var 市=市たち[位];
                if(市.当時の市[番]<=0||値[位]<=0){ continue; }
                if(市.当時の市[基]<=0){
                    if(市.当時の市[番]>値[位]){ 比[市]=new(){ [基]=1,[番]=市.当時の市[番]/値[位] }; }
                    continue;
                }
                if(!比.TryGetValue(市,out var 並び)){ 比[市]=並び=new(){ [基]=1 }; }
                並び[番]=Math.Sqrt(当時の市から(市,番)/値[位]);
            }
        }
        for(var 番=基-1;番>=0;番--){
            var 値=当てる(番);
            var 使える=値.Sum();
            var 決めた=new bool[市たち.Length];
            for(var 位=0;位<市たち.Length;位++){
                if(!比.TryGetValue(市たち[位],out var 並び)){ continue; }
                // 当時の市の人口がない年は、前と後ろの比の間を取る。それより前には、一番古い比を使う。
                var 後=並び.Keys.Where(節=>節>=番).DefaultIfEmpty(基).Min();
                var 前=並び.Keys.Where(節=>節<=番).DefaultIfEmpty(-1).Max();
                var 直し=並び[後];
                if(前<0){
                    直し=並び[並び.Keys.Min()];
                }else if(前<後){
                    直し=Math.Exp(Math.Log(並び[前])+(Math.Log(並び[後])-Math.Log(並び[前]))*(番-前)/(後-前));
                }
                値[位]=Math.Max(値[位]*直し,市たち[位].当時の市[番]);
                決めた[位]=true;
            }
            var 固定=値.Where((_,位)=>決めた[位]).Sum();
            var ほか=値.Where((_,位)=>!決めた[位]).Sum();
            for(var 位=0;位<市たち.Length;位++){
                if(ほか>0&&使える>固定){
                    if(!決めた[位]){ 値[位]*=(使える-固定)/ほか; }
                }else{
                    値[位]*=使える/(固定+ほか);
                }
                市たち[位].人口[番]=値[位];
                var 方法="県の人口に、1950 年の割合と戦後の流れを掛けた";
                if(決めた[位]){ 方法="県の人口に 1950 年の割合と流れを掛けた値と、当時の市の人口から出した値の、真ん中を取った"; }
                if(決めた[位]&&市たち[位].当時の市[基]<=0){ 方法="県の人口に 1950 年の割合と流れを掛けた値が、1920 年の当時の町の人口を下回ったので、そこまで上げた"; }
                市たち[位].印(番,"近い材料",方法,1950-年(番));
            }
        }
    }

    private static void 先の見通し(地域 国,地域[]県たち,(地域 県,地域[]市,bool 封印)[]組たち){
        var 今=調査の数-1;
        for(var 番=調査の数;番<節の数;番++){
            var 離れ=年(番)-2020;
            広げる(県たち,国,true);
            foreach(var (県,市,封印) in 組たち){ 広げる(市,県,!封印); }
            void 広げる(地域[]組,地域 親,bool 列も){
                var 値=人口を当てる(組,親,今,今-2,親.人口[番],離れ,!列も);
                for(var 位=0;位<組.Length;位++){
                    組[位].人口[番]=値[位];
                    組[位].印(番,"見通し","国連の日本の見通しを、2020 年の割合と、その前の 10 年の流れで分けた",離れ);
                }
                移す(組,中身を当てる(組,親,今,番,値,列も),番);
            }
        }
    }

    private static void 書く(DuckDBConnection 線,IEnumerable<地域>地域たち){
        using var 印=線.CreateAppender("必ず","節の印");
        using var 中身=線.CreateAppender("必ず","節の中身");
        string[]性=["男","女"];
        foreach(var 一つ in 地域たち){
            for(var 番=0;番<節の数;番++){
                印.CreateRow().AppendValue(一つ.コード).AppendValue(年(番)).AppendValue(一つ.人口[番]).AppendValue(一つ.段[番]).AppendValue(一つ.方法[番]).AppendValue(一つ.離れ[番]).AppendValue(一つ.当時の市[番]).EndRow();
                for(var 列=0;列<欄;列++){ 中身.CreateRow().AppendValue(一つ.コード).AppendValue(年(番)).AppendValue(性[列/3]).AppendValue(列%3).AppendValue(一つ.中身[番][列]).EndRow(); }
            }
        }
    }

    /// <summary>分かっている年を隠し、答える時と同じ関数で当てて、本当の値が当てた値の何倍だったかを集める。</summary>
    private static void 幅を測る(DuckDBConnection 線,地域 国,地域[]県たち,(地域 県,地域[]市,bool 封印)[]組たち){
        using var 足す=線.CreateAppender("必ず","試し");
        void 記す(string 種類,string 問い,int 基,int 先,地域 一つ,double 本当,double 当てた){
            if(本当>0&&当てた>0){ 足す.CreateRow().AppendValue(種類).AppendValue(問い).AppendValue(年(基)).AppendValue(Math.Abs(基-先)*5).AppendValue(一つ.コード).AppendValue(一つ.人口[基]).AppendValue(本当/当てた).EndRow(); }
        }
        // 中身は、人口は分かっている物として、形の外れだけを測る。
        void 形を試す(string 種類,地域[]組,地域 親,int 基,int 先,bool 列も){
            var 表=中身を当てる(組,親,基,先,[..組.Select(一つ=>一つ.人口[先])],列も);
            for(var 位=0;位<組.Length;位++){
                var 本当=組[位].中身[先];
                for(var 性=0;性<2;性++){
                    記す(種類,"性",基,先,組[位],本当.Skip(性*3).Take(3).Sum(),表[位].Skip(性*3).Take(3).Sum());
                    for(var 区分=0;区分<3;区分++){ 記す(種類,"性と年齢",基,先,組[位],本当[性*3+区分],表[位][性*3+区分]); }
                }
                for(var 区分=0;区分<3;区分++){ 記す(種類,"年齢",基,先,組[位],本当[区分]+本当[3+区分],表[位][区分]+表[位][3+区分]); }
            }
        }
        for(var 基=0;基<調査の数;基++){
            for(var 先=0;先<調査の数;先++){
                if(基==先){ continue; }
                var 離れ=Math.Abs(基-先)*5;
                var 隣=基+Math.Sign(基-先)*2;
                var 向き="先へ";
                if(先<基){ 向き="昔へ"; }
                if(基!=年番(1945)&&先!=年番(1945)){ 形を試す("県の年齢を"+向き,県たち,国,基,先,true); }
                if(基>=年番(1980)&&先>=年番(1980)){
                    foreach(var (県,市,封印) in 組たち){ 形を試す("市の年齢を"+向き,市,県,基,先,!封印); }
                }
                if(隣<0||隣>=調査の数){ continue; }
                var 県の値=人口を当てる(県たち,国,基,隣,国.人口[先],離れ,false);
                for(var 位=0;位<県たち.Length;位++){ 記す("県を"+向き,"総数",基,先,県たち[位],県たち[位].人口[先],県の値[位]); }
                if(Math.Min(基,Math.Min(先,隣))<年番(1950)){ continue; }
                foreach(var (県,市,封印) in 組たち){
                    var 試す=市.Where(一つ=>一つ.確か(基)&&一つ.確か(隣)&&一つ.確か(先)).ToArray();
                    if(試す.Length==0){ continue; }
                    // 昔へは、県の人口が分かっている。先へは、全国の人口だけが分かっている。
                    // 読めなかった町がある年は、試す町だけの割合の和が、本物では動いている。その動きは外れに数えない。
                    var 親の先=県.人口[先];
                    if(先>基){ 親の先=県の値[Array.IndexOf(県たち,県)]; }
                    if(試す.Length<市.Length){ 親の先*=試す.Sum(一つ=>一つ.人口[先])/県.人口[先]/(試す.Sum(一つ=>一つ.人口[基])/県.人口[基]); }
                    var 値=人口を当てる(試す,県,基,隣,親の先,離れ,封印||試す.Length<市.Length);
                    for(var 位=0;位<試す.Length;位++){ 記す("市を"+向き,"総数",基,先,試す[位],試す[位].人口[先],値[位]); }
                }
            }
        }
        // 戦前の動きは、戦後の試しより激しい。当時の市の人口がある大きな市で、1950 年の割合からの当て方を試す。
        foreach(var (県,市,封印) in 組たち){
            foreach(var 先 in new[]{ 年番(1920),年番(1930),年番(1940) }){
                var 基=年番(1950);
                var 値=人口を当てる(市,県,基,年番(1960),県.人口[先],1950-年(先),封印);
                for(var 位=0;位<市.Length;位++){
                    if(市[位].当時の市[先]>0&&市[位].当時の市[基]>0){ 記す("市を戦前へ","総数",基,先,市[位],当時の市から(市[位],先),値[位]); }
                }
            }
        }
        // 国勢調査の間の年。前後 5 年から真ん中の年を当てる。本当の間は 5 年なので、実際の外れはこれより小さい。
        for(var 番=1;番<調査の数-1;番++){
            foreach(var 県 in 県たち){ 記す("県の間の年","総数",番,番-1,県,県.人口[番],(県.人口[番-1]+県.人口[番+1])/2); }
            foreach(var 市 in 組たち.SelectMany(static 組=>組.市).Where(市=>市.確か(番-1)&&市.確か(番)&&市.確か(番+1))){ 記す("市の間の年","総数",番,番-1,市,市.人口[番],(市.人口[番-1]+市.人口[番+1])/2); }
        }
    }
}
