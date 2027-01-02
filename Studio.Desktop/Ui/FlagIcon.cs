using AIGameEngine.Contracts;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>表示言語の国旗。Windows の絵文字には国旗がないので、図形で描く。英語は米国の旗にする。</summary>
internal static class FlagIcon{
    private const double Width=30,Height=20;

    internal static FrameworkElement Of(UiLanguage Language){
        var Flag=new Canvas{Width=Width,Height=Height};
        void Box(double Left,double Top,double Wide,double High,uint Color){
            var Made=new Rectangle{Width=Wide,Height=High,Fill=Brush(Color)};
            Canvas.SetLeft(Made,Left);
            Canvas.SetTop(Made,Top);
            Flag.Children.Add(Made);
        }
        void Dot(double X,double Y,double Radius,uint Color){
            var Made=new Ellipse{Width=Radius*2,Height=Radius*2,Fill=Brush(Color)};
            Canvas.SetLeft(Made,X-Radius);
            Canvas.SetTop(Made,Y-Radius);
            Flag.Children.Add(Made);
        }
        void Star(double X,double Y,double Radius){
            var Points=new PointCollection();
            for(var Index=0;Index<10;Index++){
                var Reach=Index%2==0?Radius:Radius*.4;
                var Angle=Math.PI*(Index/5d-.5);
                Points.Add(new Point(X+Reach*Math.Cos(Angle),Y+Reach*Math.Sin(Angle)));
            }
            Flag.Children.Add(new Polygon{Points=Points,Fill=Brush(0xFFDE00)});
        }
        void Half(double X,double Y,double Radius,bool Upper,uint Color){
            var Points=new PointCollection();
            var From=Upper?Math.PI:0;
            for(var Index=0;Index<=12;Index++){
                var Angle=From+Math.PI*Index/12;
                Points.Add(new Point(X+Radius*Math.Cos(Angle),Y+Radius*Math.Sin(Angle)));
            }
            Flag.Children.Add(new Polygon{Points=Points,Fill=Brush(Color)});
        }
        switch(Language){
            case UiLanguage.Japanese:
                Box(0,0,Width,Height,0xFFFFFF);
                Dot(15,10,6,0xBC002D);
                break;
            case UiLanguage.English:
                for(var Stripe=0;Stripe<7;Stripe++){Box(0,Stripe*Height/7,Width,Height/7,Stripe%2==0?0xB22234u:0xFFFFFFu);}
                Box(0,0,14,Height*4/7,0x3C3B6E);
                for(var Row=0;Row<3;Row++){
                    for(var Column=0;Column<4;Column++){Dot(2+Column*3.4,2+Row*3.6,.8,0xFFFFFF);}
                }
                break;
            case UiLanguage.Spanish:
                Box(0,0,Width,Height,0xAA151B);
                Box(0,5,Width,10,0xF1BF00);
                Box(7,7,3,6,0xAA151B);
                break;
            case UiLanguage.Chinese:
                Box(0,0,Width,Height,0xDE2910);
                Star(6,6,4);
                Star(12,2.5,1.4);
                Star(14,5,1.4);
                Star(14,8.5,1.4);
                Star(12,11,1.4);
                break;
            case UiLanguage.Korean:
                Box(0,0,Width,Height,0xFFFFFF);
                Half(15,10,5,true,0xCD2E3A);
                Half(15,10,5,false,0x0047A0);
                foreach(var (Left,Top) in new[]{(3d,3d),(22d,3d),(3d,13d),(22d,13d)}){
                    for(var Bar=0;Bar<3;Bar++){Box(Left,Top+Bar*1.6,5,1,0x000000);}
                }
                break;
        }
        return new Viewbox{Child=Flag,Width=UiScale.Size(18),Height=UiScale.Size(12),VerticalAlignment=VerticalAlignment.Center};
    }

    private static SolidColorBrush Brush(uint Color)=>new(Windows.UI.Color.FromArgb(255,(byte)(Color>>16),(byte)(Color>>8),(byte)Color));
}
