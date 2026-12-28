using System.Globalization;
using System.Text.RegularExpressions;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>見つけた新しい表を、別の場所で取り込んで検算し、全部通った時だけ本番と入れ替える。</summary>
internal sealed class 更新(string 帳簿の所,string 普段の所,保管場所 保管,TextWriter 出) {
    private const string 値の所="元_出来事";
    private string 仮=>Path.Combine(保管.根,"更新の途中");

    /// <summary>手本の資料の行を写し、名前、番号、年、公表の日だけを替える。</summary>
    private static string[]行にする(帳簿 帳,見つけた物 一つ){
        var 元=帳.開く("資料");
        var 行=元.行.Single(行=>元.値(行,"資料")==一つ.手本).ToArray();
        var 前=帳.資料[一つ.手本];
        // 「すがた」の題には、版の年が入る。
        var 題=元.値(行,"題").Replace("すがた"+Regex.Match(一つ.手本,@"\d{4}").Value,$"すがた{一つ.年}");
        var 進める=0;
        if(一つ.方!=見つけ方.直された){ 進める=一つ.年-一つ.元.ある物(帳).Single(物=>物.一つ.名==一つ.手本).年; }
        var 始まり=前.始まり;
        // 昔の年も入った表は、終わりの年だけが進む。
        if(前.始まり.Year==前.終わり.Year){ 始まり=始まり.AddYears(進める); }
        var 公表=日(一つ.公開);
        var 確かさ="不明";
        if(公表.Length>0){ 確かさ="確かめた"; }
        Dictionary<string,string>替え=new(){ ["資料"]=一つ.資料名,["題"]=題,["統計表の番号"]=一つ.表?.番号??"",["ファイルの種別"]=一つ.元.種別.ToString(CultureInfo.InvariantCulture),["対象の始まり"]=日(始まり),["対象の終わり"]=日(前.終わり.AddYears(進める)),["公表の日"]=公表,["公表の日の確かさ"]=確かさ,["公表の日の根拠"]="e-Stat の一覧の公開（更新）日",["今のファイルの日"]=公表 };
        return [..元.見出し.Select((名,列)=>替え.GetValueOrDefault(名,行[列]))];
    }

    internal static 資料 資料にする(帳簿 帳,見つけた物 一つ){
        表 元=new(帳.開く("資料").見出し,[]);
        var 行=行にする(帳,一つ);
        return new(一つ.資料名,元.値(行,"調査"),元.値(行,"題"),元.値(行,"統計表の番号"),一つ.元.種別,DateOnly.ParseExact(元.値(行,"対象の始まり"),"yyyy-MM-dd",CultureInfo.InvariantCulture),DateOnly.ParseExact(元.値(行,"対象の終わり"),"yyyy-MM-dd",CultureInfo.InvariantCulture),一つ.公開,元.値(行,"公表の日の確かさ"),元.値(行,"細かさ"),元.値(行,"読み方"));
    }

    private static string 日(DateOnly?日)=>日?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"";

    private static void 写す(string 元,string 先,Func<string,bool>?要らない=null){
        foreach(var 所 in Directory.EnumerateFiles(元,"*",SearchOption.AllDirectories)){
            var 名=Path.GetRelativePath(元,所);
            if(要らない?.Invoke(名)==true){ continue; }
            var 行き先=Path.Combine(先,名);
            Directory.CreateDirectory(Path.GetDirectoryName(行き先)!);
            File.Copy(所,行き先);
        }
    }

    /// <summary>取り込める物を取り込む。</summary>
    /// <param name="試し">まだ認めていない読み方の案も当てて検算だけをし、本番は変えない。</param>
    internal async Task<bool>する(HttpClient 網,IReadOnlyList<見つけた物>見つけた,bool 試し){
        帳簿 帳=new(帳簿の所);
        var 取る物=見つけた.Where(static 一つ=>一つ.方 is 見つけ方.新しい or 見つけ方.直された).ToArray();
        if(取る物.Length==0){
            出.WriteLine("取り込む新しい表はない");
            return true;
        }
        if(Directory.Exists(this.仮)){ Directory.Delete(this.仮,true); }
        try{
            var 仮の帳簿=Path.Combine(this.仮,"道具","帳簿");
            写す(帳簿の所,仮の帳簿);
            // 紙の表から写した値は、帳簿の隣と、保管場所の庫の隣にある。
            foreach(var (元,先) in new[]{ (Path.Combine(帳簿の所,"..","読み取り"),"道具"),(Path.Combine(保管.根,"読み取り"),"保管") }){
                if(Directory.Exists(元)){ 写す(元,Path.Combine(this.仮,先,"読み取り")); }
            }
            var 資料の所=Path.Combine(仮の帳簿,"資料.csv");
            File.AppendAllText(資料の所,string.Concat(取る物.Select(一つ=>string.Join(',',行にする(帳,一つ).Select(表.囲む))+"\n")));
            帳簿 仮帳=new(仮の帳簿);
            var 控えたち=await this.取る(網,帳,仮帳,取る物);
            // 日だけが新しくなり、中身が同じ表は、取り込み直さない。
            var 同じ=取る物.Where(一つ=>一つ.方==見つけ方.直された&&帳.控え[一つ.手本].指紋==控えたち[一つ.資料名].指紋).ToArray();
            foreach(var 一つ in 同じ){
                出.WriteLine($"{一つ.手本}: 公開の日は新しいが、中身は前と同じ");
                仮帳.資料.Remove(一つ.資料名);
                仮帳.控え[一つ.手本]=帳.控え[一つ.手本] with{ 取った日=控えたち[一つ.資料名].取った日 };
            }
            取る物=[..取る物.Except(同じ)];
            foreach(var 一つ in 取る物){ 仮帳.控え[一つ.資料名]=控えたち[一つ.資料名]; }
            仮帳.控えを書く();
            File.Copy(Path.Combine(帳簿の所,"資料.csv"),資料の所,true);
            File.AppendAllText(資料の所,string.Concat(取る物.Select(一つ=>string.Join(',',行にする(帳,一つ).Select(表.囲む))+"\n")));
            if(取る物.Length>0&&!this.取り込んで確かめる(帳,仮帳,取る物,試し)){ return false; }
            if(試し){
                出.WriteLine("試しは全部通った。本番は変えていない");
                return true;
            }
            this.入れ替える(仮の帳簿,取る物.Length>0);
            出.WriteLine($"{取る物.Length} 表を取り込み、本番と入れ替えた。帳簿の「資料」と「ファイル」の変更を、Git に入れる");
            return true;
        }finally{
            if(Directory.Exists(this.仮)){ Directory.Delete(this.仮,true); }
        }
    }

    private async Task<Dictionary<string,控え>>取る(HttpClient 網,帳簿 帳,帳簿 仮帳,見つけた物[]取る物){
        using var 枠=new SemaphoreSlim(4);
        var 控えたち=await Task.WhenAll(取る物.Select(async 一つ=>{
            var 表=仮帳.資料[一つ.資料名];
            if(仮帳.封印.調べる(表)!=扱い.ふつう){ throw new InvalidDataException($"{表.名}: 封印の一覧にあるので、取らない"); }
            // 前の更新が途中で止まった時の残り。帳簿に入っていないので、取り直す。
            if(!帳.控え.ContainsKey(表.名)&&Directory.Exists(保管.原本の所(表))){ Directory.Delete(保管.原本の所(表),true); }
            await 枠.WaitAsync();
            try{ return await 原本.取る(網,表,保管,null); }finally{ 枠.Release(); }
        }));
        出.WriteLine($"{控えたち.Length} 表を保管場所へ取った");
        return 控えたち.ToDictionary(static 一つ=>一つ.名);
    }

    private bool 取り込んで確かめる(帳簿 帳,帳簿 仮帳,見つけた物[]取る物,bool 試し){
        var (仮の庫,仮の保管)=(Path.Combine(this.仮,"庫"),Path.Combine(this.仮,"保管","庫"));
        写す(普段の所,仮の庫,static 名=>名.StartsWith("全国.duckdb",StringComparison.Ordinal));
        写す(Path.Combine(保管.根,"庫"),仮の保管);
        読み方の案 案たち=new(仮帳.所);
        var 新しい=取る物.Select(static 一つ=>一つ.資料名).ToHashSet();
        var 読む物=見張り.新しい版だけ(仮帳.資料.Values.Where(出来事の表.対象か));
        var 読めない=new List<string>();
        foreach(var 一つ in 読む物.Where(一つ=>新しい.Contains(一つ.名))){
            try{
                if(!出来事の表.読む(一つ.名,一つ.終わり.Year,保管.原本(一つ),案たち.当てる物(仮帳,一つ,試し)).Any()){ throw new InvalidDataException("値が 1 つもない"); }
            }catch(Exception 失敗)when(失敗 is InvalidDataException or InvalidOperationException or IndexOutOfRangeException or IOException){
                読めない.Add($"{一つ.名}: {失敗.Message}");
                // 県ごとの表は、どれも同じ形。見出しは、種類ごとに 1 つだけ見せる。
                if(読めない.Count(文=>読み方の案.種類(文.Split(':')[0])==読み方の案.種類(一つ.名))==1){ 読めない.AddRange(読み方の案.見出しだけ(原本.行(保管.原本(一つ))).Select(static 行=>"    "+行)); }
            }
        }
        if(読めない.Count>0){
            出.WriteLine("形が前と違う表があるので、取り込まない。本番は変えていない。値の行は表示しない。");
            foreach(var 行 in 読めない){ 出.WriteLine(行); }
            出.WriteLine("次にすること: 見出しの言い方だけが違うなら「読み方の案を出す」で案を書き、「更新を試す」で検算し、人が「読み方を認める」。並び方まで違うなら、出来事.cs に読み方を足す");
            return false;
        }
        try{
            var (ふつう,封印した)=new 出来事(仮の庫,仮の保管).入れる([..読む物.Where(一つ=>新しい.Contains(一つ.名)).Select(一つ=>(一つ.名,(Func<List<出来事の値>>)(()=>[..出来事の表.読む(一つ.名,一つ.終わり.Year,保管.原本(一つ),案たち.当てる物(仮帳,一つ,試し))])))],仮帳.封印,読む物.Where(一つ=>!新しい.Contains(一つ.名)).Select(static 一つ=>一つ.名).ToHashSet());
            出.WriteLine($"出来事: ふつうの側 {ふつう} 欄、保管場所の側 {封印した} 欄。市区町村の和は、県の値と同じ");
            全国の庫 先=new(仮の庫,仮の保管);
            先.作る(Path.Combine(普段の所,"統計.duckdb"),仮帳.所,仮帳.封印.地域の名たち);
            var 合わない=先.和を確かめる(仮帳.所).Sum(static 一つ=>一つ.合わない数);
            if(合わない>0){ throw new InvalidDataException($"和が合わない組が {合わない} ある"); }
        }catch(Exception 失敗)when(失敗 is InvalidDataException or DuckDBException){
            出.WriteLine($"検算に通らないので、取り込まない。本番は変えていない。\n{失敗.Message}");
            return false;
        }
        foreach(var 一つ in this.昔の値の違い(取る物,仮の庫,帳)){ 出.WriteLine(一つ); }
        return true;
    }

    /// <summary>替わった表の、昔の年の値が前と違う数。値は出さない。</summary>
    private IEnumerable<string>昔の値の違い(見つけた物[]取る物,string 仮の庫,帳簿 帳){
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        string 読む(string 根)=>$"read_parquet({庫.文字(Path.Combine(根,値の所,"値.parquet"))})";
        foreach(var 一つ in 取る物){
            var 前=帳.資料.Values.Where(前=>見張り.幹(前.名)==見張り.幹(一つ.資料名)).OrderBy(static 前=>前.終わり).ThenBy(static 前=>見張り.版(前.名)).LastOrDefault();
            if(前 is null){ continue; }
            foreach(var 行 in 庫.行(線,$"select a.何,a.年,count(*) from {読む(普段の所)} a full join {読む(仮の庫)} b on b.資料={庫.文字(一つ.資料名)} and b.何=a.何 and b.年=a.年 and b.地域コード=a.地域コード where a.資料={庫.文字(前.名)} and a.文字 is distinct from b.文字 group by all order by 1,2")){ yield return $"公式の値が前の版と違う: {一つ.資料名}、{行[1]} 年の{行[0]}、{行[2]} か所"; }
        }
    }

    /// <summary>帳簿を最後に替える。途中で止まっても、元の層を入れ直せば同じ物ができる。</summary>
    private void 入れ替える(string 仮の帳簿,bool 値もか){
        if(値もか){
            替える(Path.Combine(this.仮,"保管","庫",値の所,"値.parquet"),Path.Combine(保管.根,"庫",値の所,"値.parquet"));
            替える(Path.Combine(this.仮,"庫",値の所,"値.parquet"),Path.Combine(普段の所,値の所,"値.parquet"));
            替える(Path.Combine(this.仮,"庫","全国.duckdb"),Path.Combine(普段の所,"全国.duckdb"));
        }
        foreach(var 名 in new[]{ "ファイル.csv","資料.csv" }){ 替える(Path.Combine(仮の帳簿,名),Path.Combine(帳簿の所,名)); }
    }

    /// <summary>保管場所と本番は、別のディスクのことがある。先に隣へ写してから、名前を替える。</summary>
    private static void 替える(string 元,string 先){
        Directory.CreateDirectory(Path.GetDirectoryName(先)!);
        File.Copy(元,先+".更新",true);
        File.Move(先+".更新",先,true);
    }
}
