using System.Text.Json.Nodes;
using Xunit;
using Target=AIGameEngine.Authoring.MemberValue;

namespace AIGameEngine.Authoring.Tests;

public sealed class MemberValue {
    private static readonly FieldType Number=new(FieldKind.Number,"数値",[],[]);
    private static readonly FieldType Vector=new(FieldKind.Group,"Vector3",[],
        new[]{"R","U","F"}.Select(Axis=>new FieldMember(Axis,Number,null,null)).ToArray());
    private static FieldMember Scale=>new("Scale",Vector,null,JsonNode.Parse("""{"R":1,"U":1,"F":1}"""));

    [Fact,Trait("Category","Unit")]public void Edit(){
        {
            // シーンにない値は既定値で見え、触らなければ何も書かない。
            var Value=new Target(Scale,null,false);
            Assert.Equal("1",Value.Read("U")!.ToJsonString());
            Assert.False(Value.IsChanged());
            Assert.Null(Value.Edit("C"));
        }
        {
            // 1 つの軸を変えると、残りの軸も既定値で書く。
            var Value=new Target(Scale,null,false);
            Value.Write(JsonNode.Parse("2"),"U");
            Assert.True(Value.IsChanged("U"));
            Assert.False(Value.IsChanged("R"));
            Assert.Equal("""{"R":1,"U":2,"F":1}""",Value.Edit("C")!.After!.ToJsonString());
        }
        {
            // 触っていない軸は、元の桁のまま残す。
            var Value=new Target(Scale,JsonNode.Parse("""{"R":0.000000000123456789123456789,"U":1,"F":1}"""),true);
            Value.Write(JsonNode.Parse("2"),"U");
            Assert.Equal("""{"R":0.000000000123456789123456789,"U":2,"F":1}""",Value.Edit("C")!.After!.ToJsonString());
        }
        {
            // 元の値へ戻せば、変更はない。
            var Value=new Target(Scale,JsonNode.Parse("""{"R":1,"U":3,"F":1}"""),true);
            Value.Write(JsonNode.Parse("2"),"U");
            Value.Write(JsonNode.Parse("3"),"U");
            Assert.Null(Value.Edit("C"));
        }
    }

    [Fact,Trait("Category","Unit")]public void Reset(){
        {
            // 全体が既定値になったら、シーンから取り除く。
            var Value=new Target(Scale,JsonNode.Parse("""{"R":1,"U":3,"F":1}"""),true);
            Value.Reset("U");
            var Edit=Value.Edit("C")!;
            Assert.True(Edit.Remove);
            Assert.False(Value.IsWritten);
        }
        {
            // ほかの軸が既定値と違えば、その値は残す。
            var Value=new Target(Scale,JsonNode.Parse("""{"R":5,"U":3,"F":1}"""),true);
            Value.Reset("U");
            Assert.Equal("""{"R":5,"U":1,"F":1}""",Value.Edit("C")!.After!.ToJsonString());
        }
    }

    [Fact,Trait("Category","Unit")]public void Restore(){
        var Value=new Target(Scale,null,false);
        var Before=Value.Save();
        Value.Write(JsonNode.Parse("2"),"U");
        Value.Restore(Before);
        Assert.Null(Value.Edit("C"));
    }

    [Fact,Trait("Category","Unit")]public void Rotation(){
        {
            // 角度で書かれた値は、文字のまま見せる。
            Assert.Equal(["0.125","0.25","0"],RotationValue.Read(JsonNode.Parse("""{"EulerRuf":{"R":0.125,"U":0.25,"F":0}}""")));
        }
        {
            // 四元数を角度にし、実行側と同じ順の回転で元に戻る。真上と真下も確かめる。
            foreach(var (R,U,F) in new[]{(.1f,.2f,-.05f),(-.2f,.4f,.3f),(.25f,.1f,0f),(-.25f,-.3f,0f),(0f,.5f,0f)}){
                var Turn=System.Numerics.Quaternion.CreateFromYawPitchRoll(U*MathF.Tau,R*MathF.Tau,F*MathF.Tau);
                var Read=RotationValue.Read(new JsonObject{["R"]=Turn.X,["U"]=Turn.Y,["F"]=Turn.Z,["W"]=Turn.W})
                    .Select(Text=>float.Parse(Text,System.Globalization.CultureInfo.InvariantCulture)*MathF.Tau).ToArray();
                var Back=System.Numerics.Quaternion.CreateFromYawPitchRoll(Read[1],Read[0],Read[2]);
                Assert.InRange(MathF.Abs(System.Numerics.Quaternion.Dot(Turn,Back)),.99999f,1.00001f);
            }
        }
    }
}
