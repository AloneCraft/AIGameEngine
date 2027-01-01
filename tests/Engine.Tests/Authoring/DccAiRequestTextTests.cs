using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccAiRequestTextTests{
    [Fact,Trait("Category","Unit")]
    public void AsksRepair(){
        {
            // 調べるだけの文では、直さない
            Assert.False(DccAiRequestText.AsksRepair("参照切れを調べて"));
            Assert.False(DccAiRequestText.AsksRepair("未使用素材を検査だけして。直さないで"));
            Assert.False(DccAiRequestText.AsksRepair("参照切れは直さず、一覧だけ出して"));
        }
        {
            // はっきり頼まれたときだけ直す
            Assert.True(DccAiRequestText.AsksRepair("参照切れを直して"));
            Assert.True(DccAiRequestText.AsksRepair("参照切れを修復してください"));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void AsksWriteBack(){
        Assert.False(DccAiRequestText.AsksWriteBack("ゲームバランスを調整して"));
        Assert.True(DccAiRequestText.AsksTune("ゲームバランスを調整して"));
        Assert.True(DccAiRequestText.AsksWriteBack("ゲームバランスを調整して書き戻して"));
        Assert.False(DccAiRequestText.AsksWriteBack("ゲームバランスを調整して。書き戻さないで"));
    }

    [Fact,Trait("Category","Unit")]
    public void Ratio(){
        Assert.Equal(0.3f,DccAiRequestText.Ratio("丘を 30% に軽くして"));
        Assert.Equal(0.5f,DccAiRequestText.Ratio("丘を軽くして"));
        Assert.Equal(0.02f,DccAiRequestText.Ratio("0% にして"));
    }

    [Fact,Trait("Category","Unit")]
    public void TargetFps(){
        Assert.Equal(30,DccAiRequestText.TargetFps("30FPS でリリース監査して"));
        Assert.Equal(60,DccAiRequestText.TargetFps("リリース監査して"));
    }
}
