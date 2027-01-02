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
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private void RunPhysicsDiagnostics(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text=T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요.");return;}
        this.AfterMapCheck(T("物理を調べる","Examine physics","Revisar la física","检查物理","물리 조사"),T("調べる","Examine","Revisar","检查","조사"),T("調べませんでした。","Physics was not examined.","No se revisó la física.","未进行检查。","조사하지 않았습니다."),()=>this.DiagnosePhysics(Sender));
    }
    private async void DiagnosePhysics(object Sender){
        try{
            var Frames=new NumberBox{Header=T("計測フレーム数","Frames to measure","Fotogramas a medir","测量帧数","측정 프레임 수"),Value=120,Minimum=1,Maximum=600,SmallChange=1};
            var Input=new TextBox{Header=T("入力シーケンス（任意）","Input sequence (optional)","Secuencia de entrada (opcional)","输入序列（可选）","입력 순서(선택)"),PlaceholderText="W@1-8;Space@4-5",MaxLength=2000};
            var Request=new UiDialog{
                XamlRoot=this.DialogRoot,Title=T("物理精度のプレイテスト","Physics accuracy playtest","Prueba de precisión física","物理精度试玩测试","물리 정밀도 플레이테스트"),PrimaryButtonText=T("計測","Measure","Medir","测量","측정"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기"),
                Content=new StackPanel{Spacing=2,Children={Frames,Input}},
            };
            if(await Request.ShowAsync()!=ContentDialogResult.Primary){return;}
            if(!double.IsFinite(Frames.Value)||Frames.Value<1||Frames.Value>600||Frames.Value!=Math.Truncate(Frames.Value)){
                this.Status.Text=T("フレーム数には 1～600 の整数を指定してください。","Enter a whole number of frames from 1 to 600.","Indica un número entero de fotogramas entre 1 y 600.","帧数请输入 1～600 的整数。","프레임 수는 1~600의 정수로 지정하세요.");
                return;
            }

            PlaytestResult? Result=null;
            Document? Scene=null;
            await this.Run(Sender,async Name=>{
                this.ClearPhysicsOverlay();
                if(this.ViewportDocument is {} Preview&&this.Workspace.Read(Name,Preview.Path)==Preview){Scene=Preview;}
                this.Status.Text=T("GPU で物理精度を計測しています…","Measuring physics accuracy on the GPU…","Midiendo la precisión física en la GPU…","正在用 GPU 测量物理精度…","GPU에서 물리 정밀도를 측정 중…");
                Result=await Playtest.Run(this.Workspace,Name,(int)Frames.Value,Input.Text,this.Lifetime.Token);
            });
            if(Result==null||this.Lifetime.IsCancellationRequested){return;}
            if(Scene!=null&&this.Game is {} Name&&this.ViewportDocument==Scene&&this.Workspace.Read(Name,Scene.Path)==Scene){
                this.LoadPhysicsOverlay(Scene,Result.Report);
            }
            var Content=await this.BuildPhysicsDiagnostics(Result);
            this.Status.Text=T("物理精度の計測が完了しました","Physics accuracy measured","Medición de precisión física terminada","物理精度测量完成","물리 정밀도 측정 완료");
            this.Feedback("saved",this.StatusPanel);
            await new UiDialog{
                XamlRoot=this.DialogRoot,Title=T("物理精度","Physics accuracy","Precisión física","物理精度","물리 정밀도"),Content=Content,CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기"),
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
            Panel.Children.Add(PhysicsText(T("このプレイテストには物理精度の記録がありません。","This playtest has no physics accuracy record.","Esta prueba no tiene registro de precisión física.","此试玩测试没有物理精度记录。","이 플레이테스트에는 물리 정밀도 기록이 없습니다.")));
        }else{
            var Profile=ReportValue(Precision,"storageProfile");
            var Step=ReportValue(Precision,"storageStepAtOneMetre");
            Panel.Children.Add(PhysicsText(T($"保存型 {Profile} · 1 m 付近の分解能 {Step} m",$"Storage type {Profile} · resolution near 1 m: {Step} m",$"Tipo de almacenamiento {Profile} · resolución cerca de 1 m: {Step} m",$"存储类型 {Profile} · 1 m 附近分辨率 {Step} m",$"저장형 {Profile} · 1 m 부근 분해능 {Step} m")));
            Panel.Children.Add(PhysicsText(T("参照座標系 ","Reference frame ","Sistema de referencia ","参考坐标系 ","기준 좌표계 ")+ReportValue(Precision,"referenceFrameId")));
            if(Precision.TryGetProperty("substepTiming",out var Timing)&&Timing.ValueKind==JsonValueKind.Object){
                var Minimum=ReportValue(Timing,"minimum");
                var Maximum=ReportValue(Timing,"maximum");
                Panel.Children.Add(PhysicsText(ReportValue(Timing,"mode")=="adaptive"
                    ?T($"適応刻み {Minimum}～{Maximum} サブステップ",$"Adaptive step: {Minimum}–{Maximum} substeps",$"Paso adaptativo: {Minimum}–{Maximum} subpasos",$"自适应步长 {Minimum}～{Maximum} 子步",$"적응 간격 {Minimum}~{Maximum} 서브스텝")
                    :T($"固定刻み {Minimum} サブステップ",$"Fixed step: {Minimum} substeps",$"Paso fijo: {Minimum} subpasos",$"固定步长 {Minimum} 子步",$"고정 간격 {Minimum} 서브스텝")));
                if(Timing.TryGetProperty("lastCompleted",out var Last)&&Last.ValueKind==JsonValueKind.Object){
                    Panel.Children.Add(PhysicsText(T($"ティック {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · 実行 {ReportValue(Last,"count")} サブステップ",$"Tick {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · ran {ReportValue(Last,"count")} substeps",$"Tick {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · {ReportValue(Last,"count")} subpasos ejecutados",$"Tick {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · 执行 {ReportValue(Last,"count")} 子步",$"틱 {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · {ReportValue(Last,"count")} 서브스텝 실행")));
                    var Duration=FormatPhysicsDuration(Last,"substepSeconds");
                    var Final=FormatPhysicsDuration(Last,"lastSubstepSeconds");
                    Panel.Children.Add(PhysicsText(Duration==Final?T($"刻み時間 {Duration}",$"Step time {Duration}",$"Duración del paso {Duration}",$"步长时间 {Duration}",$"간격 시간 {Duration}"):T($"刻み時間 {Duration} · 最終 {Final}",$"Step time {Duration} · last {Final}",$"Duración del paso {Duration} · último {Final}",$"步长时间 {Duration} · 最终 {Final}",$"간격 시간 {Duration} · 마지막 {Final}")));
                }else{
                    Panel.Children.Add(PhysicsText(T("実行した刻みの記録はありません。","No record of executed steps.","No hay registro de pasos ejecutados.","没有已执行步长的记录。","실행한 간격 기록이 없습니다.")));
                }
            }
            if(Precision.TryGetProperty("domainAvailable",out var HasDomain)&&HasDomain.ValueKind==JsonValueKind.False){
                Panel.Children.Add(PhysicsText(T("このフレームに物理ワールドがありません。","This frame has no physics world.","Este fotograma no tiene mundo físico.","此帧没有物理世界。","이 프레임에는 물리 월드가 없습니다.")));
            }else if(Precision.TryGetProperty("contactSamples",out var Samples)&&Samples.ValueKind==JsonValueKind.Array&&Samples.GetArrayLength()>0){
                foreach(var Contact in Samples.EnumerateArray()){
                    var (Label,Color)=PhysicsArithmeticStyle(ReportValue(Contact,"arithmetic"));
                    var Line=PhysicsText($"Entity {ReportValue(Contact,"firstEntityId")} / {ReportValue(Contact,"secondEntityId")} · {Label}");
                    Line.Foreground=new SolidColorBrush(Color);
                    Panel.Children.Add(Line);
                    if(Contact.TryGetProperty("points",out var Points)&&Points.ValueKind==JsonValueKind.Array&&Points.GetArrayLength()>0){
                        var Point=Points[0];
                        var Count=Points.GetArrayLength().ToString(CultureInfo.InvariantCulture);
                        Panel.Children.Add(PhysicsText(T($"接触点 {Count} 件 · 先頭の貫入深度 {ReportValue(Point,"penetrationMetres")} m",$"{Count} contact points · first penetration depth {ReportValue(Point,"penetrationMetres")} m",$"{Count} puntos de contacto · penetración del primero {ReportValue(Point,"penetrationMetres")} m",$"接触点 {Count} 个 · 首个穿透深度 {ReportValue(Point,"penetrationMetres")} m",$"접촉점 {Count}개 · 첫 관통 깊이 {ReportValue(Point,"penetrationMetres")} m")));
                        foreach(var Sample in Points.EnumerateArray()){
                            AddPhysicsMarker(Markers,Picture.Width,Picture.Height,Sample,Label,Color);
                        }
                    }
                }
                if(Precision.TryGetProperty("contactSamplesTruncated",out var Truncated)&&Truncated.ValueKind==JsonValueKind.True){
                    Panel.Children.Add(PhysicsText(T("さらに接触があります。元の JSON レポートに表示上限が適用されています。","There are more contacts. The source JSON report applies a display limit.","Hay más contactos. El informe JSON de origen limita cuántos muestra.","还有更多接触。原始 JSON 报告应用了显示上限。","접촉이 더 있습니다. 원본 JSON 보고서에 표시 상한이 적용되어 있습니다.")));
                }
            }else{
                Panel.Children.Add(PhysicsText(T("このフレームに接触の記録がありません。","This frame has no contact record.","Este fotograma no registra contactos.","此帧没有接触记录。","이 프레임에는 접촉 기록이 없습니다.")));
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
        AutomationProperties.SetName(Marker,T("接触位置 · ","Contact position · ","Posición de contacto · ","接触位置 · ","접촉 위치 · ")+Label);
        return Marker;
    }

    private static (string Label,Windows.UI.Color Color) PhysicsArithmeticStyle(string Value)=>Value switch{
        "Storage"=>(T("保存型で計算","Computed in storage type","Calculado en el tipo almacenado","以存储类型计算","저장형으로 계산"),Colors.LightSkyBlue),
        "WideFixed"=>(T("拡張整数で計算","Computed with wide integers","Calculado con enteros ampliados","以扩展整数计算","확장 정수로 계산"),Colors.SandyBrown),
        _=>(T("演算経路未記録","Arithmetic path not recorded","Ruta de cálculo sin registrar","运算路径未记录","연산 경로 기록 없음"),Colors.LightGray),
    };

    private static TextBlock PhysicsText(string Text)=>new(){Text=Text,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};

    private static string FormatPhysicsDuration(JsonElement Report,string Name)=>
        double.TryParse(ReportValue(Report,Name),NumberStyles.Float,CultureInfo.InvariantCulture,out var Seconds)&&double.IsFinite(Seconds)
            ?(Seconds*1000).ToString("G6",CultureInfo.InvariantCulture)+" ms":"—";

    private static string ReportValue(JsonElement Report,string Name)=>
        Report.ValueKind==JsonValueKind.Object&&Report.TryGetProperty(Name,out var Value)&&
        Value.ValueKind is JsonValueKind.String or JsonValueKind.Number?Value.ToString():"—";
}
