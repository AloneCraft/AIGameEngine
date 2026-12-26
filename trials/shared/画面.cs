using System.Diagnostics;
namespace 灯守の旅.採点;
/// <summary>採点から見える、ゲームとリポジトリの場所。</summary>
internal static class 場所の案内{
    internal static readonly string ゲーム=探す("灯守の旅.csproj");
    internal static readonly string ルート=探す("AIGameEngine.slnx");
    private static string 探す(string 印){
        var 場所=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(場所.FullName,印))){場所=場所.Parent!;}
        return 場所.FullName;
    }
}
public class 画面{
    /// <summary>規則を使う画面の側も、コンパイルできる。どの OS でも作れるブラウザー版で確かめる。</summary>
    [Fact]public async Task コンパイルできる(){
        var 起動=new ProcessStartInfo("dotnet"){WorkingDirectory=場所の案内.ゲーム,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var 引数 in new[]{"build","灯守の旅.csproj","--nologo","-v","q","-p:Platform=Browser","-nodeReuse:false"}){起動.ArgumentList.Add(引数);}
        using var 動かす=Process.Start(起動)!;
        var 誤り=動かす.StandardError.ReadToEndAsync();
        var 出力=await 動かす.StandardOutput.ReadToEndAsync();
        await 動かす.WaitForExitAsync();
        Assert.True(動かす.ExitCode==0,string.Join('\n',(出力+await 誤り).Split('\n').Where(行=>行.Contains("error")).Distinct().Take(5)));
    }
}
