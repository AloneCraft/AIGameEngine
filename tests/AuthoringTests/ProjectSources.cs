using System.Text.Json;
using AIGameEngine.Authoring;
using Source=AIGameEngine.Authoring.BuildFreshness.Source;
using Target=AIGameEngine.Authoring.ProjectSources;

namespace AIGameEngine.Authoring.Tests;

public sealed class ProjectSources {
    [Fact,Trait("Category","Unit")]public void NeedAsking(){
        using var Root=new Folder();
        //一時フォルダーがリポジトリの中にあっても、その設定を数えない
        bool Outside(string PathName)=>!PathName.StartsWith(Root.At(""),StringComparison.Ordinal);
        bool Asks(string Project){
            Root.Put("ゲーム/A.csproj",$"<Project>{Project}</Project>");
            return new Target(Root.At("ゲーム"),Outside).NeedAsking();
        }
        {
            //取り込みがなければ尋ねない
            Assert.False(Asks("""<Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" /><Import Project=".aige.local.props" /><Import Project="..\..\build\CSharpGameEngine.Game.props" /><ItemGroup><PackageReference Include="X" /></ItemGroup>"""));
        }
        {
            //項目、更新だけの項目、ほかの設定の読み込み
            Assert.True(Asks("""<ItemGroup><None Include="data\*.csv" /></ItemGroup>"""));
            Assert.True(Asks("""<ItemGroup><None Update="data\*.csv" /></ItemGroup>"""));
            Assert.True(Asks("""<Import Project="..\共通\共通.props" />"""));
        }
        {
            //上のフォルダーの設定だけが取り込む
            Assert.False(Asks(""));
            Root.Put("Directory.Build.targets","""<Project><ItemGroup><Content Include="a.txt" /></ItemGroup></Project>""");
            Assert.True(Asks(""));
            Assert.False(new Target(Root.At("ゲーム"),PathName=>Outside(PathName)||PathName==Root.At("Directory.Build.targets")).NeedAsking());
        }
    }
    [Fact,Trait("Category","Unit")]public async Task Find(){
        using var Root=new Folder();
        var Asked=new List<string>();
        Dictionary<string,(object Items,string[] Imported)> Others=[];
        async Task<Source[]> Found(string Project,object? Items=null,params string[] Imported){
            Asked.Clear();
            var Game=Root.Put("ゲーム/A.csproj",$"<Project>{Project}</Project>");
            Others[Game]=(Items??new{},Imported);
            var Values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){["NetCoreRoot"]=Root.At("sdk"),["NuGetPackageRoot"]="",["資料"]=Root.At("外"),["MSBuildProjectDirectory"]=Root.At("ゲーム")};
            return (await new Target(Root.At("ゲーム"),PathName=>PathName.StartsWith(Root.At("エンジン"),StringComparison.Ordinal)).Find(Game,(Now,Names)=>{
                Asked.Add(Path.GetFileName(Now));
                var (Has,Settings)=Others[Now];
                var Answer=JsonSerializer.SerializeToElement(new{Properties=Names.ToDictionary(Name=>Name,Name=>Values.GetValueOrDefault(Name,"")),Items=Has});
                return Task.FromResult<(JsonElement,string)?>((Answer,string.Join("\r\n",["<!--",Now,"-->",..Settings])));
            }))!;
        }
        Source At(string Name,bool Deep,string Extension)=>new(Root.At(Name),Deep,Extension);
        object Item(string Name,string By,string Copy="Always")=>new{FullPath=Root.At(Name),CopyToOutputDirectory=Copy,DefiningProjectFullPath=Root.At(By)};
        {
            //今はファイルがない場所も、書いてあるとおりに見る。写さない None と、ほかの入力で見ている場所は除く
            Assert.Equal([At("ゲーム/data",true,".csv"),At("ゲーム/data/地図",true,".tsv"),At("ゲーム/表",false,""),At("共有",true,".cs"),At("外",true,".wav")],await Found("""
                <ItemGroup>
                  <None Include="data\**\*.csv" CopyToOutputDirectory="PreserveNewest" />
                  <None Update="data\地図\**\道の*.tsv;表\*"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
                  <None Include="資料\**\*" />
                  <Compile Include="$(MSBuildThisFileDirectory)..\共有\**\*.cs;遊び\*.cs" />
                  <Content Include="Assets\**\*;$(資料)\**\*.wav" />
                </ItemGroup>
                """));
            Assert.Single(Asked);
        }
        {
            //計算を使う書き方は、MSBuild の答えで補う。SDK が書いた項目は除く
            Assert.Equal([At("外",false,".dll")],await Found("",new{None=new[]{Item("外/つなぎ.dll","ゲーム/A.csproj"),Item("ほか/x.json","sdk/Sdk.targets")}}));
        }
        {
            //読み込んだ設定と、その中の項目。場所はゲームから数える。SDK とエンジンの設定は除く。そこで使う値は、もう一度尋ねる
            var Common=Root.Put("共通/共通.props","""<Project><ItemGroup><Content Include="..\音\*.wav;$(資料)\*.ogg" /></ItemGroup></Project>""");
            Assert.Equal([At("共通",false,".props"),At("音",false,".wav"),At("外",false,".ogg")],
                await Found("",null,Common,Root.Put("sdk/Sdk.props","<Project />"),Root.Put("エンジン/Game.props","<Project />"),Root.At("ない.props")));
            Assert.Equal(2,Asked.Count);
        }
        {
            //参照するプロジェクトと、その設定、さらに先の参照。SDK が自動で入れるファイルも見る
            var Common=Root.Put("部品の設定/共有.projitems","""<Project><ItemGroup><Compile Include="$(MSBuildThisFileDirectory)*.cs" /></ItemGroup></Project>""");
            var Part=Root.Put("部品/部品.csproj","""<Project><ItemGroup><ProjectReference Include="..\土台\土台.csproj;..\エンジン\Engine.csproj" /></ItemGroup></Project>""");
            Others[Part]=(new{Content=new[]{Item("部品/画面/a.razor","sdk/Sdk.targets"),Item("部品/obj/b.json","sdk/Sdk.targets")}},[Common]);
            Others[Root.Put("土台/土台.csproj","""<Project><ItemGroup><ProjectReference Include="..\部品\部品.csproj" /></ItemGroup></Project>""")]=(new{},[]);
            Assert.Equal([At("部品",false,".csproj"),At("部品の設定",false,".projitems"),At("部品の設定",false,".cs"),At("部品/画面",false,".razor"),At("部品",true,".cs"),At("部品",true,".resx"),
                At("土台",false,".csproj"),At("土台",true,".cs"),At("土台",true,".resx")],await Found("""<ItemGroup><ProjectReference Include="..\部品\部品.csproj" /></ItemGroup>"""));
            Assert.Equal(["A.csproj","部品.csproj","土台.csproj"],Asked);
        }
    }
    private sealed class Folder:IDisposable {
        private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-project-sources-"+Guid.NewGuid().ToString("N"))).FullName;
        internal string At(string Name)=>Path.Combine(this.Root,Name.Replace('/',Path.DirectorySeparatorChar));
        internal string Put(string Name,string Text){
            Directory.CreateDirectory(Path.GetDirectoryName(this.At(Name))!);
            File.WriteAllText(this.At(Name),Text);
            return this.At(Name);
        }
        public void Dispose()=>Directory.Delete(this.Root,true);
    }
}
