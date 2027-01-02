using System.Diagnostics;
namespace AIGameEngine.Tests;
/// <summary>build/ の焼き込みの工程。道具や指定が変わったら必ずやり直すかを、偽の道具で調べる。</summary>
public sealed class BakeToolTargetSpec:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-bake-tool-").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);
    private string Write(string Name,string Text){
        var Place=Path.Combine(this.Folder,Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Place)!);
        File.WriteAllText(Place,Text);
        return Place;
    }
    private static string Engine(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new FileNotFoundException("AIGameEngine.slnx が見つからない。");
    }
    private void Build(string Project,string Target){
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=this.Folder,RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true};
        foreach(var Argument in new[]{"msbuild",Project,"-nologo","-nodeReuse:false","-t:"+Target}){Info.ArgumentList.Add(Argument);}
        using var Running=Process.Start(Info)!;
        var Output=Running.StandardOutput.ReadToEnd();
        Running.WaitForExit();
        Assert.True(Running.ExitCode==0,Output);
    }
    private int Lines(string Name){
        var Place=Path.Combine(this.Folder,Name);
        if(!File.Exists(Place)){return 0;}
        return File.ReadAllLines(Place).Length;
    }
    /// <summary>次の変更が、前に作った物より必ず新しい時刻になるようにする。</summary>
    private static void Renew(string Place)=>File.SetLastWriteTimeUtc(Place,DateTime.UtcNow.AddSeconds(5));

    /// <summary>道具があるかどうかだけで決めると、エンジンを直しても古い道具で焼き続ける。</summary>
    [Fact,Trait("Category","Integration")]
    public void 道具があっても毎回組み立てを確かめる(){
        var Tool=this.Write("tool/Cge.dll","");
        var ToolProject=this.Write("tool.proj","""
            <Project>
              <Target Name="Restore">
                <MakeDir Directories="$(MSBuildProjectDirectory)\obj" />
                <WriteLinesToFile File="$(MSBuildProjectDirectory)\obj\project.assets.json" Lines="{}" Overwrite="true" />
                <WriteLinesToFile File="$(MSBuildProjectDirectory)\restored.txt" Lines="restored" />
              </Target>
              <Target Name="Build"><WriteLinesToFile File="$(MSBuildProjectDirectory)\built.txt" Lines="$(Configuration)" /></Target>
            </Project>
            """);
        var Project=this.Write("game.proj",$"""
            <Project>
              <PropertyGroup><CgeEngineMode>Source</CgeEngineMode><Configuration>Release</Configuration><CgeToolProject>{ToolProject}</CgeToolProject><CgeToolDll>{Tool}</CgeToolDll></PropertyGroup>
              <Import Project="{Engine()}\build\AIGameEngine.CgeTool.targets" />
            </Project>
            """);
        this.Build(Project,"_CgeEnsureCgeTool");
        this.Build(Project,"_CgeEnsureCgeTool");
        Assert.Equal(["Release","Release"],File.ReadAllLines(Path.Combine(this.Folder,"built.txt")));
        //依存の復元は長くかかるので、依存を決めるファイルが変わったときだけ
        Assert.Equal(1,this.Lines("restored.txt"));
        Renew(ToolProject);
        this.Build(Project,"_CgeEnsureCgeTool");
        Assert.Equal(2,this.Lines("restored.txt"));
    }

    [Theory,Trait("Category","Integration"),InlineData("道具"),InlineData("取り込むファイル"),InlineData("シェーダー")]
    public void 標準のシェーダーは元が変われば翻訳し直す(string Changed){
        var Code=this.Write("tool/Engine.dll","");
        this.Write("tool/CodeAnalysis.dll","");
        var (Shader,Include)=(this.Write("Shaders/計算.hlsl",""),this.Write("Shaders/Common/共通.hlsli",""));
        this.Write("fake.cmd","@echo %* >> \"%~dp0log.txt\"\r\n@type nul > %4\r\n");
        var Project=this.Write("game.proj",$"""
            <Project>
              <PropertyGroup>
                <CgeEngineMode>Package</CgeEngineMode><Configuration>Debug</Configuration><IntermediateOutputPath>obj\</IntermediateOutputPath>
                <CgeToolDll>{this.Write("tool/Cge.dll","")}</CgeToolDll><CgeShaderToolCommand>call "{this.Folder}\fake.cmd"</CgeShaderToolCommand>
              </PropertyGroup>
              <ItemGroup><CgeComputeShader Include="{Shader}" /><CgeShaderInclude Include="{Include}" /></ItemGroup>
              <Import Project="{Engine()}\build\AIGameEngine.CgeTool.targets" />
              <Import Project="{Engine()}\build\AIGameEngine.ShaderGraph.targets" />
            </Project>
            """);
        this.Build(Project,"CompileCgeComputeShaders");
        this.Build(Project,"CompileCgeComputeShaders");
        Assert.Equal(1,this.Lines("log.txt"));
        var Place=Changed switch{"道具"=>Code,"取り込むファイル"=>Include,_=>Shader};
        Renew(Place);
        this.Build(Project,"CompileCgeComputeShaders");
        Assert.Equal(2,this.Lines("log.txt"));
    }

    [Theory,Trait("Category","Integration"),InlineData("道具"),InlineData("指定")]
    public void 地形は元が変われば作り直す(string Changed){
        var Code=this.Write("tool/Engine.dll","");
        this.Write("tool/CodeAnalysis.dll","");
        this.Write("地形.raw","");
        this.Write("fake.cmd","@echo %* >> \"%~dp0log.txt\"\r\n@type nul > %4\r\n");
        var Tool=this.Write("tool/Cge.dll","");
        string Write(string Scale)=>this.Write("game.proj",$"""
            <Project>
              <PropertyGroup>
                <CgeGameProject>true</CgeGameProject><CgeEngineMode>Package</CgeEngineMode><Configuration>Debug</Configuration>
                <CgeToolDll>{Tool}</CgeToolDll><CgeToolCommand>call "{this.Folder}\fake.cmd"</CgeToolCommand>
              </PropertyGroup>
              <ItemGroup><CgeTileSource Include="地形.raw" Name="ground" Scale="{Scale}" /></ItemGroup>
              <Import Project="{Engine()}\build\AIGameEngine.CgeTool.targets" />
              <Import Project="{Engine()}\build\AIGameEngine.TileContent.targets" />
            </Project>
            """);
        var Project=Write("0.5");
        this.Build(Project,"CgeCompileTiles");
        this.Build(Project,"CgeCompileTiles");
        Assert.Equal(1,this.Lines("log.txt"));
        if(Changed=="道具"){
            Renew(Code);
        }else{
            _=Write("0.25");
        }
        this.Build(Project,"CgeCompileTiles");
        Assert.Equal(2,this.Lines("log.txt"));
    }

    /// <summary>Studio は、シーンだけが変わると、ビルドが書き残した命令で焼き直す。ビルドの命令と違うと、焼き直しだけが失敗する。</summary>
    [Theory,Trait("Category","Integration"),InlineData("Navigation","AIGameEngine.Navigation.NavMeshBounds"),InlineData("Destruction","AIGameEngine.Destruction.Destructible")]
    public void Studioの焼き直しはビルドと同じ命令を使う(string Plugin,string Part){
        this.Write("tool/Engine.dll","");
        this.Write("tool/CodeAnalysis.dll","");
        var Tool=this.Write("tool/Cge.dll","");
        this.Write("Scenes/Main.json",$$"""{"type":"{{Part}}"}""");
        this.Write("fake.cmd","@echo %* >> \"%~dp0log.txt\"\r\n");
        var Project=this.Write("game.proj",$"""
            <Project>
              <PropertyGroup>
                <CgeEngineMode>Package</CgeEngineMode><Configuration>Debug</Configuration><IntermediateOutputPath>obj\Debug\</IntermediateOutputPath><CgeModelCookDirectory>models</CgeModelCookDirectory>
                <CgeToolDll>{Tool}</CgeToolDll><Cge{Plugin}CookCommand>call "{this.Folder}\fake.cmd" --cook</Cge{Plugin}CookCommand>
              </PropertyGroup>
              <Import Project="{Engine()}\build\AIGameEngine.CgeTool.targets" />
              <Import Project="{Engine()}\plugins\{Plugin}\{Plugin}.plugin.items" />
              <Target Name="CgePrepareModels" />
            </Project>
            """);
        this.Build(Project,$"_CgeRun{Plugin}Cook");
        var Made=Path.Combine(this.Folder,"obj","Debug","cge-"+Plugin.ToLowerInvariant());
        var Again=AIGameEngine.Authoring.BakeCommand.Read(this.Folder,Path.Combine(this.Folder,"bin","Debug"),"CgeCook"+Plugin);
        Assert.NotNull(Again);
        var Arguments=Again.Arguments("@"+Made+".scenes.txt");
        Assert.Equal(Tool,Arguments[0]);
        Assert.Equal(string.Join(' ',Arguments[1..]),File.ReadAllText(Path.Combine(this.Folder,"log.txt")).Replace("\"","",StringComparison.Ordinal).Trim());
    }
}
