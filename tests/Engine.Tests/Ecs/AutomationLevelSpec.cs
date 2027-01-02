using AIGameEngine.Entities;

namespace AIGameEngine.Tests;

public sealed class AutomationLevelSpec{
    private static readonly string[]Startup=["Play.Mode","Play.First"];
    private static readonly string[]Levels=["Play.Second"];
    private static string?Choose(string Scene,string?Level,string?At)=>AutomationLevel.Choose(Scene,Startup,Levels,Level,At);
    private static string Error(string?Level,string?At)=>Assert.Throws<InvalidOperationException>(()=>Choose("Play.Mode",Level,At)).Message;
    [Fact,Trait("Category","Unit")]public void ChooseLevel(){
        {
            //指定が無いとき、空のときは、何も替えない
            Assert.Null(Choose("Play.First",null,null));
            Assert.Null(Choose("Play.First","",""));
        }
        {
            //指定がそろっているとき、場所にしたシーンの所だけで読み込む
            Assert.Null(Choose("Play.Mode","Play.Second","Play.First"));
            Assert.Equal("Play.Second",Choose("Play.First","Play.Second","Play.First"));
        }
        {
            //場所が無いとき、知らない場所のとき、読み込むシーンが無いとき、知らないシーンのとき、起動時に読むシーンを選んだときは、どの起動時のシーンからでも止める
            Assert.Contains("CGE_AUTOMATION_LEVEL_AT に書いてください",Error("Play.Second",null),StringComparison.Ordinal);
            Assert.Contains("「Play.Typo」",Error("Play.Second","Play.Typo"),StringComparison.Ordinal);
            Assert.Contains("CGE_AUTOMATION_LEVEL に書いてください",Error(null,"Play.First"),StringComparison.Ordinal);
            Assert.Contains("「Play.Typo」",Error("Play.Typo","Play.First"),StringComparison.Ordinal);
            Assert.Contains("「Play.First」",Error("Play.First","Play.First"),StringComparison.Ordinal);
        }
        {
            //起動時に読むシーンしか無いゲームでも、指定を黙って無視しない
            Assert.Contains("選べるシーン: なし",Assert.Throws<InvalidOperationException>(static ()=>AutomationLevel.Choose("Play.Mode",Startup,[],"Play.Second","Play.Mode")).Message,StringComparison.Ordinal);
        }
    }
}
