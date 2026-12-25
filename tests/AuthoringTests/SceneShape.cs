using Target=AIGameEngine.Authoring.SceneShape;

namespace AIGameEngine.Authoring.Tests;

public sealed class SceneShape{
    private static string Scene(string Root)=>$$"""{"namespace":"A","className":"B","root":{{Root}}}""";
    [Fact,Trait("Category","Unit")]public void Of(){
        var Base=Target.Of(Scene("""{"name":"親","components":[{"type":"X","members":{"Speed":1}},{"type":"Y"}],"children":[{"components":[{"type":"X"}]},{"children":[{}]}]}"""));
        Assert.NotNull(Base);
        {
            //名前、値、部品の書いた順だけの違いは、同じ構成
            Assert.Equal(Base,Target.Of(Scene("""{"name":"別","components":[{"type":"Y"},{"type":"X","members":{"Speed":2}}],"children":[{"components":[{"type":"X"}]},{"children":[{}]}]}""")));
        }
        {
            //部品を外した、部品を移した、親を替えたのは、物の数が同じでも違う構成
            Assert.NotEqual(Base,Target.Of(Scene("""{"components":[{"type":"X"}],"children":[{"components":[{"type":"X"}]},{"children":[{}]}]}""")));
            Assert.NotEqual(Base,Target.Of(Scene("""{"components":[{"type":"X"},{"type":"Y"}],"children":[{},{"components":[{"type":"X"}],"children":[{}]}]}""")));
            Assert.NotEqual(Base,Target.Of(Scene("""{"components":[{"type":"X"},{"type":"Y"}],"children":[{"components":[{"type":"X"}],"children":[{}]},{}]}""")));
        }
        {
            //書きかけや、シーンでない文は読めない
            foreach(var Text in new[]{"","{","[]","{}",Scene("1"),Scene("""{"children":1}""")}){Assert.Null(Target.Of(Text));}
        }
    }
}
