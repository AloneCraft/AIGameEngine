using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.Authoring.Tests;

public class TranslatedRequestSpec{
    [Theory,Trait("Category","Unit")]
    [InlineData("create a stone pillar")]
    [InlineData("crea un pilar de piedra")]
    [InlineData("创建一根石柱")]
    [InlineData("돌기둥을 만들어 줘")]
    public void TryParseNaturalCommands_ReadsEveryLanguage(string Request){
        var Command=Assert.Single(DccAiCommandService.TryParseNaturalCommands(Request));
        Assert.Equal(DccAiCommandKind.Geometry,Command.Kind);
    }
}
