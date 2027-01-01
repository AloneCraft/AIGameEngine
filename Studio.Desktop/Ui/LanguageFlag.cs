using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>言語の前に置く国旗。絵文字の国旗は Windows では字になるので、図形で描く。小さく出すので、細部は省く。</summary>
internal static class LanguageFlag{
    private const double Width=30,Height=20;

    internal static FrameworkElement Of(string Code){
        var Flag=new Canvas{Width=Width,Height=Height};
        switch(Code){
            case "en":
                Box(Flag,0xFFFFFF,0,0,Width,Height);
                for(var Stripe=0;Stripe<7;Stripe++){Box(Flag,0xB22234,0,Stripe*2*Height/13,Width,Height/13);}
                Box(Flag,0x3C3B6E,0,0,Width*.45,Height*7/13);
                for(var Row=0;Row<3;Row++){
                    for(var Column=0;Column<4;Column++){Circle(Flag,0xFFFFFF,2+Column*3.2,2+Row*3.4,.8);}
                }
                break;
            case "es":
                Box(Flag,0xAA151B,0,0,Width,Height);
                Box(Flag,0xF1BF00,0,Height/4,Width,Height/2);
                Box(Flag,0xAA151B,7,7,4,6);
                break;
            case "zh":
                Box(Flag,0xEE1C25,0,0,Width,Height);
                Star(Flag,6,6,4);
                foreach(var (X,Y) in new[]{(12.0,2.5),(14.0,4.8),(14.0,7.8),(12.0,10.0)}){Star(Flag,X,Y,1.3);}
                break;
            case "ko":
                Box(Flag,0xFFFFFF,0,0,Width,Height);
                Half(Flag,0xCD2E3A,false);
                Half(Flag,0x0047A0,true);
                foreach(var (X,Y) in new[]{(2.5,3.0),(22.5,3.0),(2.5,13.0),(22.5,13.0)}){
                    for(var Bar=0;Bar<3;Bar++){Box(Flag,0x000000,X,Y+Bar*1.6,5,1);}
                }
                break;
            default:
                Box(Flag,0xFFFFFF,0,0,Width,Height);
                Circle(Flag,0xBC002D,Width/2,Height/2,Height*.3);
                break;
        }
        return new Viewbox{Child=Flag,Height=UiScale.Size(13),VerticalAlignment=VerticalAlignment.Center};
    }

    private static SolidColorBrush Paint(int Color)=>new(Windows.UI.Color.FromArgb(255,(byte)(Color>>16),(byte)(Color>>8),(byte)Color));
    private static void Put(Canvas Flag,Shape Shape,double X,double Y){
        Canvas.SetLeft(Shape,X);
        Canvas.SetTop(Shape,Y);
        Flag.Children.Add(Shape);
    }
    private static void Box(Canvas Flag,int Color,double X,double Y,double Wide,double High)=>
        Put(Flag,new Rectangle{Width=Wide,Height=High,Fill=Paint(Color)},X,Y);
    private static void Circle(Canvas Flag,int Color,double X,double Y,double Radius)=>
        Put(Flag,new Ellipse{Width=Radius*2,Height=Radius*2,Fill=Paint(Color)},X-Radius,Y-Radius);
    private static void Star(Canvas Flag,double X,double Y,double Radius){
        var Points=new PointCollection();
        for(var Corner=0;Corner<10;Corner++){
            var Angle=Math.PI*Corner/5;
            var Length=Corner%2==0?Radius:Radius*.4;
            Points.Add(new Point(X+Length*Math.Sin(Angle),Y-Length*Math.Cos(Angle)));
        }
        Flag.Children.Add(new Polygon{Points=Points,Fill=Paint(0xFFFF00)});
    }
    /// <summary>韓国の旗の円の上半分か下半分。</summary>
    private static void Half(Canvas Flag,int Color,bool Lower){
        var Points=new PointCollection();
        for(var Step=0;Step<=16;Step++){
            var Angle=Math.PI*Step/16;
            Points.Add(new Point(Width/2-5*Math.Cos(Angle),Height/2+(Lower?5:-5)*Math.Sin(Angle)));
        }
        Flag.Children.Add(new Polygon{Points=Points,Fill=Paint(Color)});
    }
}
