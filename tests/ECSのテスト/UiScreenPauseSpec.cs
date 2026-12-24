using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>画面がゲームを止める分と、ゲームや Studio が止める分を、混ぜない。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenPauseSpec {
    /// <summary>1/60 秒のフレームを流し、進んだティックの数を返す。</summary>
    private static ulong Run(UiScreenRig Rig,int Frames){
        var Before=Rig.State.FixedTick;
        for(var Index=0;Index<Frames;Index++){ Rig.Frame(); }
        return Rig.State.FixedTick-Before;
    }
    private static void Open(UiScreenRig Rig,Entity Screen,bool Open)=>Rig.Set(Screen,Value=>Value with { Open=Open });

    [Fact,Trait("Category","Unit")]
    public void 開いている間だけ止まり閉じても遅れを取り戻さない(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Open:false);
        Assert.Equal(5UL,Run(Rig,5));
        Open(Rig,Screen,true);
        Assert.Equal(0UL,Run(Rig,30));
        Assert.Equal(SimulationPlaybackState.Running,Rig.State.PlaybackState);
        Open(Rig,Screen,false);
        Assert.Equal(5UL,Run(Rig,5));
    }

    [Fact,Trait("Category","Unit")]
    public void ゲームも止めていれば画面を閉じても止まったまま(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show();
        {
            //画面を開いた後にゲームが止め、画面を先に閉じる
            Run(Rig,1);
            Rig.State.PauseSimulation();
            Assert.Equal(0UL,Run(Rig,5));
            Open(Rig,Screen,false);
            Assert.Equal(0UL,Run(Rig,5));
            Rig.State.ResumeSimulation();
            Assert.Equal(5UL,Run(Rig,5));
        }
        {
            //ゲームが止めた後に画面を開き、ゲームを先に戻す
            Rig.State.PauseSimulation();
            Open(Rig,Screen,true);
            Assert.Equal(0UL,Run(Rig,5));
            Rig.State.ResumeSimulation();
            Assert.Equal(0UL,Run(Rig,5));
            Open(Rig,Screen,false);
            Assert.Equal(5UL,Run(Rig,5));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 一コマ送りは画面が止めている間も一ティックだけ進む(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show();
        Run(Rig,2);
        Rig.State.StepSimulation();
        Assert.Equal(1UL,Run(Rig,10));
        Rig.State.StepSimulation();
        Rig.State.StepSimulation();
        Assert.Equal(2UL,Run(Rig,10));
        //1 コマ送りは、ゲームの分を止める。画面を閉じても動き出さない
        Open(Rig,Screen,false);
        Assert.Equal(0UL,Run(Rig,5));
        Rig.State.ResumeSimulation();
        Assert.Equal(5UL,Run(Rig,5));
    }

    [Fact,Trait("Category","Unit")]
    public void 止める画面が全部閉じるか消えるまで止まる(){
        using var Files=new UiScreenFiles();
        using var Rig=new UiScreenRig();
        var First=Rig.Show(Layer:1);
        var Second=Rig.Show(Files.Screen("確認",true,"はい"),Files.Look,2);
        //一番手前の画面が止めないと書いてあっても、奥の画面の分は残る
        Rig.Show(Files.Screen("体力",false,"押す"),Files.Look,3);
        Assert.Equal(0UL,Run(Rig,3));
        Open(Rig,Second,false);
        Assert.Equal(0UL,Run(Rig,3));
        Open(Rig,Second,true);
        Rig.State.World.Destroy(First);
        Assert.Equal(0UL,Run(Rig,3));
        Rig.State.World.Destroy(Second);
        Assert.Equal(3UL,Run(Rig,3));
    }

    [Fact,Trait("Category","Unit")]
    public void 止めないと書いた画面と読めない画面は止めない(){
        using var Files=new UiScreenFiles();
        using var Rig=new UiScreenRig();
        //押せる物が無くても、pause が true なら止める
        var Notice=Rig.Show(Files.Screen("お知らせ",true),Files.Look);
        Assert.Equal(0UL,Run(Rig,3));
        Open(Rig,Notice,false);
        Rig.Show(Files.Screen("体力",false,"押す"),Files.Look);
        Assert.Equal(3UL,Run(Rig,3));
        Rig.Show("Assets/UI/無い.cgeui");
        Rig.Show(Files.Write("壊れた.cgeui","""{"schema":"cge-ui/1","kind":"screen","name":"壊れた","pause":true,"children":[{"kind":"item"}]}"""),Files.Look);
        Rig.Show(Look:"Assets/UI/無い.cgeuitheme");
        Assert.Equal(3UL,Run(Rig,3));
    }

    [Fact,Trait("Category","Unit")]
    public void 画面の分は保存しない(){
        using var Source=new UiScreenRig();
        var Screen=Source.Show();
        Run(Source,5);
        var Saved=Source.State.World.CaptureSnapshot(Source.State.FixedTick,new('0',64));
        using var Target=new UiScreenRig(false);
        Assert.True(Target.State.World.RestoreSnapshot(Saved).Succeeded);
        //読み直した画面が開いているので止まる。閉じれば、続きを何も足さずに動く
        Assert.Equal(0UL,Run(Target,5));
        Open(Target,Screen,false);
        Assert.Equal(5UL,Run(Target,5));
    }
}
