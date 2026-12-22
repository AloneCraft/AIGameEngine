using System.Text.Json.Nodes;
using Xunit;
using Target=AIGameEngine.Authoring.ComponentCatalog;

namespace AIGameEngine.Authoring.Tests;

public sealed class ComponentCatalog {
    private const string Schema="""
        {"definitions":{
          "component":{"properties":{"type":{"enum":["Game.Light"]}}},
          "type:Game.Light":{"properties":{
            "Color":{"$ref":"#/definitions/type:Game.LinearLightColor","default":{"R":1,"G":1,"B":1},"x-summary":"光の色。"},
            "Power":{"$ref":"#/definitions/type:Game.Power","default":{"Lux":3}},
            "Mode":{"enum":["Hard","Soft"],"x-type":"LightMode","default":"Soft"},
            "Count":{"type":"integer"},
            "Precise":{"anyOf":[{"type":"number"},{"$ref":"#/definitions/type:Game.Fixed"}]},
            "Next":{"$ref":"#/definitions/type:Game.Loop"}}},
          "type:Game.LinearLightColor":{"properties":{"R":{"type":"number"},"G":{"type":"number"},"B":{"type":"number"}}},
          "type:Game.Power":{"properties":{"Lux":{"type":"number"}}},
          "type:Game.Fixed":{"properties":{"Raw":{"type":"integer"}}},
          "type:Game.Loop":{"properties":{"Again":{"$ref":"#/definitions/type:Game.Loop"}}}
        }}
        """;

    [Fact,Trait("Category","Unit")]public void Component(){
        var Catalog=Target.Parse(Schema);
        Assert.Null(Catalog.Component("Game.Missing"));
        var Light=Catalog.Component("Game.Light")!;
        Assert.Equal(["Color","Power","Mode","Count","Precise","Next"],Light.Members.Select(Member=>Member.Name));
        Assert.True(Light.Members[0].Type.IsRow);
        Assert.Equal("光の色。",Light.Members[0].Summary);
        Assert.True(Light.Members[1].Type.IsUnit);
        Assert.Equal(["Hard","Soft"],Light.Members[2].Type.Choices);
        Assert.Equal("Soft",(string?)Light.Members[2].Default);
        Assert.Equal(FieldKind.Integer,Light.Members[3].Type.Kind);
        // 数値としても書ける型は、中身へ進まず数値にする。
        Assert.Equal(FieldKind.Number,Light.Members[4].Type.Kind);
        // 自分自身を含む型でも止まる。
        Assert.Equal(FieldKind.Unknown,Light.Members[5].Type.Members[0].Type.Kind);
    }

    [Fact,Trait("Category","Unit")]public void Infer(){
        var Position=Target.Infer(JsonNode.Parse("""{"R":1,"U":2,"F":3}"""));
        Assert.True(Position.IsRow);
        Assert.Equal(RotationValue.TypeName,Target.Infer(JsonNode.Parse("""{"EulerRuf":{"R":0,"U":0,"F":0}}""")).Name);
        Assert.Equal(FieldKind.Unknown,Target.Infer(null).Kind);
    }
}
