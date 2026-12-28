using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Target=AIGameEngine.Compiler.CompilerCommandLine;

namespace AIGameEngine.Compiler.Tests;

public sealed class CompilerCommandLine:IDisposable {
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-line-"+Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose()=>Directory.Delete(this.Root,true);

    [Fact,Trait("Category","Unit")]public void Create(){
        var Core=typeof(object).Assembly.Location;
        var Kept=Path.Combine(this.Root,"前の版.dll");
        var Old=CSharpCompilation.Create("前の版",[],[MetadataReference.CreateFromFile(Core)],new(OutputKind.DynamicallyLinkedLibrary));
        Assert.True(Old.Emit(Kept,manifestResources:[new("絵",()=>new MemoryStream([1,2,3]),isPublic:true),new("音",()=>new MemoryStream(new byte[70000]),isPublic:false)]).Success);
        File.WriteAllText(Path.Combine(this.Root,"a.cs"),"class A{}");
        string[] Lines=["/target:library","/out:Next.dll","/reference:\""+Core+"\"","a.cs"];
        {
            //前の版に埋め込まれたものを、名前、中身、公開の別まで引き継ぐ
            using var Line=new Target(Lines,this.Root,Kept);
            var Compiler=Line.Create();
            Compiler.SetFiles(Line.Sources,Line.AdditionalFiles,Target.ReadText);
            var Made=Compiler.Compile();
            Assert.True(Made.Succeeded,string.Join('\n',Made.Diagnostics));
            var Context=new System.Runtime.Loader.AssemblyLoadContext(null,isCollectible:true);
            try{
                var Next=Context.LoadFromStream(new MemoryStream(Made.Assembly));
                Assert.Equal(["絵","音"],Next.GetManifestResourceNames());
                using var Picture=Next.GetManifestResourceStream("絵")!;
                using var Sound=Next.GetManifestResourceStream("音")!;
                var Bytes=new byte[3];
                Picture.ReadExactly(Bytes);
                Assert.Equal([1,2,3],Bytes);
                Assert.Equal((3L,70000L),(Picture.Length,Sound.Length));
            }finally{Context.Unload();}
        }
        {
            //引き継がないときは、何も埋め込まない
            using var Line=new Target(Lines,this.Root);
            var Compiler=Line.Create();
            Compiler.SetFiles(Line.Sources,Line.AdditionalFiles,Target.ReadText);
            Assert.True(Compiler.Compile().Assembly.Length<10000);
        }
    }
    [Fact,Trait("Category","Unit")]public void ReadText(){
        var PathName=Path.Combine(this.Root,"文字.cs");
        const string Text="//表ソ\nclass A{}";
        foreach(var Encoding in new Encoding[]{new UTF8Encoding(false),new UTF8Encoding(true),new UnicodeEncoding(false,true)}){
            //普通のコンパイラーと同じく、UTF-8 と、印のある UTF-16 を読む
            File.WriteAllText(PathName,Text,Encoding);
            Assert.Equal(Text,Target.ReadText(PathName).ToString());
        }
        {
            //UTF-8 でなければ、OS の既定の文字コードで読む。既定がない OS では Latin-1 で読む
            var Default=CodePagesEncodingProvider.Instance.GetEncoding(0)??Encoding.Latin1;
            File.WriteAllBytes(PathName,Default.GetBytes("//é表"));
            Assert.Equal(Default.GetString(Default.GetBytes("//é表")),Target.ReadText(PathName).ToString());
        }
        {
            //文字ではないファイルは空にする
            File.WriteAllBytes(PathName,new byte[100]);
            Assert.Equal("",Target.ReadText(PathName).ToString());
        }
    }
}
