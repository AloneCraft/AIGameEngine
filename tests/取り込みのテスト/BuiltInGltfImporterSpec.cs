using System.Text;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Cooking;
using CSharpGameEngine.Import.Gltf;
using CSharpGameEngine.Interchange;

namespace CSharpGameEngine.ContentCompiler.Tests;

/// <summary>glTF の <c>extras</c> に書いた動きの合図と床の格子が、取り込みで残ることを確かめる。</summary>
public sealed class BuiltInGltfImporterSpec:IDisposable {
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-gltf-").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);

    /// <summary>取り込み役が使う分だけの受け口。</summary>
    private sealed class Context:IImportContext {
        public readonly List<ImportDiagnostic>Reported=[];
        public required string Folder { get;init; }
        public IReadOnlyDictionary<string,string>Options { get; }=new Dictionary<string,string>();
        public void Report(ImportDiagnostic Diagnostic)=>this.Reported.Add(Diagnostic);
        public Stream OpenRead(string ProjectRelativePath)=>File.OpenRead(Path.Combine(this.Folder,ProjectRelativePath));
        public bool TryOpenRead(string ProjectRelativePath,out Stream?Stream)=>throw new NotSupportedException();
        public void RecordDependency(string ProjectRelativePath){}
        public string StageArchive(string ProjectRelativePath,ArchiveLimits Limits)=>throw new NotSupportedException();
        public IProgress<ImportProgress>Progress=>throw new NotSupportedException();
        public ValueTask<InterchangeDocument>ImportNestedAsync(string ScratchRelativePath,string ImporterIdentity,IReadOnlyDictionary<string,string>Options,CancellationToken CancellationToken)=>throw new NotSupportedException();
        public ValueTask<InterchangeDocument>ImportNestedAsync(string ScratchRelativePath,string ImporterIdentity,IReadOnlyDictionary<string,string>Options,InterchangeSpace?SpaceOverride,CancellationToken CancellationToken)=>throw new NotSupportedException();
        public ExternalTool?ResolveTool(string ToolId,string VersionRange)=>throw new NotSupportedException();
        public ValueTask<ExternalProcessResult>RunToolAsync(ExternalProcessRequest Request,CancellationToken CancellationToken)=>throw new NotSupportedException();
        public IReadOnlyList<HumanoidProfile>HumanoidProfiles=>[];
        public IReadOnlyList<ExporterProfile>ExporterProfiles=>[];
    }

    /// <summary>1 つの点が 1 秒で動く glTF。<paramref name="Extras"/> は動きに付ける JSON。</summary>
    private async Task<(InterchangeAnimationClip Clip,Context Context)>Import(string Extras){
        var Bytes=new byte[32];
        new float[]{0,1,0,0,0,0,1,0}.SelectMany(BitConverter.GetBytes).ToArray().CopyTo(Bytes,0);
        var Text="""
        {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"点"}],
         "buffers":[{"byteLength":32,"uri":"data:application/octet-stream;base64,@DATA@"}],
         "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":8},{"buffer":0,"byteOffset":8,"byteLength":24}],
         "accessors":[{"bufferView":0,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[1]},{"bufferView":1,"componentType":5126,"count":2,"type":"VEC3"}],
         "animations":[{"name":"動き","samplers":[{"input":0,"output":1}],"channels":[{"sampler":0,"target":{"node":0,"path":"translation"}}]@EXTRAS@}]}
        """.Replace("@DATA@",Convert.ToBase64String(Bytes)).Replace("@EXTRAS@",Extras);
        File.WriteAllText(Path.Combine(this.Folder,"a.gltf"),Text,new UTF8Encoding(false));
        var Context=new Context{Folder=this.Folder};
        var Result=await new BuiltInGltfImporter().ImportAsync(new(default,"a.gltf",Path.Combine(this.Folder,"a.gltf"),this.Folder,Context.Options,this.Folder),Context,CancellationToken.None);
        return (Result.Document!.Clips.Single(),Context);
    }

    /// <summary>素材を 1 つ持つ glTF。<paramref name="Key"/> は床の格子を書く extras の名前。</summary>
    private async Task<InterchangeMaterial>ImportGrid(string Key){
        File.WriteAllText(Path.Combine(this.Folder,"m.gltf"),"""
        {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"点"}],"materials":[{"name":"床","extras":{"@KEY@":{"gridSizeMeters":1,"subGridDivisions":5,"wireHalfWidth":0.01,"gridColor":[1,1,1],"subGridColor":[0.5,0.5,0.5]}}}]}
        """.Replace("@KEY@",Key),new UTF8Encoding(false));
        var Context=new Context{Folder=this.Folder};
        var Result=await new BuiltInGltfImporter().ImportAsync(new(default,"m.gltf",Path.Combine(this.Folder,"m.gltf"),this.Folder,Context.Options,this.Folder),Context,CancellationToken.None);
        return Result.Document!.Materials.Single();
    }

    [Fact]public async Task ImportAsync(){
        {
            //床の格子は、エンジンの名前でも、前の名前でも読む
            foreach(var Key in new[]{"CGE_world_grid","AIGE_world_grid"}){
                Assert.Contains((await this.ImportGrid(Key)).Blocks,static Block=>Block.Schema=="cge.world-grid/1");
            }
            Assert.DoesNotContain((await this.ImportGrid("world_grid")).Blocks,static Block=>Block.Schema=="cge.world-grid/1");
        }
        {
            //合図を時刻の順に読む。付け足しの文字は省ける
            var (Clip,_)=await this.Import(""","extras":{"events":[{"time":0.75,"name":"当たり","payload":"右"},{"time":0.25,"name":"足音"}]}""");
            Assert.Equal([new InterchangeAnimationEvent(0.25f,"足音",""),new InterchangeAnimationEvent(0.75f,"当たり","右")],Clip.Events.ToArray());
        }
        {
            //合図が無い
            var (Clip,Context)=await this.Import("");
            Assert.Empty(Clip.Events);
            Assert.DoesNotContain(Context.Reported,static Diagnostic=>Diagnostic.Code=="IMP145");
        }
        {
            //時刻や名前が欠けた合図は捨てて、知らせる
            var (Clip,Context)=await this.Import(""","extras":{"events":[{"name":"時刻なし"},{"time":0.5},{"time":-1,"name":"前"},{"time":"0.5","name":"文字"},3,{"time":0.5,"name":"残る"}]}""");
            Assert.Equal([new InterchangeAnimationEvent(0.5f,"残る","")],Clip.Events.ToArray());
            Assert.Contains(Context.Reported,static Diagnostic=>Diagnostic.Code=="IMP145");
        }
    }
}
