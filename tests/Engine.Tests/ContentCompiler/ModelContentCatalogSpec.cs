using System.Text;
using AIGameEngine.Content;
using AIGameEngine.Content.Models;
using AIGameEngine.ContentCompiler;
using AIGameEngine.Contracts;
using AIGameEngine.Core;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>元のファイルごとに分けた目録の、読み書きと上限を確かめる。</summary>
public sealed class ModelContentCatalogSpec:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-index-").FullName;
    private string IndexPath=>Path.Combine(this.Folder,"content-index.json");
    public void Dispose()=>Directory.Delete(this.Folder,true);

    private static string SourceOf(int Source)=>$"Assets/町/区画{Source:D4}.glb";
    /// <summary>区画ごとに <paramref name="PerSource"/> 件ずつ並んだ目録の項目。</summary>
    private static IEnumerable<ModelContentEntry>Entries(int Sources,int PerSource,byte Version=0)=>Enumerable.Range(0,Sources).SelectMany(Source=>{
        var Asset=new AssetId(StableId.FromName(StableId.Parse("b00b52c8-1e3e-56ed-8f47-c4569aa8ad73"),SourceOf(Source)));
        return Enumerable.Range(0,PerSource).Select(Index=>{
            var Key=new AssetKey(Asset,Index==0?null:SubAssetIdentity.Derive(SubAssetKind.Mesh,"形"+Index));
            var Hash=Hash256.Compute([..BitConverter.GetBytes(Source),..BitConverter.GetBytes(Index),Version]).ToString();
            return new ModelContentEntry(SourceOf(Source),Asset.ToString(),"形"+Index,Index==0?ContentArtifactKind.Model:ContentArtifactKind.Mesh,new AssetUri(Key).ToString(),Hash,Hash,100,false);
        });
    });
    private string[]Parts()=>[..Directory.EnumerateFiles(Path.Combine(this.Folder,"index")).Select(static Item=>Path.GetFileName(Item)).Order(StringComparer.Ordinal)];

    [Fact,Trait("Category","Unit")]public async Task ReadAsync(){
        {
            //町の広さ（320 区画、12 万件）の目録を、書いて読み直せる
            var Index=new ModelContentIndex(Entries(320,375));            var Files=await ModelContentCatalog.WriteAsync(this.IndexPath,Index);            Assert.Equal(321,Files.Length);
            Assert.All(Files,static Item=>Assert.True(File.Exists(Item)));
            var Read=await ModelContentCatalog.ReadAsync(this.IndexPath);
            Assert.Equal(120000,Read.Entries.Length);
            Assert.True(Index.Entries.SequenceEqual(Read.Entries));
        }
        {
            //分ける前の、1 つのファイルの目録も読める
            var Index=new ModelContentIndex(Entries(2,3));
            File.WriteAllBytes(this.IndexPath,Index.Write());
            Assert.StartsWith("{\"Schema\":\"cge-content-index/1\"",File.ReadAllText(this.IndexPath));
            Assert.Equal(Index.Entries.AsEnumerable(),(await ModelContentCatalog.ReadAsync(this.IndexPath)).Entries.AsEnumerable());
            Assert.Equal(Index.Entries.AsEnumerable(),(await ModelContentCatalog.ReadSourceAsync(this.IndexPath,SourceOf(1))).Entries.AsEnumerable());
        }
        {
            //壊れた目録、知らない版は断る
            foreach(var Text in new[]{"","{","[]","{}","{\"Schema\":\"cge-content-index/2\"}","{\"Schema\":\"cge-content-index/2\",\"Sources\":[null]}","{\"Schema\":\"cge-content-index/3\",\"Sources\":[]}"}){
                File.WriteAllText(this.IndexPath,Text,new UTF8Encoding(false));
                await Assert.ThrowsAsync<InvalidDataException>(()=>ModelContentCatalog.ReadAsync(this.IndexPath));
            }
        }
    }

    [Fact,Trait("Category","Unit")]public async Task ReadSourceAsync(){
        {
            //開くモデルの分だけを読む。ほかの区画の目録が無くても開ける
            var Files=await ModelContentCatalog.WriteAsync(this.IndexPath,new(Entries(3,4)));
            File.Delete(Files[0]);
            File.Delete(Files[2]);
            var Index=await ModelContentCatalog.ReadSourceAsync(this.IndexPath,SourceOf(1));
            Assert.Equal(4,Index.Entries.Length);
            Assert.All(Index.Entries,static Entry=>Assert.Equal(SourceOf(1),Entry.SourceUri));
            await Assert.ThrowsAnyAsync<IOException>(()=>ModelContentCatalog.ReadAsync(this.IndexPath));
        }
        {
            //目録に無い元のファイルは、空になる
            Assert.Empty((await ModelContentCatalog.ReadSourceAsync(this.IndexPath,"Assets/無い.glb")).Entries);
        }
        {
            //番地と中身が合わない目録は断る
            var Files=await ModelContentCatalog.WriteAsync(this.IndexPath,new(Entries(2,2)));
            File.Copy(Files[0],Files[1],true);
            await Assert.ThrowsAsync<InvalidDataException>(()=>ModelContentCatalog.ReadSourceAsync(this.IndexPath,SourceOf(1)));
        }
    }

    [Fact,Trait("Category","Unit")]public async Task WriteAsync(){
        {
            //同じ中身なら書き直さない。1 つの区画が変われば、その分と一覧だけを書く
            _=await ModelContentCatalog.WriteAsync(this.IndexPath,new(Entries(3,2)));
            var Before=this.Parts();
            var Old=DateTime.UtcNow.AddDays(-1);
            foreach(var Item in Directory.EnumerateFiles(this.Folder,"*.json",SearchOption.AllDirectories)){File.SetLastWriteTimeUtc(Item,Old);}
            _=await ModelContentCatalog.WriteAsync(this.IndexPath,new(Entries(3,2)));
            Assert.All(Directory.EnumerateFiles(this.Folder,"*.json",SearchOption.AllDirectories),Item=>Assert.Equal(Old,File.GetLastWriteTimeUtc(Item)));
            var Changed=Entries(3,2).Where(static Entry=>Entry.SourceUri!=SourceOf(1)).Concat(Entries(3,2,1).Where(static Entry=>Entry.SourceUri==SourceOf(1)));
            _=await ModelContentCatalog.WriteAsync(this.IndexPath,new(Changed));
            Assert.Single(this.Parts().Except(Before));
            Assert.NotEqual(Old,File.GetLastWriteTimeUtc(this.IndexPath));
        }
        {
            //モデルが 1 つも無い目録
            var Files=await ModelContentCatalog.WriteAsync(this.IndexPath,new([]));
            Assert.Equal(this.IndexPath,Assert.Single(Files));
            Assert.Empty((await ModelContentCatalog.ReadAsync(this.IndexPath)).Entries);
        }
    }

    [Fact,Trait("Category","Unit")]public async Task Limits(){
        {
            //1 つのモデルの中身が多すぎるときは、作り始める前に、種類、今の数、上限を 1 つの文で示して断る
            var Document=ModelArtifactPreparationSpec.Plates(1);
            Document=Document with{Meshes=[..Enumerable.Repeat(Document.Meshes[0],65535)]};
            var Error=Assert.Throws<InvalidDataException>(()=>ModelArtifactPreparation.RequireCount(Document,0));
            Assert.Equal("IMP803: 「Assets/町.glb」から作る中身の数が 65,537 で、上限の 65,536 を超えています。",Error.Message);
            ModelArtifactPreparation.RequireCount(Document with{Meshes=Document.Meshes[..65534]},0);
        }
        {
            //ゲーム全体で多すぎるときも、全部を準備し終える前に止まる。中身は 1 つも作らず、数だけを偽る
            var Prepared=0;
            var One=ModelArtifactPreparation.Prepare(new(StableId.Parse("6e0a7c52-3f0d-4c58-9d0a-5a4d8a1f2b3c")),ModelArtifactPreparationSpec.Plates(1),Hash256.Compute([1]),Hash256.Compute([2]),ModelArtifactPreparation.CurrentToolVersion);
            var Stored=One.Artifacts[0] with{Envelope=[]};
            ModelCompileInput Input(int Number){
                var Uri=SourceOf(Number);
                var Asset=new AssetId(StableId.FromName(StableId.Parse("b00b52c8-1e3e-56ed-8f47-c4569aa8ad73"),Uri));
                return new(Asset,Uri,_=>{
                    Interlocked.Increment(ref Prepared);
                    return Task.FromResult(new PreparedModelSource(Asset,Uri,[..Enumerable.Range(0,65536).Select(Index=>Stored with{Key=new(Asset,SubAssetIdentity.Derive(SubAssetKind.Mesh,"形"+Index)),Name=""})],[],new(Asset,null)));
                });
            }
            var Compiler=new ModelContentCompiler(new ContentAddressedStore(Path.Combine(this.Folder,"out")),Path.Combine(this.Folder,"state.json"),Path.Combine(this.Folder,"out","content-index.json"));
            var Error=await Assert.ThrowsAsync<InvalidDataException>(()=>Compiler.CompileAsync(Enumerable.Range(0,40).Select(Input)));
            Assert.Matches("^IMP803: ゲーム全体のモデルの中身の数が 1,[0-9]{3},[0-9]{3} で、上限の 1,048,576 を超えています。$",Error.Message);
            Assert.InRange(Prepared,17,24);
            Assert.False(File.Exists(Path.Combine(this.Folder,"out","content-index.json")));
        }
    }

    /// <summary>命令として動かしたとき、上限を超えた誤りが、例外の長い表示ではなく 1 行の文になる。</summary>
    [Fact,Trait("Category","Unit")]public async Task Command(){
        var Inputs=Path.Combine(this.Folder,"in.txt");
        File.WriteAllText(Inputs,"");
        var Output=Path.Combine(this.Folder,"out");
        Directory.CreateDirectory(Output);
        File.WriteAllText(Path.Combine(Output,"content-index.json"),"{\"Schema\":\"cge-content-index/3\"}");
        var Original=Console.Error;
        using var Text=new StringWriter();
        int Code;
        try{
            Console.SetError(Text);
            Code=await ModelProjectCommands.RunAsync(["compile-project","--project",this.Folder,"--cook","Cge.dll","--inputs",Inputs,"--out",Output],default);
        }finally{Console.SetError(Original);}
        Assert.Equal(1,Code);
        Assert.Contains("content index",Text.ToString());
        Assert.DoesNotContain("   at ",Text.ToString());
    }
}
