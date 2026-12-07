using System.Text.RegularExpressions;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class BrowserGame{
    [Fact,Trait("Category","Integration")]public void 書き出す名前(){
        //game.js は C# の書き出しを名前空間と型名の文字列で探すため、コンパイラーでは食い違いを検出できない。
        var ルート=試験パス.リポジトリのルート();
        var 宣言=File.ReadAllText(Path.Combine(ルート,"AIGameEngine.Runtime/Browser/BrowserGame.cs"));
        var 名前空間=Regex.Match(宣言,@"^namespace ([A-Za-z0-9_.]+);",RegexOptions.Multiline).Groups[1].Value;
        Assert.NotEqual("",名前空間);
        var 呼び出し=File.ReadAllText(Path.Combine(ルート,"AIGameEngine.Runtime/Browser/wwwroot/game.js"));
        Assert.Contains(".getAssemblyExports(runtime.getConfig().mainAssemblyName))."+名前空間+".BrowserGame;",呼び出し);
    }
}
