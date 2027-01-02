using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>クエスト、ボス、動線、植物の画面が共に使う、絵の枠と、マウスの操作。</summary>
internal sealed partial class DccNextGenSuitePane{
    private static readonly SKColor Back=new(20,18,28);
    private Func<string> GameDirectory=static ()=>"";
    private bool IsPointerReady;
    private SKPoint? DragFrom;

    /// <summary>保存先のゲームと、開いているシーンをつなぐ。画面を開くたびに呼ぶ。</summary>
    internal void ConnectPlay(Func<string> GameDirectory,Func<string?> SceneText){
        this.GameDirectory=GameDirectory;
        this.SceneText=SceneText;
        this.ConnectBars();
        if(this.IsPointerReady){return;}
        this.IsPointerReady=true;
        var Frame=this.CanvasFrame;
        Frame.SizeChanged+=(_,_)=>{
            if(this.ActiveMode is not(3 or 5)){this.RenderActive();}
        };
        Frame.PointerPressed+=(_,Args)=>{
            var At=PlaceOf(Args,Frame);
            if(!Args.GetCurrentPoint(Frame).Properties.IsLeftButtonPressed){return;}
            Frame.CapturePointer(Args.Pointer);
            this.DragFrom=At;
            if(this.ActiveMode==0){this.PressQuest(At);}
        };
        Frame.PointerMoved+=(_,Args)=>{
            if(this.DragFrom is not {} From){return;}
            var At=PlaceOf(Args,Frame);
            var Move=At-From;
            if(Move==default){return;}
            this.DragFrom=At;
            switch(this.ActiveMode){
                case 0: this.DragQuest(At,Move); break;
                case 4: this.TurnFoliage(Move); break;
                default: break;
            }
        };
        Frame.PointerReleased+=(_,Args)=>{
            Frame.ReleasePointerCapture(Args.Pointer);
            if(this.DragFrom==null){return;}
            this.DragFrom=null;
            if(this.ActiveMode==0){this.ReleaseQuest(PlaceOf(Args,Frame));}
        };
        Frame.PointerCaptureLost+=(_,_)=>{
            this.DragFrom=null;
            this.QuestLink=null;
        };
        OwnWheel.Mark(Frame);
        Frame.PointerWheelChanged+=(_,Args)=>{
            if(this.ActiveMode!=0){return;}
            this.ZoomQuest(PlaceOf(Args,Frame),Args.GetCurrentPoint(Frame).Properties.MouseWheelDelta);
            Args.Handled=true;
        };
    }

    private static SKPoint PlaceOf(PointerRoutedEventArgs Args,Border Frame){
        var At=Args.GetCurrentPoint(Frame).Position;
        return new((float)(At.X-Frame.BorderThickness.Left),(float)(At.Y-Frame.BorderThickness.Top));
    }

    /// <summary>絵の枠いっぱいに、画面の画素数で描く。描く側の座標は、画面の座標と同じになる。</summary>
    private void Paint(Action<SKCanvas,int,int> Draw){
        const double MostPixels=4_000_000;
        // 前の道具の絵の縦横比が残っているので、絵ではなく枠の大きさで決める。まだ出ていなければ、仮の大きさで描く。
        var (Wide,High)=(760,420);
        if(this.CanvasFrame.ActualWidth>40&&this.CanvasFrame.ActualHeight>40){
            var Edge=this.CanvasFrame.BorderThickness;
            (Wide,High)=((int)(this.CanvasFrame.ActualWidth-Edge.Left-Edge.Right),(int)(this.CanvasFrame.ActualHeight-Edge.Top-Edge.Bottom));
        }
        var Factor=Math.Min(Math.Max(1,this.XamlRoot?.RasterizationScale??1),Math.Sqrt(MostPixels/(Wide*High)));
        using var Bmp=new SKBitmap(new SKImageInfo((int)Math.Ceiling(Wide*Factor),(int)Math.Ceiling(High*Factor),SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=DccPreview.Canvas(Bmp,Wide);
        C.Clear(Back);
        Draw(C,Wide,High);
        C.Flush();
        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
    }

    private void RenderActive(){
        switch(this.ActiveMode){
            case 0: this.RenderQuest(); break;
            case 1: this.RenderBoss(); break;
            case 2: this.RenderFlow(); break;
            case 3: this.RenderCamera(); break;
            case 4: this.RenderFoliage(); break;
            default: break;
        }
    }

    /// <summary>今の編集が保存されていなければ、確かめてから見本に替える。</summary>
    private void Swap(FrameworkElement Anchor,bool IsEdited,Action Work){
        if(IsEdited){DccAsk.Show(Anchor,T("今の編集は保存していません。見本に替えると消えます。","Current edits are unsaved and will be lost if you use the sample.","La edición actual no está guardada y se perderá al usar el ejemplo.","当前编辑尚未保存，替换为示例后会丢失。","지금 편집은 저장하지 않았습니다. 예제로 바꾸면 사라집니다."),T("見本に替える","Use sample","Usar ejemplo","替换为示例","예제로 바꾸기"),this.SayCamera,Work);}
        else{DccRecipeBar.Attempt(this.SayCamera,Work);}
    }

    private static Button SampleButton(string Label,Action<Button> Clicked){
        var Made=Ui.Button("spark",Label);
        Made.Click+=(_,_)=>Clicked(Made);
        return Made;
    }

    private static Border Card(UIElement Inside)=>new(){Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Child=Inside};

    /// <summary>幅に収まらない文字は、終わりを「…」にする。</summary>
    private static string Shorten(string Text,SKFont Font,float Width){
        if(Font.MeasureText(Text)<=Width){return Text;}
        var Count=Text.Length;
        while(Count>0&&Font.MeasureText(Text[..Count]+"…")>Width){Count--;}
        return Text[..Count]+"…";
    }
}
