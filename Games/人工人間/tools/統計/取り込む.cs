// 公式の統計を取り、一宮市の行だけを 統計/ に小さな表として書き出す。
//
// 使い方: dotnet run --file tools/統計/取り込む.cs
// 元のファイルは 統計/原本/ に置き、Git に入れない。すでにあるファイルは取り直さない。
// 中身の控え（SHA-256）が前と違うときは、表を書き出さずに止まる。
//
// 決まり:
// - ほかの市の行は読み飛ばし、書き出さない。春日井市は、社会シミュレーターの最後の検証に取ってある。
// - 2025年の国勢調査の表は、最後の検証の採点だけに使う。予測と合格の線をコミットした後（3b3583e）に足した。作り方には使わない。
// - 「取っておく」の表は、作り方に使わない。採点だけが読む。リポジトリの外の保管場所へ移したので、ここでは控えだけを調べ、書き出さない。

using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var 根=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(この場所())!,"..","..","統計"));
統計表[]一覧=[
    new("一宮市/人口_年齢各歳",32142408,0,[("国籍総数か日本人","0_国籍総数")]),
    new("一宮市/年齢と配偶関係",32144440,0,[("国籍総数か日本人","0_国籍総数")]),
    new("一宮市/世帯の人数と家族の種類",32142501,0,[]),
    new("一宮市/世帯主と家族の種類",32142506,0,[]),
    new("一宮市/夫婦の子の数と末の子",32142530,0,[]),
    new("一宮市/夫婦だけの世帯の年齢の組",32142673,0,[]),
    new("一宮市/世帯の種類と人数",32142482,0,[]),
    new("一宮市/年齢と働いているか",32201519,0,[]),
    new("一宮市/年齢と産業",32201184,0,[]),
    new("一宮市/年齢と学歴",32201217,0,[]),
    new("一宮市/年齢と所得_2022",40077603,0,[("従業上の地位・雇用形態・起業の有無","0_総数")]),
    new("一宮市/町と年齢",32163425,1,[]),
    new("一宮市/町と家族の種類",32163429,1,[]),
    // 2026-12-27 に取っておいた表から移した。外れの理由を調べるため、中身を見た。
    new("一宮市/世帯の所得と家族の種類_2022",40077670,0,[]),
    new("一宮市/世帯の収入の種類_2022",40077671,0,[]),
    // 最後の検証の答え。人口と配偶関係は、年齢などの不詳を補った表。
    new("2025年/一宮市/人口_年齢各歳",40506657,0,[("国籍総数か日本人","0_国籍総数")]),
    new("2025年/一宮市/年齢と配偶関係",40506666,0,[("国籍総数か日本人","0_国籍総数")]),
    new("2025年/一宮市/世帯主と家族の種類",40506467,0,[]),
    new("2025年/一宮市/夫婦の子の数と末の子",40506487,0,[]),
    // 2015 年の国勢調査を、2020 年と同じ方法で不詳を補って数え直した表（遡及集計）。2015 年から 2020 年の変化は、この 2 つと 2020 年の表で比べる。
    new("一宮市/人口_年齢各歳_2015",32144424,0,[("国籍総数か日本人","0_国籍総数")]),
    new("一宮市/年齢と配偶関係_2015",32144428,0,[("国籍総数か日本人","0_国籍総数")]),
    // 人を動かす率。2020 年の時点で分かっていた値だけを使う。
    new("一宮市/死亡率_2015",31693271,2,[]),
    new("全国/1歳ごとの死亡率_男_2015",31543051,3,[]),
    new("全国/1歳ごとの死亡率_女_2015",31543031,3,[]),
    new("一宮市/母の年齢と出生率_2013-2017",31976396,4,[]),
    new("取っておく/家族の種類と年齢_全員",32142517,0,[]),
    new("取っておく/家族の種類と年齢_未婚",32142518,0,[]),
    new("取っておく/家族の種類と年齢_有配偶",32142519,0,[]),
    new("取っておく/家族の種類と年齢_死別",32142520,0,[]),
    new("取っておく/家族の種類と年齢_離別",32142521,0,[]),
    new("取っておく/夫婦の働き方",32201387,0,[]),
    new("取っておく/妻の年齢と世帯の所得と働き方_2022",40077672,0,[]),
    new("一宮市/世帯の所得と家族の種類_住宅2023",40209915,0,[("住宅の所有の関係","0_総数")]),
    new("一宮市/世帯の所得と一人暮らし_2017",31729927,0,[]),
    new("一宮市/家族の種類ごとの平均年収_2014",32078026,0,[("世帯区分","0_全世帯")]),
    new("一宮市/家族の種類ごとの平均年収_2019",32080287,0,[("世帯区分","0_全世帯")]),
    new("一宮市/家族の種類ごとの平均年収_2024",40487694,0,[("世帯区分","0_全世帯")]),
    new("一宮市/世帯の所得と家族の種類_住宅2018",31865744,0,[("住宅の所有の関係","0_総数")]),
];

var 帳=Path.Combine(根,"原本の控え.json");
Dictionary<string,(string 控え,string 日)>前=[];
if(File.Exists(帳)){
    using var 文=JsonDocument.Parse(File.ReadAllText(帳));
    foreach(var 項 in 文.RootElement.EnumerateObject()){
        前[項.Name]=(項.Value.GetProperty("SHA-256").GetString()!,項.Value.GetProperty("取った日").GetString()!);
    }
}

using var 網=new HttpClient{ Timeout=TimeSpan.FromMinutes(5) };
網.DefaultRequestHeaders.UserAgent.ParseAdd("statistics-fetch/1.0");
using var 枠=new SemaphoreSlim(4);
var 結果=await Task.WhenAll(一覧.Select(取る));
var 違い=一覧.Zip(結果).Where(x=>前.TryGetValue(x.First.名,out var v)&&v.控え!=x.Second.控え).Select(x=>x.First.名).ToArray();
if(違い.Length>0){
    Console.Error.WriteLine("控えと中身が違う: "+string.Join("、",違い));
    return 1;
}
await Parallel.ForEachAsync(一覧,new ParallelOptions{ MaxDegreeOfParallelism=4 },(表,_)=>{
    書き出す(表);
    return ValueTask.CompletedTask;
});

using(var 出=new MemoryStream()){
    using(var 書=new Utf8JsonWriter(出,new JsonWriterOptions{ Indented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping })){
        書.WriteStartObject();
        foreach(var (表,(大きさ,控え)) in 一覧.Zip(結果)){
            書.WriteStartObject(表.名);
            書.WriteString("元の場所",場所(表));
            書.WriteNumber("大きさ",大きさ);
            書.WriteString("SHA-256",控え);
            書.WriteString("取った日",前.TryGetValue(表.名,out var v)?v.日:DateTime.UtcNow.ToString("yyyy-MM-dd"));
            書.WriteEndObject();
        }
        書.WriteEndObject();
    }
    出.Write("\n"u8);
    File.WriteAllBytes(帳,出.ToArray());
}
Console.WriteLine($"{一覧.Length} 表、合計 {結果.Sum(x=>x.大きさ)/1e6:F0}MB");
return 0;

static string この場所([CallerFilePath]string 所="")=>所;

static string 場所(統計表 表)=>$"https://www.e-stat.go.jp/stat-search/file-download?statInfId=0000{表.番号}&fileKind={(表.形==1?1:0)}";

string 置き場(統計表 表){
    var 段=表.名.Split('/');
    var 名=段[^1];
    if(段.Length>2){ 名=段[0]+"_"+名; }
    return Path.Combine(根,"原本",名+(表.形==1?".csv":".xlsx"));
}

async Task<(long 大きさ,string 控え)>取る(統計表 表){
    var 所=置き場(表);
    if(!File.Exists(所)){
        await 枠.WaitAsync();
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(所)!);
            var 途中=所+".途中";
            for(var 回=1;;回++){
                try{
                    await using var 元=await 網.GetStreamAsync(場所(表));
                    await using var 先=File.Create(途中);
                    await 元.CopyToAsync(先);
                    break;
                }catch(Exception 失敗)when(回<3&&失敗 is HttpRequestException or IOException){
                    await Task.Delay(TimeSpan.FromSeconds(3*回));
                }
            }
            File.Move(途中,所);
        }finally{
            枠.Release();
        }
    }
    await using var 流=File.OpenRead(所);
    return (流.Length,Convert.ToHexStringLower(await SHA256.HashDataAsync(流)));
}

// 見出しの行と、一宮市の行だけを拾う。
void 書き出す(統計表 表){
    if(表.名.StartsWith("取っておく/",StringComparison.Ordinal)){
        Console.WriteLine($"{表.名}: 保管場所にあるので、書き出さない");
        return;
    }
    if(表.形>=2){
        var 文字=表.形 switch{ 2=>市の生命表(置き場(表)),3=>全国の生命表(置き場(表)),_=>市の出生率(置き場(表)) };
        var 所=Path.Combine(根,表.名+".csv");
        File.WriteAllText(所,文字);
        Console.WriteLine($"{表.名}: {文字.Count(static 字=>字=='\n')-1} 行");
        return;
    }
    List<string[]>見出し=[];
    List<string[]>市=[];
    foreach(var 行 in 表.形==0?表計算の行(置き場(表)):文字の行(置き場(表))){
        if(市.Count==0&&見出し.Count<24){ 見出し.Add(行); }
        if(行.Any(一宮市か)){ 市.Add(行); }
    }
    if(市.Count==0){ throw new InvalidDataException($"{表.名}: 一宮市の行がない"); }
    // 左の見出しの名前が並ぶ行。どの表も「地域名」「地域区分」「市区町村名」のどれかを持つ。
    var 名の行=見出し.First(static 行=>行.Any(static 値=>値 is "地域名" or "地域区分" or "地域区分－全国・都道府県・市区町村" or "市区町村名"||値.StartsWith("地域_",StringComparison.Ordinal)));
    var 印=名の行.ToList();
    // 値の列は、左の見出しが終わった後から始まる。
int 始め;
    if(表.形==1){
        始め=印.IndexOf("総数");
    }else{
        始め=印.FindLastIndex(static 値=>値.Trim().Length>0)+1;
    }
    // 表の題は 1 行目か 2 行目にあり、値の列の見出しは「番号_名前」の形である。町ごとの表だけは、名の行にそのまま入る。
    string[]列;
    if(表.形==1){
        列=名の行[始め..];
    }else{
        var 番号つき=見出し.TakeWhile(行=>!行.Any(static 値=>値.EndsWith("_全国",StringComparison.Ordinal))).Last(行=>行.Skip(始め).Count(static 値=>値.Contains('_'))>=2);
        列=番号つき[始め..];
    }
    var 幅=Array.FindLastIndex(列,static 値=>値.Trim().Length>0)+1;
    // 数字だけの見出しは、元のファイルの行の番号なので捨てる。
    var 左=Enumerable.Range(0,始め).Where(番=>名の行[番].Trim().Length>0&&!捨てる見出し(名の行[番])&&!名の行[番].All(char.IsAsciiDigit)).ToArray();
    StringBuilder 文=new();
    文.AppendJoin(',',左.Select(番=>名の行[番])).Append(',').AppendJoin(',',列.Take(幅)).Append('\n');
    var 数=0;
    foreach(var 行 in 市){
        if(表.絞り.Any(絞=>行[印.IndexOf(絞.見出し)]!=絞.値)){ continue; }
        // 町ごとの表は、大字・町の段（2 と 3）と、市の合計（1）だけを残す。字・丁目（4）は入れない。
        if(表.形==1&&行[印.IndexOf("地域階層レベル")]=="4"){ continue; }
        文.AppendJoin(',',左.Select(番=>行[番])).Append(',');
        文.AppendJoin(',',Enumerable.Range(始め,幅).Select(番=>番<行.Length?数にする(行[番]):"")).Append('\n');
        数++;
    }
    var 先=Path.Combine(根,表.名+".csv");
    Directory.CreateDirectory(Path.GetDirectoryName(先)!);
    File.WriteAllText(先,文.ToString());
    Console.WriteLine($"{表.名}: {数} 行 × {幅} 列");
}

// 市区町村の生命表は、市ごとの表が縦に並ぶ。一宮市の表（23203）の間だけを拾う。
static string 市の生命表(string 所){
    StringBuilder 文=new("性,年齢,死亡率,平均余命\n");
    var 中=false;
    var 性="";
    foreach(var 行 in 表計算の行(所,4)){
        var 値=行.Where(static 値=>値.Trim().Length>0).ToArray();
        if(値.Length==0){ continue; }
        if(値[0].StartsWith('表')){ 中=値[0]=="表23203"; }
        if(!中){ continue; }
        if(値[0] is "男" or "女"){
            性=値[0];
        }else if(性.Length>0&&値.Length==7){
            文.Append(性).Append(',').Append(string.Concat(値[0].Where(static 字=>!char.IsWhiteSpace(字)))).Append(',').Append(値[1]).Append(',').Append(値[6]).Append('\n');
        }
    }
    if(文.ToString().Count(static 字=>字=='\n')!=43){ throw new InvalidDataException("一宮市の生命表が 21 行 × 男女でない"); }
    return 文.ToString();
}

// 1 歳ごとの全国の表。前にある生後 1 年未満の内訳は、使わない。
static string 全国の生命表(string 所){
    StringBuilder 文=new("年齢,死亡率\n");
    var 次=0;
    var 始まった=false;
    foreach(var 行 in 表計算の行(所)){
        var 値=行.Where(static 値=>値.Trim().Length>0).ToArray();
        始まった|=値.Length>1&&値[1]=="年";
        if(!始まった){ continue; }
        値=[..値.Where(static 値=>値!="年")];
        if(値.Length<5||!int.TryParse(値[0],out var 齢)||齢!=次){ continue; }
        文.Append(齢).Append(',').Append(値[4]).Append('\n');
        次++;
    }
    if(次<100){ throw new InvalidDataException($"全国の生命表が {次} 歳までしか読めない"); }
    return 文.ToString();
}

// 母の年齢 5 歳ごとの、女性 1,000 人あたりの 1 年の出生。
static string 市の出生率(string 所){
    var 市=表計算の行(所).Single(static 行=>行.Any(static 値=>値.Trim().StartsWith("23203",StringComparison.Ordinal))).Where(static 値=>値.Trim().Length>0).ToArray();
    return "母の年齢,出生率\n"+string.Concat(Enumerable.Range(0,7).Select(番=>$"{15+番*5}～{19+番*5}歳,{市[2+番]}\n"));
}

static bool 一宮市か(string 値)=>値=="一宮市"||値.EndsWith("_一宮市",StringComparison.Ordinal);

static bool 捨てる見出し(string 名)=>名 is "地域識別コード" or "都道府県" or "都道府県名" or "階層レベル" or "市区町村コード" or "市区町村名" or "地域名" or "地域区分" or "地域区分－全国・都道府県・市区町村" or "字・丁目名" or "国籍総数か日本人" or "従業上の地位・雇用形態・起業の有無"||名.StartsWith("地域_",StringComparison.Ordinal)||名.StartsWith("20",StringComparison.Ordinal);

// 「-」は 0 人。それ以外の数でない印は、そのまま残して読む側で止める。
static string 数にする(string 値){
    if(値=="-"){ return "0"; }
    return 値.Replace(",","");
}

static IEnumerable<string[]>文字の行(string 所){
    foreach(var 行 in File.ReadLines(所,Encoding.GetEncoding(932))){
        List<string>値=[];
        StringBuilder 今=new();
        var 中=false;
        foreach(var 字 in 行){
            if(字=='"'){
                中=!中;
            }else if(字==','&&!中){
                値.Add(今.ToString());
                今.Clear();
            }else{
                今.Append(字);
            }
        }
        値.Add(今.ToString());
        // 先頭の列は行の番号なので外す。
        yield return [..値.Skip(1)];
    }
}

static IEnumerable<string[]>表計算の行(string 所,int 何枚目=0){
    using var 箱=ZipFile.OpenRead(所);
    List<string>共有=[];
    if(箱.GetEntry("xl/sharedStrings.xml") is { } 共有の口){
        using var 読=XmlReader.Create(共有の口.Open());
        StringBuilder 今=new();
        while(読.Read()){
            // 読みがな（rPh）は、値に含めない。
            while(読.NodeType==XmlNodeType.Element&&読.LocalName=="rPh"){ 読.Skip(); }
            if(読.NodeType==XmlNodeType.Element&&読.LocalName=="si"){
                今.Clear();
            }else if(読.NodeType==XmlNodeType.Text||読.NodeType==XmlNodeType.SignificantWhitespace){
                今.Append(読.Value);
            }else if(読.NodeType==XmlNodeType.EndElement&&読.LocalName=="si"){
                共有.Add(今.ToString());
            }
        }
    }
    var 紙=箱.Entries.Where(static 口=>口.FullName.StartsWith("xl/worksheets/sheet",StringComparison.Ordinal)).OrderBy(static 口=>口.FullName,StringComparer.Ordinal).ElementAt(何枚目);
    using var 本=XmlReader.Create(紙.Open());
    List<string>行=[];
    var 位=0;
    var 種="";
    var 値の中=false;
    while(本.Read()){
        if(本.NodeType==XmlNodeType.Element){
            if(本.LocalName=="row"){
                行.Clear();
            }else if(本.LocalName=="c"){
                位=列の位置(本.GetAttribute("r")!);
                種=本.GetAttribute("t")??"";
            }else if(本.LocalName is "v" or "t"){
                値の中=!本.IsEmptyElement;
            }
        }else if(値の中&&本.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace){
            while(行.Count<=位){ 行.Add(""); }
            if(種=="s"){
                行[位]=共有[int.Parse(本.Value)];
            }else{
                行[位]=本.Value;
            }
        }else if(本.NodeType==XmlNodeType.EndElement){
            if(本.LocalName is "v" or "t"){
                値の中=false;
            }else if(本.LocalName=="row"){
                yield return [..行];
            }
        }
    }
}

static int 列の位置(string 番地){
    var 位=0;
    foreach(var 字 in 番地){
        if(字 is <'A' or >'Z'){ break; }
        位=位*26+字-'A'+1;
    }
    return 位-1;
}

/// <summary>1 つの統計表。形は 0 が Excel、1 が CSV、2 が市の生命表、3 が全国の生命表、4 が市の出生率。絞りは、残す行の見出しと値。</summary>
internal sealed record 統計表(string 名,int 番号,int 形,(string 見出し,string 値)[]絞り);
