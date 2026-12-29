using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>見た目と乱数の種を替えても、ゲームの状態が変わらない。正しい答えは、飾りの無い標準の見た目で動かした結果。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenLookSpec {
    private const string Cut="Assets/UI/切り抜き.cgeuitheme";
    private static readonly string EventHash=new('0',64);
    private enum Act:byte { Next,Before,Decide,Back }

    /// <summary>同じ意味の操作を流し、<c>Look</c> だけをそろえてから、世界を丸ごと保存する。</summary>
    /// <param name="IsColumn">一番外側のメニューが縦に並ぶ見た目。「次へ」の矢印が替わる。</param>
    private static (byte[]World,string Signals,string Path)Play(string Look,bool IsColumn,int Seed){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Look:Look);
        Rig.Frame();
        var Random=new Random(Seed);
        var Path="";
        for(var Step=0;Step<60;Step++){
            var (At,Selected)=Rig.At(Screen);
            Path+=$"{At}|{Selected}\n";
            var Arrow=1f;
            var Now=new UiInput();
            switch((Act)Random.Next(4)){
                case Act.Decide:Now.Submit=true;break;
                case Act.Back:Now.Cancel=true;break;
                case Act.Before:Arrow=-1f;goto default;
                default:
                    if(At.Length>0||IsColumn){ Now.MoveY=Arrow; }
                    else { Now.MoveX=Arrow; }
                    break;
            }
            Rig.Press(Now);
            if(!Rig[Screen].Open){
                Rig.Set(Screen,static Item=>Item with { Open=true });
                Rig.Frame();
            }
        }
        Rig.Set(Screen,static Item=>Item with { Look=UiScreenRig.Standard });
        return (Rig.State.World.CaptureSnapshot(Rig.State.FixedTick,EventHash),Rig.Signals,Path);
    }
    [Fact,Trait("Category","Unit")]
    public void 見た目と種を替えてもゲームの状態は同じになる(){
        using var Files=new UiScreenFiles();
        var Written=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,Cut));
        var Other=Files.Write("種違い.cgeuitheme",Written.Replace("\"seed\": 5","\"seed\": 77"));
        Assert.NotEqual(Written,File.ReadAllText(Other));
        for(var Seed=0;Seed<4;Seed++){
            var Usual=Play(UiScreenRig.Standard,false,Seed);
            Assert.NotEmpty(Usual.Signals);
            foreach(var Look in new[]{Cut,Other}){
                var Shaped=Play(Look,true,Seed);
                Assert.Equal(Usual.Path,Shaped.Path);
                Assert.Equal(Usual.Signals,Shaped.Signals);
                Assert.Equal(Usual.World,Shaped.World);
            }
        }
    }
}
