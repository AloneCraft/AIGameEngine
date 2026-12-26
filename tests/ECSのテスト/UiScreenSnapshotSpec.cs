using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>開いている階層と選択を保存し、読み直した所から続ける。正しい答えは、保存せずに続けた時の結果。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenSnapshotSpec {
    private static readonly string EventHash=new('0',64);
    private static readonly UiInput Down=new(){ MoveY=1f },Up=new(){ MoveY=-1f },Left=new(){ MoveX=-1f },Right=new(){ MoveX=1f },Submit=new(){ Submit=true },Cancel=new(){ Cancel=true };
    private static byte[]Save(UiScreenRig Rig)=>Rig.State.World.CaptureSnapshot(Rig.State.FixedTick,EventHash);
    private static UiScreenRig Load(byte[]Saved,Entity Input){
        var Rig=new UiScreenRig(false);
        var Result=Rig.State.World.RestoreSnapshot(Saved);
        Assert.True(Result.Succeeded,Result.Error.Message);
        Rig.Input=Input;
        return Rig;
    }

    [Fact,Trait("Category","Unit")]
    public void 下位メニューを開いた所で保存すると別の起動でも続きから選べる(){
        using var Source=new UiScreenRig();
        var Screen=Source.Show();
        Source.Frame();
        Assert.Equal(("","ファイル"),Source.At(Screen));
        foreach(var Step in new[]{Submit,Up,Right}){ Source.Press(Step); }
        Assert.Equal(("ファイル/開き直す","自動"),Source.At(Screen));
        Source.Press(Down);
        var Saved=Save(Source);

        using var Target=Load(Saved,Source.Input);
        Assert.Equal(("ファイル/開き直す","UTF-8"),Target.At(Screen));
        Target.Frame();
        Assert.Equal(("ファイル/開き直す","UTF-8"),Target.At(Screen));
        foreach(var Rig in new[]{Source,Target}){
            Rig.Press(Submit);
            Rig.Press(Cancel);
            Rig.Press(Submit);
        }
        Assert.Equal($"{Screen.Id}:UTF-8=0;",Target.Signals);
        Assert.Equal(Source.Signals,Target.Signals);
        Assert.Equal(("ファイル/開き直す","自動"),Target.At(Screen));
        Assert.Equal(Source.At(Screen),Target.At(Screen));
    }

    [Fact,Trait("Category","Unit")]
    public void 起動時の場面ができた後に読み直しても同じになる(){
        static (UiScreenRig Rig,SceneInstance Scene,Entity Screen)Start(){
            var Rig=new UiScreenRig();
            ref var World=ref Rig.State.World;
            var Scene=World.BeginSceneInstance("global::Example.Stage");
            var Root=World.AttachToScene(Scene,World.Create(default(SceneNodeTag)));
            var Screen=World.AttachToScene(Scene,World.Create(new UiScreen{ Screen=UiScreenRig.Menu,Look=UiScreenRig.Standard,Open=true },new Parent{ Value=Root }));
            World.EndSceneInstance(Scene,Root);
            return (Rig,Scene,Screen);
        }
        var (Source,_,Screen)=Start();
        using var SourceOwner=Source;
        Source.Frame();
        Source.Press(Submit);
        Source.Press(Down);
        var Saved=Save(Source);
        var (Target,Scene,Other)=Start();
        using var TargetOwner=Target;
        //読み直す前に、別の所まで動いている
        Target.Frame();
        Target.Press(Right);
        Assert.Equal(Screen,Other);
        Assert.Equal(("","道具"),Target.At(Screen));
        Assert.True(Target.State.World.RestoreSnapshot(Saved).Succeeded);
        Assert.True(Target.State.World.IsSceneAlive(Scene));
        foreach(var Rig in new[]{Source,Target}){
            Rig.Frame();
            Assert.Equal(("ファイル","別の窓で開く"),Rig.At(Screen));
            Rig.Press(Down);
            Rig.Press(Submit);
        }
        Assert.Equal($"{Screen.Id}:上書き保存=0;",Target.Signals);
        Assert.Equal(Save(Source),Save(Target));
    }

    [Fact,Trait("Category","Unit")]
    public void 控えを捨てても操作の結果が変わらない(){
        UiInput[]Steps=[Down,Up,Left,Right,Submit,Cancel];
        var Deepest=0;
        var Signalled=0;
        for(var Seed=0;Seed<20;Seed++){
            var Random=new Random(Seed);
            using var Kept=new UiScreenRig();
            var Screen=Kept.Show();
            Kept.Frame();
            var Fresh=Load(Save(Kept),Kept.Input);
            //読み直した最初のフレームのボタンは「もう押されている」とみなす。先に、何も押さないフレームを流す
            Fresh.Frame();
            try{
                for(var Index=0;Index<30;Index++){
                    var Step=Steps[Random.Next(Steps.Length)];
                    Kept.Press(Step);
                    Fresh.Press(Step);
                    Assert.Equal((Seed,Index,Kept.At(Screen)),(Seed,Index,Fresh.At(Screen)));
                    Assert.Equal(Kept.Signals,Fresh.Signals);
                    Deepest=Math.Max(Deepest,Kept[Screen].Path.Split('/').Length);
                    //読み直すたびに、並べた結果、送った行数、押し続けの時間が無くなる
                    var Next=Load(Save(Fresh),Kept.Input);
                    Fresh.Dispose();
                    Fresh=Next;
                    Fresh.Frame();
                }
                if(Kept.Signals.Length>0){ Signalled++; }
            }finally{
                Fresh.Dispose();
            }
        }
        //何も起きない操作だけを比べていないか
        Assert.Equal(2,Deepest);
        Assert.InRange(Signalled,10,20);
    }

    [Fact,Trait("Category","Unit")]
    public void 無くなった名前は残っている階層まで戻る(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show();
        Rig.Set(Screen,Value=>Value with { Path="ファイル/昔の一覧",Selected="昔の項目" });
        Rig.Frame();
        Assert.Equal(("ファイル","新規作成"),Rig.At(Screen));
        //続きから始めるゲームは、開くのと同時に書く
        Rig.Set(Screen,Value=>Value with { Path="ファイル/開き直す",Selected="UTF-8" });
        Rig.Frame();
        Assert.Equal(("ファイル/開き直す","UTF-8"),Rig.At(Screen));
    }
}
