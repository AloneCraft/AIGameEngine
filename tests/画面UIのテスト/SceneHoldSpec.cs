using CSharpGameEngine.Rendering.Pipeline;
namespace CSharpGameEngine.Tests;
/// <summary>ゲームを止める画面の後ろに敷く、3D の絵の決まり。どの環境でも同じ。</summary>
public class SceneHoldSpec{
    private static StageSceneHold Frame(SceneHold Scene,bool IsHeld){
        var Now=Scene.Next(IsHeld);
        Scene.Settle(Now);
        return Now;
    }

    [Fact,Trait("Category","Unit")]
    public void 絵を取っておくのは大きさが変わってから60回描いた後(){
        var Scene=new SceneHold();
        for(var Turn=0;Turn<60;Turn++){ Assert.Equal(StageSceneHold.None,Frame(Scene,true)); }
        Assert.Equal(StageSceneHold.Keep,Frame(Scene,true));
        for(var Turn=0;Turn<200;Turn++){ Assert.Equal(StageSceneHold.Show,Frame(Scene,true)); }
        //大きさが変わったら、また 60 回描いてから取り直す
        Scene.Forget();
        for(var Turn=0;Turn<60;Turn++){ Assert.Equal(StageSceneHold.None,Frame(Scene,true)); }
        Assert.Equal(StageSceneHold.Keep,Frame(Scene,true));
    }

    [Fact,Trait("Category","Unit")]
    public void 画面を閉じたら描き直し次に開いた時は新しい絵を取る(){
        var Scene=new SceneHold();
        for(var Turn=0;Turn<60;Turn++){ Assert.Equal(StageSceneHold.None,Frame(Scene,false)); }
        Assert.Equal(StageSceneHold.Keep,Frame(Scene,true));
        Assert.Equal(StageSceneHold.Show,Frame(Scene,true));
        Assert.Equal(StageSceneHold.None,Frame(Scene,false));
        Assert.Equal(StageSceneHold.Keep,Frame(Scene,true));
    }

    [Fact,Trait("Category","Unit")]
    public void 描かなかったフレームは数えない(){
        var Scene=new SceneHold();
        for(var Turn=0;Turn<500;Turn++){ Assert.Equal(StageSceneHold.None,Scene.Next(true)); }
        for(var Turn=0;Turn<60;Turn++){ Scene.Settle(StageSceneHold.None); }
        Assert.Equal(StageSceneHold.Keep,Scene.Next(true));
        Assert.Equal(StageSceneHold.Keep,Scene.Next(true));
    }
}
