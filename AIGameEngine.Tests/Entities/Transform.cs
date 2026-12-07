using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
namespace AIGameEngine.Tests;
using AIGameEngine.Entities;
public sealed class Transform{
    [Fact,Trait("Category","Unit")]public void NewTransform_IsAFrameLocalLogicalIdentity(){
        Entities.Transform Transform=new();
        Assert.Equal(ReferenceFrameId.Root,Transform.Frame);
        Assert.Equal(Logical.Vector3.Zero,Transform.Position);
        Assert.Equal(LogicalQuaternion.Identity,Transform.Rotation);
        Assert.Equal(Logical.Vector3.One,Transform.Scale);
    }
    [Fact,Trait("Category","Unit")]public void AuthoritativeFields_HaveOnlyCanonicalLogicalTypes(){
        var Fields=typeof(Entities.Transform).GetFields().ToDictionary(static Field=>Field.Name,static Field=>Field.FieldType);
        Assert.Equal(typeof(ReferenceFrameId),Fields[nameof(Entities.Transform.Frame)]);
        Assert.Equal(typeof(Logical.Vector3),Fields[nameof(Entities.Transform.Position)]);
        Assert.Equal(typeof(LogicalQuaternion),Fields[nameof(Entities.Transform.Rotation)]);
        Assert.Equal(typeof(Logical.Vector3),Fields[nameof(Entities.Transform.Scale)]);
        Assert.DoesNotContain(Fields.Values,static Type=>Type==typeof(float)||Type==typeof(double));
    }
}
