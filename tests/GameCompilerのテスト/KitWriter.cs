using System.IO.Compression;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Target=AIGameEngine.Compiler.KitWriter;

namespace AIGameEngine.Compiler.Tests;

public sealed class KitWriter:IDisposable {
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-kit-"+Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose()=>Directory.Delete(this.Root,true);

    [Fact,Trait("Category","Unit")]public void Write(){
        const string Before="public class T{public static string Run()=>F();static string F()=>\"前\";}file class Hidden{}";
        var Pages=Path.Combine(this.Root,"pages");
        //同じゲームを、違う場所に置く
        var First=this.Make("一つ目",Pages,Before);
        var Second=this.Make("二つ目",Pages,Before);
        {
            //置いた場所が違っても、同じ物ができ、この PC の場所は入らない
            Assert.Equal(File.ReadAllBytes(Path.Combine(First,"kit.bin")),File.ReadAllBytes(Path.Combine(Second,"kit.bin")));
            Assert.Equal(File.ReadAllText(Path.Combine(First,"kit.json")),File.ReadAllText(Path.Combine(Second,"kit.json")));
            var Kit=KitIndex.Read(File.ReadAllText(Path.Combine(First,"kit.json")));
            foreach(var Item in Kit.Pages.Concat(Kit.Settings).Concat(Kit.Sources).Concat(Kit.Additional).Append(new("目次",0,0,false))){
                var Bytes=Encoding.UTF8.GetBytes(File.ReadAllText(Path.Combine(First,"kit.json")));
                if(Item.Name!="目次"){Bytes=Read(First,Item);}
                foreach(var Form in new Encoding[]{Encoding.UTF8,Encoding.Unicode}){
                    Assert.True(Bytes.AsSpan().IndexOf(Form.GetBytes(Path.GetFileName(this.Root)))<0,Item.Name);
                }
            }
        }
        {
            var Kit=KitIndex.Read(File.ReadAllText(Path.Combine(First,"kit.json")));
            //PC だけの設定と作業用のフォルダーは、変わったかを調べる一覧に入れない
            Assert.Equal(["Scenes/a.json","T.cs"],Kit.Files.Select(Item=>Item.Path));
            Assert.Equal(["部品"],Kit.Baked);
            Assert.Equal(["/game/T.cs"],Kit.Sources.Select(Item=>Item.Name));
            //絵は名前だけを持つ
            Assert.Equal(0,Kit.Additional.Single(Item=>Item.Name.EndsWith(".png")).Size);
            //起動の一覧の印は、束の中の dll と合う
            var Start=Encoding.UTF8.GetString(Read(First,Kit.Pages.Single(Item=>Item.Name=="_framework/dotnet.js")));
            foreach(var Name in new[]{"_framework/Game.dll","_framework/AIGameEngine.LiveUpdate.dll"}){
                Assert.Contains("sha256-"+Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Read(First,Kit.Pages.Single(Item=>Item.Name==Name)))),Start.Replace("\\u002B","+"));
            }
            Assert.Contains("\"System.Reflection.Metadata.MetadataUpdater.IsSupported\":true",Start);
        }
        {
            //束だけから、変わったメソッドの違いを作り、束の dll に当てられる
            var Kit=KitIndex.Read(File.ReadAllText(Path.Combine(First,"kit.json")));
            var Game=Read(First,Kit.Pages.Single(Item=>Item.Name=="_framework/Game.dll"));
            var Compiler=KitCompiler.Create(Kit,Item=>Read(First,Item),static _=>[],KitCompiler.KeptResources(Game),
                Name=>SourceText.From(Encoding.UTF8.GetString(Read(First,Kit.Sources.Concat(Kit.Additional).Single(Item=>Item.Name==Name))),Encoding.UTF8),Parallel:false);
            Assert.DoesNotContain(Compiler.Adopt(Game),Item=>Item.IsError);
            Compiler.SetSource("/game/T.cs",SourceText.From(Before.Replace("前","後"),Encoding.UTF8));
            var Made=Compiler.Compile(Quick:true);
            Assert.True(Made.Succeeded,string.Join('\n',Made.Diagnostics));
            Assert.NotNull(Made.Delta);
            var Context=new AssemblyLoadContext("束の試験");
            var Loaded=Context.LoadFromStream(new MemoryStream(Game));
            System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(Loaded,Made.Delta.Metadata,Made.Delta.Code,Made.Delta.Symbols);
            Assert.Equal("後",Loaded.GetType("T")!.GetMethod("Run")!.Invoke(null,null));
            //素材は、全体を作り直しても残る
            Compiler.SetSource("/game/T.cs",SourceText.From(Before+"class U{}",Encoding.UTF8));
            var Whole=Compiler.Compile(Quick:true);
            Assert.Null(Whole.Delta);
            //その後でも、束の版へ戻す編集と、新しい版からの編集の両方を、違いだけで作れる
            Compiler.SetSource("/game/T.cs",SourceText.From(Before.Replace("前","中"),Encoding.UTF8));
            var Back=Compiler.Compile(Quick:true);
            Assert.NotNull(Back.Delta);
            Assert.Same(Game,Back.Assembly);
            Compiler.SetSource("/game/T.cs",SourceText.From(Before.Replace("前","中")+"class U{}",Encoding.UTF8));
            var Next=Compiler.Compile(Quick:true);
            Assert.NotNull(Next.Delta);
            Assert.Same(Whole.Assembly,Next.Assembly);
            using var Picture=new AssemblyLoadContext("全体の試験").LoadFromStream(new MemoryStream(Whole.Assembly)).GetManifestResourceStream("絵")!;
            Assert.Equal(5,Picture.Length);
        }
        {
            //作れない C# からは、前の束も残さない。古い版と取り違えないため
            var Diagnostics=Target.Write(this.Lines("一つ目","class T{int A=>\"\";}"),Path.Combine(this.Root,"一つ目"),this.Engine,Pages,[],First);
            Assert.Contains(Diagnostics,Item=>Item.IsError);
            Assert.False(File.Exists(Path.Combine(First,"kit.json")));
        }
    }
    private string Engine=>Path.Combine(this.Root,"engine");
    private string Make(string Name,string Pages,string Code){
        var Lines=this.Lines(Name,Code);
        var Framework=Directory.CreateDirectory(Path.Combine(Pages,"_framework")).FullName;
        Assert.True(CSharpCompilation.Create("Game",[],[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],new(OutputKind.DynamicallyLinkedLibrary,deterministic:true))
            .Emit(Path.Combine(Framework,"Game.dll"),manifestResources:[new("絵",()=>new MemoryStream([1,2,3,4,5]),isPublic:true)]).Success);
        File.WriteAllText(Path.Combine(Pages,"index.html"),"<script></script>");
        File.WriteAllText(Path.Combine(Framework,"dotnet.js"),"""a/*json-start*/{"resources":{"assembly":[{"virtualPath":"Game.dll","name":"Game.dll","hash":"x"}]},"runtimeConfig":{"runtimeOptions":{"configProperties":{}}}}/*json-end*/b""");
        var To=Path.Combine(this.Root,Name,".cge","browser-kit");
        //コマンドから呼ぶときは、フォルダーの区切りが混ざる
        Assert.DoesNotContain(Target.Write(Lines,Path.Combine(this.Root,Name),this.Engine,Pages.Replace('\\','/'),["部品","ない部品"],To),Item=>Item.IsError);
        return To;
    }
    private string[] Lines(string Name,string Code){
        var Game=Path.Combine(this.Root,Name);
        Directory.CreateDirectory(Path.Combine(Game,"Scenes"));
        Directory.CreateDirectory(Path.Combine(Game,"obj"));
        File.WriteAllText(Path.Combine(Game,"T.cs"),Code);
        File.WriteAllText(Path.Combine(Game,"Scenes","a.json"),"{\"type\":\"部品\"}");
        File.WriteAllText(Path.Combine(Game,".aige.local.props"),Game);
        File.WriteAllText(Path.Combine(Game,"obj","a.editorconfig"),"is_global = true\nbuild_property.ProjectDir = "+Game+"\\\n");
        return ["/target:library","/out:"+Path.Combine(Game,"obj","Game.dll"),"/reference:"+typeof(object).Assembly.Location,"/analyzerconfig:"+Path.Combine(Game,"obj","a.editorconfig"),
            "/additionalfile:"+Path.Combine(Game,"Scenes","a.json"),"/additionalfile:"+Path.Combine(this.Root,"素材","Assets","x.png"),Path.Combine(Game,"T.cs")];
    }
    private static byte[] Read(string Kit,KitEntry Item){
        using var Bin=File.OpenRead(Path.Combine(Kit,"kit.bin"));
        Bin.Position=Item.At;
        var Bytes=new byte[Item.Size];
        Bin.ReadExactly(Bytes);
        if(!Item.Packed){return Bytes;}
        using var Out=new MemoryStream();
        using(var Zip=new GZipStream(new MemoryStream(Bytes),CompressionMode.Decompress)){Zip.CopyTo(Out);}
        return Out.ToArray();
    }
}
