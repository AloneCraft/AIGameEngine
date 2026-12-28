using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CSharpGameEngine.Ui;
using CSharpGameEngine.Ui.Cli;
namespace CSharpGameEngine.Tests;
/// <summary>前の形式 <c>cge-ui-theme/1</c> を黙って無視せず、場所と直し方を出して止めること。前の部品が残っていないこと。</summary>
public partial class UiOldFormatSpec{
    private const string Old="{\n  \"font\": \"Assets/Fonts/a.cgefont\",\n  \"schema\": \"cge-ui-theme/1\"\n}";
    private const string Guide="Document/ゲーム画面のUI/前の部品から移す/lv2.md";
    private static readonly string Repository=Samples.Repository;
    private static void Explains(string Text){
        Assert.Contains("前の形式",Text);
        Assert.Contains("cge-ui-theme/2",Text);
        Assert.Contains(Guide,Text);
    }

    [Fact,Trait("Category","Unit")]
    public void 読むと場所と直し方を出して断る(){
        var Problems=new UiProblems();
        Assert.Null(UiLook.Read(Encoding.UTF8.GetBytes(Old),"Assets/古い.cgeuitheme",static _=>null,Problems));
        var Problem=Assert.Single(Problems.Items);
        Assert.Equal((UiProblemKind.WrongSchema,"Assets/古い.cgeuitheme",3),(Problem.Kind,Problem.Location.FilePath,Problem.Location.Line));
        Explains(Problem.Message+Problem.Fix);
        Assert.True(File.Exists(Path.Combine(Repository,Guide)));
        {
            //土台が前の形式の時は、それを指した行に出す
            var Based=new UiProblems();
            UiLook.Read("""{"schema":"cge-ui-theme/2","base":"Assets/古い.cgeuitheme","rules":{}}"""u8.ToArray(),"Assets/新しい.cgeuitheme",static _=>Encoding.UTF8.GetBytes(Old),Based);
            var Inner=Assert.Single(Based.Items);
            Assert.Equal(("Assets/新しい.cgeuitheme",1),(Inner.Location.FilePath,Inner.Location.Line));
            Explains(Inner.Message+Inner.Fix);
        }
        {
            //ほかの書き間違いは、今までどおりの文にする
            var Other=new UiProblems();
            UiLook.Read("""{"schema":"cge-ui-theme/9"}"""u8.ToArray(),"Assets/別.cgeuitheme",static _=>null,Other);
            Assert.DoesNotContain("前の形式",Assert.Single(Other.Items).Message);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 画面に当てていなくてもコマンドとビルドが止まる(){
        var Folder=Directory.CreateTempSubdirectory("cge-ui-old-");
        try{
            var Place=Path.Combine(Folder.FullName,"古い.cgeuitheme");
            File.WriteAllText(Place,Old);
            var Output=new StringWriter();
            Assert.Equal(1,UiCommand.Run(["check",Place],Output,TextWriter.Null));
            var Found=Assert.Single(JsonNode.Parse(Output.ToString())!["problems"]!.AsArray())!;
            Assert.Equal(("Error",3),((string)Found["severity"]!,(int)Found["line"]!));
            Explains((string)Found["message"]!+(string)Found["fix"]!);
            var List=Path.Combine(Folder.FullName,"一覧.txt");
            var Stamp=Path.Combine(Folder.FullName,"印");
            File.WriteAllText(List,"Assets/古い.cgeuitheme|"+Place);
            Output=new();
            Assert.Equal(1,UiCommand.Run(["build",List,Stamp],Output,TextWriter.Null));
            Assert.False(File.Exists(Stamp));
            var Line=Assert.Single(Output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries));
            Assert.StartsWith(Place+"(3,",Line);
            Assert.Contains(": error CGEUI001: ",Line);
            Explains(Line);
        }finally{
            Folder.Delete(true);
        }
    }

    [GeneratedRegex(@"\b(UiKit|UiListItem|UiPanel|UiElement|UiElementState|UiTree|UiFlow|UiTheme|TextReveal)\b")]
    private static partial Regex OldNames();
    /// <summary>生成した物と、ほかの作業場所。</summary>
    private static readonly string[]Skipped=["bin","obj",".git",".artifacts",".scratch",".claude","node_modules","publish",".cge"];
    private static IEnumerable<string>FilesIn(string Folder){
        foreach(var File in Directory.EnumerateFiles(Folder)){ yield return File; }
        foreach(var Inner in Directory.EnumerateDirectories(Folder)){
            if(Skipped.Contains(Path.GetFileName(Inner))){ continue; }
            foreach(var File in FilesIn(Inner)){ yield return File; }
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 前の部品と形式を使うコードと素材が残っていない(){
        //前の形式を断る所と、その試験だけに名前を残す。Studio の UiPanel は色の名前なので見ない
        string[]MayName=["src/Engine/Core/Ui/UiLook.cs","tests/画面UIのテスト/UiOldFormatSpec.cs","tests/ECSのテスト/UiScreenRevealSpec.cs","tests/EngineProbe/UiMigrateProbe.cs","tests/画面UIのテスト/見本/Assets/UI/間違い/古い形式.cgeuitheme"];
        string[]Folders=["src","tools","plugins","Authoring","build","tests","Games/灯守の旅","Games/機能別サンプル"];
        var Read=0;
        var Left=new List<string>();
        foreach(var Folder in Folders.Select(static Name=>Path.Combine(Repository,Name)).Where(Directory.Exists)){
            foreach(var Full in FilesIn(Folder)){
                if(Path.GetExtension(Full) is not (".cs" or ".json" or ".cgeui" or ".cgeuitheme" or ".projitems" or ".csproj" or ".props" or ".targets" or ".py")){ continue; }
                var Name=Path.GetRelativePath(Repository,Full).Replace('\\','/');
                if(MayName.Contains(Name)){ continue; }
                Read++;
                var Text=File.ReadAllText(Full);
                foreach(Match Item in OldNames().Matches(Text)){ Left.Add($"{Name}: {Item.Value}"); }
                if(Text.Contains("cge-ui-theme/1",StringComparison.Ordinal)){ Left.Add($"{Name}: cge-ui-theme/1"); }
            }
        }
        Assert.True(Read>1000,$"{Read} 個しか読んでいない");
        Assert.True(Left.Count==0,string.Join("\n",Left.Distinct()));
    }
}
