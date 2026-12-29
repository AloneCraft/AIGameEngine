using System.Numerics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
namespace CSharpGameEngine.Tests;
/// <summary>指で押す所。狭い行でも、決めた長さの四角の中なら届く。見た目と、カーソルで押す所は変わらない。</summary>
public class UiTouchSpec{
    private const float Finger=132f;
    private static UiMenuLayout Lay(UiMenu Menu,UiMenuState At)=>UiMenuLayout.Create(Menu,At,new(1920f,1080f),Measure);
    private static string Name(UiMenuHit Hit)=>Hit.Box?.Part?.Name??"";

    [Fact,Trait("Category","Unit")]
    public void 狭い行は決めた長さまで届き近い方を選ぶ(){
        //帯の行は、「ファイル」0〜145、「道具」145〜213、「設定」213〜281。高さは 40
        var Layout=Lay(Standard(),new("","ファイル"));
        //行の真下。縦は、中央の 20 から 66 まで届く
        Assert.Equal("",Name(Layout.HitAt(new(179f,60f))));
        Assert.Equal("道具",Name(Layout.HitAt(new(179f,60f),Finger)));
        Assert.Equal("道具",Name(Layout.HitAt(new(179f,85.9f),Finger)));
        Assert.Equal("",Name(Layout.HitAt(new(179f,86.1f),Finger)));
        //横に並ぶ行の下では、縁に近い方。「道具」と「設定」の境は 213
        Assert.Equal("道具",Name(Layout.HitAt(new(211f,60f),Finger)));
        Assert.Equal("設定",Name(Layout.HitAt(new(215f,60f),Finger)));
        //長さが足りている向きには広げない。「ファイル」の幅は 145
        Assert.Equal("ファイル",Name(Layout.HitAt(new(2f,60f),Finger)));
        //帯の面の上で、行の無い所。「設定」の中央は 247 なので、313 まで
        Assert.Equal("設定",Name(Layout.HitAt(new(312f,20f),Finger)));
        Assert.Equal("",Name(Layout.HitAt(new(314f,20f),Finger)));
        Assert.True(Layout.HitAt(new(314f,20f),Finger).IsOnSurface);
        Assert.False(Layout.HitAt(new(900f,700f),Finger).IsOnSurface);
    }

    [Fact,Trait("Category","Unit")]
    public void じかに触れた行は広げた行より先に選ぶ(){
        foreach(var State in Explore(Standard())){
            var Layout=Lay(Standard(),State);
            for(var X=1f;X<600f;X+=9f){
                for(var Y=1f;Y<400f;Y+=7f){
                    var Plain=Layout.HitAt(new(X,Y));
                    Assert.Equal(Plain,Layout.HitAt(new(X,Y),0f));
                    if(Plain.Box is null){ continue; }
                    Assert.Equal(Plain,Layout.HitAt(new(X,Y),Finger));
                }
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 開いた一覧の面の上では裏の行に届かない(){
        //一覧の面は (0,40)〜(197,208)、行は (4,44) から。面の縁の (2,42) は、行の外で、帯の「ファイル」にも近い
        var Layout=Lay(Standard(),new("ファイル","新規作成"));
        Assert.Equal((null,true),(Layout.HitAt(new(2f,42f)).Box,Layout.HitAt(new(2f,42f)).IsOnSurface));
        Assert.Equal("新規作成",Name(Layout.HitAt(new(2f,42f),Finger)));
        //一覧の外でも、一番手前の一覧の行へ届く。最後の行の中央は 184 なので、250 まで
        Assert.Equal("開き直す",Name(Layout.HitAt(new(100f,249f),Finger)));
        Assert.Equal("",Name(Layout.HitAt(new(100f,251f),Finger)));
    }

    [Fact,Trait("Category","Unit")]
    public void 小さくして傾けた行でも画面での長さは同じ(){
        var Menu=UiMenuSamples.Menu(InMenu(Item("甲")),"""{"menu":{"place":"center"},"item":{"width":40,"height":40,"scale":0.5,"tilt":90}}""");
        var Layout=Lay(Menu,new("","甲"));
        Assert.Equal("甲",Name(Layout.HitAt(new(960f,540f))));
        Assert.Equal("",Name(Layout.HitAt(new(960f,540f+11f))));
        foreach(var Way in new Vector2[]{new(1f,0f),new(-1f,0f),new(0f,1f),new(0f,-1f)}){
            Assert.Equal("甲",Name(Layout.HitAt(new Vector2(960f,540f)+Way*65f,Finger)));
            Assert.Equal("",Name(Layout.HitAt(new Vector2(960f,540f)+Way*67f,Finger)));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 指で押して離すと届いた行が決まりカーソルでは決まらない(){
        foreach(var (Reach,Wanted) in new[]{(Finger,"道具"),(0f,"")}){
            var Menu=Standard();
            var Control=new UiMenuControl();
            var At=Menu.Settle(new("","ファイル"));
            var Signals=new List<UiMenuSignal>();
            Control.Restart(default);
            var Down=new UiMenuInput(new Vector2(179f,60f),true,Reach:Reach);
            At=Control.Step(Menu,At,in Down,0.1f,Lay(Menu,At),Signals);
            Assert.Equal(Wanted,Control.Pressed);
            //指を離したフレームには、場所が無い
            At=Control.Step(Menu,At,default,0.1f,Lay(Menu,At),Signals);
            Assert.Equal(Wanted,At.Path);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 指の知らせは押した回数を失わず離した後は場所を持たない(){
        var Input=new PortableInput();
        //遅いフレームの間に、押して離した。押した事と離した事を、別のフレームに分けて渡す
        Input.Point(0.25f,0.5f,true,true,true);
        Input.Point(0.25f,0.5f,true,false,true);
        Assert.Equal(["Pressed"],Input.Drain().Select(static Event=>Event.Kind.ToString()));
        Assert.Equal((0.25f,0.5f,true,true,false),(Input.Cursor.X,Input.Cursor.Y,Input.Cursor.Inside,Input.IsFinger,Input.IsLifted));
        Assert.Equal(["Released"],Input.Drain().Select(static Event=>Event.Kind.ToString()));
        Assert.Equal((true,true),(Input.IsFinger,Input.IsLifted));
        Assert.Empty(Input.Drain());
        Assert.True(Input.IsLifted);
        //マウスは、離していても場所を持つ
        Input.Point(0.5f,0.5f,true);
        Assert.Empty(Input.Drain());
        Assert.Equal((false,false),(Input.IsFinger,Input.IsLifted));
    }
}
