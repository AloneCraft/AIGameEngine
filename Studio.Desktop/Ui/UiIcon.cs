using XamlGeometry=Microsoft.UI.Xaml.Media.Geometry;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Path=Microsoft.UI.Xaml.Shapes.Path;
using Shape=Microsoft.UI.Xaml.Shapes.Shape;

namespace AIGameEngine.Studio;

/// <summary>
/// 線で描くアイコン。色は置いた場所の文字色に合わせ、大きさは「文字の大きさ」に合わせる。
/// 動かす部分ごとに線を分けて持ち、いつも元の線から描き直すので、拡大しても動かしてもにじまない。
/// </summary>
public sealed partial class UiIcon:UserControl{
    public static readonly DependencyProperty KindProperty=DependencyProperty.Register(
        nameof(Kind),typeof(string),typeof(UiIcon),new PropertyMetadata("",(Target,_)=>((UiIcon)Target).Draw()));
    private const double GrowMs=220,RestMs=160;
    private readonly CompositeTransform Zoom=new();
    private readonly CompositeTransform Move=new();
    // 線は 16×16 の枠で描き、Board でまとめて拡大する。
    private readonly Canvas Board=new(){IsHitTestVisible=false};
    private readonly Canvas Surface=new(){IsHitTestVisible=false};
    private IconPart[] Parts=[];
    private bool Moved;
    private double Drawn,PlayedAt=-1;
    private int Turn;

    public UiIcon(){
        this.IsTabStop=false;
        this.VerticalAlignment=VerticalAlignment.Center;
        this.Board.RenderTransform=this.Zoom;
        this.Surface.Children.Add(this.Board);
        this.Surface.RenderTransform=this.Move;
        this.Content=this.Surface;
        this.Resize(false);
        this.Loaded+=(_,_)=>{
            UiScale.Changed-=this.Grow;
            UiScale.Changed+=this.Grow;
            this.Resize(false);
        };
        this.Unloaded+=(_,_)=>UiScale.Changed-=this.Grow;
    }

    internal UiIcon(string Kind):this(){this.Kind=Kind;}

    public string Kind{
        get=>(string)this.GetValue(KindProperty);
        set=>this.SetValue(KindProperty,value);
    }

    private void Grow()=>this.Resize(true);
    /// <summary>場所の大きさはすぐに変え、線は前の大きさから滑らかに合わせる。</summary>
    private void Resize(bool Smooth){
        var Size=UiScale.Icon;
        this.Width=Size;
        this.Height=Size;
        this.Move.CenterX=Size/2;
        this.Move.CenterY=Size/2;
        var (From,Mine)=(this.Drawn,++this.Turn);
        if(!Smooth||From<=0){
            this.Fit(Size,Size);
            return;
        }
        UiMotion.Play(GrowMs,Part=>{
            if(Mine==this.Turn){this.Fit(From+(Size-From)*Part,Size);}
        });
    }
    private void Fit(double Shown,double Size){
        this.Drawn=Shown;
        this.Zoom.ScaleX=Shown/16;
        this.Zoom.ScaleY=Shown/16;
        this.Zoom.TranslateX=(Size-Shown)/2;
        this.Zoom.TranslateY=(Size-Shown)/2;
    }

    /// <summary>中心を保って、形だけを動かす。引数を省くと元の形に戻る。場所の取り方は変わらない。</summary>
    internal void Pose(double Scale=1,double Angle=0,double X=0,double Y=0,double ScaleX=1,double ScaleY=1){
        var Next=Scale!=1||Angle!=0||X!=0||Y!=0||ScaleX!=1||ScaleY!=1;
        if(!Next&&!this.Moved){return;}
        this.Moved=Next;
        this.Move.ScaleX=Scale*ScaleX;
        this.Move.ScaleY=Scale*ScaleY;
        this.Move.Rotation=Angle;
        this.Move.TranslateX=X;
        this.Move.TranslateY=Y;
    }

    /// <summary>種類ごとの動きの、始めてから <paramref name="Seconds"/> 秒後の形にする。</summary>
    internal void Play(double Seconds){
        this.PlayedAt=Math.Max(0,Seconds);
        this.Show(1);
    }
    /// <summary>種類ごとの動きをやめ、今の形から元の形へ戻す。</summary>
    internal void Rest(){
        if(this.PlayedAt<0){return;}
        var At=this.PlayedAt;
        UiMotion.Play(RestMs,Part=>{
            // 戻る途中でまた動き始めたら、そちらに任せる。
            if(this.PlayedAt!=At){return;}
            this.Show(1-Part);
            if(Part>=1){this.PlayedAt=-1;}
        });
    }
    private void Show(double Amount){
        for(var Index=0;Index<this.Parts.Length&&Index<this.Board.Children.Count;Index++){
            var Line=this.Board.Children[Index];
            var To=this.Parts[Index].Move(this.PlayedAt).Part(Amount);
            var At=(CompositeTransform)Line.RenderTransform;
            (At.ScaleX,At.ScaleY,At.Rotation,At.TranslateX,At.TranslateY)=(To.ScaleX,To.ScaleY,To.Angle,To.X,To.Y);
            Line.Opacity=To.Opacity;
        }
    }

    private void Draw(){
        this.Board.Children.Clear();
        this.PlayedAt=-1;
        this.Parts=[];
        if(!UiIcons.Paths.TryGetValue(this.Kind,out var Data)){return;}
        this.Parts=UiIconMotion.Of(this.Kind);
        var Lines=Data.Split('M',StringSplitOptions.RemoveEmptyEntries);
        for(var Index=0;Index<this.Parts.Length;Index++){
            var Part=this.Parts[Index];
            var End=Index+1<this.Parts.Length?this.Parts[Index+1].From:Lines.Length;
            var Line=new Path{
                Data=(XamlGeometry)XamlBindingHelper.ConvertValue(typeof(XamlGeometry),"M"+string.Join('M',Lines[Part.From..End])),
                StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,IsHitTestVisible=false,
                RenderTransform=new CompositeTransform{CenterX=Part.CenterX,CenterY=Part.CenterY},
            };
            Line.SetBinding(Shape.StrokeProperty,new Binding{Source=this,Path=new PropertyPath(nameof(this.Foreground))});
            if(UiIcons.IsFilled(this.Kind)){Line.SetBinding(Shape.FillProperty,new Binding{Source=this,Path=new PropertyPath(nameof(this.Foreground))});}
            this.Board.Children.Add(Line);
        }
    }
}
