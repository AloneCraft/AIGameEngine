using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Cooking;
using CSharpGameEngine.Import.Gltf;
using CSharpGameEngine.Interchange;
namespace CSharpGameEngine.ContentCompiler.Tests;
public class VrmSpringImportSpec {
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
    private static async Task<(InterchangeDocument Document,ModelSpringBones Springs)>Imported(bool Legacy){
        var Root=Directory.CreateTempSubdirectory("vrm-spring-").FullName;
        try {
            var Source=Path.Combine(Root,"Hair.vrm");
            await File.WriteAllBytesAsync(Source,SpringSample.Build(Legacy));
            var Context=new Context(Root);
            var Read=await new BuiltInGltfImporter().ImportAsync(new ImportRequest(AssetId.Parse("0193a1b2-0000-7000-8000-000000000002"),"Hair.vrm",Source,Root,new Dictionary<string,string>(),Root),Context,default);
            var Result=ModelImportPipeline.Normalize(Read.Document!);
            var Errors=Context.Diagnostics.Concat(Result.Diagnostics).Where(static Value=>Value.Severity==ImportSeverity.Error).Select(static Value=>Value.Code+": "+Value.Message).ToArray();
            Assert.True(Result.Document is not null&&Errors.Length==0,string.Join("\n",Errors));
            var Block=Assert.Single(Result.Document!.RuntimeBlocks,static Block=>Block.Schema==ModelSpringBones.Schema);
            var Model=new ModelData("Hair",[],[],[],[],[],[],[new(Block.Schema,Block.Payload)],default);
            return (Result.Document,ModelSpringBones.Read(Model)!);
        } finally { Directory.Delete(Root,true); }
    }
    /// <summary>ノードから見た位置を、取り込んだ形の世界の位置にする。</summary>
    private static Vector3 World(InterchangeDocument Document,int Node,Vector3 Local){
        for(var Index=Node;Index>=0;Index=Document.Nodes[Index].ParentIndex){ Local=Vector3.Transform(Local,Document.Nodes[Index].Local.ToMatrix()); }
        return Local;
    }
    private static void Same(Vector3 Expected,Vector3 Actual)=>Assert.True(Vector3.Distance(Expected,Actual)<2e-4f,$"{Expected} != {Actual}");
    private static string Name(InterchangeDocument Document,int Node){
        if(Node<0){ return "-"; }
        return Document.Nodes[Node].Name;
    }

    [Theory,InlineData(false),InlineData(true)]public async Task BonesKeepTheirSettingsAndFollowTheirVersion(bool Legacy){
        var (Document,Springs)=await Imported(Legacy);
        var Chain=Springs.Joints.Select(Joint=>Name(Document,Joint.Node)+">"+Name(Document,Joint.Tail)).ToArray();
        // 1.0 は列の最後を先端にだけ使う。0.x は指定した骨から先のすべてが揺れ、最後は 7cm 先を先端にする。
        if(Legacy){
            Assert.Equal(["hair1>hair2","hair2>hairEnd","hairEnd>-"],Chain);
        } else {
            Assert.Equal(["hair1>hair2","hair2>hairEnd"],Chain);
        }
        var First=Springs.Joints[0];
        Assert.Equal(1.5f,First.Stiffness,4);
        Assert.Equal(0.5f,First.Sag,4);
        Assert.Equal(0.3f,First.Drag,4);
        Assert.Equal(0.02f,First.Radius,4);
        Same(SpringSample.Down,First.Direction);
    }
    [Theory,InlineData(false),InlineData(true)]public async Task CollidersSitAtTheSamePlaceInBothVersions(bool Legacy){
        var (Document,Springs)=await Imported(Legacy);
        var Sphere=Springs.Colliders[Springs.Joints[0].Colliders[0]];
        Assert.Equal("spine",Name(Document,Sphere.Node));
        Assert.Equal(0.1f,Sphere.Radius,4);
        Assert.Equal(Sphere.Offset,Sphere.Tail);
        Same(new Vector3(0f,1.3f,0f)+SpringSample.Sphere,World(Document,Sphere.Node,Sphere.Offset));
        if(!Legacy){
            var Capsule=Springs.Colliders[Springs.Joints[0].Colliders[1]];
            Assert.Equal("hips",Name(Document,Capsule.Node));
            Same(new(0f,1f,0f),World(Document,Capsule.Node,Capsule.Offset));
            Same(new Vector3(0f,1f,0f)+SpringSample.Capsule,World(Document,Capsule.Node,Capsule.Tail));
        }
        // 後ろへ伸びる髪は、前が +Z なので -Z にある。
        var End=Document.Nodes.Select((Node,Index)=>(Node.Name,Index)).Single(static Value=>Value.Name=="hairEnd").Index;
        Same(new(0f,1.7f,-0.5f),World(Document,End,Vector3.Zero));
    }
    [Theory,InlineData(false),InlineData(true)]public async Task SwayingAndColliderBonesAreJointsAndTheHumanoidStillPointsAtItsBones(bool Legacy){
        var (Document,_)=await Imported(Legacy);
        var Skeleton=Assert.Single(Document.Skeletons);
        var Names=Skeleton.JointNodes.Select(Node=>Document.Nodes[Node].Name).ToArray();
        foreach(var Bone in (string[])["hair1","hair2","hairEnd","spine","hips"]){ Assert.Contains(Bone,Names); }
        var Avatar=Assert.Single(Document.Rig.Avatars);
        foreach(var Bone in Avatar.Bones){
            var Expected=Bone.Bone switch{ HumanoidBone.Hips=>"hips",HumanoidBone.Spine=>"spine",HumanoidBone.Head=>"head",HumanoidBone.LeftEye=>"leftEye",_=>"thumb" };
            Assert.Equal(Expected,Names[Bone.JointIndex]);
        }
    }
    [Theory,InlineData(false,"Hair.vrm"),InlineData(true,"HairLegacy.vrm")]public void TheProbeUsesTheseSamples(bool Legacy,string FileName){
        var Path=System.IO.Path.Combine(AppContext.BaseDirectory,"..","..","..","..","SpringBoneProbe","Assets",FileName);
        var Bytes=SpringSample.Build(Legacy);
        if(Environment.GetEnvironmentVariable("VRM_WRITE_SAMPLES")=="1"){ File.WriteAllBytes(Path,Bytes); }
        Assert.Equal(Bytes,File.ReadAllBytes(Path));
    }
}
