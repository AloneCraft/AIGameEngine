using System.Numerics;
using AIGameEngine.Content;
using AIGameEngine.ContentCompiler;
using AIGameEngine.Contracts;
using AIGameEngine.Core;
using AIGameEngine.Interchange;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>取り込んだモデルを中身に分ける処理の、手間の増え方と、依存先の検査を確かめる。</summary>
public sealed class ModelArtifactPreparationSpec{
    private static readonly AssetId Asset=new(StableId.Parse("6e0a7c52-3f0d-4c58-9d0a-5a4d8a1f2b3c"));
    private static readonly Hash256 Source=Hash256.Compute([1]);
    private static readonly Hash256 Options=Hash256.Compute([2]);
    private const string Uri="Assets/町.glb";

    /// <summary>板 1 枚の形を <paramref name="Count"/> 個持つモデル。</summary>
    internal static InterchangeDocument Plates(int Count)=>new(){
        Space=new(InterchangeSpaceState.Engine,SourceConvention.Unity,1f,AssetFacing.Unknown,ReferencePoseKind.Unknown,UvOrigin.TopLeft,default,string.Empty),
        Provenance=new(Uri,"試験",string.Empty,[],new("Unknown",false,string.Empty,string.Empty,[])),
        Meshes=[..Enumerable.Range(0,Count).Select(static Index=>new InterchangeMesh("板"+Index,
            new(3,[Vector3.Zero,Vector3.UnitX,Vector3.UnitZ],[Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],[new(1,0,0,1),new(1,0,0,1),new(1,0,0,1)],[],[],null,[]),
            [0,2,1],[new(0,3,-1)],[-1],[],new(Vector3.Zero,new(1,0,1))))]
    };

    private static PreparedModelSource Make(int Count,IEnumerable<PreparedModelArtifact>?Resources=null)=>
        ModelArtifactPreparation.Prepare(Asset,Plates(Count),Source,Options,ModelArtifactPreparation.CurrentToolVersion,Resources);

    [Fact,Trait("Category","Unit")]public void Prepare(){
        {
            //形の数が 4 倍になったとき、手間は 4 倍前後で済む。依存先ごとに目録を読み直すと、16 倍に近づく。時間は揺れるので、確保した量で比べる
            static long Cost(int Count){
                var Before=GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(Count+2,Make(Count).Artifacts.Length);
                return GC.GetAllocatedBytesForCurrentThread()-Before;
            }
            _=Cost(10);
            var Small=Cost(1000);
            var Large=Cost(4000);
            Assert.True(Large<Small*5,$"1,000 個で {Small:N0} バイト、4,000 個で {Large:N0} バイト");
        }
        {
            //依存先が無い中身は、断る
            var Missing=new AssetArtifactReference(new(Asset,SubAssetIdentity.Derive(SubAssetKind.Texture,"無い")),Hash256.Compute([3]));
            var Provenance=new ArtifactProvenance(ModelArtifactPreparation.CurrentToolVersion,Uri,Source,"試験",Options);
            var Broken=ModelArtifactPreparation.Validate(new(Asset,SubAssetIdentity.Derive(SubAssetKind.Material,"材質")),"材質",
                ContentArtifactCodec.Write(new(ContentArtifactKind.Material,Provenance,[Missing],[1])),Provenance);
            Assert.Equal("IMP902: prepared dependency is missing.",Assert.Throws<InvalidDataException>(()=>Make(1,[Broken])).Message);
        }
        {
            //名前は合っていても、中身の違う依存先は断る
            var Provenance=new ArtifactProvenance(ModelArtifactPreparation.CurrentToolVersion,Uri,Source,"試験",Options);
            PreparedModelArtifact Resource(SubAssetKind Kind,ContentArtifactKind Content,string Name,AssetArtifactReference[]Dependencies,byte Payload)=>
                ModelArtifactPreparation.Validate(new(Asset,SubAssetIdentity.Derive(Kind,Name)),Name,ContentArtifactCodec.Write(new(Content,Provenance,Dependencies,[Payload])),Provenance);
            var Texture=Resource(SubAssetKind.Texture,ContentArtifactKind.Texture,"絵",[],1);
            var Other=Resource(SubAssetKind.Texture,ContentArtifactKind.Texture,"絵",[],2);
            var Material=Resource(SubAssetKind.Material,ContentArtifactKind.Material,"材質",[Other.Reference],1);
            Assert.Equal("IMP902: prepared dependency hash is inconsistent.",Assert.Throws<InvalidDataException>(()=>Make(1,[Texture,Material])).Message);
        }
    }
}
