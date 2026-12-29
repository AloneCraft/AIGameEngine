using System.Reflection;
using System.Runtime.Loader;
using AIGameEngine.Authoring;
using Target=AIGameEngine.Authoring.LiveGame;

namespace AIGameEngine.Compiler.Tests;

/// <summary>小さなプロジェクトで、普通のビルドが要るときと要らないときを、本物のビルドで通す。</summary>
public sealed class LiveGame:IDisposable {
    private const string Game="Small";
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-live-game-"+Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose()=>Directory.Delete(this.Root,true);
    private string Put(string Name,string Text){
        var PathName=Path.Combine(this.Root,Name);
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName,Text);
        return PathName;
    }
    private static int Value(GameVersion Version){
        var Context=new AssemblyLoadContext(null,isCollectible:true);
        try{return (int)Context.LoadFromStream(new MemoryStream(Version.Code?.Assembly??File.ReadAllBytes(Version.AssemblyPath))).GetType("Holder")!.GetProperty("Value",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;}
        finally{Context.Unload();}
    }

    [Fact,Trait("Category","Integration")]public async Task Latest(){
        this.Put("AIGameEngine.slnx","");
        //MSBuild は上へたどって最初に見つけた設定を使う。一時フォルダーがリポジトリの中にあっても、その設定を使わせない
        foreach(var Name in new[]{"Directory.Build.props","Directory.Build.targets","Directory.Packages.props"}){this.Put(Name,"<Project />");}
        this.Put($"Games/{Game}/game.json","""{"template":"Own"}""");
        this.Put($"Games/{Game}/{Game}.csproj","""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0-windows10.0.19041</TargetFramework><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>false</SelfContained></PropertyGroup>
              <ItemGroup>
                <None Include="Assets\**\*" CopyToOutputDirectory="PreserveNewest" />
                <None Include="..\..\共有\**\*.csv" LinkBase="表" CopyToOutputDirectory="PreserveNewest" />
              </ItemGroup>
            </Project>
            """);
        this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>1;}");
        var Asset=this.Put($"Games/{Game}/Assets/絵.txt","新しい");
        this.Put("共有/深い/値.csv","1");
        using var Live=new Target(typeof(global::AIGameEngine.Compiler.KitWriter).Assembly.Location,new GameWorkspace(this.Root,Path.Combine(this.Root,"Games"),null),Game);
        var Builds=0;
        Live.Building+=()=>Builds++;
        var Version=await Live.Latest(new Dictionary<string,string>(),default);
        var Out=Path.GetDirectoryName(Version.AssemblyPath)!;
        string Copied(string Name)=>File.ReadAllText(Path.Combine(Out,Name));
        Assert.Equal((1,1),(Value(Version),Builds));
        {
            //C# だけなら、普通のビルドをしない
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>2;}");
            Assert.Equal((2,1),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
        }
        {
            //動かすときは、変わった所だけを受け取る。3D 画面のための仕事が途中でも待たない
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>20;}");
            var Shown=Live.Latest(new Dictionary<string,string>(),default);
            var Soon=await Live.Soon(new Dictionary<string,string>(),default);
            Assert.NotNull(Soon!.Code!.Delta);
            Assert.Equal(20,Value(await Shown));
            //素材が変わったときと、作れないときは、普通の道に任せるか、理由を返す
            this.Put($"Games/{Game}/値.cs","broken");
            await Assert.ThrowsAsync<GameBuildException>(()=>Live.Soon(new Dictionary<string,string>(),default));
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>2;}");
            var Extra=this.Put($"Games/{Game}/Assets/仮.txt","1");
            Assert.Null(await Live.Soon(new Dictionary<string,string>(),default));
            File.Delete(Extra);
            Assert.Equal(1,Builds);
        }
        {
            //設定が外から取り込むファイルを変えたら、ビルドして写す
            this.Put("共有/深い/値.csv","22");
            int? Compiler()=>(int?)typeof(Target).GetProperty("CompilerProcessId",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(Live);
            var Warm=Compiler();
            Assert.NotNull(Warm);
            var Whole=Live.Latest(new Dictionary<string,string>(),default);
            while(Builds<2&&!Whole.IsCompleted){await Task.Delay(20);}
            //ビルドの途中は、隣の dll や素材がそろっていないので、すぐ動かす版を渡さない
            Assert.Null(await Live.Soon(new Dictionary<string,string>(),default));
            Assert.Equal((2,2),(Value(await Whole),Builds));
            //ビルドの後も、温まったコンパイラーを使い続ける
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>21;}");
            Assert.Equal((21,2),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
            Assert.Equal(Warm,Compiler());
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>2;}");
            Assert.Equal("22",Copied("表/深い/値.csv"));
            await Live.Latest(new Dictionary<string,string>(),default);
            Assert.Equal(2,Builds);
        }
        {
            //古い時刻の素材で上書きしても、その中身になる
            File.WriteAllText(Asset,"前の版");
            File.SetLastWriteTimeUtc(Asset,new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc));
            await Live.Latest(new Dictionary<string,string>(),default);
            Assert.Equal((3,"前の版"),(Builds,Copied("Assets/絵.txt")));
            var Shared=this.Put("共有/深い/値.csv","前の表");
            File.SetLastWriteTimeUtc(Shared,new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc));
            await Live.Latest(new Dictionary<string,string>(),default);
            Assert.Equal((4,"前の表"),(Builds,Copied("表/深い/値.csv")));
            Assert.Equal(2020,File.GetLastWriteTimeUtc(Shared).Year);
        }
        {
            //設定を変えたら、その後のメモリの中のコンパイルも新しい設定を使う
            this.Put("Games/Directory.Build.props","<Project><PropertyGroup><DefineConstants>$(DefineConstants);NEXT</DefineConstants></PropertyGroup></Project>");
            this.Put($"Games/{Game}/値.cs","public static class Holder{\n#if NEXT\npublic static int Value=>3;\n#endif\n}");
            Assert.Equal((3,5),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
            this.Put($"Games/{Game}/値.cs","public static class Holder{\n#if NEXT\npublic static int Value=>4;\n#endif\n}");
            Assert.Equal((4,5),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
        }
        {
            //記録がないときは、何から作ったか分からないので、古い時刻の素材に替わっていても合わせる
            File.Delete(Path.Combine(this.Root,"Games",Game,".cge","build-state.json"));
            File.WriteAllText(Asset,"もっと前の版");
            File.SetLastWriteTimeUtc(Asset,new DateTime(2019,1,1,0,0,0,DateTimeKind.Utc));
            Assert.Equal((4,6),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
            Assert.Equal("もっと前の版",Copied("Assets/絵.txt"));
            await Live.Latest(new Dictionary<string,string>(),default);
            Assert.Equal(6,Builds);
        }
        {
            //素材と C# の誤りが重なったら、同じ失敗するビルドを繰り返さない。「実行」を押し直したときと、何かを変えたときは作り直す
            Task<GameVersion> Ask(bool ToRun)=>Live.Latest(new Dictionary<string,string>(),default,ToRun);
            this.Put($"Games/{Game}/Assets/音.txt","1");
            this.Put($"Games/{Game}/値.cs","broken");
            //「実行」と 3D 画面が続けて頼んでも、ビルドは 1 回
            var Both=await Task.WhenAll(new[]{Ask(ToRun:true),Ask(ToRun:false)}.Select(Asked=>Assert.ThrowsAsync<GameBuildException>(()=>Asked)));
            Assert.Equal(7,Builds);
            Assert.Contains("値.cs",Both[0].Output,StringComparison.Ordinal);
            Assert.Equal(Both[0].Output,Both[1].Output);
            await Assert.ThrowsAsync<GameBuildException>(()=>Ask(ToRun:false));
            Assert.Equal(7,Builds);
            await Assert.ThrowsAsync<GameBuildException>(()=>Ask(ToRun:true));
            Assert.Equal(8,Builds);
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>5;}");
            Assert.Equal((5,9),(Value(await Ask(ToRun:false)),Builds));
        }
        {
            //コンパイルに使うファイルが、パッケージの置き場の掃除などで消えたら、普通のビルドで戻してから続ける
            var Project=Path.Combine(this.Root,"Games",Game,Game+".csproj");
            File.WriteAllText(Project,File.ReadAllText(Project).Replace("</Project>","""
                  <ItemGroup><Compile Include="obj\戻す.cs" /></ItemGroup>
                  <Target Name="Bring" BeforeTargets="BeforeBuild" Condition="'$(DesignTimeBuild)'!='true'">
                    <WriteLinesToFile File="obj\戻す.cs" Lines="public static class Brought{public const int Value=6%3B}" Overwrite="true" WriteOnlyWhenDifferent="true" />
                  </Target>
                </Project>
                """,StringComparison.Ordinal));
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>Brought.Value;}");
            Assert.Equal((6,10),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
            File.Delete(Path.Combine(this.Root,"Games",Game,"obj","戻す.cs"));
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>Brought.Value+1;}");
            Assert.Equal((7,11),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
            this.Put($"Games/{Game}/値.cs","public static class Holder{public static int Value=>Brought.Value+2;}");
            Assert.Equal((8,11),(Value(await Live.Latest(new Dictionary<string,string>(),default)),Builds));
        }
    }
}
