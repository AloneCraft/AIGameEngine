using System.Globalization;
using System.Text.RegularExpressions;

namespace 統計庫;

/// <summary>毎年の新しい表を探すための、1 行の決まり。値は持たない。</summary>
/// <param name="数">1 年分がそろった時の、表の数。</param>
internal sealed record 見張り(string 名,string 組,bool 取り込むか,string たどり方,string 一覧,string 題,string 表の番号,int 数,int 種別,string 資料名){
    /// <summary>政令指定都市などと同じ「番号と名前」の名前を付ける前から、番号なしの名前を使っていた県。</summary>
    private const string 名のない県="_23愛知県";

    internal static List<見張り>読む(表 元)=>[..元.行.Select(行=>{
        var 名=元.値(行,"見張り");
        var 取り込むか=元.値(行,"すること") switch{ "取り込む"=>true,"知らせる"=>false,var 違う=>throw new InvalidDataException($"見張り {名}: すること「{違う}」を知らない") };
        var たどり方=元.値(行,"たどり方");
        if(!(取り込むか&&たどり方 is "年" or "版"||!取り込むか&&たどり方 is "本" or "表")){ throw new InvalidDataException($"見張り {名}: たどり方「{たどり方}」は使えない"); }
        if(取り込むか&&(元.値(行,"組").Length==0||!元.値(行,"資料名").Contains("{年}",StringComparison.Ordinal))){ throw new InvalidDataException($"見張り {名}: 組か資料名が足りない"); }
        return new 見張り(名,元.値(行,"組"),取り込むか,たどり方,元.値(行,"一覧"),元.値(行,"題"),元.値(行,"表の番号"),数にする(元.値(行,"数")),数にする(元.値(行,"種別")),元.値(行,"資料名"));
    })];

    private static int 数にする(string 文){
        if(文.Length==0){ return 0; }
        return int.Parse(文,CultureInfo.InvariantCulture);
    }

    private static Regex 型(string 文)=>new("^"+Regex.Escape(文).Replace(@"\{年}",@"(?<年>\d{4})").Replace(@"\{小}",@"(?<小>[^_]+)")+@"(_版\d+)?$",RegexOptions.CultureInvariant);

    private static string 入れる(string 文,int 年,string 小)=>文.Replace("{年}",年.ToString(CultureInfo.InvariantCulture)).Replace("{小}",小);

    internal string 年の一覧(int 年)=>入れる(this.一覧,年,"");

    internal int?本の年(string 本の題){
        if(型(this.題).Match(本の題) is { Success:true } 合う){ return int.Parse(合う.Groups["年"].ValueSpan,CultureInfo.InvariantCulture); }
        return null;
    }

    /// <summary>帳簿にある、この決まりの資料と、その年。</summary>
    internal List<(資料 一つ,int 年)>ある物(帳簿 帳){
        var 形=型(this.資料名);
        return [..帳.資料.Values.Select(一つ=>(一つ,合う:形.Match(一つ.名))).Where(static 組=>組.合う.Success).Select(static 組=>(組.一つ,int.Parse(組.合う.Groups["年"].ValueSpan,CultureInfo.InvariantCulture)))];
    }

    internal string 名を付ける(帳簿 帳,int 年,string 小さい題){
        var 名=入れる(this.資料名,年,Regex.Replace(小さい題,@"\s",""));
        var 番号なし=名.Replace(名のない県,"");
        if(帳.資料.ContainsKey(番号なし)){ return 番号なし; }
        return 名;
    }

    /// <summary>版と、昔の年も入った表の終わりの年を除いた名前。同じなら、新しい方だけを読む。</summary>
    internal static string 幹(string 名)=>Regex.Replace(Regex.Replace(名,@"_版\d+$",""),@"から\d{4}_","から_").Replace("_総覧"+名のない県,"_総覧");

    internal static int 版(string 名){
        if(Regex.Match(名,@"_版(\d+)$") is { Success:true } 合う){ return int.Parse(合う.Groups[1].ValueSpan,CultureInfo.InvariantCulture); }
        return 1;
    }

    /// <summary>新しい版のある資料を外す。外した資料も、帳簿と保管場所には残る。</summary>
    internal static List<資料>新しい版だけ(IEnumerable<資料>資料たち)=>[..資料たち.GroupBy(static 一つ=>幹(一つ.名)).Select(static 組=>組.OrderBy(static 一つ=>一つ.終わり).ThenBy(static 一つ=>版(一つ.名)).Last())];
}

internal enum 見つけ方 { 新しい,直された,閉じてある,そろわない,知らせ }

/// <summary>探して見つけた 1 つ。取り込める物には、帳簿に書く名前と、手本にする資料が付く。</summary>
internal sealed record 見つけた物(見張り 元,見つけ方 方,int 年,string 題,DateOnly?公開,表の案内?表,string 資料名,string 手本,string 話){
    internal string 場所{
        get{
            if(this.表 is null){ return ""; }
            return $"https://www.e-stat.go.jp/stat-search/file-download?statInfId={this.表.番号}&fileKind={this.種別}";
        }
    }

    internal int 種別{
        get{
            if(this.元.取り込むか||this.表 is null){ return this.元.種別; }
            return this.表.種別[0];
        }
    }
}

/// <summary>知らせるだけの物の、もう見た題と公開の日。</summary>
internal sealed class 見た物 {
    private static readonly string[]見出し=["見張り","題","公開の日"];
    private readonly string 所;
    private readonly SortedDictionary<(string 見張り,string 題),string>日=new(Comparer<(string,string)>.Create(static (甲,乙)=>string.CompareOrdinal(甲.Item1+"\n"+甲.Item2,乙.Item1+"\n"+乙.Item2)));

    internal 見た物(string 帳簿の所){
        this.所=Path.Combine(帳簿の所,"見た物.csv");
        if(!File.Exists(this.所)){ return; }
        表 元=new(this.所);
        foreach(var 行 in 元.行){ this.日.Add((元.値(行,"見張り"),元.値(行,"題")),元.値(行,"公開の日")); }
    }

    private static string 文(DateOnly?公開)=>公開?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"";

    /// <summary>まだ見ていないか、見た後に公開の日が変わったか。</summary>
    internal bool 新しいか(見つけた物 一つ)=>!this.日.TryGetValue((一つ.元.名,一つ.題),out var 前)||前!=文(一つ.公開);

    internal bool 前に見たか(見つけた物 一つ)=>this.日.ContainsKey((一つ.元.名,一つ.題));

    internal void 見た(IEnumerable<見つけた物>物たち){
        foreach(var 一つ in 物たち.Where(static 一つ=>一つ.方==見つけ方.知らせ)){ this.日[(一つ.元.名,一つ.題)]=文(一つ.公開); }
        表.書く(this.所,見出し,this.日.Select(static 一つ=>new[]{ 一つ.Key.見張り,一つ.Key.題,一つ.Value }));
    }
}

/// <summary>帳簿と、公式の一覧を比べる。表のファイルは開かない。</summary>
internal sealed class 探す(帳簿 帳,一覧 一覧,int 今年) {
    private readonly ILookup<string,資料>番号で=帳.資料.Values.ToLookup(static 一つ=>一つ.番号);
    private readonly List<見つけた物>答え=[];

    internal async Task<List<見つけた物>>する(IEnumerable<見張り>見張りたち){
        var 全部=見張りたち.ToArray();
        // 続けて使うページを、先に同時に読んでおく。
        await Task.WhenAll(全部.Where(static 一つ=>一つ.たどり方!="年").Select(一つ=>{
            if(一つ.たどり方=="表"){ return (Task)一覧.表たちを読む(一つ.一覧); }
            return 一覧.本たちを読む(一つ.一覧);
        }));
        foreach(var 組 in 全部.GroupBy(static 一つ=>(一つ.取り込むか,一つ.組))){
            if(!組.Key.取り込むか){
                foreach(var 一つ in 組){ await this.知らせを探す(一つ); }
            }else if(組.All(static 一つ=>一つ.たどり方=="年")){
                await this.年ごとに探す([..組]);
            }else{
                foreach(var 一つ in 組){ await this.版を探す(一つ); }
            }
        }
        return this.答え;
    }

    private async Task 知らせを探す(見張り 元){
        if(元.たどり方=="表"){
            foreach(var 一つ in await 一覧.表たちを読む(元.一覧)){ this.答え.Add(new(元,見つけ方.知らせ,一つ.年,(一つ.題+" "+一つ.小さい題).Trim(),一つ.公開,一つ,"","","")); }
        }else{
            var 本たち=(await 一覧.本たちを読む(元.一覧)).Where(一つ=>一つ.題.Contains(元.題,StringComparison.Ordinal)).ToArray();
            if(本たち.Length==0){ throw new InvalidDataException($"見張り {元.名}: 「{元.題}」が一覧に 1 つもない"); }
            foreach(var 一つ in 本たち){ this.答え.Add(new(元,見つけ方.知らせ,0,一つ.題,一つ.公開,null,"","","")); }
        }
    }

    private static bool 合うか(見張り 元,表の案内 一つ)=>一つ.表の番号==元.表の番号&&一つ.題==元.題&&一つ.種別.Contains(元.種別);

    /// <summary>1 つの組は、全部がそろった年だけを新しいとする。県の値がないと、市区町村の和を検算できない。</summary>
    private async Task 年ごとに探す(見張り[]組){
        var ある=組.ToDictionary(static 元=>元,元=>元.ある物(帳));
        foreach(var (元,物) in ある){
            if(物.Count==0){ throw new InvalidDataException($"見張り {元.名}: 手本になる資料が、帳簿に 1 つもない"); }
        }
        var 最後=ある.Values.Select(static 物=>物.Max(static 一つ=>一つ.年)).Distinct().ToArray();
        if(最後.Length!=1){ throw new InvalidDataException($"組 {組[0].組}: 帳簿の最後の年が、見張りごとに違う: {string.Join('、',最後)}"); }
        // 今ある年の一覧を先に見る。前に取った表が載っていなければ、一覧の形か場所が変わっている。
        await Task.WhenAll(組.SelectMany(元=>this.前からある年(元,ある[元],最後[0]).Select(年=>一覧.表たちを読む(元.年の一覧(年)))));
        foreach(var 元 in 組){
            foreach(var 年 in this.前からある年(元,ある[元],最後[0])){ this.直されたかを見る(元,ある[元],年,await 一覧.表たちを読む(元.年の一覧(年))); }
        }
        for(var 年=最後[0]+1;年<=今年;年++){
            List<見つけた物>新しい=[];
            List<string>足りない=[];
            foreach(var 元 in 組){
                var 表たち=(await 一覧.表たちを読む(元.年の一覧(年))).Where(一つ=>合うか(元,一つ)&&一つ.年==年).ToArray();
                var 手本=ある[元].OrderBy(static 一つ=>一つ.年).ThenBy(static 一つ=>見張り.版(一つ.一つ.名)).Last().一つ.名;
                新しい.AddRange(表たち.Select(一つ=>new 見つけた物(元,見つけ方.新しい,年,(一つ.題+" "+一つ.小さい題).Trim(),一つ.公開,一つ,元.名を付ける(帳,年,一つ.小さい題),手本,"")));
                if(表たち.Length!=元.数){ 足りない.Add($"{元.名}が {元.数} 個のうち {表たち.Length} 個"); }
            }
            if(新しい.Count==0){ break; }
            if(足りない.Count>0){
                this.答え.Add(new(組[0],見つけ方.そろわない,年,$"{年} 年の{組[0].組}",null,null,"","",string.Join('、',足りない)));
                break;
            }
            this.答え.AddRange(新しい.Select(this.閉じてあるか));
        }
    }

    /// <summary>昔の年も入った表は、今の版の年だけを見る。</summary>
    private IEnumerable<int>前からある年(見張り 元,List<(資料 一つ,int 年)>ある,int 最後){
        if(ある.Any(static 一つ=>一つ.一つ.始まり.Year!=一つ.一つ.終わり.Year)){ return [最後]; }
        return ある.Select(static 一つ=>一つ.年).Distinct().Order();
    }

    /// <summary>公開の日が、こちらが取った日より後なら、表は入れ替わっている。</summary>
    private void 直されたかを見る(見張り 元,List<(資料 一つ,int 年)>ある,int 年,List<表の案内>表たち){
        var 知っている=表たち.Count(一つ=>this.番号で.Contains(一つ.番号));
        if(知っている==0){ throw new InvalidDataException($"見張り {元.名}: 帳簿にある {年} 年の表が、公式の一覧に 1 つもない。一覧の場所か形が変わった"); }
        foreach(var 一つ in 表たち.Where(一つ=>this.番号で.Contains(一つ.番号)||合うか(元,一つ))){
            // 同じ一覧には、ほかの見張りの表も並ぶ。
            if(一つ.表の番号!=元.表の番号){ continue; }
            var 前たち=this.番号で[一つ.番号].ToArray();
            if(前たち.Length>0&&前たち.Any(前=>帳.控え.GetValueOrDefault(前.名) is not { } 控え||一つ.公開<=日(控え.取った日))){ continue; }
            var 名=元.名を付ける(帳,年,一つ.小さい題);
            var 版=帳.資料.Keys.Where(前=>見張り.幹(前)==見張り.幹(名)).Select(見張り.版).DefaultIfEmpty(0).Max();
            if(版==0){ throw new InvalidDataException($"見張り {元.名}: {年} 年の「{一つ.小さい題}」に当たる資料が、帳簿にない"); }
            var 手本=帳.資料.Values.Where(前=>見張り.幹(前.名)==見張り.幹(名)&&前.終わり.Year==年).OrderBy(static 前=>見張り.版(前.名)).Last().名;
            this.答え.Add(this.閉じてあるか(new(元,見つけ方.直された,年,(一つ.題+" "+一つ.小さい題).Trim(),一つ.公開,一つ,$"{Regex.Replace(手本,@"_版\d+$","")}_版{版+1}",手本,"こちらが取った後に、公式の表が入れ替わった")));
        }
    }

    private async Task 版を探す(見張り 元){
        var ある=元.ある物(帳);
        if(ある.Count==0){ throw new InvalidDataException($"見張り {元.名}: 手本になる資料が、帳簿に 1 つもない"); }
        var 本たち=(await 一覧.本たちを読む(元.一覧)).Select(本=>(本,年:元.本の年(本.題))).Where(static 一つ=>一つ.年 is not null).Select(static 一つ=>(一つ.本,年:一つ.年!.Value)).ToArray();
        if(!本たち.Any(本=>ある.Any(一つ=>一つ.年==本.年))){ throw new InvalidDataException($"見張り {元.名}: 帳簿にある版が、公式の一覧に 1 つもない。一覧の場所か形が変わった"); }
        foreach(var (本,年) in 本たち.OrderBy(static 一つ=>一つ.年)){
            if(ある.Where(一つ=>一つ.年==年).Select(static 一つ=>一つ.一つ).ToArray() is { Length:>0 } 前たち){
                if(前たち.All(前=>帳.控え.GetValueOrDefault(前.名) is { } 控え&&本.公開>日(控え.取った日))){ this.答え.Add(new(元,見つけ方.知らせ,年,本.題,本.公開,null,"","","こちらが取った後に、公式の本が更新された")); }
                continue;
            }
            // 一覧が公式の場所にない昔の版は、探さない。
            if(年<=ある.Max(static 一つ=>一つ.年)){ continue; }
            var 手本=ある.MaxBy(static 一つ=>一つ.年).一つ.名;
            見つけた物 仮=new(元,見つけ方.新しい,年,本.題,本.公開,null,元.名を付ける(帳,年,""),手本,"");
            // 閉じてある本は、中の表の並びも見に行かない。
            if(this.閉じてあるか(仮) is { 方:見つけ方.閉じてある } 閉じた){
                this.答え.Add(閉じた);
                continue;
            }
            List<表の案内>表たち=[];
            foreach(var 枝 in await 一覧.枝たちを読む(統計庫.一覧.場所だけ(本.場所))){ 表たち.AddRange((await 一覧.表たちを読む(枝)).Where(一つ=>一つ.表の番号==元.表の番号&&一つ.種別.Contains(元.種別))); }
            if(表たち.Count!=元.数){ this.答え.Add(仮 with{ 方=見つけ方.そろわない,話=$"表の番号 {元.表の番号} が {表たち.Count} 個" }); }else{ this.答え.Add(仮 with{ 表=表たち[0],公開=表たち[0].公開 }); }
        }
    }

    /// <summary>帳簿に書くとしたらどうなるかで、封印の決まりを当てる。</summary>
    private 見つけた物 閉じてあるか(見つけた物 一つ){
        if(帳.封印.調べる(更新.資料にする(帳,一つ))==扱い.ふつう){ return 一つ; }
        return 一つ with{ 方=見つけ方.閉じてある,表=null,話="封印の一覧にあるので、取らない" };
    }

    private static DateOnly 日(string 文)=>DateOnly.ParseExact(文,"yyyy-MM-dd",CultureInfo.InvariantCulture);
}
