using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace AIGameEngine.Studio;

internal static class SceneGizmoOverlay {
    private static readonly Color[] Colors=[
        Color.FromArgb(255,255,100,100),Color.FromArgb(255,101,220,133),Color.FromArgb(255,96,172,255),
    ];

    internal static void Draw(Canvas Target,SceneGizmo? Gizmo){
        Target.Children.Clear();
        if(Gizmo==null){return;}
        for(int Index=0;Index<Colors.Length;Index++){
            if(Gizmo.ScreenAxis(Index) is not { } Axis){continue;}
            var Brush=new SolidColorBrush(Colors[Index]);
            Target.Children.Add(new Line{X1=Axis.A.X,Y1=Axis.A.Y,X2=Axis.B.X,Y2=Axis.B.Y,Stroke=Brush,StrokeThickness=3});
            var Handle=new Ellipse{Width=9,Height=9,Fill=Brush};
            Canvas.SetLeft(Handle,Axis.B.X-4.5);Canvas.SetTop(Handle,Axis.B.Y-4.5);
            Target.Children.Add(Handle);
        }
    }
}
