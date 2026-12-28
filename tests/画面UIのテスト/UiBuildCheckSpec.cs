using System.Text;
using CSharpGameEngine.Ui.Cli;
namespace CSharpGameEngine.Tests;
/// <summary><c>Cge ui build</c>。ゲームのビルドが渡す一覧から、画面と見た目を調べる。</summary>
public class UiBuildCheckSpec{
    private const string Screen="""{"schema":"cge-ui/1","kind":"screen","name":"店","children":[{"kind":"menu","name":"外","children":[{"kind":"item","name":"買う","text":"Buy","action":"買う"}]}]}""";
    private const string Look="""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{} }}""";
    private const string Scene="""{"root":{"components":[],"children":[{"components":[{"type":"CSharpGameEngine.Runtime.Windows.UiScreen","members":{"Screen":"Assets/UI/店.cgeui","Look":"Assets/UI/店.cgeuitheme"}}]}]}}""";
    private const int Clean=-1;
    /// <param name="Files">ゲームの中の道と、中身。</param>
    /// <returns>誤りも警告も無かった印は、<c>Exit</c> を -1 にして返す。</returns>
    private static (int Exit,string[]Lines)Build(params (string Path,string Text)[]Files){
        var Folder=Directory.CreateTempSubdirectory("cge-ui-build-");
        try{
            var List=new StringBuilder();
            for(var Index=0;Index<Files.Length;Index++){
                //置き場所と、ゲームの中の道は違ってよい
                var Place=Path.Combine(Folder.FullName,Index+Path.GetExtension(Files[Index].Path));
                File.WriteAllText(Place,Files[Index].Text);
                List.AppendLine(Files[Index].Path+"|"+Place);
            }
            var ListFile=Path.Combine(Folder.FullName,"files.txt");
            File.WriteAllText(ListFile,List.ToString());
            var Output=new StringWriter();
            var Stamp=Path.Combine(Folder.FullName,"checked.stamp");
            var Exit=UiCommand.Run(["build",ListFile,Stamp],Output,TextWriter.Null);
            if(File.Exists(Stamp)){
                Assert.Equal(0,Exit);
                Exit=Clean;
            }
            return (Exit,[.. Output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(Line=>Line.Replace(Folder.FullName+Path.DirectorySeparatorChar,""))]);
        }finally{
            Folder.Delete(true);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 正しい組は何も出さず間違いはビルドの誤りの形で出す(){
        Assert.Equal((Clean,0),(Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Look),("Scenes/Main.json",Scene)).Exit,Build(("Assets\\UI\\店.cgeui",Screen),("Assets\\UI\\店.cgeuitheme",Look),("Scenes\\Main.json",Scene)).Lines.Length));
        var (Exit,Lines)=Build(("Assets/UI/店.cgeui",Screen.Replace("\"text\"","\"textt\"")));
        Assert.Equal(1,Exit);
        Assert.All(Lines,Line=>Assert.Matches(@"^0\.cgeui\(1,\d+\): (error|warning) CGEUI001: .+",Line));
        Assert.Contains(Lines,Line=>Line.Contains(": error ")&&Line.Contains("textt")&&Line.Contains("text"));
        //壊れた JSON も、行の誤りにする
        Assert.Contains(": error CGEUI001: ",Assert.Single(Build(("Assets/UI/店.cgeui","{")).Lines));
    }

    [Fact,Trait("Category","Unit")]
    public void 場面に書いた組だけを組として調べる(){
        const string Bare="""{"schema":"cge-ui-theme/2","rules":{"menu":{} }}""";
        //場面で組にしていれば、item の見え方が足りない
        var (Exit,Lines)=Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Bare),("Scenes/Main.json",Scene));
        Assert.Equal(1,Exit);
        Assert.StartsWith("0.cgeui(",Assert.Single(Lines));
        //組にしていなければ、足りないとは言えない
        Assert.Empty(Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Bare)).Lines);
        Assert.Empty(Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/別.cgeuitheme",Bare),("Assets/UI/店.cgeuitheme",Look),("Scenes/Main.json",Scene)).Lines);
    }

    [Fact,Trait("Category","Unit")]
    public void 見た目にある名前は場面に書いていない画面からも探す(){
        const string Named="""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{},"item#売る":{} }}""";
        (string,string)[]Pair=[("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Named),("Scenes/Main.json",Scene)];
        Assert.Contains("売る",Assert.Single(Build(Pair).Lines));
        //場面に書いていない画面は、C# から同じ見た目で開くかもしれない
        Assert.Empty(Build([.. Pair,("Assets/UI/裏.cgeui",Screen.Replace("買う","売る"))]).Lines);
    }

    /// <summary>直していないのに、次のビルドで検査が飛んではいけない。</summary>
    [Fact,Trait("Category","Unit")]
    public void 警告だけなら止めないが調べ終えた印も付けない(){
        const string Unused="""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{} },"words":{"買う":{"for":"Sell","text":"BUY"}}}""";
        var (Exit,Lines)=Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Unused),("Scenes/Main.json",Scene));
        Assert.All(Lines,static Line=>Assert.Contains(": warning CGEUI001: ",Line));
        Assert.NotEmpty(Lines);
        Assert.Equal(0,Exit);
    }

    [Fact,Trait("Category","Unit")]
    public void ゲームの中に残った古い写しは使わない(){
        const string Picture="""{"schema":"cge-ui-theme/2","icons":{"印":"Assets/絵/印.png"},"rules":{"menu":{},"item":{} }}""";
        Assert.Contains("印.png",Assert.Single(Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Picture),("publish/Assets/絵/印.png","")).Lines));
        //古い写しの書き間違いで、ビルドを止めない
        Assert.Empty(Build(("Assets/UI/店.cgeui",Screen),("publish/Assets/UI/古い.cgeui","{")).Lines);
    }

    /// <summary>土台には、それを使う画面の全部の名前を書く。ほかの見た目と組にした画面の名前は、誤りではない。</summary>
    [Fact,Trait("Category","Unit")]
    public void 同じ土台を2つの見た目で使える(){
        const string Base="""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{},"item#買う":{},"item#別の行":{} }}""";
        const string Derived="""{"schema":"cge-ui-theme/2","base":"Assets/UI/土台.cgeuitheme","rules":{} }""";
        const string Two="""{"schemaVersion":3,"className":"Main","root":{"name":"Level","components":[{"type":"CSharpGameEngine.Runtime.Windows.UiScreen","members":{"Screen":"Assets/UI/店.cgeui","Look":"Assets/UI/青.cgeuitheme"}}],"children":[{"name":"別","components":[{"type":"CSharpGameEngine.Runtime.Windows.UiScreen","members":{"Screen":"Assets/UI/別.cgeui","Look":"Assets/UI/赤.cgeuitheme"}}]}]}}""";
        var Other=Screen.Replace("\"買う\"","\"別の行\"",StringComparison.Ordinal);
        (string,string)[]Files(string Common)=>[("Assets/UI/店.cgeui",Screen),("Assets/UI/別.cgeui",Other),("Assets/UI/土台.cgeuitheme",Common),("Assets/UI/青.cgeuitheme",Derived),("Assets/UI/赤.cgeuitheme",Derived),("Scenes/Main.json",Two)];
        Assert.Equal("",string.Join("\n",Build(Files(Base)).Lines));
        //どの画面にも無い名前は、誤りのまま
        Assert.Contains(Build(Files(Base.Replace("別の行","無い行",StringComparison.Ordinal))).Lines,static Line=>Line.Contains("無い行",StringComparison.Ordinal)&&Line.Contains(": error ",StringComparison.Ordinal));
    }

    [Fact,Trait("Category","Unit")]
    public void 借りた素材も前の形式の見た目も正しく扱う(){
        const string Font="""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{"font":"Assets/Fonts/無い.cgefont"} }}""";
        Assert.Contains("無い.cgefont",string.Join("\n",Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Font)).Lines));
        const string Picture="""{"schema":"cge-ui-theme/2","icons":{"印":"Assets/絵/印.png"},"rules":{"menu":{},"item":{} }}""";
        Assert.Empty(Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme",Picture),("../別のゲーム/Assets/絵/印.png","")).Lines);
        //前の形式だけを使うゲームは通るが、移し方を案内する警告が出る
        var Old=Build(("Assets/UI/店.cgeui",Screen),("Assets/古い.cgeuitheme","""{"schema":"cge-ui-theme/1"}"""));
        Assert.Equal(0,Old.Exit);
        var Line=Assert.Single(Old.Lines);
        Assert.Contains(": warning ",Line);
        Assert.Contains("前の部品から移す",Line);
        Assert.Equal(1,Build(("Assets/UI/店.cgeui",Screen),("Assets/UI/店.cgeuitheme","""{"schema":"cge-ui-theme/1"}"""),("Scenes/Main.json",Scene)).Exit);
    }
}
