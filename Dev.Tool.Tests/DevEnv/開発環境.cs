using System.Diagnostics;
using 対象=Dev.Tool.DevEnv.開発環境;
namespace Dev.Tool.Tests;
using Dev.Tool.DevEnv;
public sealed class 開発環境{
    [Fact,Trait("Category","Integration")]public void 検査(){
        {
            //規則どおりの構成は違反なし
            var リポジトリ=開発環境.準備("valid");
            Assert.Empty(リポジトリ.規則ID一覧());
        }
        {
            //登録されていないプロジェクトがあると、台帳が合わない（DEV001）。同期すると直る
            var リポジトリ=開発環境.準備("unregistered");
            リポジトリ.書き込む("AIGameEngine.Extra/AIGameEngine.Extra.csproj","<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            Assert.Equal(new[]{"DEV001"},リポジトリ.規則ID一覧());
            対象.同期(リポジトリ.ルート);
            Assert.Empty(リポジトリ.規則ID一覧());
        }
        {
            //置き場所が <名前>/<名前>.csproj でない（役割のフォルダーの中、フォルダー名とプロジェクト名が違う）、または入れ子（DEV002・DEV003）
            var リポジトリ=開発環境.準備("layout");
            リポジトリ.書き込む("Wrong/Other.csproj","<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            リポジトリ.書き込む("AIGameEngine/AIGameEngine.Role/AIGameEngine.Role.csproj","<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            リポジトリ.書き込む("AIGameEngine.Core/Inner/Inner.csproj","<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            対象.同期(リポジトリ.ルート);
            Assert.Equal(new[]{"DEV002","DEV003"},リポジトリ.規則ID一覧());
        }
        {
            //csproj に書いてはいけないもの（DEV004）
            var リポジトリ=開発環境.準備("csproj");
            リポジトリ.書き込む("AIGameEngine.Core/AIGameEngine.Core.csproj",試験文字列.行("<Project Sdk=\"Microsoft.NET.Sdk\">","  <PropertyGroup>","    <AssemblyName>Other</AssemblyName>","    <TargetFramework>net10.0</TargetFramework>","  </PropertyGroup>","  <ItemGroup>","    <PackageReference Include=\"xunit\" Version=\"2.9.3\" />","    <Compile Include=\"sub\\file.cs\" />","  </ItemGroup>","</Project>"));
            Assert.Equal(new[]{"DEV004"},リポジトリ.規則ID一覧());
            Assert.Equal(4,対象.検査(リポジトリ.ルート).Count);
        }
        {
            //devenv.json で名指しした組の VersionOverride だけを許す。別のパッケージと Version 属性は違反のまま（DEV004）
            var リポジトリ=開発環境.準備("version-override");
            リポジトリ.書き込む("Dev.Tool/devenv.json","{\"ルート直下の許可名\":[\"AIGameEngine.slnx\",\"AIGameEngine.slnLaunch\",\"Directory.Build.props\",\"Directory.Packages.props\",\".vscode\",\"Dev.Tool\"],\"起動引数\":{\"AIGameEngine.App\":[\"add\",\"1\",\"2\"]},\"版の上書きの例外\":[{\"プロジェクト\":\"AIGameEngine.Core\",\"パッケージ\":\"Roslyn\",\"理由\":\"コンパイラーより新しくできない\"}]}\n");
            リポジトリ.書き込む("AIGameEngine.Core/AIGameEngine.Core.csproj",試験文字列.行("<Project Sdk=\"Microsoft.NET.Sdk\">","  <ItemGroup>","    <PackageReference Include=\"Roslyn\" VersionOverride=\"4.14.0\" />","  </ItemGroup>","</Project>"));
            Assert.Empty(対象.検査(リポジトリ.ルート));
            リポジトリ.書き込む("AIGameEngine.Core/AIGameEngine.Core.csproj",試験文字列.行("<Project Sdk=\"Microsoft.NET.Sdk\">","  <ItemGroup>","    <PackageReference Include=\"Roslyn\" VersionOverride=\"4.14.0\" />","    <PackageReference Include=\"Other\" VersionOverride=\"1.0.0\" />","    <PackageReference Include=\"Roslyn\" Version=\"4.14.0\" />","  </ItemGroup>","</Project>"));
            Assert.Equal(2,対象.検査(リポジトリ.ルート).Count(違反値=>違反値.規則=="DEV004"));
        }
        {
            //共有プロジェクトは、projitems が対で、GUID が一致し、ファイルを1つずつ載せる（DEV005）
            var リポジトリ=開発環境.準備("shared");
            リポジトリ.書き込む("Common.Shared/Common.Shared.shproj",開発環境.共有プロジェクト定義("{11111111-1111-1111-1111-111111111111}"));
            リポジトリ.書き込む("Common.Shared/Common.Shared.projitems",開発環境.共有項目("{22222222-2222-2222-2222-222222222222}","Listed.cs"));
            リポジトリ.書き込む("Common.Shared/Listed.cs","namespace Common.Shared;\n");
            リポジトリ.書き込む("Common.Shared/Unlisted.cs","namespace Common.Shared;\n");
            対象.同期(リポジトリ.ルート);
            Assert.Equal(new[]{"DEV005"},リポジトリ.規則ID一覧());
            Assert.Equal(2,対象.検査(リポジトリ.ルート).Count);
        }
        {
            //共有プロジェクトが規則どおりなら違反なし
            var リポジトリ=開発環境.準備("sharedValid");
            リポジトリ.書き込む("Common.Shared/Common.Shared.shproj",開発環境.共有プロジェクト定義("{11111111-1111-1111-1111-111111111111}"));
            リポジトリ.書き込む("Common.Shared/Common.Shared.projitems",開発環境.共有項目("{11111111-1111-1111-1111-111111111111}","Listed.cs"));
            リポジトリ.書き込む("Common.Shared/Listed.cs","namespace Common.Shared;\n");
            対象.同期(リポジトリ.ルート);
            Assert.Empty(リポジトリ.規則ID一覧());
        }
        {
            //浮動版のパッケージ（DEV006）
            var リポジトリ=開発環境.準備("packages");
            リポジトリ.書き込む("Directory.Packages.props",試験文字列.行("<Project>","  <ItemGroup>","    <PackageVersion Include=\"xunit\" Version=\"2.*\" />","  </ItemGroup>","</Project>"));
            Assert.Equal(new[]{"DEV006"},リポジトリ.規則ID一覧());
        }
        {
            //ルート直下に置いてよい名前以外（DEV007）
            var リポジトリ=開発環境.準備("root");
            リポジトリ.書き込む("memo.txt","メモ\n");
            Assert.Equal(new[]{"DEV007"},リポジトリ.規則ID一覧());
        }
        {
            //文書の付録は、実ファイルの中身をそのまま載せる（DEV009）。同期すると書き直される
            var リポジトリ=開発環境.準備("templates");
            リポジトリ.書き込む("Dev.Tool/devenv.json","{\"ルート直下の許可名\":[\"AIGameEngine.slnx\",\"AIGameEngine.slnLaunch\",\"Directory.Build.props\",\"Directory.Packages.props\",\".vscode\",\"Dev.Tool\",\"DOC.md\"],\"ひな形文書\":\"DOC.md\",\"ひな形ファイル\":[\"Directory.Packages.props\"],\"起動引数\":{\"AIGameEngine.App\":[\"add\",\"1\",\"2\"]}}\n");
            リポジトリ.書き込む("DOC.md","本文\n\n"+開発環境.開始印+"\n\n"+開発環境.終了印+"\n");
            Assert.Equal(new[]{"DEV009"},リポジトリ.規則ID一覧());
            Assert.Contains("DOC.md",対象.同期(リポジトリ.ルート));
            Assert.Empty(リポジトリ.規則ID一覧());
            var 文書=File.ReadAllText(Path.Combine(リポジトリ.ルート,"DOC.md"));
            Assert.Contains("#### `Directory.Packages.props`",文書);
            Assert.Contains("<PackageVersion Include=\"xunit\" Version=\"2.9.3\" />",文書);
            Assert.StartsWith("本文\n",文書);
            リポジトリ.書き込む("DOC.md","マーカーの無い文書\n");
            Assert.Equal(new[]{"DEV009"},リポジトリ.規則ID一覧());
            File.Delete(Path.Combine(リポジトリ.ルート,"DOC.md"));
            Assert.Empty(リポジトリ.規則ID一覧());
        }
        {
            //ドライブ文字付きのパス（DEV008）。.md の文書は対象外
            var リポジトリ=開発環境.準備("machine");
            リポジトリ.書き込む("AIGameEngine.Core/data.json","{\"path\":\""+"G"+":\\\\data\"}\n");
            Assert.Equal(new[]{"DEV008"},リポジトリ.規則ID一覧());
            リポジトリ.書き込む("AIGameEngine.Core/data.json","{}\n");
            リポジトリ.書き込む("AIGameEngine.Core/notes.md","G"+":\\ は文書にだけ書いてよい\n");
            Assert.Empty(リポジトリ.規則ID一覧());
        }
    }
    [Fact,Trait("Category","Integration")]public void 同期(){
        var リポジトリ=開発環境.準備("sync");
        {
            //起動できるプロジェクトごとに、起動メニューと launchSettings を作る
            var 起動設定=File.ReadAllText(Path.Combine(リポジトリ.ルート,".vscode","launch.json"));
            Assert.Contains("\"name\": \"AIGameEngine.App\"",起動設定);
            Assert.Contains("${workspaceFolder}/AIGameEngine.App/bin/Debug/net10.0/AIGameEngine.App.dll",起動設定);
            Assert.DoesNotContain("AIGameEngine.Core",起動設定);
            var 設定値=File.ReadAllText(Path.Combine(リポジトリ.ルート,"AIGameEngine.App","Properties","launchSettings.json"));
            Assert.Contains("\"commandLineArgs\": \"add 1 2\"",設定値);
            var ソリューション起動設定=File.ReadAllText(Path.Combine(リポジトリ.ルート,"AIGameEngine.slnLaunch"));
            Assert.Contains("AIGameEngine.App\\\\AIGameEngine.App.csproj",ソリューション起動設定);
        }
        {
            //台帳にフォルダーを作らず、プロジェクトだけをプロジェクト名の順に並べる。役割は、起動メニューを作るかどうかにだけ効く
            foreach(var 名前 in new[]{"Tests.Kit","DevEnv.Tool","AIGameEngine.Core.Sample"}){
                リポジトリ.書き込む(名前+"/"+名前+".csproj","<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
            }
            var 実行できる=試験文字列.行("<Project Sdk=\"Microsoft.NET.Sdk\">","  <PropertyGroup>","    <OutputType>Exe</OutputType>","  </PropertyGroup>","</Project>");
            リポジトリ.書き込む("AIGameEngine.Core.Benchmark/AIGameEngine.Core.Benchmark.csproj",実行できる);
            リポジトリ.書き込む("AIGameEngine.Core.Tests/AIGameEngine.Core.Tests.csproj",実行できる);
            対象.同期(リポジトリ.ルート);
            var 台帳=System.Xml.Linq.XDocument.Load(Path.Combine(リポジトリ.ルート,"AIGameEngine.slnx"));
            Assert.Empty(台帳.Root!.Elements("Folder"));
            Assert.Equal(new[]{"AIGameEngine.App/AIGameEngine.App.csproj","AIGameEngine.Core/AIGameEngine.Core.csproj","AIGameEngine.Core.Benchmark/AIGameEngine.Core.Benchmark.csproj","AIGameEngine.Core.Sample/AIGameEngine.Core.Sample.csproj","AIGameEngine.Core.Tests/AIGameEngine.Core.Tests.csproj","DevEnv.Tool/DevEnv.Tool.csproj","Tests.Kit/Tests.Kit.csproj"},台帳.Root!.Elements("Project").Select(子=>(string)子.Attribute("Path")!).ToArray());
            var 起動設定=File.ReadAllText(Path.Combine(リポジトリ.ルート,".vscode","launch.json"));
            Assert.Contains("\"name\": \"AIGameEngine.Core.Benchmark\"",起動設定);
            Assert.DoesNotContain("AIGameEngine.Core.Tests",起動設定);
            Assert.Empty(リポジトリ.規則ID一覧());
        }
        {
            //台帳はフォルダーを作らない。対象ごとにまとまるよう、親の名前（AIGameEngine.Core）を子（AIGameEngine.Core.Tests）より先に並べる
            var ソリューション=File.ReadAllText(Path.Combine(リポジトリ.ルート,"AIGameEngine.slnx"));
            Assert.DoesNotContain("<Folder",ソリューション);
            Assert.True(ソリューション.IndexOf("AIGameEngine.Core.csproj",StringComparison.Ordinal)<ソリューション.IndexOf("AIGameEngine.Core.Benchmark.csproj",StringComparison.Ordinal));
        }
        {
            //もう一度同期しても何も書き換えない
            Assert.Empty(対象.同期(リポジトリ.ルート));
        }
        {
            //起動メニューが手で壊されたら、検査で見つかり、同期で直る
            File.WriteAllText(Path.Combine(リポジトリ.ルート,".vscode","launch.json"),"{}\n");
            Assert.Equal(new[]{"DEV001"},リポジトリ.規則ID一覧());
            Assert.Equal(new[]{".vscode/launch.json"},対象.同期(リポジトリ.ルート));
        }
        {
            //既定で表せない構成は devenv.json に書く（台帳のプラットフォーム、台帳にだけ載せるプロジェクト、起動ファイル、追加の起動構成・タスク・複数起動・起動プロファイル）
            var 追加リポジトリ=開発環境.準備("extra");
            追加リポジトリ.書き込む("Dev.Tool/devenv.json",試験文字列.行("{","\"ルート直下の許可名\":[\"AIGameEngine.slnx\",\"AIGameEngine.slnLaunch\",\"Directory.Build.props\",\"Directory.Packages.props\",\".vscode\",\"Dev.Tool\"],","\"プロジェクト別\":{\"AIGameEngine.App\":{\"台帳のプラットフォーム\":\"x64\",\"起動ファイル\":\"bin/x64/Debug/net10.0/AIGameEngine.App.dll\",\"追加の起動プロファイル\":{\"追加のプロファイル\":{\"commandName\":\"Project\"}}}},","\"台帳の追加\":[{\"パス\":\"Templates/Game/Game.csproj\",\"ビルドするか\":false}],","\"追加の起動構成\":[{\"name\":\"追加の構成\",\"type\":\"coreclr\"}],","\"追加のタスク\":[{\"label\":\"追加のタスク\"}],","\"追加の複数起動\":[{\"Name\":\"追加の複数起動\"}]","}"));
            対象.同期(追加リポジトリ.ルート);
            var 台帳=System.Xml.Linq.XDocument.Load(Path.Combine(追加リポジトリ.ルート,"AIGameEngine.slnx"));
            var アプリ=台帳.Root!.Elements("Project").Single(子=>(string?)子.Attribute("Path")=="AIGameEngine.App/AIGameEngine.App.csproj");
            Assert.Equal("x64",(string)アプリ.Element("Platform")!.Attribute("Project")!);
            var ひな形=台帳.Root!.Elements("Project").Last();
            Assert.Equal("Templates/Game/Game.csproj",(string)ひな形.Attribute("Path")!);
            Assert.Equal("false",(string)ひな形.Element("Build")!.Attribute("Project")!);
            var 起動設定=File.ReadAllText(Path.Combine(追加リポジトリ.ルート,".vscode","launch.json"));
            Assert.Contains("${workspaceFolder}/AIGameEngine.App/bin/x64/Debug/net10.0/AIGameEngine.App.dll",起動設定);
            Assert.Contains("\"name\": \"追加の構成\"",起動設定);
            Assert.Contains("\"label\": \"追加のタスク\"",File.ReadAllText(Path.Combine(追加リポジトリ.ルート,".vscode","tasks.json")));
            Assert.Contains("\"Name\": \"追加の複数起動\"",File.ReadAllText(Path.Combine(追加リポジトリ.ルート,"AIGameEngine.slnLaunch")));
            Assert.Contains("\"追加のプロファイル\"",File.ReadAllText(Path.Combine(追加リポジトリ.ルート,"AIGameEngine.App","Properties","launchSettings.json")));
            Assert.Empty(追加リポジトリ.規則ID一覧());
        }
    }
    [Fact,Trait("Category","External")]public void フックを有効にする(){
        var ルート=試験パス.空のフォルダーを作る(nameof(開発環境),nameof(フックを有効にする));
        Assert.Equal(0,開発環境.git実行(ルート,"init","-b","main").終了コード);
        var フック=Path.Combine(ルート,".githooks","commit-msg");
        Directory.CreateDirectory(Path.GetDirectoryName(フック)!);
        File.Copy(Path.Combine(試験パス.リポジトリのルート(),".githooks","commit-msg"),フック);
        if(!OperatingSystem.IsWindows()){
            File.SetUnixFileMode(フック,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        }
        {
            //フックを有効にする（core.hooksPath を .githooks にする）
            Assert.Equal(0,対象.フックを有効にする(ルート,new StringWriter()));
            Assert.Equal(".githooks",開発環境.git実行(ルート,"config","core.hooksPath").出力.Trim());
        }
        {
            //件名に日本語が無いコミットは止まる
            var 結果=開発環境.git実行(ルート,"-c","user.name=test","-c","user.email=test@example.com","commit","--allow-empty","-m","add a feature");
            Assert.NotEqual(0,結果.終了コード);
        }
        {
            //件名が日本語のコミットは通る。自動で作る Merge の件名も通る
            Assert.Equal(0,開発環境.git実行(ルート,"-c","user.name=test","-c","user.email=test@example.com","commit","--allow-empty","-m","機能を足した").終了コード);
            Assert.Equal(0,開発環境.git実行(ルート,"-c","user.name=test","-c","user.email=test@example.com","commit","--allow-empty","-m","Merge branch 'x'").終了コード);
        }
    }
    private const string 開始印="<!-- BEGIN"+" templates: Dev.Tool の env sync が実ファイルから書き直します。手で直さないでください。 -->";
    private const string 終了印="<!-- END"+" templates -->";
    /// <summary>規則どおりの小さなリポジトリを作り、同期まで済ませる。</summary>
    private static 仮リポジトリ 準備(string ケース名){
        var ルート=試験パス.空のフォルダーを作る(nameof(開発環境),"Prepare",ケース名);
        var リポジトリ=new 仮リポジトリ(ルート);
        リポジトリ.書き込む("AIGameEngine.slnx","<Solution />\n");
        リポジトリ.書き込む("Directory.Build.props",試験文字列.行("<Project>","  <PropertyGroup>","    <TargetFramework>net10.0</TargetFramework>","    <Nullable>enable</Nullable>","  </PropertyGroup>","</Project>"));
        リポジトリ.書き込む("Directory.Packages.props",試験文字列.行("<Project>","  <ItemGroup>","    <PackageVersion Include=\"xunit\" Version=\"2.9.3\" />","  </ItemGroup>","</Project>"));
        リポジトリ.書き込む("Dev.Tool/devenv.json","{\"ルート直下の許可名\":[\"AIGameEngine.slnx\",\"AIGameEngine.slnLaunch\",\"Directory.Build.props\",\"Directory.Packages.props\",\".vscode\",\"Dev.Tool\"],\"起動引数\":{\"AIGameEngine.App\":[\"add\",\"1\",\"2\"]}}\n");
        リポジトリ.書き込む("AIGameEngine.Core/AIGameEngine.Core.csproj","<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        リポジトリ.書き込む("AIGameEngine.App/AIGameEngine.App.csproj",試験文字列.行("<Project Sdk=\"Microsoft.NET.Sdk\">","  <PropertyGroup>","    <OutputType>Exe</OutputType>","  </PropertyGroup>","</Project>"));
        対象.同期(ルート);
        return リポジトリ;
    }
    private static string 共有プロジェクト定義(string GUID値){
        return 試験文字列.行("<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">","  <PropertyGroup Label=\"Globals\">","    <ProjectGuid>"+GUID値+"</ProjectGuid>","  </PropertyGroup>","  <Import Project=\"Common.Shared.projitems\" Label=\"Shared\" />","</Project>");
    }
    private static string 共有項目(string GUID値,string ファイル){
        return 試験文字列.行("<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">","  <PropertyGroup Label=\"Globals\">","    <SharedGUID>"+GUID値+"</SharedGUID>","  </PropertyGroup>","  <ItemGroup>","    <Compile Include=\"$(MSBuildThisFileDirectory)"+ファイル+"\" />","  </ItemGroup>","</Project>");
    }
    private static(int 終了コード,string 出力)git実行(string フォルダー,params string[]引数一覧){
        var 情報=new ProcessStartInfo("git"){WorkingDirectory=フォルダー,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var 引数値 in 引数一覧){
            情報.ArgumentList.Add(引数値);
        }
        using var プロセス=Process.Start(情報)!;
        var 出力=プロセス.StandardOutput.ReadToEnd()+プロセス.StandardError.ReadToEnd();
        プロセス.WaitForExit();
        return(プロセス.ExitCode,出力);
    }
    private sealed class 仮リポジトリ(string ルート){
        public string ルート{get;}=ルート;
        public void 書き込む(string 相対パス,string 内容){
            試験パス.書き込む(this.ルート,相対パス,内容);
        }
        /// <summary>検査で見つかった規則の ID（重複なし、並べ替え済み）。</summary>
        public IReadOnlyList<string>規則ID一覧(){
            return 対象.検査(this.ルート).Select(項目=>項目.規則).Distinct().OrderBy(項目=>項目,StringComparer.Ordinal).ToList();
        }
    }
}
