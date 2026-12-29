using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using 統計庫;

Console.OutputEncoding=Encoding.UTF8;
var 根=Path.GetDirectoryName(この場所())!;
var 統計の根=Path.GetFullPath(Path.Combine(根,"..","..","統計"));
var 帳=new 帳簿(Path.Combine(根,"帳簿"));
var 普段の所=Path.Combine(統計の根,"庫");
var 普段=new 庫(普段の所);
try{
    return await (args switch{
        ["確かめる"]=>Task.FromResult(確かめる()),
        ["取る",..]=>取る(扱い.ふつう),
        ["取っておく表を取る"]=>取る(扱い.保管場所だけ),
        ["形を見る",var 名]=>Task.FromResult(形を見る(名)),
        ["形を登録する"]=>Task.FromResult(形を登録する()),
        ["見本を作る"]=>Task.FromResult(見本を作る()),
        ["取り込む"]=>Task.FromResult(取り込む(扱い.ふつう,普段)),
        ["取っておく表を取り込む"]=>Task.FromResult(取り込む(扱い.保管場所だけ,new(Path.Combine(保管().根,"庫")))),
        ["作る"]=>Task.FromResult(作る()),
        ["比べる"]=>Task.FromResult(比べる()),
        ["書き出す",var 先]=>Task.FromResult(書き出す(先,null)),
        ["書き出す",var 先,"1" or "2"]=>Task.FromResult(書き出す(先,args[2][0]-'0')),
        ["問い合わせる",var 文]=>Task.FromResult(問い合わせる(文)),
        ["全国を取り込む"]=>Task.FromResult(全国を取り込む()),
        ["長い年を取り込む"]=>Task.FromResult(長い年を取り込む()),
        ["世界を取り込む"]=>Task.FromResult(世界を取り込む()),
        ["内訳を取り込む"]=>Task.FromResult(内訳を取り込む()),
        ["出来事を取り込む"]=>Task.FromResult(出来事を取り込む()),
        ["全国を作る"]=>Task.FromResult(全国を作る()),
        ["全国に問い合わせる",var 文]=>Task.FromResult(全国に問い合わせる(文)),
        ["答える",var 地域,var 年]=>Task.FromResult(答える(地域,年)),
        ["出来事を答える",var 地域,var 年]=>Task.FromResult(出来事を答える(地域,年)),
        ["世帯と所得を答える",var 地域,var 年]=>Task.FromResult(世帯と所得を答える(地域,年)),
        ["内訳を答える",var 地域,var 年]=>Task.FromResult(内訳を答える(地域,年)),
        ["出典を答える",var 地域,var 年]=>Task.FromResult(出典を答える(地域,年)),
        ["元の値を探す",var 地域コード,var 年]=>Task.FromResult(元の値を探す(地域コード,年)),
        ["訂正する",var 資料,var 欄,var 直した文字,var 理由,var 根拠,var だれ]=>Task.FromResult(訂正する(資料,欄,直した文字,理由,根拠,だれ)),
        ["訂正の一覧"]=>Task.FromResult(訂正の一覧()),
        ["訂正を取り消す",var 番号]=>Task.FromResult(訂正を取り消す(番号)),
        ["市の一式",var 市,var 先]=>Task.FromResult(市の一式を書く(市,先)),
        ["隠して当てる"]=>Task.FromResult(全国で試す()),
        ["新しい表を探す"]=>新しい表を探す(),
        ["知らせを読んだ"]=>知らせを読んだ(),
        ["更新する"]=>更新する(false),
        ["更新を試す"]=>更新する(true),
        ["読み方の案を出す",var 資料,var 書いてある見出し,var 読む時の見出し,var わけ,var だれ]=>Task.FromResult(読み方の案を出す(資料,書いてある見出し,読む時の見出し,わけ,だれ)),
        ["読み方の案の一覧"]=>Task.FromResult(読み方の案の一覧()),
        ["読み方を認める",var 番号,var だれ]=>Task.FromResult(読み方を認める(番号,だれ)),
        ["読み方の案を捨てる",var 番号]=>Task.FromResult(読み方の案を捨てる(番号)),
        ["取っておく表を移す"]=>Task.FromResult(取っておく表を移す()),
        _=>Task.FromResult(使い方()),
    });
}catch(Exception 失敗)when(失敗 is InvalidDataException or InvalidOperationException or IOException or HttpRequestException or KeyNotFoundException or DuckDB.NET.Data.DuckDBException){
    Console.Error.WriteLine("止めた: "+失敗.Message);
    return 1;
}

static string この場所([System.Runtime.CompilerServices.CallerFilePath]string 所="")=>所;

static 保管場所 保管()=>new(Environment.GetEnvironmentVariable(保管場所.変数));

int 使い方(){
    Console.WriteLine($"""
        使い方: dotnet run --project tools/統計庫 -- <すること>

          確かめる                帳簿のつじつまと、今の CSV の全部に出典があるかを調べる
          取る                    公式のファイルを保管場所へ取り、指紋を帳簿と比べる
          形を見る <資料>         見出しだけを表示する。値は表示しない
          形を登録する            まだ登録のない見出しの指紋を、帳簿に書く
          見本を作る              見出しと作り物の数だけの見本を、試験のために書く
          取り込む                許した行だけを、書かれたままの文字で元の層に入れる
          作る                    データベースを作り直し、合計を検算する
          比べる                  書き出した CSV が、今の CSV と同じかを調べる
          書き出す <フォルダー> [版]
                                  ゲームが読む形の CSV を書く。版を書かない時は、帳簿の「使う版」で決めた物。版 1 は手で写した前の物、版 2 は直した方法
          市の一式 <市> <フォルダー>
                                  どの市区町村でも、ゲームが読む 2020 年の CSV の一式を書く。先に「全国を作る」が要る。元の値か、借りた値かは「値の生まれ方.csv」に書く
          問い合わせる <文>       読むだけで開き、ほかのファイルへの道を閉じて、結果を表示する

          全国を取り込む          2020 年の国勢調査の、全国の市区町村の行を入れる。封印した地域の行は、保管場所へ分ける
          長い年を取り込む        1920 年から 2020 年までの国勢調査の時系列と、市区町村の合併の一覧を入れる
          世界を取り込む          世界の国の人口と、明治と大正の全国の人口を入れる
          内訳を取り込む          昔の産業、配偶関係、学歴の表を入れる
          出来事を取り込む        出生、死亡、結婚、離婚の件数と、寿命の表を入れる
          全国を作る              全国のデータベースを作り、市区町村の和と県の値を、保管場所の中で比べる
          全国に問い合わせる <文> 全国のデータベースを読むだけで開き、結果を表示する
          答える <地域> <年>      その年の、その地域の人口を、男女と年齢 3 区分で答える。元の値がない所は、埋めた値に段と幅と方法を付ける
          内訳を答える <地域> <年> その年の、15 歳以上の人の、産業、配偶関係、学歴の分かれ方を答える（日本だけ）
          出来事を答える <地域> <年>
                                  その年の、生まれた人、亡くなった人、結婚、離婚の件数と、寿命を答える（日本だけ）
          世帯と所得を答える <地域> <年>
                                  その年の、世帯の数、1 人の世帯、核家族、納税者 1 人の所得を答える（日本だけ）
          出典を答える <地域> <年>
                                  その年の、その地域の答えの全部について、使った資料の題と取る先を示す

          元の値を探す <地域コード> <年>
                                  公式の表に書かれたままの値を、資料と欄を付けて並べる。訂正する時に使う
          訂正する <資料> <欄> <直した文字> <理由> <根拠> <だれ>
                                  公式の表の 1 つの値の直しを書く。元の値は書き換えない。「全国を作る」で答えに重なる
          訂正の一覧、訂正を取り消す <番号>
                                  取り消した訂正も、一覧には残る

          新しい表を探す          公式の一覧を見て、帳簿にない新しい年の表、直された表、ほかの調査の知らせを並べる。表のファイルは開かない。保管場所も要らない
          知らせを読んだ          今の知らせを「見た物」に書く。次からは、新しい知らせだけが出る
          更新する                見つけた表を取り、別の場所で取り込んで検算し、全部通った時だけ本番と入れ替える
          更新を試す              まだ認めていない読み方の案も使って検算だけをする。本番は変えない
          読み方の案を出す <資料> <書いてある見出し> <読む時の見出し> <わけ> <だれ>
                                  見出しの言い方が変わった表の、読み替えの案を書く。値は書けない
          読み方の案の一覧、読み方を認める <番号> <だれ>、読み方の案を捨てる <番号>
                                  人が認めた案だけが、更新に使われる

          隠して当てる            全国の市区町村をわざと隠し、合計とほかの地域の形から当てて、外れと幅を測る

        封印した物を扱う（環境変数 {保管場所.変数} に、リポジトリの外の保管場所を書いた人だけ）

          取っておく表を取る、取っておく表を取り込む、取っておく表を移す
        """);
    return 2;
}

int 確かめる(){
    List<string>悪い=[..帳.確かめる(統計の根),..new 訂正の帳簿(帳.所).確かめる(帳)];
    foreach(var 一つ in 悪い){ Console.WriteLine(一つ); }
    Console.WriteLine($"資料 {帳.資料.Count}、指紋のある物 {帳.控え.Count}、直す所 {悪い.Count}");
    return Math.Min(悪い.Count,1);
}

async Task<int>取る(扱い 何を){
    var 箱=保管();
    using var 網=網を作る();
    using var 枠=new SemaphoreSlim(4);
    var 結果=await Task.WhenAll(帳.資料.Values.Where(一つ=>一つ.番号.Length>0&&帳.封印.調べる(一つ)==何を).Select(async 一つ=>{
        await 枠.WaitAsync();
        try{ return await 原本.取る(網,一つ,箱,帳.控え.GetValueOrDefault(一つ.名)); }finally{ 枠.Release(); }
    }));
    foreach(var 一つ in 結果){ 帳.控え[一つ.名]=一つ; }
    帳.控えを書く();
    Console.WriteLine($"{結果.Length} 表、合計 {結果.Sum(static 一つ=>一つ.大きさ)/1e6:F0}MB。指紋は全部、帳簿と同じか、初めて書いた物");
    return 0;
}

int 形を見る(string 名){
    var 資料=帳.資料[名];
    foreach(var 形 in 帳.形[名]){
        var 結果=形.読む(保管().原本(資料),帳.封印);
        Console.WriteLine($"{名} 版 {形.版}: 指紋 {結果.指紋}、入れる行 {結果.行の数}、ほかの行 {結果.ほかの行の数}、封印した行 {結果.封印した行の数}");
        foreach(var 文 in 結果.注記){ Console.WriteLine($"  注記 {文}"); }
        foreach(var 組 in 結果.左.Where(static 一つ=>一つ.軸!="町丁字コード").GroupBy(static 一つ=>一つ.軸)){ Console.WriteLine($"  左 {組.Key}: {string.Join('｜',組.Select(static 一つ=>一つ.文字.Trim()).Distinct().Take(60))}"); }
        foreach(var 組 in 結果.上.GroupBy(static 一つ=>一つ.軸)){ Console.WriteLine($"  上 {組.Key}: {string.Join('｜',組.Select(static 一つ=>一つ.文字.Trim()).Distinct())}"); }
    }
    return 0;
}

// 指紋が空の行だけに書く。すでにある指紋は、人が消さない限り変わらない。
int 形を登録する(){
    var 元=帳.開く("表の形");
    var 列=Array.IndexOf(元.見出し,"見出しの指紋");
    var 数=0;
    foreach(var 行 in 元.行.Where(行=>行[列].Length==0)){
        行[列]=new 表の形(元,行).読む(保管().原本(帳.資料[元.値(行,"資料")]),帳.封印).指紋;
        数++;
    }
    表.書く(Path.Combine(帳.所,"表の形.csv"),元.見出し,元.行);
    Console.WriteLine($"{数} 個の形に指紋を書いた");
    return 0;
}

int 見本を作る(){
    var 先=Path.Combine(根,"試験","見本");
    Directory.CreateDirectory(先);
    // 同じ見出しの表は、1 つあれば足りる。
    foreach(var 形 in 帳.形.Values.SelectMany(static 組=>組).DistinctBy(static 一つ=>一つ.指紋)){
        var 行=形.見本(保管().原本(帳.資料[形.資料]),帳.封印);
        表.書く(Path.Combine(先,$"{形.資料}.{形.版}.csv"),行[0],行.Skip(1));
    }
    return 0;
}

int 取り込む(扱い 何を,庫 先){
    var 箱=保管();
    var 対象=帳.資料.Values.Where(一つ=>帳.封印.調べる(一つ)==何を&&帳.形.ContainsKey(一つ.名)).ToArray();
    var 悪い=0;
    Parallel.ForEach(対象,new ParallelOptions{ MaxDegreeOfParallelism=4 },一つ=>{
        try{
            using(var 流=File.OpenRead(箱.原本(一つ))){
                if(Convert.ToHexStringLower(SHA256.HashData(流))!=帳.控え.GetValueOrDefault(一つ.名)?.指紋){ throw new InvalidDataException("原本の指紋が、帳簿にないか、帳簿と違う"); }
            }
            var 結果=表の形.合う形で読む(一つ.名,帳.形[一つ.名],箱.原本(一つ),帳.封印);
            var 新しい=先.入れる(一つ.名,帳.形[一つ.名].First(形=>形.指紋==結果.指紋).版,結果);
            var 印="前と同じ";
            if(新しい){ 印="入れた"; }
            Console.WriteLine($"{一つ.名}: {印}。{結果.行の数} 行、{結果.値.Count} 欄。封印した行 {結果.封印した行の数} は数えただけ");
        }catch(Exception 失敗)when(失敗 is InvalidDataException or IOException){
            Interlocked.Increment(ref 悪い);
            Console.WriteLine($"{一つ.名}: 止めた。{失敗.Message}");
        }
    });
    Console.WriteLine($"{対象.Length} 表のうち {対象.Length-悪い} 表が入っている");
    return Math.Min(悪い,1);
}

int 作る(){
    普段.作る(帳);
    using var 線=普段.開く();
    foreach(var 行 in 庫.行(線,"select 内容 from 確かめ.まとめ")){ Console.WriteLine(行[0]); }
    return 0;
}

int 比べる(){
    using var 線=普段.開く();
    int 同じ=0,丸め=0,違う=0;
    foreach(var (名,文) in 書き出し.作って計算する(線,帳.開く("CSVの形")).Concat(書き出し.使う物(線,帳.開く("CSVの形"),帳.開く("使う版")).SelectMany(static 一つ=>new[]{ (一つ.名,一つ.文),("印/"+一つ.名,一つ.印) }))){
        var 所=Path.Combine(統計の根,名);
        if(!File.Exists(所)){
            違う++;
            Console.WriteLine($"ない: {名}");
            continue;
        }
        var 今=File.ReadAllText(所);
        if(今==文){
            同じ++;
            continue;
        }
        var (外れ,例)=書き出し.外れ(今,文);
        if(外れ<=1e-9){
            丸め++;
        }else{
            違う++;
            Console.WriteLine($"違う: {名}。最も大きい外れ {外れ:G4}、{例}");
        }
    }
    Console.WriteLine($"1 文字も違わない CSV {同じ}、計算の終わりの桁だけ違う CSV {丸め}、違う CSV {違う}");
    return Math.Min(違う,1);
}

int 書き出す(string 先,int?版){
    using var 線=普段.開く();
    var 形=帳.開く("CSVの形");
    var 写した物=書き出し.使う物(線,形,帳.開く("使う版"));
    if(版 is { } 番){ 写した物=書き出し.写し直す(線,形,番); }
    void 書く(string 名,string 文){
        var 所=Path.Combine(先,名);
        Directory.CreateDirectory(Path.GetDirectoryName(所)!);
        File.WriteAllText(所,文);
    }
    foreach(var (名,文) in 書き出し.作って計算する(線,形)){ 書く(名,文); }
    foreach(var (名,文,印) in 写した物){
        書く(名,文);
        書く("印/"+名,印);
    }
    return 0;
}

int 市の一式を書く(string 市,string 先){
    var 封印した名=帳.封印.地域の名たち;
    if(封印した名.Contains(市)){ throw new InvalidOperationException($"{市}は封印してある。書き出さない"); }
    using var 線=new 全国の庫(普段の所,"").開く();
    var 合う=庫.行(線,$"select c.コード,c.名前,p.コード,p.名前,(select a.値/b.値 from 必ず.支点 a join 必ず.支点 b using(年,性,年齢) where a.地域コード=c.コード and b.地域コード=p.コード and 年=2020 and 性='総数' and 年齢='総数') from 地域.市区町村 c join 地域.市区町村 p on p.コード=c.県のコード where c.段 in('市町村','政令指定都市','特別区部') and {庫.文字(市)} in(c.コード,c.名前,p.名前||c.名前)");
    if(合う.Count!=1){ throw new InvalidDataException($"「{市}」に合う市区町村が {合う.Count} 個ある。県の名前を付けるか、5 桁の番号で書く"); }
    var 箱=保管();
    var 名=合う[0];
    var 全部=市の一式.作る(帳,資料=>箱.原本(帳.資料[資料]),new(名[0],名[1]),new(名[2],名[3]),double.Parse(名[4],CultureInfo.InvariantCulture));
    void 書く(string どこ,string 文){
        var 所=Path.Combine(先,どこ);
        Directory.CreateDirectory(Path.GetDirectoryName(所)!);
        File.WriteAllText(所,文);
    }
    foreach(var 一つ in 全部){
        Console.WriteLine($"{一つ.名}: {一つ.印}、{Math.Max(0,一つ.文.Count(static 字=>字=='\n')-1)} 行");
        if(一つ.文.Length>0){ 書く(一つ.名,一つ.文); }
    }
    // どの市でも同じ全国の表は、そのまま写す。
    foreach(var 所 in Directory.GetFiles(Path.Combine(統計の根,"全国"),"*.csv")){ 書く("全国/"+Path.GetFileName(所),File.ReadAllText(所)); }
    // アプリを使う人の割合は、市ごとの調査がない。一宮市で作った、性と年齢ごとの割合を借りる［仮定］。
    foreach(var 所 in Directory.GetFiles(Path.Combine(統計の根,"作った値"),"2020年10月*.csv")){
        var どこ="作った値/"+Path.GetFileName(所);
        書く(どこ,File.ReadAllText(所));
        全部.Add(new(どこ,"-","一宮市で作った割合を借りた"));
    }
    書く("値の生まれ方.csv",市の一式.印の表(全部));
    書く("対象の市.csv",$"市,県\n{名[1]},{名[3]}\n");
    return Math.Min(全部.Count(static 一つ=>一つ.文.Length==0),1);
}

int 問い合わせる(string 文){
    using var 線=普段.開く();
    foreach(var 行 in 庫.行(線,文,static 名=>Console.WriteLine(string.Join('\t',名)))){ Console.WriteLine(string.Join('\t',行)); }
    return 0;
}

int 全国を取り込む(){
    var 箱=保管();
    全国の庫 先=new(普段の所,Path.Combine(箱.根,"庫"));
    var 対象=帳.資料.Values.Where(一つ=>全国の庫.対象か(一つ,帳.封印)&&帳.形.ContainsKey(一つ.名)).ToArray();
    var 悪い=0;
    Parallel.ForEach(対象,new ParallelOptions{ MaxDegreeOfParallelism=2 },一つ=>{
        try{
            using(var 流=File.OpenRead(箱.原本(一つ))){
                if(Convert.ToHexStringLower(SHA256.HashData(流))!=帳.控え.GetValueOrDefault(一つ.名)?.指紋){ throw new InvalidDataException("原本の指紋が、帳簿にないか、帳簿と違う"); }
            }
            var 分け=先.入れる(一つ.名,帳.形[一つ.名].Single(),原本.行(箱.原本(一つ)),帳.封印);
            Console.WriteLine($"{一つ.名}: ふつうの側 {分け.ふつうの行} 行、保管場所の側 {分け.封印した行} 行、使わない行 {分け.使わない行}");
        }catch(Exception 失敗)when(失敗 is InvalidDataException or IOException or InvalidOperationException){
            Interlocked.Increment(ref 悪い);
            Console.WriteLine($"{一つ.名}: 止めた。{失敗.Message}");
        }
    });
    Console.WriteLine($"{対象.Length} 表のうち {対象.Length-悪い} 表が入っている");
    return Math.Min(悪い,1);
}

string 確かめた原本(string 名){
    var 所=保管().原本(帳.資料[名]);
    using var 流=File.OpenRead(所);
    if(Convert.ToHexStringLower(SHA256.HashData(流))!=帳.控え.GetValueOrDefault(名)?.指紋){ throw new InvalidDataException($"{名}: 原本の指紋が、帳簿にないか、帳簿と違う"); }
    return 所;
}

int 世界を取り込む(){
    foreach(var 名 in 帳.資料.Values.Where(static 一つ=>一つ.読み方=="世界").Select(static 一つ=>一つ.名)){ Console.WriteLine($"{名}: {世界.入れる(普段の所,名,世界.読む(名,確かめた原本(名)))} 個"); }
    var 国たち=帳.開く("国の番号").行.Select(static 行=>行[0]).ToHashSet();
    var (州の数,数えた,落ちた)=世界の州.入れる(普段の所,Path.Combine(保管().根,"格子の途中"),確かめた原本,国たち);
    Console.WriteLine($"世界の州と県: {州の数} か所、数えた人 {数えた/1e6:F0} 百万人、どこにも入らなかった人 {落ちた/1e6:F2} 百万人");
    return 0;
}

int 長い年を取り込む(){
    長い年 先=new(普段の所,Path.Combine(保管().根,"庫"));
    List<string[]>合併の行=[];
    using(var 読=new StreamReader(確かめた原本(長い年.廃置分合))){
        while(表.分ける(読) is { } 行){ 合併の行.Add(行); }
    }
    var 移り=合併.読む(合併の行.Skip(1));
    表.書く(Path.Combine(帳.所,"廃置分合.csv"),["日","元","先","入り方"],移り.Select(static 一つ=>new[]{ 一つ.日,一つ.元,一つ.先,一つ.入り方 }));
    Console.WriteLine($"コードの移り変わり {移り.Count} 件");
    var ふつう=0;
    var 封印した=0;
    foreach(var 名 in 帳.資料.Values.Where(static 一つ=>一つ.読み方=="時系列").Select(static 一つ=>一つ.名)){
        var 所=確かめた原本(名);
        IEnumerable<年の値>?値=null;
        if(名.StartsWith(長い年.三区分,StringComparison.Ordinal)){
            値=Enumerable.Range(0,原本.枚数(所)).SelectMany(枚=>時系列.三区分の表(原本.行(所,枚)));
        }else if(名==長い年.県の五歳){
            値=時系列.県の五歳の表(原本.行(所));
        }else if(名==長い年.配偶関係){
            値=時系列.全国の配偶関係の表(原本.行(所));
        }
        if(値 is null){ continue; }
        var (甲,乙)=先.入れる(名,値,帳.封印);
        ふつう+=甲;
        封印した+=乙;
    }
    Console.WriteLine($"ふつうの側 {ふつう} 欄、保管場所の側 {封印した} 欄");
    return 0;
}

int 内訳を取り込む(){
    var (ふつう,封印した)=new 内訳(普段の所,Path.Combine(保管().根,"庫")).入れる(帳.資料.Values.Where(内訳の表.対象か).Select(一つ=>(一つ.名,内訳の表.読む(一つ.名,一つ.終わり.Year,確かめた原本(一つ.名)))),帳.封印);
    Console.WriteLine($"ふつうの側 {ふつう} 欄、保管場所の側 {封印した} 欄");
    return 0;
}
int 出来事を取り込む(){
    読み方の案 案たち=new(帳.所);
    var (ふつう,封印した)=new 出来事(普段の所,Path.Combine(保管().根,"庫")).入れる([..見張り.新しい版だけ(帳.資料.Values.Where(出来事の表.対象か)).Select(一つ=>(一つ.名,(Func<List<出来事の値>>)(()=>[..出来事の表.読む(一つ.名,一つ.終わり.Year,確かめた原本(一つ.名),案たち.当てる物(帳,一つ,false))])))],帳.封印);
    Console.WriteLine($"ふつうの側 {ふつう} 欄、保管場所の側 {封印した} 欄。どの年も、市区町村の和が県の値と同じ");
    return 0;
}

static HttpClient 網を作る(){
    var 網=new HttpClient{ Timeout=TimeSpan.FromMinutes(5) };
    網.DefaultRequestHeaders.UserAgent.ParseAdd("statistics-fetch/1.0");
    return 網;
}

async Task<List<見つけた物>>探した物(HttpClient 網){
    var 見つけた=await new 探す(帳,new(網),DateTime.UtcNow.Year).する(見張り.読む(帳.開く("見張り")));
    見た物 前=new(帳.所);
    foreach(var 組 in 見つけた.Where(一つ=>一つ.方!=見つけ方.知らせ||前.新しいか(一つ)).GroupBy(static 一つ=>一つ.方).OrderBy(static 組=>組.Key)){
        Console.WriteLine(組.Key switch{ 見つけ方.新しい=>"新しい表（「更新する」で取り込める）",見つけ方.直された=>"公式の側で入れ替わった表（「更新する」で取り込める）",見つけ方.閉じてある=>"閉じてある表（名前だけ。中は見ていない）",見つけ方.そろわない=>"まだ全部がそろっていない表（そろうまで待つ）",_=>"ほかの調査の知らせ（取り込むかは人が決める。読んだら「知らせを読んだ」）" });
        // 県ごとの 47 個は、1 行にまとめる。
        foreach(var 多い in 組.Where(static 一つ=>一つ.元.数>1).GroupBy(static 一つ=>(一つ.元.名,一つ.年))){ Console.WriteLine($"  {多い.Key.名}\t{多い.Key.年} 年\t{多い.Count()} 表\t{多い.First().場所} など"); }
        foreach(var 一つ in 組.Where(static 一つ=>一つ.元.数<=1)){
            var 話=一つ.話;
            if(一つ.方==見つけ方.知らせ&&話.Length==0&&前.前に見たか(一つ)){ 話="公開の日が変わった"; }
            Console.WriteLine($"  {一つ.元.名}\t{一つ.題}\t{一つ.公開:yyyy-MM-dd}\t{一つ.場所}\t{話}".TrimEnd('\t'));
        }
    }
    return 見つけた;
}

async Task<int>新しい表を探す(){
    using var 網=網を作る();
    var 見つけた=await 探した物(網);
    if(!見つけた.Any(static 一つ=>一つ.方 is 見つけ方.新しい or 見つけ方.直された)){ Console.WriteLine("取り込める新しい表は、まだ出ていない"); }
    return 0;
}

async Task<int>知らせを読んだ(){
    using var 網=網を作る();
    new 見た物(帳.所).見た(await 探した物(網));
    Console.WriteLine("上の知らせを、見た物に書いた");
    return 0;
}

async Task<int>更新する(bool 試し){
    using var 網=網を作る();
    var 見つけた=await 探した物(網);
    if(await new 更新(帳.所,普段の所,保管(),Console.Out).する(網,見つけた,試し)){ return 0; }
    return 1;
}

int 読み方の案を出す(string 資料,string 書いてある見出し,string 読む時の見出し,string わけ,string だれ){
    var 足した=new 読み方の案(帳.所).出す(資料,書いてある見出し,読む時の見出し,わけ,だれ,DateOnly.FromDateTime(DateTime.Now));
    Console.WriteLine($"案 {足した.番号} を書いた。「更新を試す」で検算し、通ったら人が「読み方を認める {足した.番号} <だれ>」");
    return 0;
}

int 読み方の案の一覧(){
    var 全部=new 読み方の案(帳.所).全部;
    foreach(var 一つ in 全部){
        var 今="まだ認めていない";
        if(一つ.認めたか){ 今=$"{一つ.認めた日} に {一つ.認めた人} が認めた"; }
        Console.WriteLine($"{一つ.番号}\t{一つ.資料}\t「{一つ.書いてある見出し}」を「{一つ.読む時の見出し}」と読む\t{一つ.わけ}\t{一つ.作った日} {一つ.作った人}\t{今}");
    }
    Console.WriteLine($"案 {全部.Count} 個");
    return 0;
}

int 読み方を認める(string 番号,string だれ){
    var 認めた=new 読み方の案(帳.所).認める(int.Parse(番号,CultureInfo.InvariantCulture),だれ,DateOnly.FromDateTime(DateTime.Now));
    Console.WriteLine($"案 {認めた.番号} を認めた。「更新する」で使う");
    return 0;
}

int 読み方の案を捨てる(string 番号){
    new 読み方の案(帳.所).捨てる(int.Parse(番号,CultureInfo.InvariantCulture));
    Console.WriteLine($"案 {番号} を捨てた");
    return 0;
}

int 全国を作る(){
    全国の庫 先=new(普段の所,Path.Combine(保管().根,"庫"));
    先.作る(Path.Combine(普段の所,"統計.duckdb"),帳.所,帳.封印.地域の名たち);
    using(var 線=先.開く()){
        foreach(var 行 in 庫.行(線,"select 段,count(*) from 地域.市区町村 group by 段 order by 2")){ Console.WriteLine($"{行[0]}: {行[1]}"); }
        Console.WriteLine($"値 {庫.数(線,"select count(*) from 値")} 欄");
    }
    var 合わない=0L;
    foreach(var (資料,段,調べた数,合わない数) in 先.和を確かめる(帳.所)){
        合わない+=合わない数;
        Console.WriteLine($"{資料}、{段}: {調べた数} 組を調べ、合わない組 {合わない数}");
    }
    return (int)Math.Min(合わない,1);
}

int 全国で試す(){
    using var 線=new 全国の庫(普段の所,"").開く();
    隠して当てる.する(線,Console.Out);
    return 0;
}

int 答える(string 地域,string 年)=>答えて出典を示す(地域,年,"地域名,年,性,年齢,値,下,上,段,方法","答える"," order by 地域コード,性='総数' desc,性 desc,年齢='総数' desc,年齢","人口","年齢の形","州の割合");

int 出来事を答える(string 地域,string 年)=>答えて出典を示す(地域,年,"地域名,年,何,値,下,上,段,方法","出来事を答える","","出生","死亡","結婚","離婚","寿命","人口");

int 世帯と所得を答える(string 地域,string 年)=>答えて出典を示す(地域,年,"地域名,年,何,値,下,上,段,方法","世帯と所得を答える","","世帯","1人の世帯","核家族の世帯","所得","人口");

int 内訳を答える(string 地域,string 年)=>答えて出典を示す(地域,年,"地域名,年,問い,区分,値,百分率,下,上,段,方法,説明","内訳を答える","","産業","配偶関係","学歴","人口");

int 出典を答える(string 地域,string 年)=>答えて出典を示す(地域,年,"","","");

// 答えの後に、使った資料の題と取る先を示す。問いを書かない時は、全部の問いの出典だけを示す。
int 答えて出典を示す(string 地域,string 年,string 列,string 窓口,string 並び,params string[]問い){
    var 引数=$"({庫.文字(地域)},{int.Parse(年,CultureInfo.InvariantCulture)})";
    using var 線=new 全国の庫(普段の所,"").開く();
    if(窓口.Length>0){
        foreach(var 行 in 庫.行(線,$"select {列} from 必ず.{窓口}{引数}{並び}",static 名=>Console.WriteLine(string.Join('\t',名)))){ Console.WriteLine(string.Join('\t',行)); }
        Console.WriteLine();
    }
    var 選ぶ="";
    if(問い.Length>0){ 選ぶ=$" where list_has_any(string_split(問い,'、'),[{string.Join(',',問い.Select(庫.文字))}])"; }
    var 数=0;
    foreach(var 行 in 庫.行(線,$"select 範囲,年,問い,調査||'「'||題||'」',場所,coalesce('訂正 '||訂正||' を重ねた','') from 必ず.出典を答える{引数}{選ぶ}")){
        if(数==0){ Console.WriteLine("出典（その年の表。なければ、すぐ前とすぐ後の年の表）"); }
        数++;
        Console.WriteLine(string.Join('\t',行).TrimEnd('\t'));
    }
    if(数==0){ Console.WriteLine("出典: 示せる資料がない"); }
    return 0;
}

int 元の値を探す(string 地域コード,string 年){
    if(帳.封印.封印した地域か([地域コード])){ throw new InvalidDataException("封印した市の値は見せない"); }
    using var 線=new DuckDB.NET.Data.DuckDBConnection("Data Source=:memory:");
    線.Open();
    foreach(var (資料,欄,文字) in 訂正の帳簿.探す(線,普段の所,地域コード,int.Parse(年,CultureInfo.InvariantCulture))){ Console.WriteLine($"{資料}\t{欄}\t{文字}"); }
    return 0;
}

int 訂正する(string 資料,string 欄,string 直した文字,string 理由,string 根拠,string だれ){
    using var 線=new DuckDB.NET.Data.DuckDBConnection("Data Source=:memory:");
    線.Open();
    var 足した=new 訂正の帳簿(帳.所).足す(線,普段の所,帳,資料,欄,直した文字,理由,根拠,だれ,DateOnly.FromDateTime(DateTime.Now));
    Console.WriteLine($"訂正 {足した.番号} を書いた: {足した.元の文字} を {足した.直した文字} に。「全国を作る」を動かすと、答えに重なる");
    return 0;
}

int 訂正の一覧(){
    var 全部=new 訂正の帳簿(帳.所).全部;
    foreach(var 一つ in 全部){
        var 今="";
        if(!一つ.効くか){ 今=$"（{一つ.取り消した日} に取り消した）"; }
        Console.WriteLine($"訂正 {一つ.番号}{今}\t{一つ.資料}\t{一つ.欄の文}\t{一つ.元の文字} → {一つ.直した文字}\t{一つ.理由}\t{一つ.根拠}\t{一つ.だれ}\t{一つ.日}");
    }
    Console.WriteLine($"訂正は {全部.Count}、今も効く物は {全部.Count(static 一つ=>一つ.効くか)}");
    return 0;
}

int 訂正を取り消す(string 番号){
    new 訂正の帳簿(帳.所).取り消す(int.Parse(番号,CultureInfo.InvariantCulture),DateOnly.FromDateTime(DateTime.Now));
    Console.WriteLine($"訂正 {番号} を取り消した。「全国を作る」を動かすと、元の値に戻る");
    return 0;
}

int 全国に問い合わせる(string 文){
    using var 線=new 全国の庫(普段の所,"").開く();
    foreach(var 行 in 庫.行(線,文,static 名=>Console.WriteLine(string.Join('\t',名)))){ Console.WriteLine(string.Join('\t',行)); }
    return 0;
}

// 中身は表示しない。写した先の指紋が同じだと確かめてから、元を消す。
int 取っておく表を移す(){
    var 元=Path.Combine(統計の根,"取っておく");
    var 先=保管().取っておく;
    if(!Directory.Exists(元)){ throw new IOException("統計/取っておく がない。もう移してある"); }
    Directory.CreateDirectory(先);
    var 数=0;
    foreach(var 所 in Directory.GetFiles(元,"*.csv")){
        var 行き先=Path.Combine(先,Path.GetFileName(所));
        if(!File.Exists(行き先)){ File.Copy(所,行き先); }
        if(!SHA256.HashData(File.ReadAllBytes(所)).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(行き先)))){ throw new IOException($"{Path.GetFileName(所)}: 保管場所に、中身の違う同じ名前の物がある"); }
        File.Delete(所);
        数++;
    }
    if(!Directory.EnumerateFileSystemEntries(元).Any()){ Directory.Delete(元); }
    Console.WriteLine($"{数} 個を保管場所へ移した");
    return 0;
}
