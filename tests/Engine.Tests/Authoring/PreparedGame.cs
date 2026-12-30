using Target=AIGameEngine.Authoring.PreparedGame;

namespace AIGameEngine.Authoring.Tests;

public sealed class PreparedGame{
    [Fact,Trait("Category","Unit")]public async Task Ends(){
        {
            //短い文は、そのまま返す
            Assert.Equal("",await Target.Ends(new StringReader("")));
            var Whole=new string('あ',Target.KeptEnd*2);
            Assert.Equal(Whole,await Target.Ends(new StringReader(Whole)));
        }
        {
            //長い文は、最初と最後を残し、省いたことを書く
            var Long="最初の誤り"+new string('x',Target.KeptEnd*9)+"最後の誤り";
            var Kept=await Target.Ends(new StringReader(Long));
            Assert.StartsWith("最初の誤り",Kept);
            Assert.EndsWith("最後の誤り",Kept);
            Assert.Contains($"（途中の {Long.Length-Target.KeptEnd*2} 文字を省きました）",Kept);
            Assert.True(Kept.Length<Target.KeptEnd*2+100);
        }
    }
}
