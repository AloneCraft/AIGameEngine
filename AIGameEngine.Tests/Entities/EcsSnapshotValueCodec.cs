using System.Text;
using System.Text.Json;
namespace AIGameEngine.Tests;
using AIGameEngine.Entities;
public sealed class EcsSnapshotValueCodec{
    [Fact,Trait("Category","Unit")]public void RestoringRoundedVectorsChecksOneSourcePrecisionAcrossEntities(){
        var Source=new EcsSnapshotProfileValues(64);
        using var First=JsonDocument.Parse("""{"F":"0","LengthSquared":"0","R":"0.5","U":"0"}""");
        using var Incompatible=JsonDocument.Parse("""{"F":"0","LengthSquared":"0.25","R":"0.5","U":"0"}""");
        // 小数部1ビットでは 0.5² を偶数丸めで 0 と保存する。二番目は最低2ビットの小数部を必要とする。
        Assert.Equal(LogicalScalar.FromRatio(1,4),Source.ReadSquaredLength(First.RootElement,false));
        Assert.Throws<JsonException>(()=>Source.ReadSquaredLength(Incompatible.RootElement,false));
        Assert.Equal(LogicalScalar.FromRatio(1,4),new EcsSnapshotProfileValues(64).ReadSquaredLength(Incompatible.RootElement,false));
    }
    [Fact,Trait("Category","Unit")]public void AForeignProfileCannotMergeTwoDistinctRegisteredComponentIds(){
        var GameComponent=new EcsSnapshotComponentDescriptor("Example.Component",false,"example");
        var LocalVector=new EcsSnapshotComponentDescriptor("Logical128.Vector3",false,"local");
        var Colliding=new EcsSnapshotComponentDescriptor(GameComponent.TypeId,false,"other");
        Assert.Null(EcsSnapshotProfileSchema.Create(64,[EcsSnapshotArchetypeDescriptor.Create(GameComponent),EcsSnapshotArchetypeDescriptor.Create(LocalVector)],new(){[LocalVector]=Colliding}));
    }
    [Fact,Trait("Category","Unit")]public void CanonicalSourceCanRoundWithoutBeingMistakenForCorruptData(){
        const string Text="{\"Value\":\"1.000000059604644775390625\"}";
        var Bytes=Encoding.UTF8.GetBytes(Text);using var Document=JsonDocument.Parse(Bytes);
        var Root=Document.RootElement;Entities.EcsSnapshotValueCodec.AssertObject(Root,"Value");
        var Element=Root.GetProperty("Value");
        Assert.Equal(1f,Entities.EcsSnapshotValueCodec.ReadSingle(Element));
        Assert.Equal(1d+Math.ScaleB(1d,-24),Entities.EcsSnapshotValueCodec.ReadDouble(Element));
        Entities.EcsSnapshotValueCodec.AssertCanonicalJson(Bytes,Root);
    }
    [Theory,Trait("Category","Unit")][InlineData("{\"Value\":\"0.1\"}")][InlineData("{\"Value\":\"1.250\"}")][InlineData("{ \"Value\":\"1.25\"}")][InlineData("{\"Value\":\"1\\u002e25\"}")][InlineData("{\"Value\":\"1.25\",\"Value\":\"1.25\"}")][InlineData("{\"Other\":\"1.25\"}")]public void InvalidOrNoncanonicalSourceIsRejectedBeforePublication(string Text){
        var Bytes=Encoding.UTF8.GetBytes(Text);using var Document=JsonDocument.Parse(Bytes);
        Assert.Throws<JsonException>(()=>{
            var Root=Document.RootElement;Entities.EcsSnapshotValueCodec.AssertObject(Root,"Value");
            Entities.EcsSnapshotValueCodec.ReadSingle(Root.GetProperty("Value"));Entities.EcsSnapshotValueCodec.AssertCanonicalJson(Bytes,Root);
        });
    }
    [Theory,Trait("Category","Unit")][InlineData("1.25")][InlineData("1.250")]public void TheVersionOneJsonNumberIsRejected(string Text){
        // ADR-0098 §5 の D：版 1 の JSON 数値（共通の数値文字列になる前の形）は読まない。
        using var Document=JsonDocument.Parse(Text);
        Assert.Throws<JsonException>(()=>Entities.EcsSnapshotValueCodec.ReadSingle(Document.RootElement));
        Assert.Throws<JsonException>(()=>Entities.EcsSnapshotValueCodec.ReadDouble(Document.RootElement));
    }
}
