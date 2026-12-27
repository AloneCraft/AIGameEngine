using System.Numerics;
using CSharpGameEngine.Content;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Cooking;
using CSharpGameEngine.Import.Gltf;
using CSharpGameEngine.Import.Models;
using CSharpGameEngine.Interchange;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.ContentCompiler.Tests;
public class VrmImportSpec {
    private sealed class Context(string Root):IImportContext {
        internal List<ImportDiagnostic>Diagnostics{ get;}=[];
        public IReadOnlyDictionary<string,string>Options{ get;} =new Dictionary<string,string>();
        public IProgress<ImportProgress>Progress{ get;} =new Progress<ImportProgress>();
        public IReadOnlyList<HumanoidProfile>HumanoidProfiles=>[];
        public IReadOnlyList<ExporterProfile>ExporterProfiles=>[];
        public void Report(ImportDiagnostic Diagnostic)=>this.Diagnostics.Add(Diagnostic);
        public Stream OpenRead(string Path)=>File.OpenRead(System.IO.Path.Combine(Root,Path));
        public bool TryOpenRead(string Path,out Stream?Stream){
            Stream=null;
            if(!File.Exists(System.IO.Path.Combine(Root,Path))){ return false; }
            Stream=this.OpenRead(Path);
            return true;
        }
        public void RecordDependency(string Path){ }
        public string StageArchive(string Path,ArchiveLimits Limits)=>throw new NotSupportedException();
        public ExternalTool?ResolveTool(string ToolId,string VersionRange)=>null;
        public ValueTask<ExternalProcessResult>RunToolAsync(ExternalProcessRequest Request,CancellationToken CancellationToken)=>throw new NotSupportedException();
        public ValueTask<InterchangeDocument>ImportNestedAsync(string Path,string Identity,IReadOnlyDictionary<string,string>Options,CancellationToken CancellationToken)=>throw new NotSupportedException();
        public ValueTask<InterchangeDocument>ImportNestedAsync(string Path,string Identity,IReadOnlyDictionary<string,string>Options,InterchangeSpace?Space,CancellationToken CancellationToken)=>throw new NotSupportedException();
    }
    /// <summary>取り込みのツールと同じ順に、読み、宣言された利用条件を当て、エンジンの形にする。</summary>
    private static async Task<(InterchangeDocument?Document,string[]Errors)>Import(byte[]Bytes,Dictionary<string,string>?Options=null){
        var Root=Directory.CreateTempSubdirectory("vrm-spec-").FullName;
        try {
            var Source=Path.Combine(Root,"Avatar.vrm");
            await File.WriteAllBytesAsync(Source,Bytes);
            var Context=new Context(Root);
            var Importer=new BuiltInGltfImporter();
            var Read=await Importer.ImportAsync(new ImportRequest(AssetId.Parse("0193a1b2-0000-7000-8000-000000000001"),"Avatar.vrm",Source,Root,Options??[],Root),Context,default);
            var Document=ModelImportPipeline.ApplyDeclaredLicense(Read.Document!,Options??[]);
            var Result=ModelImportPipeline.Normalize(Document);
            var Errors=Context.Diagnostics.Concat(Result.Diagnostics).Where(static Value=>Value.Severity==ImportSeverity.Error).Select(static Value=>Value.Code+": "+Value.Message).ToArray();
            return (Result.Document,Errors);
        } finally { Directory.Delete(Root,true); }
    }
    private static async Task<InterchangeDocument>Imported(bool Legacy){
        var (Document,Errors)=await Import(new VrmSample(Legacy).Build());
        Assert.True(Document is not null&&Errors.Length==0,string.Join("\n",Errors));
        return Document!;
    }
    private static InterchangeMesh Mesh(InterchangeDocument Document,string Name)=>Document.Meshes.SingleOrDefault(Mesh=>Mesh.Name==Name||Mesh.Name.StartsWith(Name+".",StringComparison.Ordinal))??throw new InvalidOperationException("meshes: "+string.Join(", ",Document.Meshes.Select(static Mesh=>Mesh.Name)));
    private static void Same(Vector3 Expected,Vector3 Actual)=>Assert.True(Vector3.Distance(Expected,Actual)<2e-4f,$"{Expected} != {Actual}");
    /// <summary>glTF の向きから、エンジンの座標へ。前は +Z、左は -X。</summary>
    private static Vector3 Engine(Vector3 Value)=>new(-Value.X,Value.Y,Value.Z);

    [Theory,InlineData(false),InlineData(true)]public async Task BothVersionsFaceForwardWithTheFaceWhereTheBonesAre(bool Legacy){
        var Document=await Imported(Legacy);
        var Body=Mesh(Document,"Body/0").Vertices.Positions;
        for(var Index=0;Index<VrmSample.Body.Length;Index++){ Same(Engine(VrmSample.Body[Index]),Body[Index]); }
        // 顔は、結び付けた姿勢ではなく、骨の今の姿勢の所にある。
        var Face=Mesh(Document,"Face/0");
        for(var Index=0;Index<VrmSample.Face.Length;Index++){ Same(Engine(VrmSample.Head+VrmSample.Face[Index]),Face.Vertices.Positions[Index]); }
        Same(Engine(Vector3.UnitZ),Face.Vertices.Normals[0]);
        var Eye=Mesh(Document,"Face/1").Vertices.Positions;
        Same(Engine(VrmSample.Head+VrmSample.Eye[2]),Eye[2]);
    }
    [Theory,InlineData(false),InlineData(true)]public async Task SkinsWithDifferentRootsBecomeOneAndBonesNoSkinUsesAreKept(bool Legacy){
        var Document=await Imported(Legacy);
        Assert.Single(Document.Skins);
        var Skeleton=Assert.Single(Document.Skeletons);
        var Names=Skeleton.JointNodes.Select(Node=>Document.Nodes[Node].Name).ToArray();
        foreach(var Name in (string[])["hips","spine","head","leftEye","thumb"]){ Assert.Contains(Name,Names); }
        // 頂点が使う関節は、元と同じ骨を指したまま。
        var Skin=Document.Skins[0];
        string Bone(string Mesh,int Vertex)=>Names[Skin.JointMap[VrmImportSpec.Mesh(Document,Mesh).Vertices.Influences!.Joints[Vertex*VrmImportSpec.Mesh(Document,Mesh).Vertices.Influences!.PerVertex]]];
        Assert.Equal("hips",Bone("Body/0",0));
        Assert.Equal("spine",Bone("Body/0",3));
        Assert.Equal("head",Bone("Face/0",0));
    }
    [Theory,InlineData(false),InlineData(true)]public async Task ExpressionsBecomeNamedMorphTargets(bool Legacy){
        var Document=await Imported(Legacy);
        var Face=Mesh(Document,"Face/0");
        var Names=Face.MorphTargets.Select(static Morph=>Morph.Name).ToArray();
        Assert.Contains("mouthOpen",Names);
        Assert.Contains("happy",Names);
        Assert.Contains("aa",Names);
        Assert.DoesNotContain("neutral",Names);
        Assert.Equal(Names.Length,Names.Distinct().Count());
        Vector3 Moved(string Mesh,string Name,int Vertex){
            var Morph=VrmImportSpec.Mesh(Document,Mesh).MorphTargets.Single(Morph=>Morph.Name==Name);
            var Index=Morph.SparseVertices.Length==0?Vertex:Morph.SparseVertices.IndexOf(Vertex);
            if(Index<0){ return Vector3.Zero; }
            return Morph.PositionDeltas[Index];
        }
        Same(new(0f,-0.02f,0f),Moved("Face/0","happy",1));
        Same(Engine(new(0f,-0.02f,0.01f)),Moved("Face/0","happy",2));
        Same(new(0f,-0.04f,0f),Moved("Face/0","aa",1));
        Same(new(0f,-0.05f,0f),Moved("Face/1","happy",2));
        // 元の形の差分と同じ名前の表情は、表情が名前を持ち、元の差分は名前を変える。
        Same(Engine(new(0f,-0.01f,0.005f)),Moved("Face/0","eyeClose",2));
        Same(Engine(new(0f,-0.02f,0.01f)),Moved("Face/0","eyeClose~shape",2));
    }
    [Theory,InlineData(false),InlineData(true)]public async Task HumanoidBonesPointAtTheirJoints(bool Legacy){
        var Document=await Imported(Legacy);
        var Avatar=Assert.Single(Document.Rig.Avatars);
        var Skeleton=Document.Skeletons[Avatar.SkeletonIndex];
        var Bones=Avatar.Bones.ToDictionary(static Bone=>Bone.Bone,Bone=>Document.Nodes[Skeleton.JointNodes[Bone.JointIndex]].Name);
        Assert.Equal("hips",Bones[HumanoidBone.Hips]);
        Assert.Equal("head",Bones[HumanoidBone.Head]);
        Assert.Equal("leftEye",Bones[HumanoidBone.LeftEye]);
        Assert.Equal("thumb",Bones[HumanoidBone.LeftThumbMetacarpal]);
        Assert.InRange(Avatar.HipsHeightMeters,0.999f,1.001f);
    }
    [Fact]public async Task LicenseFollowsTheModelAndADeclarationOverridesIt(){
        {
            //1.0 の利用条件を写す
            var License=(await Imported(false)).Provenance.License;
            Assert.Equal("VRM-1.0",License.Kind);
            Assert.False(License.Confirmed);
            Assert.Equal("tester",License.Credit);
            Assert.Contains("RedistributionProhibited",License.Restrictions);
            Assert.DoesNotContain("ModificationProhibited",License.Restrictions);
            Assert.DoesNotContain("NonCommercial",License.Restrictions);
        }
        {
            //0.x の利用条件を写す
            var License=(await Imported(true)).Provenance.License;
            Assert.Equal("VRM-0:CC_BY",License.Kind);
            Assert.Equal("tester",License.Credit);
            Assert.DoesNotContain("ModificationProhibited",License.Restrictions);
        }
        {
            //改変を禁止するモデルは、骨への結び直しが必要なら取り込まない
            foreach(var Sample in (VrmSample[])[new(false){ Modification="prohibited" },new(false){ Modification=null },new(true){ LicenseName="CC_BY_ND" }]){
                var (_,Errors)=await Import(Sample.Build());
                Assert.Contains(Errors,static Error=>Error.StartsWith("IMP705",StringComparison.Ordinal));
            }
        }
        {
            //権利があると .meta に書けば取り込む
            var (Document,Errors)=await Import(new VrmSample(false){ Modification="prohibited" }.Build(),new(){ [ImportOptions.LicenseKind]="Own",[ImportOptions.LicenseConfirmed]="true" });
            Assert.True(Document is not null&&Errors.Length==0,string.Join("\n",Errors));
            Assert.Equal("Own",Document!.Provenance.License.Kind);
        }
    }
    [Theory,InlineData(false),InlineData(true)]public async Task MaterialsKeepTransparencySidesAndToonShading(bool Legacy){
        var Document=await Imported(Legacy);
        StageImportedLook?Look(string Name)=>ModelToonBlock.Look(Document.Materials.Single(Material=>Material.Name==Name));
        var Cloth=Look("cloth")!;
        Assert.Equal(StageSurfaceBlend.Masked,Cloth.Blend);
        Assert.Equal(0.4f,Cloth.MaskThreshold,4);
        Assert.True(Cloth.TwoSided);
        var Toon=Cloth.Toon!;
        Assert.Equal(0.002f,Toon.OutlineWidthMeters,5);
        if(Legacy){
            // 0.x は影の境目の下端と上端で書く。色は sRGB。
            Assert.Equal(0f,Toon.ShadowEdge,4);
            Assert.Equal(0.12f,Toon.Blur,4);
            Assert.Equal(0.214f,Toon.ShadowColor.X,3);
            Assert.Equal(0.1f,Look("face")!.Toon!.ShadowEdge,4);
        } else {
            Assert.Equal(0.2f,Toon.ShadowEdge,4);
            Assert.Equal(0.2f,Toon.Blur,4);
            Assert.Equal(0.5f,Toon.ShadowColor.X,4);
            Assert.Equal(0.1f,Toon.OutlineColor.X,4);
        }
        // 奥行きを書く半透明は抜き、書かない半透明は半透明。照明を受けない材質は金属にしない。
        Assert.Equal(StageSurfaceBlend.Masked,Look("face")!.Blend);
        Assert.Equal(StageSurfaceBlend.Translucent,Look("eye")!.Blend);
        var Eye=Document.Materials.Single(static Material=>Material.Name=="eye");
        Assert.Equal(0f,Eye.MetallicFactor);
    }
    [Fact]public void ALookSurvivesTheCookedMaterialAndPlainMaterialsDoNotChange(){
        var Provenance=new ArtifactProvenance("test","Avatar.vrm",Hash256.Compute([1]),"cge.gltf",Hash256.Compute([2]));
        var Texture=new AssetArtifactReference(new(AssetId.Parse("0193a1b2-0000-7000-8000-000000000001"),null),Hash256.Compute([3]));
        var Plain=new RenderMaterialArtifactDefinition(Vector4.One,0.5f,0f,Vector3.Zero,1f,Texture,Texture,Texture,Texture);
        var Envelope=RenderArtifactCodec.CreateMaterialEnvelope(Provenance,Plain);
        Assert.Null(RenderArtifactCodec.ReadMaterialDefinition(Envelope).Look);
        var Look=new StageImportedLook(StageSurfaceBlend.Masked,0.4f,true,new(0.2f,0.1f,new(0.5f,0.4f,0.3f),0.002f,new(0.1f,0f,0f)));
        var Styled=RenderArtifactCodec.CreateMaterialEnvelope(Provenance,Plain with { Look=Look });
        Assert.Equal(Look,RenderArtifactCodec.ReadMaterialDefinition(Styled).Look);
        Assert.Equal(Envelope.Length+48,Styled.Length);
    }
    [Theory,InlineData(false,"Avatar.vrm"),InlineData(true,"Legacy.vrm")]public void TheProbeUsesTheseSamples(bool Legacy,string Name){
        var Path=System.IO.Path.Combine(AppContext.BaseDirectory,"..","..","..","..","VrmProbe","Assets",Name);
        var Bytes=new VrmSample(Legacy).Build();
        if(Environment.GetEnvironmentVariable("VRM_WRITE_SAMPLES")=="1"){ File.WriteAllBytes(Path,Bytes); }
        Assert.Equal(Bytes,File.ReadAllBytes(Path));
    }
}
