using System.Diagnostics;
using System.Text;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>焼き込みの道具が、元のコードより古いことを知らせるか。build/AIGameEngine.CgeTool.targets の写しを、小さな木の中で動かす。</summary>
public sealed class CgeToolTargetsSpec:IDisposable{
    private readonly string Root=Directory.CreateTempSubdirectory("cge-tool-targets-").FullName;
    public void Dispose()=>Directory.Delete(this.Root,true);
    private string Put(string Path_,string Text,DateTime Time){
        var File_=Path.Combine(this.Root,Path_);
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_,Text);
        File.SetLastWriteTimeUtc(File_,Time);
        return File_;
    }
    private (int Exit,string Output)Build(){
        var Info=new ProcessStartInfo("dotnet",["msbuild","Game.proj","-nologo","-t:_CgeEnsureCgeTool","-p:Configuration=Debug","-nodeReuse:false"]){WorkingDirectory=this.Root,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,CreateNoWindow=true};
        Info.Environment["DOTNET_CLI_UI_LANGUAGE"]="ja";
        using var Child=Process.Start(Info)!;
        var Output=Child.StandardOutput.ReadToEnd();
        Child.WaitForExit();
        return (Child.ExitCode,Output);
    }
    [Fact,Trait("Category","Unit")]public void TellStale(){
        var Built=new DateTime(2026,1,2,0,0,0,DateTimeKind.Utc);
        var Targets=EngineProbe.GameRun.Root()+"/build/AIGameEngine.CgeTool.targets";
        this.Put("build/AIGameEngine.CgeTool.targets",File.ReadAllText(Targets),Built);
        this.Put("Game.proj","<Project><Import Project=\"build/AIGameEngine.CgeTool.targets\" /></Project>",Built);
        //道具の入口は、エンジンの中だけが変わっても作り直されない。時刻が古くても、道具が古いとは言えない
        this.Put("Studio.Desktop/bin/Debug/Studio.Desktop.dll","",Built.AddDays(-9));
        this.Put("Studio.Desktop/bin/Debug/Engine.dll","",Built);
        var Source=this.Put("src/Engine/Tools/A.cs","",Built.AddDays(-1));
        this.Put("src/Engine/obj/Debug/Generated.cs","",Built.AddDays(1));
        {
            //道具の方が新しいときは、何も知らせない
            var (Exit,Output)=this.Build();
            Assert.Equal(0,Exit);
            Assert.DoesNotContain("道具が古い",Output,StringComparison.Ordinal);
        }
        {
            //コードの方が新しいときは、1 行だけ知らせ、組み立ては続ける
            File.SetLastWriteTimeUtc(Source,Built.AddDays(1));
            var (Exit,Output)=this.Build();
            Assert.Equal(0,Exit);
            Assert.Single(Output.Split('\n'),static Line=>Line.Contains("道具が古い",StringComparison.Ordinal));
        }
    }
}
