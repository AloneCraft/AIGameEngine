using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>画面を開く、閉じる、重ねる、書き直す時の決まり。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenSpec {
    private static readonly UiInput Down=new(){ MoveY=1f },Submit=new(){ Submit=true },Cancel=new(){ Cancel=true };

    [Fact,Trait("Category","Unit")]
    public void 閉じて開き直すと最初の項目から始まる(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show();
        Rig.Frame();
        Rig.Press(Submit);
        Rig.Press(Down);
        Assert.Equal(("ファイル","別の窓で開く"),Rig.At(Screen));
        Rig.Set(Screen,Value=>Value with { Open=false });
        Rig.Press(Submit);
        Assert.Equal(("",""),Rig.At(Screen));
        Rig.Set(Screen,Value=>Value with { Open=true });
        Rig.Frame();
        Assert.Equal(("","ファイル"),Rig.At(Screen));
        Assert.Equal("",Rig.Signals);
    }

    [Fact,Trait("Category","Unit")]
    public void 操作を受けるのは押せる物がある一番手前の一枚だけ(){
        using var Files=new UiScreenFiles();
        using var Rig=new UiScreenRig();
        var Look=Files.Look;
        var Back=Rig.Show(Files.Screen("奥",false,"奥1","奥2"),Look,1);
        var Front=Rig.Show(Files.Screen("手前",false,"前1","前2"),Look,2);
        //押せる物の無い画面は、一番手前でも操作を取らない
        Rig.Show(Files.Screen("体力",false),Look,3);
        Rig.Frame();
        Rig.Press(Down);
        Assert.Equal("前2",Rig[Front].Selected);
        Assert.Equal("奥1",Rig[Back].Selected);
        {
            //Layer が同じなら、番号の大きい方
            Rig.Set(Back,Value=>Value with { Layer=2 });
            Rig.Press(Cancel);
            Assert.Equal($"{Front.Id}:手前=0;",Rig.Signals);
        }
        {
            //手前を閉じるのに使った押下は、離すまで奥の画面へ渡さない
            Rig.Frame(Submit);
            Rig.Set(Front,Value=>Value with { Open=false });
            for(var Index=0;Index<60;Index++){ Rig.Frame(Submit); }
            Assert.Equal($"{Front.Id}:手前=0;{Front.Id}:前2=0;",Rig.Signals);
            Rig.Frame();
            Rig.Press(Submit);
            Assert.EndsWith($"{Back.Id}:奥1=0;",Rig.Signals);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 開くのに使った決定で最初の項目を押さない(){
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Open:false);
        Rig.Frame(Submit);
        Rig.Set(Screen,Value=>Value with { Open=true });
        for(var Index=0;Index<60;Index++){ Rig.Frame(Submit); }
        Assert.Equal(("","ファイル"),Rig.At(Screen));
        Rig.Frame();
        Rig.Frame(Submit);
        Assert.Equal(("ファイル","新規作成"),Rig.At(Screen));
    }

    [Fact,Trait("Category","Unit")]
    public void 保存した画面ファイルはすぐ映り書き間違いの間は前の画面を残す(){
        using var Files=new UiScreenFiles();
        using var Rig=new UiScreenRig();
        var Look=Files.Look;
        var Path=Files.Screen("画面",false,"一","二");
        var Screen=Rig.Show(Path,Look);
        void Later(int Seconds){
            File.SetLastWriteTimeUtc(Path,new DateTime(2030,1,1,0,0,Seconds,DateTimeKind.Utc));
            for(var Index=0;Index<90;Index++){ Rig.Frame(); }
        }
        Rig.Frame();
        Rig.Press(Down);
        Assert.Equal("二",Rig[Screen].Selected);
        Files.Screen("画面",false,"零","二","三");
        Later(1);
        Assert.Equal("二",Rig[Screen].Selected);
        Rig.Press(Down);
        Assert.Equal("三",Rig[Screen].Selected);
        Files.Write("画面.cgeui","""{"schema":""");
        Later(2);
        Rig.Press(Submit);
        Assert.Equal($"{Screen.Id}:三=0;",Rig.Signals);
        Files.Screen("画面",false,"四");
        Later(3);
        Assert.Equal("四",Rig[Screen].Selected);
    }
}
