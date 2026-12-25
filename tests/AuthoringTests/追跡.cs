using Target=AIGameEngine.Authoring.追跡;

namespace AIGameEngine.Authoring.Tests;

public sealed class 追跡{
    private const string Game="灯台",Overview="企画/概要.md",Talk="企画/外部/会話.md",Detail="企画/詳細/長老.md",Code="ルール/進行.cs";
    // 版は、Python の hashlib で別に求めた SHA-256 の先頭 12 桁。
    private const string OverviewText="# 概要\n灯を 3 つ集める。\n",OverviewVersion="FDDA315F67CA";
    private const string OverviewText5="# 概要\n灯を 5 つ集める。\n",OverviewVersion5="97513AAC5AB8";
    private const string TalkText="# 会話\n長老が頼む。\n",TalkVersion="A0A182DAB169";
    private const string TalkText5="# 会話\n長老が 5 つ頼む。\n",TalkVersion5="54D0CF3CA6EE";
    private const string CodeText="// 灯は 3 つ\n",CodeVersion="215DA11CC5C2";
    private const string CodeText5="// 灯は 5 つ\n",CodeVersion5="FA5C689057DB";
    private const string DecidedVersion="C02565C2FD3F";

    private static void WithGame(Action<Authoring.GameWorkspace,Action<string,string>> Test){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-trace-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            void Put(string Relative,string Text){
                var PathName=Path.Combine(Root,Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,Text);
            }
            Put("game.json","""{"template":"Own"}""");
            Test(new(ComponentForms.RepositoryRoot(),Games,null),Put);
        }finally{Directory.Delete(Games,true);}
    }
    private static string Talking(string Upper,string Own,string Implementation,string Text)=>
        $"---\n上位:\n  - {Overview} @ {Upper}\n本文: {Own}\n実装:\n  - {Code} @ {Implementation}\n---\n\n{Text}";
    private static (string,string,string,string,string?,string?)[] Rows(TraceResult Result)=>
        [..Result.Mismatches.Select(Item=>(Item.Path,Item.Relation,Item.Target,Item.State,Item.Recorded,Item.Current))];

    [Fact,Trait("Category","Unit")]public void 伝播(){
        WithGame((Workspace,Put)=>{
            {
                //企画書がないゲームは、合わせるものがない
                Put(Code,CodeText);
                var Result=Target.実行(Workspace,Game);
                Assert.True(Result.Consistent);
                Assert.Empty(Result.Versions);
            }
            Put(Overview,OverviewText);
            Put(Talk,Talking(OverviewVersion,TalkVersion,CodeVersion,TalkText));
            Put(Detail,$"---\n上位:\n  - {Talk} @ {TalkVersion}\n---\n# 台詞\n");
            {
                //すべて合っている。版は本文だけから作る
                var Result=Target.実行(Workspace,Game);
                Assert.Empty(Result.Problems);
                Assert.Empty(Result.Mismatches);
                Assert.True(Result.Consistent);
                Assert.Empty(Result.Isolated);
                Assert.Contains(new TraceVersion(Overview,OverviewVersion),Result.Versions);
                Assert.Contains(new TraceVersion(Talk,TalkVersion),Result.Versions);
                Assert.Contains(new TraceVersion(Code,CodeVersion),Result.Versions);
            }
            Put(Overview,OverviewText5);
            {
                //上位を変えると、直接の下位だけが挙がる
                var Result=Target.実行(Workspace,Game);
                Assert.False(Result.Consistent);
                Assert.Equal([(Talk,"upper",Overview,"stale",OverviewVersion,OverviewVersion5)],Rows(Result));
                Assert.Equal(3,Result.Mismatches[0].Line);
            }
            {
                //影響なしとして版の欄だけを直すと、その下へは進まない
                Put(Talk,Talking(OverviewVersion5,TalkVersion,CodeVersion,TalkText));
                Assert.True(Target.実行(Workspace,Game).Consistent);
            }
            Put(Talk,Talking(OverviewVersion5,TalkVersion,CodeVersion,TalkText5));
            {
                //本文を直すと、自分の実装と、次の下位が挙がる。上の文書から順に並ぶ
                Assert.Equal([(Talk,"body",Talk,"stale",TalkVersion,TalkVersion5),(Detail,"upper",Talk,"stale",TalkVersion,TalkVersion5)],Rows(Target.実行(Workspace,Game)));
            }
            {
                //実装だけが変わったときは、対応する文書を確かめ直す
                Put(Talk,Talking(OverviewVersion5,TalkVersion5,CodeVersion,TalkText5));
                Put(Detail,$"---\n上位:\n  - {Talk} @ {TalkVersion5}\n---\n# 台詞\n");
                Put(Code,CodeText5);
                Assert.Equal([(Talk,"implementation",Code,"stale",CodeVersion,CodeVersion5)],Rows(Target.実行(Workspace,Game)));
                Put(Talk,Talking(OverviewVersion5,TalkVersion5,CodeVersion5,TalkText5));
                Assert.True(Target.実行(Workspace,Game).Consistent);
            }
        });
    }

    [Fact,Trait("Category","Unit")]public void 版(){
        WithGame((Workspace,Put)=>{
            string Version()=>Target.実行(Workspace,Game).Versions.Single(Item=>Item.Path==Overview).Version;
            {
                //改行の種類と BOM が違うだけなら同じ版。git の改行の変換で古くならない
                Put(Overview,"\uFEFF"+OverviewText.Replace("\n","\r\n"));
                Assert.Equal(OverviewVersion,Version());
            }
            {
                //版の欄を足しても同じ版。全角のコロンも読む
                Put(Overview,"---\n上位：\n本文： "+OverviewVersion+"\n\n---\n\n"+OverviewText);
                Assert.Equal(OverviewVersion,Version());
                Assert.Empty(Target.実行(Workspace,Game).Problems);
            }
            {
                //案を決定に変えるなど、ほかの欄の変更は版に入れる
                Put(Overview,"---\n上位:\n状態: 決定\n---\n"+OverviewText);
                Assert.Equal(DecidedVersion,Version());
                Assert.Empty(Target.実行(Workspace,Game).Problems);
            }
        });
    }

    [Fact,Trait("Category","Unit")]public void 不備(){
        WithGame((Workspace,Put)=>{
            Put(Code,CodeText);
            Put(Overview,OverviewText);
            {
                //版を書いていない関係は、書くべき版を返す
                Put(Talk,$"---\n上位:\n  - {Overview}\n実装:\n  - {Code}\n---\n{TalkText}");
                var Result=Target.実行(Workspace,Game);
                Assert.False(Result.Consistent);
                Assert.Equal([(Talk,"upper",Overview,"unrecorded",null,OverviewVersion),(Talk,"implementation",Code,"unrecorded",null,CodeVersion),(Talk,"body",Talk,"unrecorded",null,TalkVersion)],Rows(Result));
            }
            {
                //消えた参照。ゲームの外と、扱えないファイルも読まない
                foreach(var Missing in new[]{"企画/消えた.md","../外.md","README.md"}){
                    Put(Talk,$"---\n上位:\n  - {Missing} @ {OverviewVersion}\n---\n{TalkText}");
                    var Result=Target.実行(Workspace,Game);
                    Assert.False(Result.Consistent);
                    Assert.Equal([(Talk,"upper",Missing,"missing",OverviewVersion,null)],Rows(Result));
                }
            }
            {
                //上位に実装を、実装に企画書を書いた間違い
                Put(Talk,$"---\n上位:\n  - {Code} @ {CodeVersion}\n本文: {TalkVersion}\n実装:\n  - {Overview} @ {OverviewVersion}\n---\n{TalkText}");
                var Result=Target.実行(Workspace,Game);
                Assert.False(Result.Consistent);
                Assert.Equal([3,6],Result.Problems.Select(Item=>Item.Line));
            }
            {
                //読めない書き方は、黙って飛ばさずに行を示す
                foreach(var (Text,Line) in new[]{
                    ($"---\n上位:\n  - {Overview} @ {OverviewVersion}\n{TalkText}",1),
                    ($"---\n上位: {Overview} @ {OverviewVersion}\n---\n{TalkText}",2),
                    ($"---\n上位:\n  - {Overview} @ {new string('A',64)}\n---\n{TalkText}",3),
                    ($"---\n上位:\n  - {Overview} @ {OverviewVersion}\n  - {Overview} @ {OverviewVersion}\n---\n{TalkText}",4),
                    ($"---\n上位:\n上位:\n---\n{TalkText}",3),
                    ($"---\n上位:\n  {Overview}\n---\n{TalkText}",3),
                    ($"---\n上位\n---\n{TalkText}",2)}){
                    Put(Talk,Text);
                    var Result=Target.実行(Workspace,Game);
                    Assert.False(Result.Consistent);
                    Assert.Equal((Talk,Line),Result.Problems.Select(Item=>(Item.Path,Item.Line)).Single());
                }
            }
        });
    }

    [Fact,Trait("Category","Unit")]public void 循環(){
        WithGame((Workspace,Put)=>{
            static string Under(string Upper)=>$"---\n上位:\n  - 企画/{Upper}.md\n---\n";
            {
                //回っている文書だけを、つながる順に示す
                Put("企画/a.md",Under("b"));
                Put("企画/b.md",Under("c"));
                Put("企画/c.md",Under("a"));
                Put("企画/0.md",Under("b"));
                Put("企画/d.md",Under("a"));
                var Result=Target.実行(Workspace,Game);
                Assert.False(Result.Consistent);
                //調べ始める文書は回っていないので、b から始まる
                Assert.Equal(new[]{"企画/b.md","企画/c.md","企画/a.md"},Assert.Single(Result.Cycles));
            }
            {
                //自分を上位にした場合
                Put("企画/0.md","# 0\n");
                Put("企画/c.md","# c\n");
                Put("企画/d.md",Under("d"));
                Assert.Equal(new[]{"企画/d.md"},Assert.Single(Target.実行(Workspace,Game).Cycles));
            }
            {
                //二つの道で同じ上位に着くだけなら、循環ではない
                Put("企画/a.md","---\n上位:\n  - 企画/b.md\n  - 企画/c.md\n---\n");
                Put("企画/d.md","# d\n");
                Assert.Empty(Target.実行(Workspace,Game).Cycles);
            }
            {
                //どこにもつながらない文書は知らせるが、それだけでは不合格にしない
                Put("企画/a.md","# a\n");
                Put("企画/b.md","# b\n");
                var Result=Target.実行(Workspace,Game);
                Assert.True(Result.Consistent);
                Assert.Equal(new[]{"企画/0.md","企画/a.md","企画/b.md","企画/c.md","企画/d.md"},Result.Isolated);
            }
        });
    }
}
