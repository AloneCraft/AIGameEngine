using System.Globalization;
using System.Text.Json;
using AIGameEngine.Authoring;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private void RunPhysicsDiagnostics(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text="ゲームを開いてください。";return;}
        this.AfterMapCheck("物理を調べる","調べる","調べませんでした。",()=>this.DiagnosePhysics(Sender));
    }
    private async void DiagnosePhysics(object Sender){
        try{
            var Frames=new NumberBox{Header="計測フレーム数",Value=120,Minimum=1,Maximum=600,SmallChange=1};
            var Input=new TextBox{Header="入力シーケンス（任意）",PlaceholderText="W@1-8;Space@4-5",MaxLength=2000};
            var Request=new UiDialog{
                XamlRoot=this.DialogRoot,Title="物理精度のプレイテスト",PrimaryButtonText="計測",CloseButtonText="戻る",
                Content=new StackPanel{Spacing=2,Children={Frames,Input}},
            };
            if(await Request.ShowAsync()!=ContentDialogResult.Primary){return;}
            if(!double.IsFinite(Frames.Value)||Frames.Value<1||Frames.Value>600||Frames.Value!=Math.Truncate(Frames.Value)){
                this.Status.Text="フレーム数には 1～600 の整数を指定してください。";
                return;
            }

            PlaytestResult? Result=null;
            Document? Scene=null;
            await this.Run(Sender,async Name=>{
                this.ClearPhysicsOverlay();
                if(this.ViewportDocument is {} Preview&&this.Workspace.Read(Name,Preview.Path)==Preview){Scene=Preview;}
                this.Status.Text="GPU で物理精度を計測しています…";
                Result=await Playtest.Run(this.Workspace,Name,(int)Frames.Value,Input.Text,this.Lifetime.Token);
            });
            if(Result==null||this.Lifetime.IsCancellationRequested){return;}
            if(Scene!=null&&this.Game is {} Name&&this.ViewportDocument==Scene&&this.Workspace.Read(Name,Scene.Path)==Scene){
                this.LoadPhysicsOverlay(Scene,Result.Report);
            }
            var Content=await this.BuildPhysicsDiagnostics(Result);
            this.Status.Text="物理精度の計測が完了しました";
            this.Feedback("saved",this.StatusPanel);
            await new UiDialog{
                XamlRoot=this.DialogRoot,Title="物理精度",Content=Content,CloseButtonText="閉じる",
            }.ShowAsync();
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }

    private async Task<ScrollViewer> BuildPhysicsDiagnostics(PlaytestResult Result){
        await using var Source=File.OpenRead(Result.Screenshot);
        using var BitmapStream=new InMemoryRandomAccessStream();
        await Source.CopyToAsync(BitmapStream.AsStreamForWrite(),this.Lifetime.Token);
        BitmapStream.Seek(0);
        var Bitmap=new BitmapImage();
        await Bitmap.SetSourceAsync(BitmapStream);
        var Image=new Image{Source=Bitmap,Stretch=Stretch.Uniform,MaxHeight=220};
        var Picture=new Grid{HorizontalAlignment=HorizontalAlignment.Center};
        var Markers=new Canvas{IsHitTestVisible=false};
        if(Bitmap.PixelWidth>0&&Bitmap.PixelHeight>0){
            var Aspect=(double)Bitmap.PixelWidth/Bitmap.PixelHeight;
            Picture.Width=Math.Min(420,220*Aspect);
            Picture.Height=Picture.Width/Aspect;
            Markers.Clip=new RectangleGeometry{Rect=new Rect(0,0,Picture.Width,Picture.Height)};
        }
        Picture.Children.Add(Image);
        Picture.Children.Add(Markers);
        var Panel=new StackPanel{
            Spacing=2,
            Children={Picture},
        };
        if(!Result.Report.TryGetProperty("physicsPrecision",out var Precision)||Precision.ValueKind!=JsonValueKind.Object){
            Panel.Children.Add(PhysicsText("このプレイテストには物理精度の記録がありません。"));
        }else{
            var Profile=ReportValue(Precision,"storageProfile");
            var Step=ReportValue(Precision,"storageStepAtOneMetre");
            Panel.Children.Add(PhysicsText($"保存型 {Profile} · 1 m 付近の分解能 {Step} m"));
            Panel.Children.Add(PhysicsText("参照座標系 "+ReportValue(Precision,"referenceFrameId")));
            if(Precision.TryGetProperty("substepTiming",out var Timing)&&Timing.ValueKind==JsonValueKind.Object){
                var Minimum=ReportValue(Timing,"minimum");
                var Maximum=ReportValue(Timing,"maximum");
                Panel.Children.Add(PhysicsText(ReportValue(Timing,"mode")=="adaptive"
                    ?$"適応刻み {Minimum}～{Maximum} サブステップ"
                    :$"固定刻み {Minimum} サブステップ"));
                if(Timing.TryGetProperty("lastCompleted",out var Last)&&Last.ValueKind==JsonValueKind.Object){
                    Panel.Children.Add(PhysicsText($"ティック {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · 実行 {ReportValue(Last,"count")} サブステップ"));
                    var Duration=FormatPhysicsDuration(Last,"substepSeconds");
                    var Final=FormatPhysicsDuration(Last,"lastSubstepSeconds");
                    Panel.Children.Add(PhysicsText(Duration==Final?$"刻み時間 {Duration}":$"刻み時間 {Duration} · 最終 {Final}"));
                }else{
                    Panel.Children.Add(PhysicsText("実行した刻みの記録はありません。"));
                }
            }
            if(Precision.TryGetProperty("domainAvailable",out var HasDomain)&&HasDomain.ValueKind==JsonValueKind.False){
                Panel.Children.Add(PhysicsText("このフレームに物理ワールドがありません。"));
            }else if(Precision.TryGetProperty("contactSamples",out var Samples)&&Samples.ValueKind==JsonValueKind.Array&&Samples.GetArrayLength()>0){
                foreach(var Contact in Samples.EnumerateArray()){
                    var (Label,Color)=PhysicsArithmeticStyle(ReportValue(Contact,"arithmetic"));
                    var Line=PhysicsText($"Entity {ReportValue(Contact,"firstEntityId")} / {ReportValue(Contact,"secondEntityId")} · {Label}");
                    Line.Foreground=new SolidColorBrush(Color);
                    Panel.Children.Add(Line);
                    if(Contact.TryGetProperty("points",out var Points)&&Points.ValueKind==JsonValueKind.Array&&Points.GetArrayLength()>0){
                        var Point=Points[0];
                        var Count=Points.GetArrayLength().ToString(CultureInfo.InvariantCulture);
                        Panel.Children.Add(PhysicsText($"接触点 {Count} 件 · 先頭の貫入深度 {ReportValue(Point,"penetrationMetres")} m"));
                        foreach(var Sample in Points.EnumerateArray()){
                            AddPhysicsMarker(Markers,Picture.Width,Picture.Height,Sample,Label,Color);
                        }
                    }
                }
                if(Precision.TryGetProperty("contactSamplesTruncated",out var Truncated)&&Truncated.ValueKind==JsonValueKind.True){
                    Panel.Children.Add(PhysicsText("さらに接触があります。元の JSON レポートに表示上限が適用されています。"));
                }
            }else{
                Panel.Children.Add(PhysicsText("このフレームに接触の記録がありません。"));
            }
        }
        return new ScrollViewer{Content=Panel,MaxHeight=470,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }

    private static void AddPhysicsMarker(Canvas Markers,double Width,double Height,JsonElement Sample,string Label,Windows.UI.Color Color){
        if(!double.IsFinite(Width)||Width<=0||!double.IsFinite(Height)||Height<=0
            ||!Sample.TryGetProperty("capturePosition",out var Position)||Position.ValueKind!=JsonValueKind.Object
            ||!TryCoordinate(Position,"x",out var X)||!TryCoordinate(Position,"y",out var Y)){return;}
        const double Diameter=11;
        var Marker=CreatePhysicsMarker(Label,Color);
        Canvas.SetLeft(Marker,X*Width-Diameter/2);
        Canvas.SetTop(Marker,Y*Height-Diameter/2);
        Markers.Children.Add(Marker);

        static bool TryCoordinate(JsonElement Position,string Name,out double Value){
            Value=default;
            return Position.TryGetProperty(Name,out var Coordinate)&&Coordinate.ValueKind==JsonValueKind.Number
                &&Coordinate.TryGetDouble(out Value)&&Value>=0&&Value<=1;
        }
    }

    private static Ellipse CreatePhysicsMarker(string Label,Windows.UI.Color Color){
        var Marker=new Ellipse{
            Width=11,Height=11,Fill=new SolidColorBrush(Color),
            Stroke=new SolidColorBrush(Colors.Black),StrokeThickness=1.5,
        };
        AutomationProperties.SetName(Marker,"接触位置 · "+Label);
        return Marker;
    }

    private static (string Label,Windows.UI.Color Color) PhysicsArithmeticStyle(string Value)=>Value switch{
        "Storage"=>("保存型で計算",Colors.LightSkyBlue),
        "WideFixed"=>("拡張整数で計算",Colors.SandyBrown),
        _=>("演算経路未記録",Colors.LightGray),
    };

    private static TextBlock PhysicsText(string Text)=>new(){Text=Text,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};

    private static string FormatPhysicsDuration(JsonElement Report,string Name)=>
        double.TryParse(ReportValue(Report,Name),NumberStyles.Float,CultureInfo.InvariantCulture,out var Seconds)&&double.IsFinite(Seconds)
            ?(Seconds*1000).ToString("G6",CultureInfo.InvariantCulture)+" ms":"—";

    private static string ReportValue(JsonElement Report,string Name)=>
        Report.ValueKind==JsonValueKind.Object&&Report.TryGetProperty(Name,out var Value)&&
        Value.ValueKind is JsonValueKind.String or JsonValueKind.Number?Value.ToString():"—";
}
