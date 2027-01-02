using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using AIGameEngine.Runtime.Windows;
using Xunit;
namespace AIGameEngine.Ui.Tests;
public sealed class RuntimeResourceLoaderSpec{
    [Fact,Trait("Category","Unit")]public void OpenEmbedded(){
        const string Path="Assets/RuntimeResourceLoaderSpec.txt";
        var Before=RuntimeResourceLoader.Game;
        try{
            {
                //どの dll にも無い
                Assert.Null(RuntimeResourceLoader.OpenEmbedded("Cge.Files/"+Path));
                Assert.Null(GameFiles.Read(Path));
            }
            RuntimeResourceLoader.Game=Assembly.Load(Library("Cge.Files/"+Path,"ゲームの素材"));
            {
                //ゲームの dll にある。入口の dll でなくても見つかる
                using var Found=RuntimeResourceLoader.OpenEmbedded("Cge.Files/"+Path);
                Assert.NotNull(Found);
            }
            {
                //ゲームのファイルを読む側も、同じ dll から読む
                Assert.Equal("ゲームの素材",Encoding.UTF8.GetString(GameFiles.Read(Path)!));
            }
        }finally{
            RuntimeResourceLoader.Game=Before;
        }
    }
    private static byte[] Library(string Name,string Text){
        using var Output=new MemoryStream();
        var Made=CSharpCompilation.Create("GameWithResource",references:[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],options:new(OutputKind.DynamicallyLinkedLibrary))
            .Emit(Output,manifestResources:[new ResourceDescription(Name,()=>new MemoryStream(Encoding.UTF8.GetBytes(Text)),isPublic:true)]);
        Assert.True(Made.Success,string.Join("\n",Made.Diagnostics));
        return Output.ToArray();
    }
}
