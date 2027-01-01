using System.Diagnostics;
namespace AIGameEngine.Tests;
/// <summary>build/AIGameEngine.ModelContent.targets。モデルを変換し直すかどうかの判断を、変換そのものは動かさずに調べる。</summary>
public sealed class ModelBuildTargetSpec:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-model-build-").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);
    private string Write(string Name,string Text){
        var Place=Path.Combine(this.Folder,Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Place)!);
        File.WriteAllText(Place,Text);
        return Place;
    }
    private static string Targets(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            var Place=Path.Combine(Folder.FullName,"build","AIGameEngine.ModelContent.targets");
            if(File.Exists(Place)){return Place;}
        }
        throw new FileNotFoundException("AIGameEngine.ModelContent.targets が見つからない。");
    }
    private void Check(string Project){
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=this.Folder,RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true};
        foreach(var Argument in new[]{"msbuild",Project,"-nologo","-nodeReuse:false","-t:_CgeWriteModelInputList"}){Info.ArgumentList.Add(Argument);}
        using var Running=Process.Start(Info)!;
        var Output=Running.StandardOutput.ReadToEnd();
        Running.WaitForExit();
        Assert.True(Running.ExitCode==0,Output);
    }

    /// <summary>作り直しの前の掃除は、出力先のファイルだけを消し、フォルダーと変換済みの印を残す。</summary>
    [Fact,Trait("Category","Integration")]
    public void 書き出したモデルが1つでも無ければ変換し直す(){
        var Tool=this.Write("tool.dll","");
        var Project=this.Write("game.proj",$"""
            <Project>
              <PropertyGroup>
                <CgeGameProject>true</CgeGameProject><CgeToolDll>{Tool}</CgeToolDll><CgeModelCookCli>{Tool}</CgeModelCookCli><CgeModelImportModule>{Tool}</CgeModelImportModule>
                <TargetDir>$(MSBuildProjectDirectory)\bin\</TargetDir><IntermediateOutputPath>obj\</IntermediateOutputPath>
              </PropertyGroup>
              <Import Project="{Targets()}" />
            </Project>
            """);
        this.Write("obj/cge-content/models/content-index.json","{}");
        var Index=this.Write("bin/Content/Models/content-index.json","{}");
        var Model=this.Write("bin/Content/Models/objects/01/01.cgea","");
        this.Write("obj/cge-models/files.txt",Model+Environment.NewLine+Index);
        var Stamp=this.Write("obj/cge-models/prepare.stamp","");
        this.Check(Project);
        Assert.True(File.Exists(Stamp),"そろっているのに、変換し直そうとした。");
        File.Delete(Model);
        this.Check(Project);
        Assert.False(File.Exists(Stamp),"モデルが無いのに、変換済みとみなした。");
    }
}
