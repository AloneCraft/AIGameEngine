using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Tests;

[Collection("UiText")]
public sealed class UiTextSpec:IDisposable{
    private readonly UiLanguage Before=UiText.Current;
    public void Dispose()=>UiText.Current=this.Before;

    [Fact,Trait("Category","Unit")]public void T(){
        var Expected=new[]{"保存","Save","Guardar","保存する","저장"};
        foreach(var Language in Enum.GetValues<UiLanguage>()){
            //選んでいる言語の訳を返す
            UiText.Current=Language;
            Assert.Equal(Expected[(int)Language],UiText.T("保存","Save","Guardar","保存する","저장"));
        }
    }

    [Fact,Trait("Category","Unit")]public void Code(){
        Assert.Equal(["ja","en","es","zh","ko"],Enum.GetValues<UiLanguage>().Select(UiText.Code));
    }

    [Fact,Trait("Category","Unit")]public void Parse(){
        {
            //書いた名前を読み戻せる
            foreach(var Language in Enum.GetValues<UiLanguage>()){Assert.Equal(Language,UiText.Parse(UiText.Code(Language)));}
        }
        {
            //知らない名前と null は日本語
            Assert.Equal(UiLanguage.Japanese,UiText.Parse("fr"));
            Assert.Equal(UiLanguage.Japanese,UiText.Parse(null));
        }
    }

    [Fact,Trait("Category","Unit")]public void NativeName(){
        UiText.Current=UiLanguage.English;
        Assert.Equal(["日本語","English","Español","简体中文","한국어"],Enum.GetValues<UiLanguage>().Select(UiText.NativeName));
    }

    [Fact,Trait("Category","Unit")]public void Name(){
        {
            //日本語の画面
            UiText.Current=UiLanguage.Japanese;
            Assert.Equal(["日本語","英語","スペイン語","中国語","韓国語"],Enum.GetValues<UiLanguage>().Select(UiText.Name));
        }
        {
            //英語の画面
            UiText.Current=UiLanguage.English;
            Assert.Equal(["Japanese","English","Spanish","Chinese","Korean"],Enum.GetValues<UiLanguage>().Select(UiText.Name));
        }
        {
            //どの画面でも、全言語の名前が空でない
            foreach(var Shown in Enum.GetValues<UiLanguage>()){
                UiText.Current=Shown;
                Assert.All(Enum.GetValues<UiLanguage>(),Language=>Assert.NotEqual("",UiText.Name(Language)));
            }
        }
    }
}
