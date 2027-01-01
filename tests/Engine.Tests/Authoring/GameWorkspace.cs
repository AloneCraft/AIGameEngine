using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.GameWorkspace;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameWorkspace{
    private const string Game="Clip Game";
    private const string SourceId="0123456789abcdef01234567";

    [Fact,Trait("Category","Unit")]public void Demos(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-demos-"+Guid.NewGuid().ToString("N"))).FullName;
        void Put(string Folder,string? Manifest){
            var Dir=Directory.CreateDirectory(Path.Combine(Root,Folder)).FullName;
            if(Manifest!=null){File.WriteAllText(Path.Combine(Dir,"game.json"),Manifest);}
        }
        try{
            File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"");
            var Workspace=new Target(Root,Path.Combine(Root,"Games"),null);
            {
                //tests フォルダーがない配布版では空
                Assert.Empty(Workspace.Demos());
            }
            Put("tests/Crowd","""{"template":"Demo","title":"大勢を描く"}""");
            Put("tests/Plain","""{"template":"Demo"}""");
            Put("tests/Not.A.Demo",null);
            Put("tests/Copied","""{"template":"TopDown"}""");
            Put("Games/Fake","""{"template":"Demo"}""");
            {
                //game.json の種類が Demo のものだけを出し、ゲームの一覧には混ぜない
                Assert.Equal(new[]{new DemoInfo("Crowd","大勢を描く"),new DemoInfo("Plain","Plain")},Workspace.Demos());
                Assert.Equal(new[]{"Fake"},Workspace.Games());
                Assert.False(Workspace.IsDemo("Fake"));
                Assert.Throws<IOException>(()=>Workspace.Inspect("Fake"));
                Assert.Throws<IOException>(()=>Workspace.Inspect("Copied"));
            }
            {
                //素材を自分で持つゲームは、テンプレートの素材なしで開ける
                Put("Games/Original","""{"template":"Own"}""");
                Assert.True(Workspace.Inspect("Original").AssetsAvailable);
                Directory.Delete(Path.Combine(Root,"Games","Original"),true);
            }
            {
                //元の場所のまま開き、編集も元のファイルへ保存する
                Directory.CreateDirectory(Path.Combine(Root,"tests","Crowd","Scenes"));
                Workspace.Save("Crowd","Scenes/Level.json","{}","new");
                var Info=Workspace.Inspect("Crowd");
                Assert.True(Info.AssetsAvailable);
                Assert.Equal(new[]{"Scenes/Level.json"},Info.Files);
                Assert.True(File.Exists(Path.Combine(Root,"tests","Crowd","Scenes","Level.json")));
            }
            {
                //エンジンのソースを直接使うデモではできない操作
                Assert.Throws<InvalidOperationException>(()=>Workspace.UseEngineSource("Crowd"));
                Assert.Throws<InvalidOperationException>(()=>Workspace.BindAssets("Crowd"));
                Assert.Throws<InvalidOperationException>(()=>new Authoring.GameChangeReview(new(Root,Path.Combine(Root,"Games"),null),Workspace,"Crowd"));
                Assert.Throws<IOException>(()=>Workspace.Create("Crowd","TopDown"));
            }
            {
                //同じ名前のゲームがあれば、ゲームを開き、デモは出さない
                Put("Games/Crowd","""{"template":"TopDown"}""");
                Assert.Equal(Path.Combine(Root,"Games","Crowd"),Workspace.GameDirectory("Crowd"));
                Assert.Equal(new[]{"Plain"},Workspace.Demos().Select(Demo=>Demo.Name));
            }
            {
                //Games 配下で demo: true を付けた Own プロジェクトは、デモ一覧に出すが IsDemo は false のまま（Windows ビルド制限を避ける）
                Put("Games/Showcase","""{"template":"Own","title":"機能見本","demo":true}""");
                Assert.Equal(new[]{new DemoInfo("Showcase","機能見本"),new DemoInfo("Plain","Plain")},Workspace.Demos());
                Assert.False(Workspace.IsDemo("Showcase"));
                Assert.Contains("Showcase",Workspace.Games());
                Assert.True(Workspace.Inspect("Showcase").AssetsAvailable);
                //Games/.asset-library の末尾改行を除去して読めること
                var AssetLib=Path.Combine(Root,"AssetLib");
                File.WriteAllText(Path.Combine(Root,"Games",".asset-library"),AssetLib+"\r\n");
                var Previous=Environment.GetEnvironmentVariable("AIGE_TEMPLATE_ASSETS");
                Environment.SetEnvironmentVariable("AIGE_TEMPLATE_ASSETS",null);
                try{
                    var Parsed=WorkspaceOptions.Parse(["--engine",Root,"--games",Path.Combine(Root,"Games")]);
                    Assert.Equal(AssetLib,Parsed.Assets);
                }finally{
                    Environment.SetEnvironmentVariable("AIGE_TEMPLATE_ASSETS",Previous);
                }
            }
            {
                //リポジトリのデモは、フォルダー名とプロジェクト名が同じで、レベルを持つ
                var Real=new Target(ComponentForms.RepositoryRoot(),Path.Combine(Root,"None"),null);
                Assert.NotEmpty(Real.Demos());
                foreach(var Demo in Real.Demos()){
                    Assert.True(File.Exists(Path.Combine(Real.GameDirectory(Demo.Name),Demo.Name+".csproj")));
                    Assert.Contains(Real.Inspect(Demo.Name).Files,PathName=>PathName.StartsWith("Scenes/Lvl_",StringComparison.Ordinal));
                }
            }
        }finally{Directory.Delete(Root,true);}
    }
    /// <summary>画面のスレッドの代わり。ここへ戻ってきた仕事を数える。</summary>
    private sealed class Screen:SynchronizationContext{
        private int Count;
        public int Returns=>Volatile.Read(ref this.Count);
        public override void Post(SendOrPostCallback Work,object? State){
            Interlocked.Increment(ref this.Count);
            base.Post(_=>{
                SetSynchronizationContext(this);
                Work(State);
            },null);
        }
        /// <summary>画面のスレッドから呼んだときと同じように始める。</summary>
        public Task<T> Start<T>(Func<Task<T>> Work){
            var Before=Current;
            SetSynchronizationContext(this);
            try{return Work();}
            finally{SetSynchronizationContext(Before);}
        }
    }
    /// <summary>すぐに終わるビルドを持つゲームを作る。</summary>
    private static Target Buildable(string Root,string Dll){
        var Dir=Directory.CreateDirectory(Path.Combine(Root,"Games","Sample")).FullName;
        File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"");
        File.WriteAllText(Path.Combine(Dir,"game.json"),"""{"template":"Own"}""");
        File.WriteAllText(Path.Combine(Dir,"Sample.csproj"),$"""
            <Project DefaultTargets="Build">
              <Target Name="Restore" />
              <Target Name="Build"><WriteLinesToFile File="{Dll}" Lines="built" Overwrite="true" /></Target>
              <Target Name="CgeCookNavigation" />
            </Project>
            """);
        return new(Root,Path.Combine(Root,"Games"),null);
    }
    [Fact,Trait("Category","Unit")]public void Create(){
        var Engine=ComponentForms.RepositoryRoot();
        var Outer=CentralVersions();
        try{
            var Workspace=new Target(Engine,Path.Combine(Outer,"Games"),null);
            {
                //SDK の荷物がなくても作れて、エンジンのソースを読む。上のフォルダーの版の一括管理は受け付けない
                Workspace.Create("Sample","TopDown");
                UsesEngine(Engine,Path.Combine(Outer,"Games","Sample","Sample.csproj"));
            }
        }finally{Directory.Delete(Outer,true);}
    }
    [Fact,Trait("Category","Unit")]public void UseEngineSource(){
        var Engine=ComponentForms.RepositoryRoot();
        var Outer=CentralVersions();
        try{
            var Dir=Directory.CreateDirectory(Path.Combine(Outer,"Games","Old")).FullName;
            File.WriteAllText(Path.Combine(Dir,"game.json"),"""{"template":"TopDown"}""");
            File.WriteAllText(Path.Combine(Dir,"Old.csproj"),"""
                <Project>
                  <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk.WebAssembly" Condition="'$(Platform)' == 'Browser'" />
                  <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" Condition="'$(Platform)' != 'Browser'" />
                  <PropertyGroup>
                    <CgeTargetPlatforms>Windows;Android;Browser</CgeTargetPlatforms>
                    <TargetFramework>net10.0-windows10.0.19041</TargetFramework>
                    <RootNamespace>Old</RootNamespace>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="AIGameEngine.Sdk" Version="0.1.0-dev.256" />
                  </ItemGroup>
                  <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk.WebAssembly" Condition="'$(Platform)' == 'Browser'" />
                  <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" Condition="'$(Platform)' != 'Browser'" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(Dir,"Directory.Build.props"),"""<Project><Import Project=".aige.local.props" Condition="Exists('.aige.local.props')" /></Project>""");
            File.WriteAllText(Path.Combine(Dir,"Directory.Build.targets"),"<Project />");
            File.WriteAllText(Path.Combine(Dir,".aige.local.props"),"<Project><PropertyGroup><AigeTemplateDirectory>C:\\素材\\TopDown</AigeTemplateDirectory></PropertyGroup></Project>");
            var Workspace=new Target(Engine,Path.Combine(Outer,"Games"),null);
            {
                //SDK を使うゲームを、素材の場所を保ったまま、エンジンのソースを使う形にする
                var Before=File.ReadAllBytes(Path.Combine(Dir,"Old.csproj"));
                var Backup=Workspace.UseEngineSource("Old");
                UsesEngine(Engine,Path.Combine(Dir,"Old.csproj"));
                Assert.Contains("C:\\素材\\TopDown",File.ReadAllText(Path.Combine(Dir,".aige.local.props")));
                //書き換える前の設定ファイルが .cge に残る
                Assert.StartsWith(Path.Combine(Dir,".cge","backup"),Backup);
                Assert.Equal(Before,File.ReadAllBytes(Path.Combine(Backup,"Old.csproj")));
                Assert.Equal("<Project />",File.ReadAllText(Path.Combine(Backup,"Directory.Build.targets")));
                Assert.Contains(".aige.local.props",File.ReadAllText(Path.Combine(Backup,"Directory.Build.props")));
            }
            {
                //もう直してあれば、断る。断ったときは控えを増やさない
                Assert.Throws<InvalidOperationException>(()=>Workspace.UseEngineSource("Old"));
                Assert.Single(Directory.GetDirectories(Path.Combine(Dir,".cge","backup")));
            }
        }finally{Directory.Delete(Outer,true);}
    }
    /// <summary>版をまとめて管理する設定を持つ、仮のフォルダー。</summary>
    private static string CentralVersions(){
        var Outer=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-create-"+Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(Outer,"Directory.Packages.props"),"<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>");
        return Outer;
    }
    /// <summary>MSBuild に読ませて、ゲームが何を参照するかを確かめる。組み立てはしない。</summary>
    private static void UsesEngine(string Engine,string Project){
        var Start=new System.Diagnostics.ProcessStartInfo("dotnet"){RedirectStandardOutput=true,UseShellExecute=false,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=Path.GetDirectoryName(Project)};
        foreach(var Argument in new[]{"msbuild",Project,"-nodeReuse:false","-getProperty:CgeEngineRoot,ManagePackageVersionsCentrally,Platforms,TreatWarningsAsErrors","-getItem:ProjectReference,PackageReference"}){Start.ArgumentList.Add(Argument);}
        using var Process=System.Diagnostics.Process.Start(Start)!;
        var Output=Process.StandardOutput.ReadToEnd();
        Process.WaitForExit();
        Assert.True(Process.ExitCode==0,Output);
        var Result=JsonNode.Parse(Output)!;
        Assert.Equal(Path.TrimEndingDirectorySeparator(Engine),Path.TrimEndingDirectorySeparator((string)Result["Properties"]!["CgeEngineRoot"]!),ignoreCase:true);
        Assert.NotEqual("true",(string?)Result["Properties"]!["ManagePackageVersionsCentrally"]);
        Assert.Equal("AnyCPU;x64;Android;Browser",(string?)Result["Properties"]!["Platforms"]);
        Assert.Equal("false",(string?)Result["Properties"]!["TreatWarningsAsErrors"]);
        var Names=Result["Items"]!["ProjectReference"]!.AsArray().Select(Item=>(string)Item!["Filename"]!).ToArray();
        Assert.Contains("Engine",Names);
        Assert.Contains("CodeAnalysis",Names);
        Assert.DoesNotContain(Result["Items"]!["PackageReference"]!.AsArray(),Item=>(string?)Item!["Identity"]=="AIGameEngine.Sdk");
    }
    [Fact,Trait("Category","Unit")]public void ContentFiles(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-content-"+Guid.NewGuid().ToString("N"))).FullName;
        void Put(string Name,string Text=""){
            var Full=Path.Combine(Root,Name);
            Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
            File.WriteAllText(Full,Text);
        }
        try{
            Put("AIGameEngine.slnx");
            Put("Games/Sample/game.json","""{"template":"Own"}""");
            var Workspace=new Target(Root,Path.Combine(Root,"Games"),null);
            {
                //素材も出し、ビルドの出力、生成物、「.」で始まる物は出さない
                foreach(var Name in new[]{"Scenes/Level.json","Assets/絵/空.png","bin/a.dll","Source/obj/b.cs","Source/Generated/c.cs",".aige/d.json","Source/Main.cs"}){Put("Games/Sample/"+Name);}
                Assert.Equal(new[]{"Assets/絵/空.png","Scenes/Level.json","Source/Main.cs","game.json"},
                    Workspace.ContentFiles("Sample",CancellationToken.None).Order(StringComparer.Ordinal));
            }
            {
                //別のゲームへ移ったら、途中でやめる
                Assert.Throws<OperationCanceledException>(()=>Workspace.ContentFiles("Sample",new CancellationToken(true)));
            }
        }finally{Directory.Delete(Root,true);}
    }

    [Fact,Trait("Category","Unit")]public async Task Build(){
        if(!OperatingSystem.IsWindows()){return;}
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-build-"+Guid.NewGuid().ToString("N"))).FullName;
        var Dll=Path.Combine(Root,"Games","Sample","bin","Debug","net10.0-windows10.0.19041","win-x64","Sample.dll");
        try{
            var Workspace=Buildable(Root,Dll);
            var Screen=new Screen();
            Task<BuildResult> Building;
            {
                //前のビルドの記録をすぐに読めなくても、呼んだ画面のスレッドを待たせない
                var Record=Path.Combine(Directory.CreateDirectory(Path.Combine(Root,"Games","Sample",".cge")).FullName,"build-state.json");
                using(new FileStream(Record,FileMode.Create,FileAccess.ReadWrite,FileShare.None)){
                    Building=Screen.Start(()=>Workspace.Build("Sample"));
                    Assert.False(Building.IsCompleted);
                }
            }
            {
                //終わるまで、画面のスレッドへ仕事を戻さない。終わった後の照合も済んでいる
                var Result=await Building;
                Assert.True(Result.ExitCode==0,Result.Output);
                Assert.Equal(0,Screen.Returns);
                Assert.Equal(BuildNeed.None,new global::AIGameEngine.Authoring.BuildFreshness(Workspace,"Sample").Check(Dll));
            }
            {
                //始められない理由は、今までどおり呼んだ側へ届く
                await Assert.ThrowsAsync<ArgumentException>(()=>Workspace.Build("Sample",default,"Mac"));
                using(new FileStream(Path.Combine(Root,"Games","Sample",".cge","build.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                    Assert.Contains("ビルド中",(await Assert.ThrowsAsync<IOException>(()=>Workspace.Build("Sample"))).Message);
                }
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Workspace.Build("Sample",new CancellationToken(true)));
            }
        }finally{
            Directory.Delete(Root,true);
        }
    }
    [Fact,Trait("Category","Unit")]public async Task Bake(){
        if(!OperatingSystem.IsWindows()){return;}
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-bake-"+Guid.NewGuid().ToString("N"))).FullName;
        var Dll=Path.Combine(Root,"Games","Sample","bin","Debug","net10.0-windows10.0.19041","win-x64","Sample.dll");
        try{
            var Workspace=Buildable(Root,Dll);
            Directory.CreateDirectory(Path.GetDirectoryName(Dll)!);
            File.WriteAllText(Dll,"built");
            {
                //作ったデータを写す間も、画面のスレッドへ仕事を戻さない
                var Screen=new Screen();
                var Result=await Screen.Start(()=>Workspace.Bake("Sample",[0],"",default));
                Assert.True(Result.ExitCode==0,Result.Output);
                Assert.Equal(0,Screen.Returns);
            }
        }finally{
            Directory.Delete(Root,true);
        }
    }

    [Fact,Trait("Category","Unit")]public void Unsure(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-unsure-"+Guid.NewGuid().ToString("N")));
        try{
            //中身で確かめるモデルと、ほかの対象の物は残す。時刻で確かめるタイルなど、それ以外は消す
            foreach(var Name in new[]{"Debug","Browser","Android","cge-content/models","cge-content/ir-cache","cge-content/registry","cge-content/prepared-1","cge-content/tiles","cge-content/model-resources"}){Root.CreateSubdirectory(Name);}
            foreach(var Name in new[]{"project.assets.json","cge-content/model-state-1.json"}){File.WriteAllText(Path.Combine(Root.FullName,Name),"");}
            Assert.Equal(["Debug","cge-content/model-resources","cge-content/tiles","project.assets.json"],
                Target.Unsure(Root).Select(Item=>Path.GetRelativePath(Root.FullName,Item.FullName).Replace('\\','/')).Order(StringComparer.Ordinal));
        }finally{Root.Delete(recursive:true);}
    }
    [Fact,Trait("Category","Unit")]public void AnimationClipChoices(){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-clips-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Workspace=new Target(ComponentForms.RepositoryRoot(),Games,null);
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            File.WriteAllText(Path.Combine(Root,"game.json"),"{}");
            var Imported=Directory.CreateDirectory(Path.Combine(Root,"Assets","Imported",SourceId)).FullName;
            var MeshPath="Assets/Imported/"+SourceId+"/hero.glb";
            WriteGlb(Path.Combine(Imported,"hero.glb"));
            File.WriteAllText(Path.Combine(Imported,"other.glb"),"メッシュの GLB");
            var Source=new AssetSource(SourceId,"G:/Art/hero.blend",[
                new("a","アニメーション","Wave",""),new("b","アニメーション","Prop",""),new("c","アニメーション","Bad:Name",""),
                new("d","メッシュ","Hero","",MeshPath,true)]);
            File.WriteAllText(Path.Combine(Imported,"source.json"),JsonSerializer.Serialize(Source));
            var Anims=Directory.CreateDirectory(Path.Combine(Root,"Assets","Anims")).FullName;
            foreach(var Name in new[]{"Idle.glb","Run.glb","Walk.glb","notes.txt"}){File.WriteAllText(Path.Combine(Anims,Name),"");}
            {
                //取り込んだ骨格には、同じ元ファイルのうち骨格の関節を動かすクリップだけを出す
                var Choices=Workspace.AnimationClipChoices(Game,MeshPath,[]);
                Assert.Equal(new[]{MeshPath+":Wave"},Choices.Select(Choice=>Choice.Value));
                Assert.Equal("Wave",Choices[0].Label);
            }
            {
                //設定済みのクリップファイルと同じフォルダーの GLB を出す。クリップ名付きの値もファイルのフォルダーで扱う
                var Choices=Workspace.AnimationClipChoices(Game,null,["Assets/Anims/Idle.glb","Assets/Anims/Run.glb:Fast",""]);
                Assert.Equal(new[]{"Assets/Anims/Idle.glb","Assets/Anims/Run.glb","Assets/Anims/Walk.glb"},Choices.Select(Choice=>Choice.Value));
                Assert.Equal(new[]{"Idle","Run","Walk"},Choices.Select(Choice=>Choice.Label));
            }
            {
                //取り込みフォルダーのメッシュと、ゲームの外のフォルダーは候補にしない
                var Choices=Workspace.AnimationClipChoices(Game,null,[MeshPath+":Wave","../Outside/x.glb","Assets/Missing/y.glb"]);
                Assert.Empty(Choices);
            }
            {
                //何も設定していなくても、取り込み素材でないメッシュと同じフォルダーの GLB を出す
                var Choices=Workspace.AnimationClipChoices(Game,"Assets/Anims/Idle.glb",[]);
                Assert.Equal(new[]{"Idle","Run","Walk"},Choices.Select(Choice=>Choice.Label));
            }
        }finally{
            Directory.Delete(Games,true);
        }
    }

    [Fact,Trait("Category","Unit")]public void DataAssets(){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-data-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Workspace=new Target(ComponentForms.RepositoryRoot(),Games,null);
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Games,Game)).FullName,"game.json"),"{}");
            {
                //素材がなければ空
                Assert.Empty(Workspace.DataAssets(Game));
            }
            {
                //保存した中身を、そのまま読み戻せる
                var Data=JsonNode.Parse("{\"状態\":[{\"名前\":\"見回る\",\"秒\":1.5}]}")!;
                Workspace.SaveDataAsset(Game,"Assets/行動/歩き.json",Data);
                Assert.Equal(new[]{"Assets/行動/歩き.json"},Workspace.DataAssets(Game));
                Assert.True(JsonNode.DeepEquals(Data,Workspace.ReadDataAsset(Game,"Assets/行動/歩き.json")));
            }
            {
                //Assets の外と、JSON でないファイルは扱わない
                Assert.Throws<ArgumentException>(()=>Workspace.ReadDataAsset(Game,"game.json"));
                Assert.Throws<ArgumentException>(()=>Workspace.SaveDataAsset(Game,"Assets/../../x.json",new JsonObject()));
                Assert.Throws<ArgumentException>(()=>Workspace.SaveDataAsset(Game,"Assets/x.txt",new JsonObject()));
            }
        }finally{
            Directory.Delete(Games,true);
        }
    }

    /// <summary>関節0を動かす Wave と、骨格外のノードを動かす Prop を持つ、JSON だけの GLB。</summary>
    private static void WriteGlb(string PathName){
        var Json=JsonSerializer.Serialize(new{
            asset=new{version="2.0"},
            nodes=new object[]{new{name="Root"},new{name="Body",mesh=0,skin=0},new{name="Prop"}},
            skins=new[]{new{joints=new[]{0}}},
            meshes=new[]{new{primitives=Array.Empty<object>()}},
            animations=new object[]{
                new{name="Wave",channels=new[]{new{sampler=0,target=new{node=0,path="rotation"}}},samplers=Array.Empty<object>()},
                new{name="Prop",channels=new[]{new{sampler=0,target=new{node=2,path="rotation"}}},samplers=Array.Empty<object>()}
            }
        });
        var Chunk=Encoding.UTF8.GetBytes(Json);
        var Padded=(Chunk.Length+3)&~3;
        using var Writer=new BinaryWriter(File.Create(PathName));
        Writer.Write(0x46546C67u);
        Writer.Write(2u);
        Writer.Write((uint)(20+Padded));
        Writer.Write((uint)Padded);
        Writer.Write(0x4E4F534Au);
        Writer.Write(Chunk);
        for(var Index=Chunk.Length;Index<Padded;Index++){Writer.Write((byte)' ');}
    }
}
