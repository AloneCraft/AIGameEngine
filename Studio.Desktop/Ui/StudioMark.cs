using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using XamlGeometry=Microsoft.UI.Xaml.Media.Geometry;
using Path=Microsoft.UI.Xaml.Shapes.Path;

namespace AIGameEngine.Studio;

/// <summary>窓の左上に置く「AI」の印。輪の中に文字を線で描く。同じ形の <c>Assets/AppIcon.png</c> をタスクバーに使う。</summary>
public sealed partial class StudioMark:UserControl {
    public StudioMark(){
        this.IsTabStop=false;
        AutomationProperties.SetName(this,"AIGameEngine Studio");
        var Board=new Canvas{Width=48,Height=48};
        var Ring=new Ellipse{Width=43,Height=43,StrokeThickness=2.4,Stroke=Ui.Brush("UiVioletSoft"),Fill=Ui.Brush("UiVoid")};
        Canvas.SetLeft(Ring,2.5);
        Canvas.SetTop(Ring,2.5);
        Board.Children.Add(Ring);
        Board.Children.Add(Line("M11.5 33.5L20 14.5L28.5 33.5M14.8 27H25.2","UiInk"));
        Board.Children.Add(Line("M35 14.5V33.5","UiVioletSoft"));
        this.Content=new Viewbox{Child=Board};
    }
    private static Path Line(string Data,string Color)=>new(){
        Data=(XamlGeometry)XamlBindingHelper.ConvertValue(typeof(XamlGeometry),Data),Stroke=Ui.Brush(Color),StrokeThickness=4,
        StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
    };
}
