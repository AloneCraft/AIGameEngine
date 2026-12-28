using System.Text;
using AIGameEngine.Contracts;
using Fixed128=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q64_64>;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Entities.Tests;
/// <summary>既にある部品の保存の形が変わらないか。正解は、固定小数点の並びに対応する前のコード（ee45f57）が書いた値。</summary>
public sealed class SnapshotFormatSpec {
    private static readonly WorldCellId Cell=WorldCellId.Parse("30000000-0000-5000-8000-000000000001");
    private static readonly PersistentEntityId Persistent=PersistentEntityId.Parse("40000000-0000-5000-8000-000000000001");
    [Fact,Trait("Category","Unit")]public void ExistingComponentsKeepTheirArchetypeKeysAndPayloads(){
        {
            //単精度の部品
            World World=new();
            World.AttachToCell(Cell,Persistent,World.Create(new Position{X=1.25f,Y=-2f,Z=3f},new Velocity{X=0.1f}));
            AssertSaved(World,"05ecaa8c43e277462b3ffb05c53ca27d4220cd13565ad274159e0c0cd0eee6e4","""
                AIGameEngine.Entities.Tests.Position {"X":"1.25","Y":"-2","Z":"3"}
                AIGameEngine.Entities.Tests.Velocity {"X":"0.100000001490116119384765625","Y":"0","Z":"0"}
                """);
        }
        {
            //単精度、倍精度、論理座標
            World World=new();
            World.AttachToCell(Cell,Persistent,World.Create(new Space<float>.Position(1.25f,2f,3f),new Space<double>.Position(2.5,4,6),
                new Space<LogicalScalar>.Position(LogicalScalar.FromRatio(7,4),LogicalScalar.One,LogicalScalar.Zero)));
            AssertSaved(World,"f62f6366e0bf92f86c9d2ec10b9b38461e6cb291945aede09c9b396cfc4ad107","""
                AIGameEngine.Numerics.Space`1[AIGameEngine.Numerics.LogicalScalar]+Position {"F":"0","R":"1.75","U":"1"}
                AIGameEngine.Numerics.Space`1[System.Double]+Position {"F":"6","R":"2.5","U":"4"}
                AIGameEngine.Numerics.Space`1[System.Single]+Position {"F":"3","R":"1.25","U":"2"}
                """);
        }
        {
            //精度の設定によらない固定小数点
            World World=new();
            World.AttachToCell(Cell,Persistent,World.Create(new Space<Fixed128>.Position(new(new(7,-2)),Fixed128.One,default),new Space<Fixed192>.Position(new(new(13,2,1)),default,Fixed192.One)));
            AssertSaved(World,"3e4ca86c9d7977ef8d706d0b24a66d6a2c6ce553bd1a143635703f0433990dc3","""
                AIGameEngine.Numerics.Space`1[AIGameEngine.Numerics.FixedScalar`1[AIGameEngine.Numerics.Q64_64]]+Position {"F":{"Raw":{"High":0,"Low":0}},"R":{"Raw":{"High":-2,"Low":7}},"U":{"Raw":{"High":1,"Low":0}}}
                AIGameEngine.Numerics.Space`1[AIGameEngine.Numerics.FixedScalar`1[AIGameEngine.Numerics.Q96_96]]+Position {"F":{"Raw":{"High":0,"Low":0,"Middle":4294967296}},"R":{"Raw":{"High":1,"Low":13,"Middle":2}},"U":{"Raw":{"High":0,"Low":0,"Middle":0}}}
                """);
        }
    }
    private static void AssertSaved(World World,string ArchetypeKey,string Payloads){
        var Artifact=World.CaptureSnapshot(1,new string('0',64));
        Assert.True(EcsSnapshotArtifactCodec.TryRead(Artifact,World.SnapshotSchemaFingerprint,out var Document,out var Error),Error.Message);
        var Saved=Assert.Single(Document!.Entities);
        Assert.Equal(Payloads.ReplaceLineEndings("\n"),string.Join("\n",Saved.Components.Select(static Component=>Component.TypeId+" "+Encoding.UTF8.GetString(Component.Payload))));
        Assert.Equal(ArchetypeKey,Saved.ArchetypeKey);
    }
}
