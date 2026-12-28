using System.Globalization;
using System.Net;
using System.Text;

namespace 統計庫;

/// <summary>一覧と表のファイルを返す、作り物の公式の場所。開かれた住所を全部覚える。</summary>
internal sealed class 作り物の場所(Func<string,byte[]>答え):HttpMessageHandler {
    internal readonly System.Collections.Concurrent.ConcurrentQueue<string>開かれた=new();

    protected override Task<HttpResponseMessage>SendAsync(HttpRequestMessage 頼み,CancellationToken 止め){
        var 所=頼み.RequestUri!.ToString();
        this.開かれた.Enqueue(所);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){ Content=new ByteArrayContent(答え(所)) });
    }
}

internal static class 作り物の一覧 {
    internal const string ない="<html>該当する統計データはありませんでした。</html>";
    internal static readonly 帳簿 帳=new(作り物.帳簿の所);
    internal static readonly List<見張り>見張りたち=見張り.読む(帳.開く("見張り"));

    internal static string 表(string 表の番号,string 題,string 小,int 年,string 日,string 番号,int 種別=1){
        var 前=$"<span>{題}</span>";
        var 名=小;
        if(小.Length==0){ (前,名)=("",題); }
        return $"<article class=\"stat-dataset_list-item\"><span class=\"stat-sp\">表番号&nbsp;<span>{表の番号}</span></span>{前}<a tabindex=\"22\" href=\"x\" class=\"stat-link_text js-data\" data-key=\"uid\">\n{名}\n</a><span>調査年月&nbsp;</span> {年}年<span>公開（更新）日&nbsp;&nbsp;</span>{日}<a href=\"/stat-search/file-download?statInfId={番号}&fileKind={種別}\"></a></article>";
    }

    internal static string 本(string 題,string 日,string 番号)=>$"<a tabindex=\"22\" href=\"/stat-search/files?page=1&amp;toukei=0&amp;tstat={番号}\" class=\"js-tstat_link\"><span class=\"stat-title\"><span data-key=\"tstat\">{題}<span class=\"stat-pc\">[11件]</span></span></span><span class=\"stat-date\"><span class=\"stat-sp\">11件</span><span class=\"stat-sp\">&nbsp;公開（更新）日&nbsp;</span>{日}</span></a>";

    /// <summary>帳簿にある表の全部と、足した年の表が載っている場所。</summary>
    /// <param name="足す年">0 なら足さない。</param>
    internal static 作り物の場所 場所(int 足す年,Func<string,string>?替える=null,Func<string,byte[]>?ファイル=null){
        var 県の名=帳.資料.Keys.Where(static 名=>名.StartsWith("人口動態統計2025_総覧_",StringComparison.Ordinal)).Select(static 名=>名["人口動態統計2025_総覧_".Length..]).Append("23愛知県").ToArray();
        string 答え(string 所){
            foreach(var 元 in 見張りたち.Where(static 一つ=>一つ.たどり方=="年")){
                foreach(var 年 in Enumerable.Range(2004,24).Where(年=>所.EndsWith(元.年の一覧(年),StringComparison.Ordinal))){
                    StringBuilder 紙=new();
                    foreach(var 相手 in 見張りたち.Where(一つ=>一つ.一覧==元.一覧)){
                        if(年==足す年){
                            string[]小たち=[""];
                            if(相手.数==47){ 小たち=県の名; }
                            foreach(var 小 in 小たち){ 紙.Append(表(相手.表の番号,相手.題,小.Replace("県","　県"),年,"2027-09-16",$"9{小たち.IndexOf(小)+1:000}{見張りたち.IndexOf(相手):0000}{年}")); }
                        }
                        foreach(var 一つ in 帳.資料.Values.Where(一つ=>一つ.終わり.Year==年&&相手.ある物(帳).Any(物=>物.一つ==一つ)||相手.数==47&&一つ.名==$"人口動態統計{年}_総覧")){ 紙.Append(表(相手.表の番号,相手.題,一つ.名.Split('_')[^1],年,"2020-01-01",一つ.番号)); }
                    }
                    if(紙.Length==0){ return ない; }
                    return 紙.ToString();
                }
            }
            if(所.Contains("toukei=00200502",StringComparison.Ordinal)){ return 本("統計でみる市区町村のすがた2025","2025-06-20","1")+本("統計でみる市区町村のすがた2026","2026-06-19","2"); }
            if(所.Contains("tclass2=000001078997",StringComparison.Ordinal)){ return 表("1","確定数（出生）","",2024,"2026-06-12","000000000001",2); }
            return 本("令和７年国勢調査","2026-12-25","3")+本("令和4年就業構造基本調査","2023-12-19","4")+"<span class=\"stat-title-has-child\"><span>■市区町村別生命表<span class=\"stat-pc\">[3件]</span></span></span>";
        }
        return new(所=>{
            if(所.Contains("file-download",StringComparison.Ordinal)){ return ファイル!(所); }
            var 紙=答え(所);
            return Encoding.UTF8.GetBytes(替える?.Invoke(紙)??紙);
        });
    }

    internal static async Task<List<見つけた物>>探す(作り物の場所 場所,帳簿?使う帳簿=null){
        using var 網=new HttpClient(場所,false);
        return await new 探す(使う帳簿??帳,new(網),2027).する(見張りたち);
    }
}

public class 一覧の試験 {
    [Fact,Trait("Category","Unit")]public void 表たち(){
        {
            //題の下に県が並ぶ表と、題だけの表。区切りだけの行は飛ばす
            var 値=一覧.表たち("<article class=\"stat-dataset_list-item\">上巻</article>"+作り物の一覧.表("2","総覧","01　北海道",2025,"2026-09-30","000040503593")+作り物の一覧.表("3-2-1","年次別","",2025,"2026-09-30","000040503588"));
            Assert.Equal([("2","総覧","01 北海道"),("3-2-1","年次別","")],値.Select(static 一つ=>(一つ.表の番号,一つ.題,一つ.小さい題)));
            Assert.Equal((2025,new DateOnly(2026,9,30),"000040503593"),(値[0].年,値[0].公開,値[0].番号));
        }
        {
            //「ない」と書いてある時だけ空。何も読めないだけなら止まる
            Assert.Empty(一覧.表たち(作り物の一覧.ない));
            Assert.Throws<InvalidDataException>(()=>一覧.表たち("<html>作り直した画面</html>"));
        }
    }

    [Fact,Trait("Category","Unit")]public void 本たち(){
        //続けて並ぶ本を 1 つも飛ばさない。分類だけの見出しには、公開の日がない
        var 値=一覧.本たち(作り物の一覧.本("甲","2026-01-01","1")+作り物の一覧.本("乙","2026-01-02","2")+"<span class=\"stat-title-has-child\"><span>■丙<span class=\"stat-pc\">[3件]</span></span></span>"+作り物の一覧.本("丁","2026-01-04","4"));
        Assert.Equal([("甲",1),("乙",2),("丙",0),("丁",4)],値.Select(static 一つ=>(一つ.題,一つ.公開?.Day??0)));
        Assert.EndsWith("tstat=2",値[1].場所,StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(()=>一覧.本たち("<html></html>"));
    }
}

public class 見張りの試験 {
    [Fact,Trait("Category","Unit")]public void 新しい版だけ(){
        var 元=作り物の一覧.帳.資料["人口動態統計1947から2025_出生_県"];
        var 次=元 with{ 名="人口動態統計1947から2026_出生_県",終わり=new(2026,12,31) };
        var 直し=元 with{ 名="人口動態統計1947から2026_出生_県_版2",終わり=new(2026,12,31) };
        var 死亡=元 with{ 名="人口動態統計1947から2025_死亡_県" };
        Assert.Equal([直し,死亡],見張り.新しい版だけ([元,直し,次,死亡]));
        //愛知県だけは、番号のない前の名前と、番号のある名前が、同じ表を指す
        Assert.Equal(見張り.幹("人口動態統計2025_総覧"),見張り.幹("人口動態統計2025_総覧_23愛知県_版2"));
        //今の帳簿には、替わった版はまだ 1 つもない
        var 今=作り物の一覧.帳.資料.Values.Where(出来事の表.対象か).ToArray();
        Assert.Equal(今.Length,見張り.新しい版だけ(今).Count);
    }

    [Fact,Trait("Category","Unit")]public async Task する(){
        {
            //新しい年がなければ、閉じてある本と知らせだけ。閉じてある本の中も、表のファイルも、1 つも開かない
            var 場所=作り物の一覧.場所(0);
            var 値=await 作り物の一覧.探す(場所);
            Assert.All(値,static 一つ=>Assert.True(一つ.方 is 見つけ方.閉じてある or 見つけ方.知らせ));
            Assert.Equal("統計でみる市区町村のすがた2026",Assert.Single(値,static 一つ=>一つ.方==見つけ方.閉じてある).題);
            Assert.DoesNotContain(場所.開かれた,static 所=>所.Contains("file-download",StringComparison.Ordinal)||所.Contains("tstat=2",StringComparison.Ordinal));
            Assert.Contains(値,static 一つ=>一つ.題=="市区町村別生命表");
        }
        {
            //そろった年は、帳簿に書く名前と年まで決まる
            var 値=(await 作り物の一覧.探す(作り物の一覧.場所(2026))).Where(static 一つ=>一つ.方==見つけ方.新しい).ToArray();
            Assert.Equal(52,値.Length);
            Assert.Contains(値,static 一つ=>一つ.資料名=="人口動態統計2026_総覧_01北海道");
            var 国=更新.資料にする(作り物の一覧.帳,値.Single(static 一つ=>一つ.資料名=="人口動態統計1899から2026_総覧_全国"));
            Assert.Equal((new DateOnly(1899,1,1),new DateOnly(2026,12,31),new DateOnly(2027,9,16)),(国.始まり,国.終わり,国.公表));
            var 県=更新.資料にする(作り物の一覧.帳,値.Single(static 一つ=>一つ.資料名=="人口動態統計2026_総覧_23愛知県"));
            Assert.Equal(new DateOnly(2026,1,1),県.始まり);
        }
        {
            //1 つの県でも足りなければ、待つ
            var 値=await 作り物の一覧.探す(作り物の一覧.場所(2026,static 紙=>紙.Replace("人口動態総覧（件数），都道府県・市部－郡部－保健所－市区町村別</span><a tabindex=\"22\" href=\"x\" class=\"stat-link_text js-data\" data-key=\"uid\">\n01北海道","別の表</span><a class=\"js-data\">\n01北海道")));
            Assert.DoesNotContain(値,static 一つ=>一つ.方==見つけ方.新しい);
            Assert.Contains("46",Assert.Single(値,static 一つ=>一つ.方==見つけ方.そろわない).話,StringComparison.Ordinal);
        }
        {
            //こちらが取った後に公開の日が新しくなった表は、2 つ目の版になる
            var 番号=作り物の一覧.帳.資料["人口動態統計2024_総覧_01北海道"].番号;
            var 印=作り物の一覧.表("2","人口動態総覧（件数），都道府県・市部－郡部－保健所－市区町村別","01北海道",2024,"2020-01-01",番号);
            var 値=Assert.Single(await 作り物の一覧.探す(作り物の一覧.場所(0,紙=>紙.Replace(印,印.Replace("2020-01-01","2099-01-01")))),static 一つ=>一つ.方==見つけ方.直された);
            Assert.Equal(("人口動態統計2024_総覧_01北海道_版2",2024),(値.資料名,更新.資料にする(作り物の一覧.帳,値).終わり.Year));
        }
        {
            //前からある表が一覧にない時は、「新しい物はない」とせずに止まる
            await Assert.ThrowsAsync<InvalidDataException>(()=>作り物の一覧.探す(作り物の一覧.場所(0,static 紙=>紙.Replace("statInfId=0000","statInfId=7777"))));
        }
    }

    [Fact,Trait("Category","Unit")]public async Task 見た物(){
        using 仮の所 所=new();
        var 値=(await 作り物の一覧.探す(作り物の一覧.場所(0))).Where(static 一つ=>一つ.方==見つけ方.知らせ).ToArray();
        Assert.All(値,一つ=>Assert.True(new 見た物(所.根).新しいか(一つ)));
        new 見た物(所.根).見た(値);
        Assert.All(値,一つ=>Assert.False(new 見た物(所.根).新しいか(一つ)));
        Assert.True(new 見た物(所.根).新しいか(値[0] with{ 公開=new(2099,1,1) }));
    }
}

public class 読み方の案の試験 {
    [Fact,Trait("Category","Unit")]public void 当てる物(){
        using 仮の所 所=new();
        var 帳=作り物の一覧.帳;
        var 日=new DateOnly(2027,10,1);
        const string 資料="人口動態統計2025_総覧_01北海道";
        読み方の案 案たち=new(所.根);
        {
            //数の読み替えと、知らない見出しは書けない
            Assert.Throws<InvalidDataException>(()=>案たち.出す(資料,"1,234","出生数","わけ","だれか",日));
            Assert.Throws<InvalidDataException>(()=>案たち.出す(資料,"出生","1234","わけ","だれか",日));
        }
        {
            //認めるまでは、試しだけに使う。同じ種類の後の年には当て、前の年とほかの種類には当てない
            案たち.出す(資料,"出生の件数","出生数","言い方が変わった","だれか",日);
            var 今=帳.資料[資料];
            Assert.Empty(案たち.当てる物(帳,今,false));
            Assert.Equal("出生数",案たち.当てる物(帳,今,true)["出生の件数"]);
            案たち.認める(1,"作者",日);
            読み方の案 読み直し=new(所.根);
            Assert.Single(読み直し.当てる物(帳,帳.資料["人口動態統計2025_総覧_47沖縄県"],false));
            Assert.Empty(読み直し.当てる物(帳,帳.資料["人口動態統計2024_総覧_01北海道"],false));
            Assert.Empty(読み直し.当てる物(帳,帳.資料["人口動態統計1947から2025_出生_県"],false));
            Assert.Throws<InvalidDataException>(()=>読み直し.捨てる(1));
        }
        {
            Assert.Equal(["出生数","5"],読み方の案.当てる([["出生の 件数","5"]],案たち.当てる物(帳,帳.資料[資料],false)).Single());
        }
    }

    [Fact,Trait("Category","Unit")]public void 見出しだけ(){
        //値の行の前で止まる
        Assert.Equal(["2 列目「出生の件数」、3 列目「死亡数」","1 列目「2025」、2 列目「（数）」"],読み方の案.見出しだけ([["","出生の件数","死亡数"],["2025","12"],["01 北海道","9","8"],["","続き"]]));
        Assert.Empty(読み方の案.見出しだけ([["","","77","88"],["","見出し"]]));
    }
}

public class 更新の試験 {
    [Fact,Trait("Category","Unit")]public async Task する(){
        using 仮の所 所=new();
        var 帳簿の所=Path.Combine(所.根,"道具","帳簿");
        Directory.CreateDirectory(帳簿の所);
        foreach(var 元 in Directory.EnumerateFiles(作り物.帳簿の所)){ File.Copy(元,Path.Combine(帳簿の所,Path.GetFileName(元))); }
        var 前=File.ReadAllText(Path.Combine(帳簿の所,"資料.csv"));
        var 普段=Directory.CreateDirectory(Path.Combine(所.根,"庫")).FullName;
        Directory.CreateDirectory(Path.Combine(所.根,"保管","庫"));
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var 場所=作り物の一覧.場所(2026,null,static _=>Encoding.GetEncoding(932).GetBytes(",出生の件数,死亡数,婚姻件数,離婚件数\n01 北海道,98765,1,1,1\n"));
        using var 網=new HttpClient(場所);
        using var 出=new StringWriter(CultureInfo.InvariantCulture);
        保管場所 保管=new(Path.Combine(所.根,"保管"));
        {
            //形が違えば取り込まない。見出しは見せ、値は見せない。帳簿は 1 文字も変わらない
            Assert.False(await new 更新(帳簿の所,普段,保管,出).する(網,await 作り物の一覧.探す(場所),false));
            Assert.Contains("出生の件数",出.ToString(),StringComparison.Ordinal);
            Assert.DoesNotContain("98765",出.ToString(),StringComparison.Ordinal);
            Assert.Equal(前,File.ReadAllText(Path.Combine(帳簿の所,"資料.csv")));
            Assert.Empty(Directory.EnumerateFileSystemEntries(普段));
            Assert.False(Directory.Exists(Path.Combine(保管.根,"更新の途中")));
        }
        {
            //読み替えの案は、試しでは当たり、認めるまでは更新に当たらない
            new 読み方の案(帳簿の所).出す("人口動態統計2025_総覧_01北海道","出生の件数","出生数","言い方が変わった","だれか",new(2027,10,1));
            async Task<string>外れ(bool 試し){
                using var 話=new StringWriter(CultureInfo.InvariantCulture);
                Assert.False(await new 更新(帳簿の所,普段,保管,話).する(網,(await 作り物の一覧.探す(場所)).Where(static 一つ=>一つ.資料名=="人口動態統計2026_総覧_02青森県").ToArray(),試し));
                return 話.ToString();
            }
            Assert.Contains("見出しの行がない",await 外れ(false),StringComparison.Ordinal);
            Assert.Contains("番号が違う",await 外れ(true),StringComparison.Ordinal);
            new 読み方の案(帳簿の所).認める(1,"作者",new(2027,10,2));
            Assert.Contains("番号が違う",await 外れ(false),StringComparison.Ordinal);
        }
        {
            //新しい表がなければ、何も取らない
            var 数=場所.開かれた.Count;
            Assert.True(await new 更新(帳簿の所,普段,保管,出).する(網,[],false));
            Assert.Equal(数,場所.開かれた.Count);
        }
    }
}
