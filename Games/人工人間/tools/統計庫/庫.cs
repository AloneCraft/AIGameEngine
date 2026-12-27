using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>元の層のファイルと、そこから作り直すデータベース。</summary>
internal sealed class 庫(string 根) {
    private readonly string 元=Path.Combine(根,"元");
    private string 場所=>Path.Combine(根,"統計.duckdb");

    /// <summary>書かれたままの文字を、資料ごとのファイルに書く。すでにあれば比べるだけで、上書きしない。</summary>
    internal bool 入れる(string 資料,int 版,読んだ表 表){
        Directory.CreateDirectory(this.元);
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        実行(線,"create table 値(資料 varchar,形の版 integer,行 integer,列 integer,文字 varchar);create table 見出し(資料 varchar,形の版 integer,向き varchar,行 integer,列 integer,軸 varchar,文字 varchar)");
        using(var 足す=線.CreateAppender("値")){
            foreach(var 欄 in 表.値){ 足す.CreateRow().AppendValue(資料).AppendValue(版).AppendValue(欄.行).AppendValue(欄.列).AppendValue(欄.文字).EndRow(); }
        }
        using(var 足す=線.CreateAppender("見出し")){
            foreach(var (行,軸,文字) in 表.左){ 足す.CreateRow().AppendValue(資料).AppendValue(版).AppendValue("左").AppendValue(行).AppendValue((int?)null).AppendValue(軸).AppendValue(文字).EndRow(); }
            foreach(var 欄 in 表.上){ 足す.CreateRow().AppendValue(資料).AppendValue(版).AppendValue("上").AppendValue((int?)null).AppendValue(欄.列).AppendValue(欄.軸).AppendValue(欄.文字).EndRow(); }
            foreach(var 文 in 表.注記){ 足す.CreateRow().AppendValue(資料).AppendValue(版).AppendValue("注記").AppendValue((int?)null).AppendValue((int?)null).AppendValue("").AppendValue(文).EndRow(); }
        }
        var 新しい=false;
        foreach(var 名 in new[]{ "見出し","値" }){
            var 先=Path.Combine(this.元,$"{資料}.{名}.parquet");
            if(File.Exists(先)){
                if(数(線,$"select count(*) from ((from {名} except all from read_parquet({文字(先)})) union all (from read_parquet({文字(先)}) except all from {名}))")!=0){ throw new InvalidDataException($"{資料}: 元の層にある物と違う。上書きしないで止める"); }
                continue;
            }
            実行(線,$"copy (from {名} order by all) to {文字(先+".途中")} (format parquet)");
            File.Move(先+".途中",先);
            新しい=true;
        }
        return 新しい;
    }

    /// <summary>元の層と帳簿から、データベースを全部作り直す。検算に外れたら、前の物を残して止まる。</summary>
    internal void 作る(帳簿 帳){
        var 途中=this.場所+".途中";
        File.Delete(途中);
        using(var 線=new DuckDBConnection($"Data Source={途中}")){
            線.Open();
            実行(線,"create schema 帳簿;create schema 地域;create schema 鍵;create schema 元;create schema そろえ;create schema 埋め;create schema 使う;create schema 確かめ");
            foreach(var (組,名) in new[]{ ("帳簿","資料"),("帳簿","ファイル"),("帳簿","表の形"),("帳簿","書き出し"),("帳簿","見た値"),("帳簿","封印の一覧"),("帳簿","開封の記録"),("帳簿","写す時に変えたこと"),("地域","版"),("地域","対応"),("地域","上下"),("鍵","軸の読み替え"),("鍵","見出しの読み替え"),("鍵","区分の中身"),("帳簿","昔の形"),("帳簿","区分の写し方"),("帳簿","写し方"),("帳簿","埋め方") }){
                実行(線,$"create table {組}.{名} as from read_csv({文字(Path.Combine(帳.所,名+".csv"))},all_varchar=true,header=true,delim=',',quote='\"',nullstr='')");
            }
            foreach(var 名 in new[]{ "値","見出し" }){ 実行(線,$"create table 元.{名} as from read_parquet({文字(Path.Combine(this.元,$"*.{名}.parquet"))}) order by 資料,行,列"); }
            foreach(var 名 in new[]{ "作る.sql","埋める.sql" }){
                using var 口=typeof(庫).Assembly.GetManifestResourceStream(名)!;
                using var 読=new StreamReader(口);
                実行(線,読.ReadToEnd());
            }
            var 悪い=文の列(線,"select 内容 from (from 確かめ.止まる理由 union all from 確かめ.埋めて止まる理由) order by 内容 limit 40");
            if(悪い.Count>0){ throw new InvalidDataException("検算に外れた。\n"+string.Join('\n',悪い)); }
            実行(線,"checkpoint");
        }
        File.Move(途中,this.場所,true);
    }

    /// <summary>ふだんの入口。読むだけで開き、ほかのファイルへの道を閉じて、設定を固定する。</summary>
    internal DuckDBConnection 開く(){
        if(!File.Exists(this.場所)){ throw new FileNotFoundException("データベースがまだない。先に「作る」を動かす"); }
        var 線=new DuckDBConnection($"Data Source={this.場所};ACCESS_MODE=READ_ONLY");
        線.Open();
        実行(線,"set enable_external_access=false;set lock_configuration=true");
        return 線;
    }

    internal static void 実行(DuckDBConnection 線,string 文){
        using var 命令=線.CreateCommand();
        命令.CommandText=文;
        命令.ExecuteNonQuery();
    }

    internal static long 数(DuckDBConnection 線,string 文){
        using var 命令=線.CreateCommand();
        命令.CommandText=文;
        return Convert.ToInt64(命令.ExecuteScalar(),System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static List<string>文の列(DuckDBConnection 線,string 文)=>[..行(線,文).Select(static 値=>値[0])];

    internal static List<string[]>行(DuckDBConnection 線,string 文,Action<string[]>?見出し=null){
        using var 命令=線.CreateCommand();
        命令.CommandText=文;
        using var 読=命令.ExecuteReader();
        見出し?.Invoke([..Enumerable.Range(0,読.FieldCount).Select(読.GetName)]);
        List<string[]>出=[];
        while(読.Read()){
            出.Add([..Enumerable.Range(0,読.FieldCount).Select(番=>{
                if(読.IsDBNull(番)){ return ""; }
                return 読.GetValue(番) switch{
                    DateOnly 日=>日.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
                    IFormattable 値=>値.ToString(null,System.Globalization.CultureInfo.InvariantCulture),
                    var 値=>値.ToString()??"",
                };
            })]);
        }
        return 出;
    }

    internal static string 文字(string 値)=>$"'{値.Replace("'","''")}'";
}
