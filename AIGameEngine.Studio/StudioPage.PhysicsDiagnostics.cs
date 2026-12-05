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
    private async void RunPhysicsDiagnostics(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text="ゲームを開いてください。";return;}
        try{
            var Frames=new NumberBox{Header="計測フレーム数",Value=120,Minimum=1,Maximum=600,SmallChange=1,TextAlignment=TextAlignment.Right};
            var Input=new TextBox{Header="入力シーケンス（任意）",PlaceholderText="W@1-8;Space@4-5",MaxLength=2000};
            var Request=new ContentDialog{
                XamlRoot=this.XamlRoot,Title="物理精度のプレイテスト",PrimaryButtonText="計測",CloseButtonText="戻る",
                Content=new StackPanel{Spacing=8,Children={Frames,Input}},
            };
            if(await Request.ShowAsync()!=ContentDialogResult.Primary){return;}
            if(!double.IsFinite(Frames.Value)||Frames.Value<1||Frames.Value>600||Frames.Value!=Math.Truncate(Frames.Value)){
                this.Status.Text="フレーム数には 1～600 の整数を指定してください。";
                return;
            }
            PlaytestResult?Result=null;
            Document?Scene=null;
            await this.Run(Sender,async Name=>{
                this.ClearPhysicsOverlay();
                if(this.ViewportDocument is{}Preview&&this.Workspace.Read(Name,Preview.Path)==Preview){Scene=Preview;}
                this.Status.Text="D3D12 WARP で物理精度を計測しています…";
                Result=await Playtest.Run(this.Workspace,Name,(int)Frames.Value,Input.Text,this.Lifetime.Token);
            });
            if(Result==null||this.Lifetime.IsCancellationRequested){return;}
            if(Scene!=null&&this.Game is{}Name&&this.ViewportDocument==Scene&&this.Workspace.Read(Name,Scene.Path)==Scene){
                this.LoadPhysicsOverlay(Scene,Result.Report);
            }
            var Content=await this.BuildPhysicsDiagnostics(Result);
            this.Status.Text="物理精度の計測が完了しました";
            this.Feedback("saved",this.StatusPanel);
            await new ContentDialog{
                XamlRoot=this.XamlRoot,Title="物理精度",Content=Content,CloseButtonText="閉じる",
            }.ShowAsync();
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}catch(Exception Error){this.ShowError(Error);}
    }
    private async Task<ScrollViewer>BuildPhysicsDiagnostics(PlaytestResult Result){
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
                string 選んだ値;
                if(ReportValue(Timing,"mode")=="adaptive"){
                    選んだ値=$"適応刻み {Minimum}～{Maximum} サブステップ";
                }else{
                    選んだ値=$"固定刻み {Minimum} サブステップ";
                }
                Panel.Children.Add(PhysicsText(選んだ値));
                if(Timing.TryGetProperty("lastCompleted",out var Last)&&Last.ValueKind==JsonValueKind.Object){
                    Panel.Children.Add(PhysicsText($"ティック {ReportValue(Last,"tick")} · {ReportValue(Last,"tickRateHz")} Hz · 実行 {ReportValue(Last,"count")} サブステップ"));
                    var Duration=FormatPhysicsDuration(Last,"substepSeconds");
                    var Final=FormatPhysicsDuration(Last,"lastSubstepSeconds");
                    string 選んだ値2;
                    if(Duration==Final){
                        選んだ値2=$"刻み時間 {Duration}";
                    }else{
                        選んだ値2=$"刻み時間 {Duration} · 最終 {Final}";
                    }
                    Panel.Children.Add(PhysicsText(選んだ値2));
                }else{
                    Panel.Children.Add(PhysicsText("実行した刻みの記録はありません。"));
                }
            }
            if(Precision.TryGetProperty("localContactSolver",out var Solver)&&Solver.ValueKind==JsonValueKind.Object){
                string Dispatch;
                if(ReportValue(Solver,"dispatch")=="parallel"){
                    Dispatch="並列";
                }else{
                    Dispatch="直列";
                }
                var Summary=$"最終サブステップの領域内拘束 {ReportValue(Solver,"constraints")} 件 · {Dispatch} · ワーカー上限 {ReportValue(Solver,"workerLimit")}";
                if(Solver.TryGetProperty("islands",out var Islands)&&Islands.ValueKind==JsonValueKind.Number){
                    Summary+=$" · 拘束グループ {ReportValue(Solver,"islands")}";
                }
                Panel.Children.Add(PhysicsText(Summary));
            }
            if(Precision.TryGetProperty("crossFrameContactSolver",out var CrossSolver)&&CrossSolver.ValueKind==JsonValueKind.Object){
                string Dispatch;
                if(ReportValue(CrossSolver,"dispatch")=="parallel"){
                    Dispatch="並列";
                }else{
                    Dispatch="直列";
                }
                Panel.Children.Add(PhysicsText($"ティック {ReportValue(CrossSolver,"tick")} · 領域間拘束 {ReportValue(CrossSolver,"constraints")} 件 · 連成した領域内拘束 {ReportValue(CrossSolver,"coupledLocalConstraints")} 件"));
                Panel.Children.Add(PhysicsText($"{Dispatch} · ワーカー上限 {ReportValue(CrossSolver,"workerLimit")} · 拘束グループ {ReportValue(CrossSolver,"islands")}"));
            }
            if(Precision.TryGetProperty("domainAvailable",out var HasDomain)&&HasDomain.ValueKind==JsonValueKind.False){
                Panel.Children.Add(PhysicsText("このフレームに物理ワールドがありません。"));
            }else if(Precision.TryGetProperty("contactSamples",out var Samples)&&Samples.ValueKind==JsonValueKind.Array&&Samples.GetArrayLength()>0){
                foreach(var Contact in Samples.EnumerateArray()){
                    var(Label,Color)=PhysicsArithmeticStyle(ReportValue(Contact,"arithmetic"));
                    var Line=PhysicsText($"Entity {ReportValue(Contact,"firstEntityId")} / {ReportValue(Contact,"secondEntityId")} · {Label}");
                    Line.Foreground=new SolidColorBrush(Color);
                    Panel.Children.Add(Line);
                    var Reason=PhysicsPrecisionReasonLabel(ReportValue(Contact,"precisionReason"));
                    if(Reason!=null){Panel.Children.Add(PhysicsText(Reason));}
                    var Island=ReportValue(Contact,"constraintIslandId");
                    if(Island!="—"){
                        Panel.Children.Add(PhysicsText($"拘束グループ {Island}"));
                    }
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
                Panel.Children.Add(PhysicsText("このフレームに同一座標系内の接触の記録がありません。"));
            }
            if(Precision.TryGetProperty("spherePrecisionTransitions",out var Transitions)
                &&Transitions.ValueKind==JsonValueKind.Array&&Transitions.GetArrayLength()>0){
                Panel.Children.Add(PhysicsText("球接触の精度切り替え"));
                foreach(var Transition in Transitions.EnumerateArray()){
                    Panel.Children.Add(PhysicsText($"ティック {ReportValue(Transition,"tick")} · 接触 {ReportValue(Transition,"pairId")} · {ReportValue(Transition,"from")} → {ReportValue(Transition,"to")}"));
                    if(PhysicsPrecisionReasonLabel(ReportValue(Transition,"reason"))is{}Reason){
                        Panel.Children.Add(PhysicsText(Reason));
                    }
                }
                if(Precision.TryGetProperty("spherePrecisionTransitionsTruncated",out var HistoryTruncated)&&HistoryTruncated.ValueKind==JsonValueKind.True){
                    Panel.Children.Add(PhysicsText("直近16件を表示しています。"));
                }
            }
            if(Precision.TryGetProperty("crossFrameSphereImpacts",out var Impacts)&&Impacts.ValueKind==JsonValueKind.Array){
                foreach(var Impact in Impacts.EnumerateArray()){
                    Panel.Children.Add(PhysicsText($"座標系をまたぐ球の衝突 · ティック {ReportValue(Impact,"tick")} + {FormatPhysicsDuration(Impact,"secondsIntoTick")}"));
                    Panel.Children.Add(PhysicsText($"Entity {ReportValue(Impact,"firstEntityId")} / {ReportValue(Impact,"secondEntityId")} · 貫入 {ReportValue(Impact,"penetrationMetres")} m · 法線力積 {ReportValue(Impact,"normalImpulseNewtonSeconds")} N·s"));
                    Panel.Children.Add(PhysicsText($"{ReportValue(Impact,"firstFrameId")} → {ReportValue(Impact,"secondFrameId")}"));
                }
                if(Precision.TryGetProperty("crossFrameSphereImpactsTruncated",out var Truncated)&&Truncated.ValueKind==JsonValueKind.True){
                    Panel.Children.Add(PhysicsText("座標系をまたぐ球の衝突は先頭8件を記録しました。"));
                }
            }
            if(Precision.TryGetProperty("orbitalConservation",out var Orbit)&&Orbit.ValueKind==JsonValueKind.Object){
                this.AddOrbitalConservation(Panel,Orbit);
            }
        }
        return new ScrollViewer{Content=Panel,MaxHeight=470,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    private static string?PhysicsPrecisionReasonLabel(string Reason)=>Reason switch{
        "StorageProfile"=>"格納精度で判定",
        "StorageNeedsWiderArithmetic"=>"格納精度のままでは中間計算を確定できなかったため昇格",
        "ExactLocalGeometry"=>"相対位置と半径を正確に変換できたため局所精度で判定",
        "LocalGeometryNotExact"=>"相対位置または半径を正確に変換できなかったため高精度で判定",
        "LocalResultUncertain"=>"局所精度で判定を確定できなかったため高精度で再計算",
        "RetainedHighPrecision"=>"接触が継続しているため前回の高精度を維持",
        "ReturnedToLocalPrecision"=>"両精度の接触結果が一致したため局所精度に復帰",
        _=>null,
    };
    private void AddOrbitalConservation(StackPanel Panel,JsonElement Orbit){
        Panel.Children.Add(this.PhysicsText("軌道の保存量"));
        var Status=ReportValue(Orbit,"status");
        if(Status!="Success"){
            Panel.Children.Add(this.PhysicsText($"保存量を計測できませんでした · {Status}"));
            return;
        }
        Panel.Children.Add(this.PhysicsText($"積分ティック {ReportValue(Orbit,"integratedTick")} · 公開ティック {ReportValue(Orbit,"publishedTick")} · {ReportValue(Orbit,"bodyCount")} 天体"));
        Panel.Children.Add(this.PhysicsText($"慣性座標系 {ReportValue(Orbit,"inertialFrameId")} · 軌道の長さ1単位 = {ReportValue(Orbit,"metresPerLengthUnit")} m"));
        Panel.Children.Add(this.PhysicsText("運動量とエネルギーは物理量に重力定数 G を掛けた値です。"));
        Panel.Children.Add(this.PhysicsText("直線運動量 "+Vector("linearMomentum")));
        Panel.Children.Add(this.PhysicsText("直線運動量の残差 "+Vector("linearMomentumResidual")));
        Panel.Children.Add(this.PhysicsText("角運動量 "+Vector("angularMomentum")));
        Panel.Children.Add(this.PhysicsText($"全エネルギー {ReportValue(Orbit,"totalEnergy")} · 運動 {ReportValue(Orbit,"kineticEnergy")} · 重力ポテンシャル {ReportValue(Orbit,"potentialEnergy")}"));
        string Vector(string Name){
            if(!Orbit.TryGetProperty(Name,out var Value)||Value.ValueKind!=JsonValueKind.Object){return"—";}
            return$"R {ReportValue(Value,"R")} · U {ReportValue(Value,"U")} · F {ReportValue(Value,"F")}";
        }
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
    private static(string Label,Windows.UI.Color Color)PhysicsArithmeticStyle(string Value)=>Value switch{
        "Storage"=>("保存型で計算",Colors.LightSkyBlue),
        "WideFixed"=>("拡張整数で計算",Colors.SandyBrown),
        _=>("演算経路未記録",Colors.LightGray),
    };
    private TextBlock PhysicsText(string Text)=>new(){
        Text=Text,FontSize=this.ContentTextSize,TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true,
    };
    private static string FormatPhysicsDuration(JsonElement Report,string Name){
        if(double.TryParse(ReportValue(Report,Name),NumberStyles.Float,CultureInfo.InvariantCulture,out var Seconds)&&double.IsFinite(Seconds)){
            return(Seconds*1000).ToString("G6",CultureInfo.InvariantCulture)+" ms";
        }else{
            return"—";
        }
    }
    private static string ReportValue(JsonElement Report,string Name){
        if(Report.ValueKind==JsonValueKind.Object&&Report.TryGetProperty(Name,out var Value)&&
        Value.ValueKind is JsonValueKind.String or JsonValueKind.Number){
            return Value.ToString();
        }else{
            return"—";
        }
    }
}
