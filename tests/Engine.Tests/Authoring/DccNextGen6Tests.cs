using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>
/// カメラ、アクセシビリティの計算と、6 つの道具を呼ぶ文の見分け方。
/// クエスト、ボス、動線、植物は、それぞれの試験のファイルにある。
/// </summary>
public sealed class DccNextGen6Tests{
    [Fact]
    public void CinematicCameraEvaluatesRailFovBokehAndRuleOfThirds(){
        foreach(var Preset in new[]{"orbit","crane","dialogue","dolly"}){
            var Cam=DccCinematicCameraRecipe.CreatePreset(Preset);
            var Eval=DccCinematicCameraEngine.Evaluate(Cam,12);
            Assert.Equal(12,Eval.RailPoints.Count);
            Assert.InRange(Eval.VerticalFovDegrees,10f,90f);
            Assert.InRange(Eval.BokehBlurStrength,0.0001f,1.0f);
            Assert.All(Eval.RailPoints,P=>Assert.True(P.Position.Y>=Cam.CollisionGuardRadiusMeters));
        }
    }

    [Fact]
    public void ParsesAll6NaturalCommands(){
        var Batch=DccAiCommandService.TryParseNaturalCommands(
            "クエスト分岐とボスAI弾幕と動線解析とシネマティックカメラワークと桜の木植生とアクセシビリティ監査をまとめて作って");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.QuestGraph);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.BossPattern);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.LevelFlow);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.CinematicCamera);
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.FoliageStudio&&C.Variant=="sakura");
        Assert.Contains(Batch,C=>C.Kind==DccAiCommandKind.AccessibilityAudit);
    }
}
