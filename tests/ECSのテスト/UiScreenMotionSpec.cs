using System.Numerics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>画面を描く係。ゲームの描く所の代わりに、同じ順で描く物を作る。</summary>
public struct UiPainted(){
    public bool ReducesMotion;
    /// <summary>描いた画面と、描いた物の数。</summary>
    public string Pictures="";
    /// <summary>これまでに鳴らした音。</summary>
    public string Sounds="";
}
/// <summary>描く時に、開いている画面を集め直す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct UiPaintedGather:ISystem {
    public void Update(Entity Entity,in UiScreen Screen,UiScreens Screens){
        if(Screen.Open){ Screens.Add(Entity,in Screen); }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiPaintedGather))]
internal struct UiPaintedSystem:ISystem {
    /// <summary>字体を読まずに、おおよその大きさを返す。</summary>
    private sealed class Ruler:IUiMeasure {
        public Vector2 Text(string Font,string Text,float Size)=>new(Text.Length*Size,Size*1.5f);
        public Vector2 Image(string Path)=>new(16f,16f);
    }
    private static readonly Ruler Measure=new();
    public void Spawn(ref UiPainted Painted){}
    public void Update(ref UiPainted Painted,UiScreens Screens){
        Screens.ReducesMotion=Painted.ReducesMotion;
        Painted.Pictures="";
        foreach(var (Entity,Screen,View) in Screens.TakePictures()){
            if(View.Picture(in Screen,new(1920f,1080f),Measure) is not var (Menu,At,Layout)){ continue; }
            View.IsPainted=true;
            var Draws=new List<UiDraw>();
            UiMenuPainter.Paint(Menu,At,Layout,"","",Measure,Draws,Screens.ClockOf(Entity),View.Motion);
            Painted.Pictures+=$"{Entity.Id}={Draws.Count};";
            Painted.Sounds+=string.Concat(View.Motion.Sounds);
            View.Motion.Sounds.Clear();
        }
    }
}
/// <summary>動きと「動きを減らす」は見え方だけを変え、ゲームの状態と知らせを変えない。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenMotionSpec {
    private const string Moving="Assets/UI/切り抜き動き.cgeuitheme";
    private static readonly string EventHash=new('0',64);
    private enum Act:byte { Next,Before,Decide,Back,Wait,Reopen }

    /// <param name="IsPainted">絵を描くか。描かない機材でも、ゲームは同じに進む。</param>
    private static (byte[]World,string Signals)Play(string Look,bool IsPainted,bool ReducesMotion,int Seed){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Look:Look);
        var Painter=Rig.State.World.Create(new UiPainted{ ReducesMotion=ReducesMotion });
        if(!IsPainted){ Rig.State.World.Destroy(Painter); }
        Rig.Frame();
        var Random=new Random(Seed);
        for(var Step=0;Step<80;Step++){
            var Now=new UiInput();
            switch((Act)Random.Next(6)){
                case Act.Decide:Now.Submit=true;break;
                case Act.Back:Now.Cancel=true;break;
                case Act.Before:Now.MoveY=-1f;break;
                case Act.Next:Now.MoveY=1f;break;
                case Act.Reopen:Rig.Set(Screen,static Item=>Item with { Open=!Item.Open });break;
                default:break;
            }
            Rig.Press(Now);
        }
        Rig.Set(Screen,static Item=>Item with { Look=UiScreenRig.Standard });
        if(IsPainted){ Rig.State.World.Destroy(Painter); }
        return (Rig.State.World.CaptureSnapshot(Rig.State.FixedTick,EventHash),Rig.Signals);
    }
    [Fact,Trait("Category","Unit")]
    public void 動きを減らしても描かなくてもゲームの状態は同じになる(){
        for(var Seed=0;Seed<4;Seed++){
            // 正しい答えは、動きの無い見た目で、絵を描かずに動かした結果。
            var Usual=Play("Assets/形/切り抜き.cgeuitheme",false,false,Seed);
            Assert.NotEmpty(Usual.Signals);
            foreach(var (IsPainted,IsLess) in new[]{(true,false),(true,true),(false,false)}){
                var Other=Play(Moving,IsPainted,IsLess,Seed);
                Assert.Equal(Usual.Signals,Other.Signals);
                Assert.Equal(Usual.World,Other.World);
            }
        }
    }
    private static UiPainted Of(UiScreenRig Rig,Entity Painter){
        Assert.True(Rig.State.World.TryGetComponent(Painter,out UiPainted Painted));
        return Painted;
    }
    [Fact,Trait("Category","Unit")]
    public void 閉じた画面は絵だけが残り操作を受けない(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Look:Moving);
        var Painter=Rig.State.World.Create(new UiPainted());
        for(var Index=0;Index<40;Index++){ Rig.Frame(); }
        Assert.Contains($"{Screen.Id}=",Of(Rig,Painter).Pictures);
        // 閉じている途中で決定しても、何も起きない。
        Rig.Set(Screen,static Item=>Item with { Open=false });
        Rig.Frame();
        Assert.Equal(("",""),Rig.At(Screen));
        Assert.NotEmpty(Of(Rig,Painter).Pictures);
        Assert.False(Rig.State.IsHeldByScreen);
        Rig.Press(new(){ Submit=true });
        Assert.Equal("",Rig.Signals);
        Assert.False(Rig[Screen].Open);
        Assert.NotEmpty(Of(Rig,Painter).Pictures);
        // 閉じ切ると、描く物が無くなる。
        for(var Index=0;Index<40;Index++){ Rig.Frame(); }
        Assert.Equal("",Of(Rig,Painter).Pictures);
    }
    [Fact,Trait("Category","Unit")]
    public void 閉じる途中で開き直すと最初の項目から操作できる(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Look:Moving);
        var Painter=Rig.State.World.Create(new UiPainted());
        for(var Index=0;Index<40;Index++){ Rig.Frame(); }
        Rig.Press(new(){ MoveY=1f });
        Assert.Equal(("","道具"),Rig.At(Screen));
        Rig.Set(Screen,static Item=>Item with { Open=false });
        for(var Index=0;Index<5;Index++){ Rig.Frame(); }
        Rig.Set(Screen,static Item=>Item with { Open=true });
        Rig.Frame();
        Assert.Equal(("","ファイル"),Rig.At(Screen));
        Assert.NotEmpty(Of(Rig,Painter).Pictures);
        Rig.Press(new(){ Submit=true });
        Assert.Equal("ファイル",Rig[Screen].Path);
        // 開く音 2 回と、遊ぶ人が選んだ音 1 回だけが鳴った。
        Assert.Equal("Assets/動き/開く.wavAssets/動き/選ぶ.wavAssets/動き/開く.wav",Of(Rig,Painter).Sounds);
    }
}
