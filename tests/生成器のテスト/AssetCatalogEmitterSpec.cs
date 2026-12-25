using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace CSharpGameEngine.CodeAnalysis.Tests;

public sealed class AssetCatalogEmitterSpec {
    /// <summary>場面に書いた素材のうち、ファイルが無いと知らせた物。</summary>
    private static string[] Missing(string[]Files,params string[]Values){
        var Project=Path.GetTempPath();
        var Members=string.Join(",",Values.Select(static (Value,Index)=>$"\"Value{Index}\":\"{Value}\""));
        var Json="{\"schemaVersion\":3,\"nodes\":[{\"id\":\"a\",\"name\":\"A\",\"components\":{\"Sample.Motion\":{"+Members+"}}}]}";
        var Compilation=CSharpCompilation.Create("AssetSample",[..GameSystemParallelAnalyzerSpec.Engine.Value],GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true));
        var Driver=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],
            [new Text(Path.Combine(Project,"Scenes","Level.json"),Json),..Files.Select(File=>new Text(Path.Combine(Project,File),""))],
            GameSystemParallelAnalyzerSpec.Options,new ProjectOptions(Project)).RunGenerators(Compilation);
        return [..Driver.GetRunResult().Diagnostics.Where(static Diagnostic=>Diagnostic.Id=="SCENE208").Select(static Diagnostic=>{
            // 下線を引く所も、知らせる道と同じにする。
            var Path=Diagnostic.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1];
            Assert.Equal(Path.Length,Diagnostic.Location.SourceSpan.Length);
            return Path;
        }).Order(StringComparer.Ordinal)];
    }

    [Fact,Trait("Category","Unit")]public void ReportMissing(){
        {
            //動きの名前を付けたモデルが、あるとき
            Assert.Empty(Missing(["Assets/Hero.glb","Assets/Anims/Run.gltf","Assets/Old.FBX","Plugins/Cars/Assets/Car.glb"],
                "Assets/Hero.glb","Assets/Hero.glb:Idle","Assets/Anims/Run.gltf:Fast run","Assets/Old.FBX:走る","Plugins/Cars/Assets/Car.glb:Door"));
        }
        {
            //動きの名前を付けたモデルが、無いとき。無いファイルの道を知らせる
            Assert.Equal(["Assets/No.glb","Plugins/Cars/Assets/No.fbx"],Missing(["Assets/Hero.glb"],"Assets/No.glb:Idle","Plugins/Cars/Assets/No.fbx:Door","Assets/Hero.glb:Idle"));
        }
        {
            //「|」で区切った並びでは、1 つずつ調べるとき。動きの名前に「|」が入っていても、ファイルを見つける
            Assert.Equal(["Assets/No.glb","Assets/No.png"],Missing(["Assets/Hero.glb","Assets/A.png"],"Assets/A.png|Assets/No.png|Assets/Hero.glb:Idle|Assets/No.glb:Run","Assets/Hero.glb:Armature|Run"));
        }
        {
            //モデルでない素材には名前を付けられないとき
            Assert.Equal(["Assets/A.png:Idle","Assets/B.wav:Idle"],Missing(["Assets/A.png","Assets/B.wav"],"Assets/A.png:Idle","Assets/B.wav:Idle"));
        }
        {
            //実行時と同じ区切り方をするとき。最後の「:」で分け、「/」の前の「:」では分けない
            Assert.Equal(["Assets/Hero.glb:A/B","Assets/Hero.glb:A:B"],Missing(["Assets/Hero.glb"],"Assets/Hero.glb:A:B","Assets/Hero.glb:A/B"));
        }
    }

    private sealed class Text(string FilePath,string Content):AdditionalText {
        public override string Path=>FilePath;
        public override SourceText GetText(CancellationToken CancellationToken=default)=>SourceText.From(Content,Encoding.UTF8);
    }

    private sealed class ProjectOptions(string Directory):AnalyzerConfigOptionsProvider {
        private readonly AnalyzerConfigOptions Global=new Values(Directory);
        public override AnalyzerConfigOptions GlobalOptions=>this.Global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree Tree)=>this.Global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText TextFile)=>this.Global;
        private sealed class Values(string Directory):AnalyzerConfigOptions {
            public override bool TryGetValue(string Key,[NotNullWhen(true)]out string?Value){
                Value=null;
                if(Key=="build_property.ProjectDir"){ Value=Directory; }
                return Value is not null;
            }
        }
    }
}
