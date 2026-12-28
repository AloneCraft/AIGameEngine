using System.Text.RegularExpressions;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>全国の表の 1 行。鍵は、地域のほかの左の見出しをつないだ物。</summary>
internal readonly record struct 地域の行(string コード,string 名,string 鍵,string[]値);

/// <summary>全国の表の行を、ふつうの側と、保管場所の側に分ける。</summary>
internal sealed partial class 行を分ける(Action<地域の行>ふつう,Action<地域の行>保管場所) {
    internal const string 分からない="不明";
    internal int ふつうの行{ get; private set; }
    internal int 封印した行{ get; private set; }
    internal int 分からない行{ get; private set; }
    internal int 使わない行{ get; private set; }

    [GeneratedRegex(@"^\d{5}(?=_|$)")]private static partial Regex コードの形();

    /// <param name="始め">値の始まりの列。それより左が見出し。</param>
    internal void 入れる(原本の行 行,IReadOnlyList<左の軸>左,int 始め,IReadOnlyList<int>値の列,封印 封印){
        if(値の列.All(列=>string.IsNullOrWhiteSpace(行.欄(列)))){
            this.使わない行++;
            return;
        }
        var 見出し=行.値.AsSpan(0,Math.Min(始め,行.値.Length));
        var コード=分からない;
        foreach(var 文 in 見出し){
            var 合う=コードの形().Match(表の形.整える(文));
            if(合う.Success){
                コード=合う.Value;
                break;
            }
        }
        var 名=string.Concat(左.Where(static 一つ=>一つ.軸=="地域名").Select(一つ=>行.欄(一つ.列)));
        名=名[(名.IndexOf('_')+1)..];
        var 鍵=string.Join('|',左.Where(static 一つ=>一つ.軸!="地域名").OrderBy(static 一つ=>一つ.軸,StringComparer.Ordinal).Select(一つ=>行.欄(一つ.列)));
        地域の行 出=new(コード,名,鍵,[..値の列.Select(行.欄)]);
        if(封印.封印した地域か(見出し)){
            this.封印した行++;
            保管場所(出);
        }else if(コード==分からない||名.Length==0){
            this.分からない行++;
            保管場所(出);
        }else if(名.StartsWith("（旧：",StringComparison.Ordinal)){
            // 2000 年の市町村の範囲に組み替えた行。今の市町村の中身なので、足すと二重になる。
            this.使わない行++;
        }else{
            this.ふつうの行++;
            ふつう(出);
        }
    }
}

/// <summary>2020 年の国勢調査の、全国の市区町村の表。見出しの意味は、一宮市で確かめた物をそのまま使う。</summary>
internal sealed class 全国の庫(string ふつうの根,string 保管の根) {
    private const string 列の宣言="(地域コード varchar,地域名 varchar,鍵 varchar,列 integer,文字 varchar)";
    private string ふつう=>Path.Combine(ふつうの根,"元_全国");
    private string 保管=>Path.Combine(保管の根,"元_全国");
    private string 場所=>Path.Combine(ふつうの根,"全国.duckdb");

    internal static bool 対象か(資料 一つ,封印 封印)=>一つ.調査=="国勢調査"&&一つ.終わり==new DateOnly(2020,10,1)&&一つ.細かさ=="市区町村"&&封印.調べる(一つ)==扱い.ふつう;

    /// <summary>1 つの表を、2 つの側に分けて書く。分からない行があれば、保管場所へ書いてから止まる。</summary>
    internal 行を分ける 入れる(string 資料,表の形 形,IEnumerable<string[]>行,封印 封印){
        Directory.CreateDirectory(this.ふつう);
        Directory.CreateDirectory(this.保管);
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,$"set threads=2;create table ふつう{列の宣言};create table 保管{列の宣言}");
        行を分ける 分け;
        読んだ表 結果;
        using(var ふつうへ=線.CreateAppender("ふつう")){
            using var 保管へ=線.CreateAppender("保管");
            int[]値の列=[];
            分け=new(一つ=>足す(ふつうへ,値の列,一つ),一つ=>足す(保管へ,値の列,一つ));
            結果=形.全国を読む(行,封印,(行,左,始め,列)=>{
                値の列=列;
                分け.入れる(行,左,始め,列,封印);
            });
        }
        if(結果.指紋!=形.指紋){ throw new InvalidDataException($"{資料}: 見出しが登録と違う"); }
        書く(線,"保管",Path.Combine(this.保管,資料+".parquet"),"地域コード,鍵,列");
        if(分け.分からない行>0){ throw new InvalidDataException($"{資料}: どの地域か分からない行が {分け.分からない行} ある。保管場所へ入れて止める"); }
        書く(線,"ふつう",Path.Combine(this.ふつう,資料+".parquet"),"地域コード,鍵,列");
        return 分け;
        static void 足す(DuckDBAppender 先,int[]列,地域の行 一つ){
            for(var 番=0;番<列.Length;番++){ 先.CreateRow().AppendValue(一つ.コード).AppendValue(一つ.名).AppendValue(一つ.鍵).AppendValue(列[番]).AppendValue(一つ.値[番]).EndRow(); }
        }
    }

    internal static void 書く(DuckDBConnection 線,string 表,string 先,string 並び){
        if(File.Exists(先)){
            if(庫.数(線,$"select count(*) from ((from {表} except all from read_parquet({庫.文字(先)})) union all (from read_parquet({庫.文字(先)}) except all from {表}))")!=0){ throw new InvalidDataException($"{Path.GetFileName(先)}: 前に入れた物と違う。上書きしないで止める"); }
            return;
        }
        庫.実行(線,$"copy (from {表} order by {並び}) to {庫.文字(先+".途中")} (format parquet)");
        File.Move(先+".途中",先);
    }

    /// <summary>ふつうの側だけから、データベースを作る。</summary>
    /// <param name="封印した名">隠した市の番号と名前。窓口が「封印している」と答えるためだけに使う。値は持たない。渡さなければ、窓口は作らない。</param>
    internal void 作る(string 一宮市の庫,string 帳簿の所,IReadOnlyList<string>?封印した名=null){
        訂正の帳簿 直し=new(帳簿の所);
        var 途中=this.場所+".途中";
        if(直し.効く物.Count==0){
            this.組み立てる(途中,一宮市の庫,帳簿の所,封印した名,[],true);
        }else{
            // 直しのない物も作り、答えが変わった所だけに「訂正した値」の印を付ける。直す前の表は検算に合わないことがあるので、こちらでは止めない。
            var 前=this.場所+".訂正前";
            try{
                Task.WaitAll(Task.Run(()=>this.組み立てる(前,一宮市の庫,帳簿の所,封印した名,[],false)),Task.Run(()=>this.組み立てる(途中,一宮市の庫,帳簿の所,封印した名,直し.効く物,true)));
                if(封印した名 is not null){ 印を付ける(途中,前); }
            }catch(AggregateException 失敗)when(失敗.InnerExceptions[0] is InvalidDataException or DuckDBException){
                throw new InvalidDataException(失敗.InnerExceptions[0].Message,失敗);
            }finally{
                File.Delete(前);
            }
        }
        File.Move(途中,this.場所,true);
    }

    /// <summary>直しのないデータベースと比べて、変わった所を控える。</summary>
    private static void 印を付ける(string 先,string 前){
        using var 線=new DuckDBConnection($"Data Source={先}");
        線.Open();
        庫.実行(線,$"attach {庫.文字(前)} as 前 (read_only)");
        庫.実行(線,読む("訂正の印.sql"));
        庫.実行(線,"detach 前;checkpoint");
    }

    private void 組み立てる(string 先,string 一宮市の庫,string 帳簿の所,IReadOnlyList<string>?封印した名,IReadOnlyList<訂正>直し,bool 止めるか){
        File.Delete(先);
        using(var 線=new DuckDBConnection($"Data Source={先}")){
            線.Open();
            庫.実行(線,$"attach {庫.文字(一宮市の庫)} as 一宮 (read_only)");
            new 訂正の帳簿(帳簿の所).今も合うか(線,ふつうの根);
            直しを入れる(線,直し);
            庫.実行(線,$"create temp view 元 as {訂正の帳簿.重ねる(訂正の帳簿.全国の表,ふつうの根,直し)}");
            庫.実行(線,読む("全国.sql"));
            庫.実行(線,$"create temp view 元の長い年 as {訂正の帳簿.重ねる(訂正の帳簿.長い年の表,ふつうの根,直し)}");
            庫.実行(線,$"create table 地域.廃置分合 as from read_csv({庫.文字(Path.Combine(帳簿の所,"廃置分合.csv"))},all_varchar=true,header=true) union all by name select 日,元,先,入り方 from read_csv({庫.文字(Path.Combine(帳簿の所,"廃置分合の補い.csv"))},all_varchar=true,header=true)");
            庫.実行(線,$"create schema 長い年;create table 長い年.紙の表 as {紙の表を読む([紙の表(帳簿の所)])}");
            // 昔のコードが、2020 年 10 月 1 日のどのコードになったかを、合併の一覧をたどって求める。
            var 移り=庫.行(線,"select 日,元,先,入り方 from 地域.廃置分合").Select(static 行=>new 移り(行[0],行[1],行[2],行[3])).ToLookup(static 一つ=>一つ.元);
            庫.実行(線,"create table 地域.今へ(年 integer,コード varchar,今のコード varchar,分かれた boolean)");
            // 紙の表の値は、本に書いてある年の境界で並んでいる。1965 年までの値は、1970 年の境界にそろえてある。
            var 昔=庫.行(線,"select distinct 年,地域コード,年 区域の年 from 元の長い年 where 資料 like '%年齢3区分%' and 地域コード not like '%000' union select distinct 年,地域コード,区域の年 from 長い年.紙の表 where 使う");
            using(var 足す=線.CreateAppender("地域","今へ")){
                foreach(var 行 in 昔){
                    foreach(var (コード,分かれた) in 合併.たどる(行[1],$"{行[2]}-10-01",移り)){ 足す.CreateRow().AppendValue(int.Parse(行[0],System.Globalization.CultureInfo.InvariantCulture)).AppendValue(行[1]).AppendValue(コード).AppendValue(分かれた).EndRow(); }
                }
            }
            庫.実行(線,読む("長い年.sql"));
            var 悪い=庫.文の列(線,"select 内容 from (from 止まる理由 union all from 長い年.止まる理由) order by 内容 limit 40");
            if(止めるか&&悪い.Count>0){ throw new InvalidDataException("検算に外れた。\n"+string.Join('\n',悪い)); }
            if(封印した名 is not null){
                this.窓口を作る(線,帳簿の所,封印した名,直し,止めるか);
                new 内訳(ふつうの根,保管の根).作る(線,移り,直し,止めるか);
                new 出来事(ふつうの根,保管の根).作る(線,移り,直し,止めるか);
                出典を入れる(線,帳簿の所);
                庫.実行(線,$"create table 出典.大きな市 as select 地域コード,年::integer 年 from (unpivot (from read_csv({庫.文字(Path.Combine(帳簿の所,"..","読み取り","昔の大きな市.csv"))},all_varchar=true,header=true)) on \"1950\",\"1940\",\"1930\",\"1920\" into name 年 value 人) join 必ず.市の名簿 on 地域名=市");
                庫.実行(線,"create table 出典.何の問い as select 何,case when 何 in('出生','死亡','結婚','離婚') then 何 when 何 like '寿命%' then '寿命' when 何='世帯_1人' or 何 like '人数%' then '1人の世帯' when 何='世帯_核家族' then '核家族の世帯' when 何 like '世帯%' then '世帯' else '所得' end 問い from (select distinct 何 from 出来事.元)");
                庫.実行(線,読む("出典と訂正.sql"));
                悪い=庫.文の列(線,"select 内容 from 出典.止まる理由 limit 20");
                if(止めるか&&悪い.Count>0){ throw new InvalidDataException("出典の検算に外れた。\n"+string.Join('\n',悪い)); }
            }
            庫.実行(線,"detach 一宮;checkpoint");
        }
    }

    private static void 直しを入れる(DuckDBConnection 線,IReadOnlyList<訂正>直し){
        庫.実行(線,"create schema 訂正;create table 訂正.一覧(番号 integer,資料 varchar,地域コード varchar,年 integer,欄 varchar,元の文字 varchar,直した文字 varchar,理由 varchar,根拠 varchar,だれ varchar,日 date)");
        foreach(var 一つ in 直し){
            // 2020 年の全国の表は、鍵に年を持たない。
            var 値=new[]{ 一つ.資料,一つ.欄.GetValueOrDefault("地域コード")??一つ.欄["国"],一つ.欄.GetValueOrDefault("年","2020"),一つ.欄の文,一つ.元の文字,一つ.直した文字,一つ.理由,一つ.根拠,一つ.だれ,一つ.日 };
            庫.実行(線,$"insert into 訂正.一覧 values({一つ.番号},{string.Join(',',値.Select(庫.文字))})");
        }
    }

    /// <summary>帳簿の資料と、書き写した資料を、題と取る先の付いた 1 つの表にする。</summary>
    private static void 出典を入れる(DuckDBConnection 線,string 帳簿の所){
        帳簿 帳=new(帳簿の所);
        庫.実行(線,"create schema 出典;create table 出典.資料(資料 varchar primary key,調査 varchar,題 varchar,場所 varchar,公表の日 date,取った日 varchar,指紋 varchar)");
        using var 足す=線.CreateAppender("出典","資料");
        foreach(var 一つ in 帳.資料.Values){
            string?場所=null;
            if(一つ.番号.Length>0){ 場所=一つ.場所; }
            var 写し=帳.控え.GetValueOrDefault(一つ.名);
            足す.CreateRow().AppendValue(一つ.名).AppendValue(一つ.調査).AppendValue(一つ.題).AppendValue(場所).AppendValue(一つ.公表).AppendValue(写し?.取った日).AppendValue(写し?.指紋).EndRow();
        }
        var 写した=帳.開く("写した資料");
        foreach(var 行 in 写した.行){ 足す.CreateRow().AppendValue(写した.値(行,"資料")).AppendValue(写した.値(行,"調査")).AppendValue(写した.値(行,"題")).AppendValue(写した.値(行,"場所")).AppendNullValue().AppendNullValue().AppendNullValue().EndRow(); }
    }

    /// <summary>世界の表を入れ、どの市、どの年でも答える窓口を作る。</summary>
    private void 窓口を作る(DuckDBConnection 線,string 帳簿の所,IReadOnlyList<string>封印した名,IReadOnlyList<訂正>直し,bool 止めるか){
        庫.実行(線,$"create temp view 元の世界 as {訂正の帳簿.重ねる(訂正の帳簿.世界の表,ふつうの根,直し)}");
        庫.実行(線,$"create table 国の番号 as from read_csv({庫.文字(Path.Combine(帳簿の所,"国の番号.csv"))},all_varchar=true,header=true)");
        庫.実行(線,"create table 封印した名(名 varchar)");
        foreach(var 名 in 封印した名){ 庫.実行(線,$"insert into 封印した名 values({庫.文字(名)})"); }
        必ず答える.作る(線,Path.Combine(帳簿の所,"..","読み取り","昔の大きな市.csv"),Path.Combine(帳簿の所,"..","読み取り","明治の町.csv"));
        庫.実行(線,$"create table 必ず.昔の調査 as select 記事の版,種類,名,年::integer 年,人::double 人 from read_csv({庫.文字(Path.Combine(帳簿の所,"..","読み取り","昔の県と旧国.csv"))},all_varchar=true,header=true)");
        庫.実行(線,$"create table 必ず.県と旧国 as select * replace(\"1873年の人\"::double as \"1873年の人\") from read_csv({庫.文字(Path.Combine(帳簿の所,"県と旧国.csv"))},all_varchar=true,header=true)");
        庫.実行(線,読む("昔の県.sql"));
        庫.実行(線,読む("昔の年齢.sql"));
        庫.実行(線,$"create table 必ず.明治の町 as select t.地域コード,t.年::integer 年,t.人::double 人 from read_csv({庫.文字(Path.Combine(帳簿の所,"..","読み取り","明治の町.csv"))},all_varchar=true,header=true) t semi join 必ず.市の名簿 using(地域コード)");
        庫.実行(線,読む("昔の市.sql"));
        foreach(var (表名,名) in new[]{ ("州の格子","州"),("州の昔","昔"),("公","公") }){ 庫.実行(線,$"create table {表名} as from read_parquet({庫.文字(Path.Combine(ふつうの根,"元_州",名+".parquet"))})"); }
        庫.実行(線,$"create table 州の昔のつながり as from read_csv({庫.文字(Path.Combine(帳簿の所,"州の昔のつながり.csv"))},all_varchar=true,header=true)");
        庫.実行(線,読む("世界の州.sql"));
        庫.実行(線,読む("必ず答える_窓口.sql"));
        庫.実行(線,"drop table 州の格子;drop table 公");
        var 悪い=庫.文の列(線,"select 内容 from (from 必ず.止まる理由 union all from 必ず.昔の止まる理由 union all from 必ず.州の止まる理由 union all from 必ず.昔の年齢の止まる理由 union all from 必ず.昔の市の止まる理由 union all from 必ず.窓口の止まる理由) limit 20");
        if(止めるか&&悪い.Count>0){ throw new InvalidDataException("必ず答える値の検算に外れた。\n"+string.Join('\n',悪い)); }
    }

    /// <summary>
    /// 保管場所の中だけで、市区町村の和と県の値、県の和と全国の値が合うかを調べる。返すのは、調べた組の数と合わない組の数だけで、値は返さない。
    /// </summary>
    internal List<(string 資料,string 段,long 調べた数,long 合わない数)>和を確かめる(string 帳簿の所){
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,$"attach {庫.文字(this.場所)} as 全 (read_only)");
        庫.実行(線,$"create view 元 as select parse_filename(filename,true) 資料,* exclude(filename) from read_parquet([{庫.文字(Path.Combine(this.ふつう,"*.parquet"))},{庫.文字(Path.Combine(this.保管,"*.parquet"))}],filename=true)");
        長い年 長い=new(ふつうの根,保管の根);
        庫.実行(線,$"create view 元の長い年 as select parse_filename(filename,true) 資料,* exclude(filename) from read_parquet([{庫.文字(Path.Combine(長い.ふつう,"*.parquet"))},{庫.文字(Path.Combine(長い.保管,"*.parquet"))}],filename=true)");
        庫.実行(線,$"create view 紙の表 as {紙の表を読む([紙の表(帳簿の所),..new[]{ Path.Combine(保管の根,"..","読み取り","紙の表.csv") }.Where(File.Exists)])}");
        return [..new[]{ "全国の和.sql","長い年の和.sql" }.SelectMany(名=>庫.行(線,読む(名))).Select(static 行=>(行[0],行[1],long.Parse(行[2],System.Globalization.CultureInfo.InvariantCulture),long.Parse(行[3],System.Globalization.CultureInfo.InvariantCulture)))];
    }

    private static string 紙の表(string 帳簿の所)=>Path.Combine(帳簿の所,"..","読み取り","紙の表.csv");

    /// <summary>紙の表を画像から読み取った値。川崎市と福岡市は、番号が 30 で終わる政令指定都市。1975 年の本の 1970 年の値は、2 冊を比べる時だけに使う。</summary>
    private static string 紙の表を読む(string[]所)=>$"select 本の年,年,greatest(本の年,1970) 区域の年,コード 地域コード,人口 値,読み方,substr(コード,3,1)='1' and right(コード,2)<>'00' and コード not in('14130','40130') 区か,not(本の年=1975 and 年=1970) 使う from read_csv([{string.Join(',',所.Select(庫.文字))}],header=true,columns={{'本の年':'integer','年':'integer','コード':'varchar','人口':'bigint','読み方':'varchar'}})";

    internal DuckDBConnection 開く(){
        if(!File.Exists(this.場所)){ throw new FileNotFoundException("全国のデータベースがまだない。先に「全国を作る」を動かす"); }
        var 線=new DuckDBConnection($"Data Source={this.場所};ACCESS_MODE=READ_ONLY");
        線.Open();
        庫.実行(線,"set enable_external_access=false;set lock_configuration=true");
        return 線;
    }

    internal static string 読む(string 名){
        using var 口=typeof(庫).Assembly.GetManifestResourceStream(名)!;
        using var 読=new StreamReader(口);
        return 読.ReadToEnd();
    }
}
