using AIGameEngine.Studio;

namespace AIGameEngine.Tests.Authoring;

public sealed class ImeKeyTests{
    [Fact,Trait("Category","Unit")]public void Resolve(){
        if(!OperatingSystem.IsWindows()){return;}
        {
            //変換中として届いたキーは、物理的な位置の番号から戻る
            Assert.Equal('F',ImeKey.Resolve(ImeKey.Processing,0x21));
            Assert.Equal('Q',ImeKey.Resolve(ImeKey.Processing,0x10));
        }
        {
            //ふつうに届いたキーは変えない
            Assert.Equal('W',ImeKey.Resolve('W',0x21));
        }
        {
            //位置の番号が分からなければ、そのまま返す
            Assert.Equal(ImeKey.Processing,ImeKey.Resolve(ImeKey.Processing,0));
        }
    }
}
