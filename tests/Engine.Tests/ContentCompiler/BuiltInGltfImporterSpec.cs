using System.Text;
using AIGameEngine.Contracts;
using AIGameEngine.Cooking;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Interchange;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>glTF の <c>extras</c> に書いた動きの合図と床の格子が、取り込みで残ることを確かめる。</summary>
public sealed class BuiltInGltfImporterSpec:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-gltf-").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);

    /// <summary>取り込み役が使う分だけの受け口。</summary>
    private sealed class Context:IImportContext{
        public readonly List<ImportDiagnostic>Reported=[];
        public required string Folder{get;init;}
        public IReadOnlyDictionary<string,string>Options{get;}=new Dictionary<string,string>();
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

    /// <summary>三角形 1 枚を、2 つの材質で持つ形。<paramref name="Names"/> ごとに 1 つずつ置く。</summary>
    private async Task<(InterchangeDocument Source,ModelImportPipelineResult Normalized)>ImportParts(params string?[]Names){
        var Bytes=new float[]{0,0,0,1,0,0,0,1,0}.SelectMany(BitConverter.GetBytes).ToArray();
        string Node(string? Name,int Index)=>"{"+(Name is null?"":$"\"name\":\"{Name}\",")+$"\"mesh\":{Index}}}";
        string Shape(int Index)=>$"{{\"name\":\"形{Index}\",\"primitives\":[{{\"attributes\":{{\"POSITION\":0}},\"material\":0}},{{\"attributes\":{{\"POSITION\":0}},\"material\":1}}]}}";
        var Text="""
        {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[@ROOTS@]}],"nodes":[@NODES@],"meshes":[@MESHES@],"materials":[{"name":"壁"},{"name":"窓"}],
         "buffers":[{"byteLength":36,"uri":"data:application/octet-stream;base64,@DATA@"}],"bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36}],
         "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]}]}
        """.Replace("@ROOTS@",string.Join(',',Enumerable.Range(0,Names.Length))).Replace("@NODES@",string.Join(',',Names.Select(Node)))
            .Replace("@MESHES@",string.Join(',',Enumerable.Range(0,Names.Length).Select(Shape))).Replace("@DATA@",Convert.ToBase64String(Bytes));
        File.WriteAllText(Path.Combine(this.Folder,"parts.gltf"),Text,new UTF8Encoding(false));
        var Context=new Context{Folder=this.Folder};
        var Result=await new BuiltInGltfImporter().ImportAsync(new(default,"parts.gltf",Path.Combine(this.Folder,"parts.gltf"),this.Folder,Context.Options,this.Folder),Context,CancellationToken.None);
        return (Result.Document!,ModelImportPipeline.Normalize(Result.Document!));
    }

    [Fact]public async Task ImportAsync(){
        {
            //材質を 2 つ以上持つ形から作る子に、親の名前を付ける。自分で付けた名前を、自分で重なりとして知らせない
            var (_,Normalized)=await this.ImportParts("家","塀","門");
            Assert.Equal(["家","家/primitive0","家/primitive1","塀","塀/primitive0","塀/primitive1","門","門/primitive0","門/primitive1"],Normalized.Document!.Nodes.Select(static Node=>Node.Name));
            Assert.DoesNotContain(Normalized.Diagnostics,static Diagnostic=>Diagnostic.Code=="IMP151");
        }
        {
            //元のファイルで親の名前が重なるか無いときは、親の分だけを知らせ、子の分は知らせない
            var (_,Normalized)=await this.ImportParts("家","家",null,null);
            Assert.Equal(["家","家/primitive0","家/primitive1","家~2","家~2/primitive0","家~2/primitive1"],Normalized.Document!.Nodes.Take(6).Select(static Node=>Node.Name));
            Assert.Equal("Disambiguated node '家' as '家~2'.",Assert.Single(Normalized.Diagnostics,static Diagnostic=>Diagnostic.Code=="IMP151").Message);
            Assert.Equal(2,Normalized.Diagnostics.Count(static Diagnostic=>Diagnostic.Code=="IMP150"));
        }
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

    /// <summary>変換の後の接線は、元のファイルに接線があっても無くても、法線の画像の決まりに合う。</summary>
    [Theory,InlineData(false,false),InlineData(true,false),InlineData(false,true),InlineData(true,true)]
    public async Task NormalizedTangents(bool Mirrored,bool HasTangents){
        var Source=Path.Combine(this.Folder,"p.gltf");
        File.WriteAllText(Source,MeshTangentSpec.Gltf(Mirrored,HasTangents),new UTF8Encoding(false));
        var Context=new Context{Folder=this.Folder};
        var Result=await new BuiltInGltfImporter().ImportAsync(new(default,"p.gltf",Source,this.Folder,Context.Options,this.Folder),Context,CancellationToken.None);
        var Mesh=Assert.Single(ModelImportPipeline.Normalize(Result.Document!).Document!.Meshes);
        MeshTangentSpec.AssertFrame(Mesh.Vertices.Positions,Mesh.Vertices.Normals,Mesh.Vertices.Tangents,Mesh.Vertices.TexCoords[0],Mesh.Indices);
    }

    [Fact]public void SanitizeGlbIfNeededFixesZeroBufferViewAndLowIor(){
        static byte[] BuildGlb(string Json,byte[] Bin){
            var JsonBytes=Encoding.UTF8.GetBytes(Json);
            var JsonPad=(4-(JsonBytes.Length%4))%4;
            var JsonLen=JsonBytes.Length+JsonPad;
            var Total=12+8+JsonLen+8+Bin.Length;
            var Out=new byte[Total];
            BitConverter.GetBytes(0x46546C67u).CopyTo(Out,0);
            BitConverter.GetBytes(2u).CopyTo(Out,4);
            BitConverter.GetBytes((uint)Total).CopyTo(Out,8);
            BitConverter.GetBytes((uint)JsonLen).CopyTo(Out,12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(Out,16);
            JsonBytes.CopyTo(Out,20);
            for(var I=0;I<JsonPad;I++){Out[20+JsonBytes.Length+I]=0x20;}
            var BinPos=20+JsonLen;
            BitConverter.GetBytes((uint)Bin.Length).CopyTo(Out,BinPos);
            BitConverter.GetBytes(0x004E4942u).CopyTo(Out,BinPos+4);
            Bin.CopyTo(Out,BinPos+8);
            return Out;
        }
        var Normal=BuildGlb("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":4}],"bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":4}]}""",new byte[4]);
        Assert.Same(Normal,BuiltInGltfImporter.SanitizeGlbIfNeeded(Normal));

        var Broken=BuildGlb("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":4}],"bufferViews":[{"buffer":0,"byteOffset":4,"byteLength":0}],"accessors":[{"bufferView":0,"count":0,"type":"VEC3","componentType":5126}],"materials":[{"extensions":{"KHR_materials_ior":{"ior":0.9}}}]}""",new byte[4]);
        var Fixed=BuiltInGltfImporter.SanitizeGlbIfNeeded(Broken);
        Assert.NotSame(Broken,Fixed);
        var FixedJsonLen=BitConverter.ToInt32(Fixed,12);
        var FixedJson=Encoding.UTF8.GetString(Fixed,20,FixedJsonLen).TrimEnd();
        Assert.Contains("\"byteLength\":16",FixedJson);
        Assert.Contains("\"byteLength\":20",FixedJson);
        Assert.Contains("\"count\":1",FixedJson);
        Assert.Contains("\"ior\":1",FixedJson);
        Assert.Equal(20,BitConverter.ToInt32(Fixed,20+FixedJsonLen));
    }
}
