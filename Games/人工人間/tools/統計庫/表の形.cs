using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace 統計庫;

/// <summary>原本の 1 行と、上から数えた位置（1 から）。</summary>
internal readonly record struct 原本の行(int 番,string[]値){
    internal string 欄(int 列){
        if((uint)列<(uint)this.値.Length){ return this.値[列]; }
        return "";
    }
}

internal readonly record struct 左の軸(int 列,string 軸);

internal readonly record struct 上の欄(int 列,string 軸,string 文字);

internal readonly record struct 値の欄(int 行,int 列,string 文字);

/// <summary>原本から取り出した物。見出しと値を分けて持つ。</summary>
internal sealed class 読んだ表 {
    internal readonly List<string>注記=[];
    internal readonly List<上の欄>上=[];
    internal readonly List<(int 行,string 軸,string 文字)>左=[];
    internal readonly List<値の欄>値=[];
    internal string 指紋="";
    /// <summary>見出しがある、原本の最初と最後の行。</summary>
    internal (int 始まり,int 終わり)見出しの行;
    internal int 値の始まり;
    internal int 行の数;
    internal int 封印した行の数;
    internal int ほかの行の数;
}

/// <summary>形は合ったが、選んだ市の行がない。ほかの間違いと分け、県から借りるかどうかを決めるのに使う。</summary>
internal sealed class 市の行がない(string 文):IOException(文);

/// <summary>原本から行を選ぶ市。名前の同じ市があるので、番号も見る。</summary>
internal sealed record 対象の市(string コード,string 名) {
    internal static readonly 対象の市 一宮=new("23203","一宮市");
    /// <summary>市が使えない調査で、代わりに読む県。</summary>
    internal bool 県か=>this.コード.EndsWith("000",StringComparison.Ordinal);

    /// <summary>左の見出しに、この市の名前があるか。名前の前の番号は、5 桁の地域の番号、表の中の通し番号、県の番号に 1 桁を足した物があり、調査ごとに違う。</summary>
    private const string 特別区部の番号="13100";
    /// <summary>政令指定都市と特別区部。町の表では、区ごとに行が分かれている。</summary>
    internal bool 区に分かれるか=>!this.県か&&this.コード[2]=='1'&&this.コード[4]=='0';

    /// <summary>この市の区の行か。</summary>
    internal bool 区の行か(ReadOnlySpan<string>見出し){
        foreach(var 一つ in 見出し){
            if(this.コード==特別区部の番号){
                if(一つ.Length==5&&string.CompareOrdinal(一つ,"13101")>=0&&string.CompareOrdinal(一つ,"13123")<=0){ return true; }
            }else if(一つ.Length>this.名.Length&&一つ.StartsWith(this.名,StringComparison.Ordinal)&&一つ[^1]=='区'){
                return true;
            }
        }
        return false;
    }

    /// <summary>番号と名前を続けて書く表の、最初の欄が、この地域か。県と、区に分かれる市は、番号の書き方が違う。</summary>
    internal bool 番号と名前か(string 整えた欄){
        // 同じ村の名前が、年によって「ヶ」と「ケ」の両方で書かれている。
        if(整えた欄.Replace('ヶ','ケ')==this.コード+this.名.Replace('ヶ','ケ')){ return true; }
        if(this.県か){ return 整えた欄==this.名||整えた欄==this.コード[..2]+this.名; }
        if(!this.区に分かれるか){ return false; }
        if(this.コード==特別区部の番号){ return 整えた欄 is "都区部" or "13100東京都の区部"; }
        // 政令指定都市になる前の年は、別の 5 桁の番号が付いている。4 桁は保健所の番号。
        return 整えた欄==this.名||整えた欄.Length==this.名.Length+5&&整えた欄.EndsWith(this.名,StringComparison.Ordinal)&&整えた欄.StartsWith(this.コード[..2],StringComparison.Ordinal);
    }

    internal bool 名前がある(ReadOnlySpan<string>見出し){
        var 番号がある=false;
        var 別の番号がある=false;
        foreach(var 一つ in 見出し){
            var 頭=一つ.AsSpan(0,Math.Max(0,一つ.IndexOf('_')));
            if(頭.Length==0){ 頭=一つ; }
            // 町ごとの表の番号は、市の番号の後に、町の番号が続く。
            if(頭.Length<5||頭.ContainsAnyExceptInRange('0','9')){ continue; }
            if(頭.StartsWith(this.コード)){
                番号がある=true;
            }else{
                別の番号がある=true;
            }
        }
        foreach(var 一つ in 見出し){
            var 切れ目=一つ.IndexOf('_');
            if(!一つ.AsSpan(切れ目+1).SequenceEqual(this.名)){ continue; }
            if(番号がある){ return true; }
            // 県ごとに分かれた古い表は、名前だけで書いてある。同じ名前の市がないと確かめた一宮市だけに許す。
            if(切れ目<0&&this.コード==一宮.コード){ return true; }
            if(別の番号がある||切れ目<0){ continue; }
            var 番号=一つ.AsSpan(0,切れ目);
            if(番号.StartsWith(this.コード.AsSpan(0,2))&&(this.県か&&番号.Length==2||!this.県か&&番号.Length==3)){ return true; }
        }
        return false;
    }
}

/// <summary>1 つの資料の、見出しの置き方。合わない表は、推測せずに止める。</summary>
internal sealed class 表の形 {
    /// <summary>2005 年の県の表で、市の全体を表す印。印のない番号は、人口集中地区。</summary>
    private const string 全体の印="**";
    private const int 県の表の値の列=11;
    private const int 県の数の上限=60;
    /// <summary>2007 年の就業構造基本調査の県の表で、名前と、値の始まりと終わりの次の列。</summary>
    private const int 就業の表の名の列=7;
    private const int 就業の表の値の列=9;
    private const int 就業の表の終わり=54;
    internal readonly string 資料;
    internal readonly int 版;
    internal readonly string 指紋;
    private readonly string 種類;
    private readonly int シート;
    private readonly string 目印;
    private readonly (string 名,string 軸)[]左;
    private readonly (int ずれ,bool 前を写す,string 軸)[]上;
    private readonly string 値の始まり;
    private readonly string 行の選び方;

    internal 表の形(表 元,string[]行){
        this.資料=元.値(行,"資料");
        this.版=int.Parse(元.値(行,"版"),CultureInfo.InvariantCulture);
        this.種類=元.値(行,"種類");
        this.シート=int.Parse(元.値(行,"シート"),CultureInfo.InvariantCulture);
        this.目印=元.値(行,"目印");
        this.左=[..元.値(行,"左の見出し").Split(';',StringSplitOptions.RemoveEmptyEntries).Select(static 文=>{
            var 組=文.Split('=');
            return (組[0],組[^1]);
        })];
        this.上=[..元.値(行,"上の見出し").Split(';',StringSplitOptions.RemoveEmptyEntries).Select(static 文=>{
            var 組=文.Split(':');
            return (int.Parse(組[0].TrimEnd('→'),CultureInfo.InvariantCulture),組[0].EndsWith('→'),組[1]);
        })];
        this.値の始まり=元.値(行,"値の始まり");
        this.行の選び方=元.値(行,"行の選び方");
        this.指紋=元.値(行,"見出しの指紋");
        if(this.種類 is not ("横" or "市の生命表" or "各歳の生命表" or "県の表の古い形" or "県の就業の表の古い形")||this.行の選び方 is not ("名前" or "県の全体" or "県の在学者" or "番号と名前" or "コードと識別" or "全体の印" or "全部")){ throw new InvalidDataException($"{this.資料}: 表の形に、知らない種類か行の選び方がある"); }
    }

    /// <summary>登録した全部の形で見出しを調べ、ちょうど 1 つ合う物で読む。値は、合った後にだけ返す。</summary>
    internal static 読んだ表 合う形で読む(string 資料,IReadOnlyList<表の形>形,string 所,封印 封印,対象の市?市=null){
        List<読んだ表>合った=[];
        List<string>理由=[];
        foreach(var 一つ in 形){
            try{
                var 結果=一つ.読む(所,封印,市);
                if(結果.指紋==一つ.指紋){
                    合った.Add(結果);
                }else{
                    理由.Add($"版 {一つ.版}: 見出しが登録と違う");
                }
            }catch(市の行がない)when(市 is not null){
                throw;
            }catch(Exception 失敗)when(失敗 is InvalidDataException or 市の行がない){
                理由.Add($"版 {一つ.版}: {失敗.Message}");
            }
        }
        if(合った.Count!=1){ throw new InvalidDataException($"{資料}: 合う形が {合った.Count} 個ある。取り込まずに止める。{string.Join("。",理由)}"); }
        return 合った[0];
    }

    internal 読んだ表 読む(string 所,封印 封印,対象の市?市=null){
        if(市 is null||this.種類!="市の生命表"){ return this.読む(原本.行(所,this.シート),封印,市,null); }
        // 市区町村の生命表は、県ごとにシートが分かれている。
        for(var 番=0;番<県の数の上限;番++){
            try{
                return this.読む(原本.行(所,番),封印,市,null);
            }catch(Exception 失敗)when(失敗 is InvalidDataException or 市の行がない){
                // 次の県のシートを見る。
            }catch(ArgumentOutOfRangeException){
                break;
            }
        }
        throw new 市の行がない($"{市.名}の生命表がない");
    }

    /// <summary>全国の表を読む。見出しだけを返し、値の行は、行を分ける所へ 1 行ずつ渡す。</summary>
    internal 読んだ表 全国を読む(IEnumerable<string[]>元,封印 封印,Action<原本の行,左の軸[],int,int[]>行ごと)=>this.読む(元,封印,null,行ごと);

    internal 読んだ表 読む(IEnumerable<string[]>元,封印 封印)=>this.読む(元,封印,null,null);

    private 読んだ表 読む(IEnumerable<string[]>元,封印 封印,対象の市?指定,Action<原本の行,左の軸[],int,int[]>?行ごと){
        var 市=指定??対象の市.一宮;
        読んだ表 出=new();
        var 行=元.Select(static (値,番)=>new 原本の行(番+1,値));
        if(this.種類=="市の生命表"){
            行=市の生命表(行,出,市.コード);
        }else if(this.種類=="各歳の生命表"){
            行=各歳の生命表(行);
        }else if(this.種類=="県の表の古い形"){
            行=県の表の古い形(行);
        }else if(this.種類=="県の就業の表の古い形"){
            行=県の就業の表の古い形(行);
        }
        var 上の範囲=Math.Max(0,this.上.Select(static 一つ=>一つ.ずれ).DefaultIfEmpty(0).Max());
        List<原本の行>前=[];
        左の軸[]左の列=[];
        var 名の位置=-1;
        var 始め=0;
        int[]?値の列=null;
        foreach(var 一行 in 行){
            if(名の位置<0||前.Count<=名の位置+上の範囲){
                // 見出しが終わる前に市の行が来たら、形が違う。封印した行を見出しに混ぜない。
                if(封印.封印した地域か(一行.値)){ throw new InvalidDataException("見出しの中に、封印した地域の名前がある"); }
                前.Add(一行);
                if(名の位置<0&&一行.値.Any(値=>整える(値)==this.目印)){
                    名の位置=前.Count-1;
                    左の列=this.左の列を探す(一行.値);
                    始め=this.始めを探す(一行.値);
                }else if(名の位置<0&&前.Count>40){
                    throw new InvalidDataException($"見出しの目印「{this.目印}」がない");
                }
                if(名の位置>=0&&前.Count==名の位置+上の範囲+1){ this.上を読む(前,名の位置,始め,出); }
                continue;
            }
            if(行ごと is not null){
                値の列??=[..出.上.Select(static 一つ=>一つ.列).Distinct()];
                行ごと(一行,左の列,始め,値の列);
                出.行の数++;
                continue;
            }
            // 人数の値が、たまたま封印した地域の番号と同じことがある。見出しの列だけを調べる。
            if(封印.封印した地域か(一行.値.AsSpan(0,Math.Min(始め,一行.値.Length)))){
                出.封印した行の数++;
                continue;
            }
            if(!this.許した行か(一行,左の列,市,始め)){
                出.ほかの行の数++;
                continue;
            }
            出.行の数++;
            foreach(var (列,軸) in 左の列){ 出.左.Add((一行.番,軸,一行.欄(列))); }
            foreach(var 列 in 出.上.Select(static 一つ=>一つ.列).Distinct()){ 出.値.Add(new(一行.番,列,一行.欄(列))); }
        }
        if(名の位置<0){ throw new InvalidDataException($"見出しの目印「{this.目印}」がない"); }
        if(出.行の数==0){ throw new 市の行がない("許した行が 1 つもない"); }
        出.指紋=this.指紋を作る(前[名の位置],始め,出);
        出.見出しの行=(前[0].番,前[^1].番);
        出.値の始まり=始め;
        return 出;
    }

    /// <summary>見出しと、作り物の数だけの、小さな見本を作る。道具を変えた時に、前に読めた形が全部読めるかを確かめるために使う。</summary>
    internal List<string[]>見本(string 所,封印 封印){
        var 結果=this.読む(所,封印);
        var ずれ=0;
        if(this.種類=="市の生命表"){ ずれ=1; }
        // 市の生命表は、見出しの前に「表」と番号の行、後に「男」の行がある。
        var 残す=結果.左.Select(static 一つ=>一つ.行).Distinct().Take(3).ToHashSet();
        var 数=0;
        // 原本の列で数えた、値の始まり。横に並んだ表の一部だけを読む時も、読まない列の本物の値を見本に残さない。
        var 始め=結果.値の始まり-ずれ;
        if(this.種類=="県の表の古い形"){
            始め=県の表の値の列;
        }else if(this.種類=="県の就業の表の古い形"){
            始め=就業の表の値の列;
        }else if(this.値の始まり.Contains('-')){
            始め=this.左.Max(static 一つ=>int.Parse(一つ.名.AsSpan(1),CultureInfo.InvariantCulture))+1;
        }
        return [..原本.行(所,this.シート).Select(static (値,番)=>new 原本の行(番+1,値)).Where(行=>行.番>=結果.見出しの行.始まり-ずれ&&行.番<=結果.見出しの行.終わり+ずれ||残す.Contains(行.番)).Select(行=>{
            if(行.番<=結果.見出しの行.終わり+ずれ&&!残す.Contains(行.番)){ return 行.値; }
            return [..行.値.Select((値,列)=>{
                if(列<始め||string.IsNullOrWhiteSpace(値)||値=="年"){ return 値; }
                return (++数).ToString(CultureInfo.InvariantCulture);
            })];
        })];
    }

    private 左の軸[]左の列を探す(string[]名の行)=>[..this.左.Select(一つ=>{
        if(一つ.名.StartsWith('#')){ return new 左の軸(int.Parse(一つ.名.AsSpan(1),CultureInfo.InvariantCulture),一つ.軸); }
        var 位置=Enumerable.Range(0,名の行.Length).Where(番=>整える(名の行[番])==一つ.名).ToArray();
        if(位置.Length!=1){ throw new InvalidDataException($"左の見出し「{一つ.名}」が {位置.Length} 個ある"); }
        return new(位置[0],一つ.軸);
    })];

    private int 始めを探す(string[]名の行){
        if(this.値の始まり.Length==0){ return Array.FindLastIndex(名の行,static 値=>!string.IsNullOrWhiteSpace(値))+1; }
        if(this.値の始まり.StartsWith('#')){ return int.Parse(this.値の始まり[1..].Split('-')[0],CultureInfo.InvariantCulture); }
        var 位置=Array.FindIndex(名の行,値=>整える(値)==this.値の始まり);
        if(位置<0){ throw new InvalidDataException($"値の始まりの見出し「{this.値の始まり}」がない"); }
        return 位置;
    }

    private void 上を読む(List<原本の行>前,int 名の位置,int 始め,読んだ表 出){
        出.注記.AddRange(前.Take(名の位置).SelectMany(static 行=>行.値.Take(1)).Where(static 値=>値.Trim().Length>8));
        // 「#33-48」と書くと、横に並んだ表のうち、その列だけを読む。
        var 範囲=this.値の始まり.Split('-');
        int 終わり;
        if(this.値の始まり.StartsWith('#')&&範囲.Length==2){
            終わり=int.Parse(範囲[1],CultureInfo.InvariantCulture);
        }else{
            終わり=this.上.Max(一つ=>Array.FindLastIndex(前[名の位置+一つ.ずれ].値,static 値=>!string.IsNullOrWhiteSpace(値)));
        }
        foreach(var (ずれ,前を写す,軸) in this.上){
            if(名の位置+ずれ<0){ throw new InvalidDataException("上の見出しの行が足りない"); }
            var 今="";
            for(var 列=始め;列<=終わり;列++){
                var 文=前[名の位置+ずれ].欄(列);
                if(!前を写す||!string.IsNullOrWhiteSpace(文)){ 今=文; }
                出.上.Add(new(列,軸,今));
            }
        }
    }

    private bool 許した行か(原本の行 行,左の軸[]左の列,対象の市 市,int 始め)=>this.行の選び方 switch{
        "全部"=>true,
        // 町の表だけは、市の全体の行がなく、区ごとの行になっている。
        "名前" when 市.区に分かれるか&&左の列.Any(static 一つ=>一つ.軸=="町丁字コード")=>市.区の行か(行.値.AsSpan(0,Math.Min(始め,行.値.Length))),
        "名前"=>市.名前がある(行.値.AsSpan(0,Math.Min(始め,行.値.Length))),
        "全体の印"=>整える(行.欄(0))==市.コード+全体の印,
        "県の全体"=>整える(行.欄(0))=="23000",
        // 学校にいる人の学校の種類だけを使う。市部と、ほかの県の行は入れない。
        "県の在学者"=>行.値.Contains(在学の県(市))&&行.値.Any(static 値=>値.Contains("在学者",StringComparison.Ordinal)),
        "番号と名前"=>市.番号と名前か(整える(行.欄(0))),
        // 識別の 1 は政令指定都市と特別区部、2 は市、3 は町村、a は県の全体。人口集中地区や、合併前の市町村を含まない。
        _=>行.欄(左の列.Single(static 一つ=>一つ.軸=="地域コード").列)==市.コード&&行.欄(左の列.Single(static 一つ=>一つ.軸=="地域識別コード").列) is "1" or "2" or "3" or "a",
    };

    private static string 在学の県(対象の市 市){
        if(市.県か){ return 市.コード[..2]+"_"+市.名; }
        return "23_愛知県";
    }

    private string 指紋を作る(原本の行 名の行,int 始め,読んだ表 出){
        StringBuilder 文=new();
        文.AppendJoin('\n',名の行.値.Take(始め).Select(整える)).Append("\n\n");
        文.AppendJoin('\n',出.上.Select(static 一つ=>$"{一つ.軸}\t{整える(一つ.文字)}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(文.ToString())))[..16];
    }

    /// <summary>空白をなくし、全角の英数字と記号を半角にそろえる。比べる時だけに使い、元の文字は変えない。</summary>
    internal static string 整える(string 値)=>string.Concat(値.Where(static 字=>!char.IsWhiteSpace(字)).Select(static 字=>{
        if(字 is >='！' and <='～'){ return (char)(字-'！'+'!'); }
        if(字=='〜'){ return '~'; }
        return 字;
    }));

    /// <summary>市ごとの表が縦に並ぶ。選んだ市の表の間だけを、性の列を足して返す。</summary>
    private static IEnumerable<原本の行>市の生命表(IEnumerable<原本の行>元,読んだ表 出,string コード){
        var 中=false;
        var 性="";
        foreach(var 行 in 元){
            var 頭=整える(行.欄(0));
            if(頭.StartsWith('表')){
                中=頭=="表"+コード;
                if(!中){ 出.ほかの行の数++; }
                continue;
            }
            if(!中||頭.Length==0&&行.値.All(string.IsNullOrWhiteSpace)){ continue; }
            if(頭 is "男" or "女"){
                性=頭;
            }else if(頭.StartsWith("年齢",StringComparison.Ordinal)){
                yield return 行 with{ 値=["性",..行.値] };
            }else if(頭.Length==0&&性.Length==0){
                // 「死亡率」の下にある「nqx」などの、2 段目の見出し。
                yield return 行 with{ 値=["",..行.値] };
            }else if(頭.Length>0&&char.IsAsciiDigit(頭[0])&&性.Length>0){
                yield return 行 with{ 値=[性,..行.値] };
            }
        }
    }

    /// <summary>年齢の見出しが 3 つの列に分かれ、1 歳ごとの後に 5 歳ごとの再掲が続く。番号、段、年齢、値の順に並べ直す。</summary>
    private static IEnumerable<原本の行>県の表の古い形(IEnumerable<原本の行>元){
        var 段="";
        foreach(var 行 in 元){
            var 齢=行.欄(7)+行.欄(8)+行.欄(9);
            var 整えた=整える(齢);
            if(整えた=="総数"){
                段="";
            }else if(整えた.StartsWith("0~4",StringComparison.Ordinal)||整えた.StartsWith("15~19",StringComparison.Ordinal)){
                // 15 歳以上の人だけの表は、15～19 歳から始まる。
                段="（再掲）5歳ごと";
            }
            yield return 行 with{ 値=[行.欄(1),段,齢,..行.値.Skip(県の表の値の列)] };
        }
    }

    /// <summary>県と県の市部が縦に並び、就業状態の下に年齢が続く。教育の見出しは「卒業者」と「在学者」の下にあるので、2 段を 1 つにつなぐ。英語の見出しは使わない。</summary>
    private static IEnumerable<原本の行>県の就業の表の古い形(IEnumerable<原本の行>元){
        var 状態="";
        var 性の行=int.MinValue;
        string[]段=[];
        foreach(var 行 in 元){
            var 名=整える(行.欄(就業の表の名の列));
            string[]日本語=[..Enumerable.Range(就業の表の値の列,就業の表の終わり-就業の表の値の列).Select(列=>{
                if(行.欄(列).All(char.IsAscii)){ return ""; }
                return 行.欄(列);
            })];
            if(名=="男女教育"){ 性の行=行.番; }
            if(行.番==性の行){
                yield return 行 with{ 値=["地域コード","就業状態",行.欄(就業の表の名の列),..日本語] };
            }else if(行.番==性の行+1){
                段=日本語;
                yield return 行 with{ 値=["","","",..日本語] };
            }else if(行.番==性の行+2){
                var 上="";
                yield return 行 with{ 値=["","","",..日本語.Select((文,番)=>{
                    if(段[番].Length>0){ 上=段[番]; }
                    if(文.Length==0){ return 上; }
                    return 上+"："+文;
                })] };
            }else if(行.番>性の行+2&&名.Length>0){
                var 年齢=行.欄(就業の表の名の列);
                if(!char.IsAsciiDigit(名[0])){
                    状態=年齢;
                    年齢="総数";
                }
                yield return 行 with{ 値=[行.欄(1),状態,年齢,..行.値[就業の表の値の列..就業の表の終わり]] };
            }
        }
    }

    /// <summary>1 歳ごとの全国の表。前にある生後 1 年未満の内訳（週と月）は、年の行が始まるまで飛ばす。</summary>
    private static IEnumerable<原本の行>各歳の生命表(IEnumerable<原本の行>元){
        var 始まった=false;
        foreach(var 行 in 元){
            var 齢か=int.TryParse(行.欄(1),NumberStyles.None,CultureInfo.InvariantCulture,out _);
            始まった|=齢か&&整える(行.欄(2))=="年";
            if(始まった){
                if(齢か){ yield return 行; }
            }else if(!齢か&&!行.値.All(string.IsNullOrWhiteSpace)){
                yield return 行;
            }
        }
    }
}
