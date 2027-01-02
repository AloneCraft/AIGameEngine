using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace AIGameEngine.Tests;
/// <summary>文書のリンク、プロジェクトの参照、機能票が指すファイルが、リポジトリの中にあるかを調べる。ファイルを動かしたときの直し忘れを見つける。</summary>
public sealed partial class RepositoryReferencesSpec{
    [Fact,Trait("Category","Unit")]public void DocumentLinks(){
        {
            //書き方ごとに、リンク先を取り出す
            Assert.Equal(["文書/隣.md","絵 1.png","文書/上","文書/空白 あり.md"],ReadLinks("文書/a.md","[a](隣.md#節) ![絵](<../絵 1.png>) [上](../文書/上) [空白](空白%20あり.md \"題\")"));
        }
        {
            //外のページ、同じ文書の節、コードの中は調べない
            Assert.Empty(ReadLinks("a.md","[外](https://example.com/a) [節](#節) `[a](b.md)`\n```\n[a](b.md)\n```\n"));
        }
        {
            //リポジトリの文書に、切れたリンクがない
            var Broken=Files.Where(static File=>File.EndsWith(".md",StringComparison.Ordinal)).SelectMany(static File=>Missing(File,ReadLinks(File,Read(File))));
            Assert.True(!Broken.Any(),string.Join("\n",Broken));
        }
    }

    [Fact,Trait("Category","Unit")]public void ProjectReferences(){
        {
            //プロジェクトの参照とソリューションの登録を取り出す。プロパティを使う参照は、ビルドのときにしか決まらないので調べない
            Assert.Equal(["src/A/A.csproj","src/B/B.csproj","src/C/C.csproj"],ReadReferences("src/X/X.csproj","""
                <ProjectReference Include="..\A\A.csproj;../B/B.csproj" /><ProjectReference Include="$(Root)D.csproj" /><Project Path="../C/C.csproj" />
                """));
        }
        {
            //リポジトリのプロジェクトに、ないプロジェクトへの参照がない
            string[]Kinds=[".csproj",".slnx",".props",".targets",".proj"];
            var Broken=Files.Where(File=>Kinds.Contains(Path.GetExtension(File))).SelectMany(static File=>Missing(File,ReadReferences(File,Read(File))));
            Assert.True(!Broken.Any(),string.Join("\n",Broken));
        }
    }

    [Fact,Trait("Category","Unit")]public void FeatureFiles(){
        {
            //文書、実装、固定する検査、起動するプロジェクト、壊し方の対象を取り出す
            Assert.Equal(["a.md","b.cs","c.cs","d.csproj"],ReadFeature("""{"documents":["a.md"],"sources":["b.cs"],"frozen":["c.cs"],"checks":[{"run":["dotnet","test","d.csproj","{trx}","--filter","X"]}]}"""));
            Assert.Equal(["e.cs"],ReadFeature("""[{"file":"e.cs","find":"x"}]"""));
        }
        {
            //リポジトリの機能票に、ないファイルを指す物がない
            var Broken=Files.Where(static File=>File.StartsWith("features/",StringComparison.Ordinal)&&Path.GetFileName(File) is "feature.json" or "mutants.json")
                .SelectMany(static File=>Missing(File,ReadFeature(Read(File))));
            Assert.True(!Broken.Any(),string.Join("\n",Broken));
        }
    }

    private static readonly string Root=FindRoot();
    /// <summary>git が管理するファイル。作業中の一時ファイルや、作者の手元だけにあるファイルは調べない。</summary>
    private static readonly string[]Files=ListFiles();
    private static readonly HashSet<string>Places=[..Files,..Files.SelectMany(Folders)];

    private static List<string>ReadLinks(string Document,string Text){
        List<string>Result=[];
        foreach(Match Link in LinkPattern().Matches(CodePattern().Replace(Text,""))){
            var Target=Link.Groups[1].Value+Link.Groups[2].Value;
            if(!OutsidePattern().IsMatch(Target)){Result.Add(Combine(Document,Uri.UnescapeDataString(Target.Split('#')[0])));}
        }
        return Result;
    }

    private static List<string>ReadReferences(string Project,string Text)=>[..ReferencePattern().Matches(Text)
        .SelectMany(static Reference=>Reference.Groups[1].Value.Split(';'))
        .Where(static Target=>!Target.Contains("$(",StringComparison.Ordinal))
        .Select(Target=>Combine(Project,Target))];

    private static List<string>ReadFeature(string Text){
        using var Document=JsonDocument.Parse(Text);
        //壊し方の一覧（mutants.json）は、配列だけのファイル
        if(Document.RootElement.ValueKind==JsonValueKind.Array){return [..Document.RootElement.EnumerateArray().Select(static Item=>Item.GetProperty("file").GetString()!)];}
        List<string>Result=[];
        foreach(var Name in new[]{"documents","sources","frozen"}){
            if(Document.RootElement.TryGetProperty(Name,out var List)){Result.AddRange(List.EnumerateArray().Select(static Item=>Item.GetString()!));}
        }
        if(Document.RootElement.TryGetProperty("checks",out var Checks)){
            foreach(var Check in Checks.EnumerateArray()){
                Result.AddRange(Check.GetProperty("run").EnumerateArray().Select(static Item=>Item.GetString()!).Where(static Item=>Path.GetExtension(Item) is ".csproj" or ".py" or ".cs"));
            }
        }
        return Result;
    }

    private static IEnumerable<string>Missing(string From,IEnumerable<string>Targets)=>
        Targets.Where(static Target=>Target.Length>0&&!Places.Contains(Target.TrimEnd('/'))).Select(Target=>From+" -> "+Target);

    private static string Combine(string From,string Target){
        List<string>Parts=[..From.Split('/')[..^1]];
        foreach(var Part in Target.Replace('\\','/').Split('/')){
            if(Part==".."&&Parts.Count>0&&Parts[^1]!=".."){
                Parts.RemoveAt(Parts.Count-1);
            }else if(Part is not ("."or"")){
                Parts.Add(Part);
            }
        }
        return string.Join('/',Parts);
    }

    private static IEnumerable<string>Folders(string File){
        for(var End=File.LastIndexOf('/');End>0;End=File.LastIndexOf('/',End-1)){yield return File[..End];}
    }

    private static string Read(string File)=>System.IO.File.ReadAllText(Path.Combine(Root,File));

    private static string FindRoot(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new FileNotFoundException("AIGameEngine.slnx が見つからない。");
    }

    private static string[]ListFiles(){
        var Info=new ProcessStartInfo("git"){WorkingDirectory=Root,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,UseShellExecute=false,CreateNoWindow=true};
        foreach(var Argument in new[]{"ls-files","-z"}){Info.ArgumentList.Add(Argument);}
        using var Running=Process.Start(Info)!;
        var Output=Running.StandardOutput.ReadToEnd();
        Running.WaitForExit();
        Assert.Equal(0,Running.ExitCode);
        string[]Listed=[..Output.Split('\0',StringSplitOptions.RemoveEmptyEntries).Where(static File=>System.IO.File.Exists(Path.Combine(Root,File)))];
        Assert.NotEmpty(Listed);
        return Listed;
    }

    [GeneratedRegex(@"```.*?```|`[^`\n]*`",RegexOptions.Singleline)]private static partial Regex CodePattern();
    [GeneratedRegex("""\]\((?:<([^>]+)>|([^)\s]+))(?: "[^"]*")?\)""")]private static partial Regex LinkPattern();
    [GeneratedRegex("^([a-z]+:|#)")]private static partial Regex OutsidePattern();
    [GeneratedRegex("""<(?:ProjectReference Include|Project Path)="([^"]+)"[^>]*>""")]private static partial Regex ReferencePattern();
}
