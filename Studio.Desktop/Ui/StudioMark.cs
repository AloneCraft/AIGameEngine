using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Shapes;
using Path=Microsoft.UI.Xaml.Shapes.Path;

namespace AIGameEngine.Studio;

/// <summary>窓の左上に置く「AI」の印。輪の中に文字を線で描く。同じ形の <c>Assets/AppIcon.png</c> をタスクバーに使う。</summary>
public sealed partial class StudioMark:UserControl{
    public StudioMark(){
        this.IsTabStop=false;
        AutomationProperties.SetName(this,"AIGameEngine Studio");
        var Board=new Canvas{Width=48,Height=48};
        var Back=new Ellipse{Width=43,Height=43,Fill=Ui.Brush("UiVoid")};
        Canvas.SetLeft(Back,2.5);
        Canvas.SetTop(Back,2.5);
        Board.Children.Add(Back);
        Board.Children.Add(new Path{Data=SmoothStroke.Ring(24,20.3f,2.4f),Fill=Ui.Brush("UiVioletSoft")});
        Board.Children.Add(Line("M11.5 33.5L20 14.5L28.5 33.5M14.8 27H25.2","UiInk"));
        Board.Children.Add(Line("M35 14.5V33.5","UiVioletSoft"));
        this.Content=new Viewbox{Child=Board};
    }
    private static Path Line(string Data,string Color)=>new(){Data=SmoothStroke.Outline(Data,4f),Fill=Ui.Brush(Color)};
}
