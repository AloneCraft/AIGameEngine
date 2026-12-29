using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 3D 造形ワークスペース（粘土スカルプト・カーブ描画・パーツ合体/くり抜き）。
/// <see cref="DccSculptLayer"/> / <see cref="DccSdfNode"/> / <see cref="DccSdfMesher"/> / <see cref="DccCurveTube"/> をリアルタイム操作する。
/// </summary>
internal sealed class DccGeometryPane:UserControl {
    private enum Mode { Sculpt, Curve, Csg }

    private readonly Action<string> Notify;
    private readonly ToggleButton SculptTab,CurveTab,CsgTab;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly Border CanvasHost;
    private readonly StackPanel OptionsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private Mode Current=Mode.Sculpt;
    private readonly DccSculptLayer SculptLayer=new();
    private bool SculptSubtract;
    private float BrushRadius=0.18f;
    private float BrushStrength=1.0f;
    private bool Dragging;

    private readonly List<Vector3> CurvePoints=[
        new(-0.75f,-0.25f,0f),
        new(-0.20f,0.45f,0f),
        new(0.35f,-0.30f,0f),
        new(0.75f,0.25f,0f),
    ];
    private int DragCurveIndex=-1;
    private float CurveRadius=0.14f;

    private int CsgOperation; // 0=SmoothUnion, 1=Union, 2=Subtract
    private float CsgOffsetX=0.35f;
    private float CsgBlend=0.22f;

    private static readonly Vector3 BoundsMin=new(-1.2f,-1.2f,-1.2f);
    private static readonly Vector3 BoundsMax=new(1.2f,1.2f,1.2f);

    private readonly Action<DccMeshData,string>? SaveToScene;

    internal DccGeometryPane(Action<string> Notify,Action<DccMeshData,string>? SaveToScene=null){
        this.Notify=Notify;
        this.SaveToScene=SaveToScene;
        this.SculptTab=MakeTab("brush","粘土スカルプト",()=>this.SwitchMode(Mode.Sculpt));
        this.CurveTab=MakeTab("curve","カーブ描画",()=>this.SwitchMode(Mode.Curve));
        this.CsgTab=MakeTab("cube","パーツ合体・くり抜き",()=>this.SwitchMode(Mode.Csg));

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.SculptTab);
        TopBar.Children.Add(this.CurveTab);
        TopBar.Children.Add(this.CsgTab);
        TopBar.Children.Add(Ui.Button("check","メッシュ検証",this.ValidateCurrentMesh));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存＋配置",this.SaveCurrentMeshToScene));
        TopBar.Children.Add(Ui.Button("back","リセット",this.ResetCurrentMode));

        this.CanvasHost=new Border{
            Background=Ui.Brush("UiVoid"),
            BorderBrush=Ui.Brush("UiHover"),
            BorderThickness=new Thickness(1),
            Child=this.Preview
        };
        AutomationProperties.SetName(this.CanvasHost,"3D 造形プレビューキャンバス");
        this.CanvasHost.PointerPressed+=this.OnCanvasPressed;
        this.CanvasHost.PointerMoved+=this.OnCanvasMoved;
        this.CanvasHost.PointerReleased+=this.OnCanvasReleased;

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(240)});
        Body.Children.Add(this.CanvasHost);
        var Side=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),
            Padding=new Thickness(8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=this.OptionsPanel
        };
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var TopHost=new Border{
            Background=Ui.Brush("UiPanel"),
            Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        };
        Layout.Children.Add(TopHost);
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SwitchMode(Mode.Sculpt);
    }

    internal void SetMode(string ToolId){
        var Next=ToolId switch{
            "geo.curve"=>Mode.Curve,
            "geo.csg"=>Mode.Csg,
            _=>Mode.Sculpt,
        };
        this.SwitchMode(Next);
    }

    private static ToggleButton MakeTab(string Icon,string Label,Action OnClick){
        var Btn=new ToggleButton();
        Ui.SetIcon(Btn,Icon);
        Ui.SetLabel(Btn,Label);
        Btn.Click+=(_,_)=>OnClick();
        return Btn;
    }

    private void SwitchMode(Mode Next){
        this.Current=Next;
        this.SculptTab.IsChecked=Next==Mode.Sculpt;
        this.CurveTab.IsChecked=Next==Mode.Curve;
        this.CsgTab.IsChecked=Next==Mode.Csg;
        this.RebuildOptions();
        this.RenderPreview();
    }

    private void RebuildOptions(){
        this.OptionsPanel.Children.Clear();
        if(this.Current==Mode.Sculpt){
            this.OptionsPanel.Children.Add(Ui.Line("brush","粘土スカルプト設定"));
            var SubCheck=new CheckBox{IsChecked=this.SculptSubtract};
            Ui.SetIcon(SubCheck,"minus");
            Ui.SetLabel(SubCheck,"削る（オフで盛る）");
            SubCheck.Checked+=(_,_)=>{this.SculptSubtract=true;};
            SubCheck.Unchecked+=(_,_)=>{this.SculptSubtract=false;};
            this.OptionsPanel.Children.Add(SubCheck);
            this.OptionsPanel.Children.Add(LabeledSlider("ブラシ半径",0.08,0.40,this.BrushRadius,V=>{this.BrushRadius=(float)V;}));
            this.OptionsPanel.Children.Add(LabeledSlider("強さ",0.2,1.8,this.BrushStrength,V=>{this.BrushStrength=(float)V;}));
            this.OptionsPanel.Children.Add(Ui.Button("plus","中央へ盛り足す",()=>{
                this.SculptLayer.Strokes.Add(new DccSculptStroke(DccElementId.FromName("Sculpt","Center"),new Vector3(0.55f,0.62f,0.5f),this.BrushRadius,this.BrushStrength,this.SculptSubtract));
                this.RenderPreview();
            }));
            this.OptionsPanel.Children.Add(new TextBlock{Text="キャンバスをクリックまたはドラッグして粘土を盛る・削ることができます。",Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap,FontSize=UiScale.Small});
        }else if(this.Current==Mode.Curve){
            this.OptionsPanel.Children.Add(Ui.Line("curve","カーブ描画設定"));
            this.OptionsPanel.Children.Add(LabeledSlider("チューブ半径",0.05,0.35,this.CurveRadius,V=>{this.CurveRadius=(float)V;this.RenderPreview();}));
            this.OptionsPanel.Children.Add(Ui.Button("plus","制御点を末尾に追加",()=>{
                var Last=this.CurvePoints[^1];
                this.CurvePoints.Add(new Vector3(Math.Clamp(Last.X+0.25f,-0.95f,0.95f),Math.Clamp(-Last.Y*0.6f,-0.8f,0.8f),0f));
                this.RenderPreview();
            }));
            this.OptionsPanel.Children.Add(Ui.Button("trash","最後の制御点を削除",()=>{
                if(this.CurvePoints.Count>2){this.CurvePoints.RemoveAt(this.CurvePoints.Count-1);this.RenderPreview();}
            }));
            this.OptionsPanel.Children.Add(new TextBlock{Text="制御点（紫丸）をドラッグ移動、空白クリックで新規追加できます。",Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap,FontSize=UiScale.Small});
        }else{
            this.OptionsPanel.Children.Add(Ui.Line("cube","パーツ合体・くり抜き"));
            var Ops=new StackPanel{Spacing=UiScale.Gap};
            Ops.Children.Add(Ui.Button("cube","滑らか合体（SmoothUnion）",()=>{this.CsgOperation=0;this.RenderPreview();}));
            Ops.Children.Add(Ui.Button("plus","通常合体（Union）",()=>{this.CsgOperation=1;this.RenderPreview();}));
            Ops.Children.Add(Ui.Button("minus","くり抜き（Subtract）",()=>{this.CsgOperation=2;this.RenderPreview();}));
            this.OptionsPanel.Children.Add(Ops);
            this.OptionsPanel.Children.Add(LabeledSlider("パーツ B 横位置",-0.7,0.7,this.CsgOffsetX,V=>{this.CsgOffsetX=(float)V;this.RenderPreview();}));
            this.OptionsPanel.Children.Add(LabeledSlider("滑らか結合半径",0.02,0.5,this.CsgBlend,V=>{this.CsgBlend=(float)V;this.RenderPreview();}));
        }
    }

    private static StackPanel LabeledSlider(string Label,double Min,double Max,double Value,Action<double> OnChange){
        var Box=new StackPanel{Spacing=2};
        var Header=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var Slider=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/20.0,Value=Value};
        AutomationProperties.SetName(Slider,Label);
        Slider.ValueChanged+=(_,Args)=>{
            Header.Text=$"{Label}: {Args.NewValue:0.##}";
            OnChange(Args.NewValue);
        };
        Box.Children.Add(Header);
        Box.Children.Add(Slider);
        return Box;
    }

    private (float Nx,float Ny) ToNormalized(Windows.Foundation.Point Pt){
        var W=Math.Max(1.0,this.CanvasHost.ActualWidth);
        var H=Math.Max(1.0,this.CanvasHost.ActualHeight);
        return ((float)Math.Clamp(Pt.X/W,0.0,1.0),(float)Math.Clamp(Pt.Y/H,0.0,1.0));
    }

    private void OnCanvasPressed(object Sender,PointerRoutedEventArgs Args){
        var (Nx,Ny)=this.ToNormalized(Args.GetCurrentPoint(this.CanvasHost).Position);
        this.Dragging=true;
        this.CanvasHost.CapturePointer(Args.Pointer);
        if(this.Current==Mode.Sculpt){
            this.SculptLayer.Strokes.Add(new DccSculptStroke(DccElementId.FromName("Sculpt",$"S{this.SculptLayer.Strokes.Count}"),new Vector3(Nx,1f-Ny,0.5f),this.BrushRadius,this.BrushStrength,this.SculptSubtract));
            this.RenderPreview();
        }else if(this.Current==Mode.Curve){
            var World=new Vector3((Nx-0.5f)*2f,(0.5f-Ny)*2f,0f);
            this.DragCurveIndex=-1;
            for(var I=0;I<this.CurvePoints.Count;I++){
                if(Vector2.Distance(new(this.CurvePoints[I].X,this.CurvePoints[I].Y),new(World.X,World.Y))<0.14f){
                    this.DragCurveIndex=I;break;
                }
            }
            if(this.DragCurveIndex<0){
                this.CurvePoints.Add(World);
                this.DragCurveIndex=this.CurvePoints.Count-1;
            }
            this.RenderPreview();
        }
    }

    private void OnCanvasMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.Dragging){return;}
        var (Nx,Ny)=this.ToNormalized(Args.GetCurrentPoint(this.CanvasHost).Position);
        if(this.Current==Mode.Curve&&this.DragCurveIndex>=0&&this.DragCurveIndex<this.CurvePoints.Count){
            this.CurvePoints[this.DragCurveIndex]=new Vector3((Nx-0.5f)*2f,(0.5f-Ny)*2f,0f);
            this.RenderPreview();
        }
    }

    private void OnCanvasReleased(object Sender,PointerRoutedEventArgs Args){
        this.Dragging=false;
        this.DragCurveIndex=-1;
        this.CanvasHost.ReleasePointerCapture(Args.Pointer);
    }

    private DccSdfNode BuildActiveSdf(){
        if(this.Current==Mode.Sculpt){
            var Base=DccSdfNode.Sphere(Vector3.Zero,0.62f);
            return this.SculptLayer.ApplyToSdf(Base,BoundsMin,BoundsMax);
        }
        var BoxA=DccSdfNode.Box(new Vector3(-0.22f,0f,0f),new Vector3(0.48f,0.48f,0.48f));
        var SphereB=DccSdfNode.Sphere(new Vector3(this.CsgOffsetX,0.08f,0f),0.44f);
        return this.CsgOperation switch{
            1=>DccSdfNode.Union(BoxA,SphereB),
            2=>DccSdfNode.Subtract(BoxA,SphereB),
            _=>DccSdfNode.SmoothUnion(BoxA,SphereB,this.CsgBlend),
        };
    }

    private DccMeshData BuildCurrentMesh()=>this.Current==Mode.Curve
        ?DccCurveTube.Sweep(this.CurvePoints,this.CurveRadius,RadialSegments:10)
        :DccSdfMesher.ToMesh(this.BuildActiveSdf(),BoundsMin,BoundsMax,Resolution:14);

    private void SaveCurrentMeshToScene(){
        var Mesh=this.BuildCurrentMesh();
        var ModeLabel=this.Current switch{Mode.Curve=>"DccCurve",Mode.Csg=>"DccCsg",_=>"DccSculpt"};
        if(this.SaveToScene is { } Save){
            Save(Mesh,ModeLabel);
            this.SummaryText.Text=$"GLB 保存＋シーン反映を実行しました · {ModeLabel}（頂点 {Mesh.Positions.Length} / 三角形 {Mesh.TriangleCount}）";
        }else{
            this.ValidateCurrentMesh();
        }
    }

    private void ValidateCurrentMesh(){
        if(this.Current==Mode.Curve){
            var Mesh=DccCurveTube.Sweep(this.CurvePoints,this.CurveRadius,RadialSegments:10);
            var Check=Mesh.ValidateManifold();
            this.SummaryText.Text=$"カーブチューブ生成 OK · 制御点 {this.CurvePoints.Count} / 頂点 {Mesh.Positions.Length} / 三角形 {Mesh.TriangleCount} / 閉多様体 {(Check.IsClosedManifold?"合格":"要調整")}";
        }else{
            var Sdf=this.BuildActiveSdf();
            var Mesh=DccSdfMesher.ToMesh(Sdf,BoundsMin,BoundsMax,Resolution:14);
            var Check=Mesh.ValidateManifold();
            this.SummaryText.Text=$"SDF メッシュ化 OK · ストローク {this.SculptLayer.Strokes.Count} / 頂点 {Mesh.Positions.Length} / 三角形 {Mesh.TriangleCount} / 開辺 {Check.OpenEdgeCount} / 非多様体辺 {Check.NonManifoldEdgeCount}";
        }
        this.Notify(this.SummaryText.Text);
    }

    private void ResetCurrentMode(){
        if(this.Current==Mode.Sculpt){this.SculptLayer.Strokes.Clear();}
        else if(this.Current==Mode.Curve){
            this.CurvePoints.Clear();
            this.CurvePoints.AddRange([new(-0.75f,-0.25f,0f),new(-0.20f,0.45f,0f),new(0.35f,-0.30f,0f),new(0.75f,0.25f,0f)]);
        }else{this.CsgOperation=0;this.CsgOffsetX=0.35f;this.CsgBlend=0.22f;}
        this.RebuildOptions();
        this.RenderPreview();
        this.Notify("3D 造形ワークスペースを初期状態へ戻しました");
    }

    private void RenderPreview(){
        const int Size=320;
        using var Bitmap=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(15,14,20));

        if(this.Current==Mode.Curve){
            using var Grid=new SKPaint{Color=new SKColor(34,31,44),StrokeWidth=1};
            for(var I=0;I<=8;I++){
                var P=I*(Size/8f);
                Canvas.DrawLine(P,0,P,Size,Grid);
                Canvas.DrawLine(0,P,Size,P,Grid);
            }
            var Pts=this.CurvePoints.Select(P=>new SKPoint((P.X*0.5f+0.5f)*Size,(0.5f-P.Y*0.5f)*Size)).ToArray();
            using var TubePaint=new SKPaint{
                Color=new SKColor(124,96,214,190),
                StrokeWidth=Math.Max(6f,this.CurveRadius*Size*0.5f),
                StrokeCap=SKStrokeCap.Round,
                StrokeJoin=SKStrokeJoin.Round,
                Style=SKPaintStyle.Stroke,
                IsAntialias=true
            };
            using var CorePaint=new SKPaint{Color=new SKColor(220,208,255),StrokeWidth=2f,Style=SKPaintStyle.Stroke,IsAntialias=true};
            if(Pts.Length>0){
                var Builder=new SKPathBuilder();
                Builder.MoveTo(Pts[0]);
                for(var I=1;I<Pts.Length;I++){Builder.LineTo(Pts[I]);}
                using var Path=Builder.Detach();
                Canvas.DrawPath(Path,TubePaint);
                Canvas.DrawPath(Path,CorePaint);
            }
            using var DotFill=new SKPaint{Color=new SKColor(255,214,102),Style=SKPaintStyle.Fill,IsAntialias=true};
            foreach(var Pt in Pts){Canvas.DrawCircle(Pt,6f,DotFill);}
            this.SummaryText.Text=$"カーブ描画 · 制御点 {this.CurvePoints.Count} 点 / チューブ半径 {this.CurveRadius:0.00} m（ドラッグで移動、クリックで追加）";
        }else{
            var Sdf=this.BuildActiveSdf();
            var Pixels=Bitmap.GetPixelSpan();
            var LightDir=Vector3.Normalize(new Vector3(0.45f,0.65f,0.6f));
            for(var Py=0;Py<Size;Py+=2){
                var Wy=1.15f-(Py/(float)Size)*2.3f;
                for(var Px=0;Px<Size;Px+=2){
                    var Wx=(Px/(float)Size)*2.3f-1.15f;
                    var D=Sdf.Sample(new Vector3(Wx,Wy,0f));
                    byte R,G,B;
                    if(D<=0f){
                        var Nx=Sdf.Sample(new Vector3(Wx+0.02f,Wy,0f))-D;
                        var Ny=Sdf.Sample(new Vector3(Wx,Wy+0.02f,0f))-D;
                        var Nz=MathF.Sqrt(MathF.Max(0.001f,0.0008f-Nx*Nx-Ny*Ny));
                        var N=Vector3.Normalize(new Vector3(Nx,Ny,Nz));
                        var NdL=Math.Clamp(Vector3.Dot(N,LightDir)*0.65f+0.35f,0.18f,1f);
                        R=(byte)(138*NdL+32);
                        G=(byte)(108*NdL+24);
                        B=(byte)(220*NdL+30);
                    }else{
                        var Band=MathF.Abs(MathF.Sin(D*28f))<0.08f?14:0;
                        R=(byte)(18+Band);
                        G=(byte)(16+Band);
                        B=(byte)(26+Band);
                    }
                    for(var Dy=0;Dy<2&&Py+Dy<Size;Dy++){
                        for(var Dx=0;Dx<2&&Px+Dx<Size;Dx++){
                            var Off=((Py+Dy)*Size+(Px+Dx))*4;
                            Pixels[Off]=B;Pixels[Off+1]=G;Pixels[Off+2]=R;Pixels[Off+3]=255;
                        }
                    }
                }
            }
            this.SummaryText.Text=this.Current==Mode.Sculpt
                ?$"粘土スカルプト · ストローク {this.SculptLayer.Strokes.Count} 回 / 半径 {this.BrushRadius:0.00}（「メッシュ検証」で閉多様体を確認）"
                :$"パーツ合体・くり抜き · 演算 {(this.CsgOperation==0?"滑らか合体":this.CsgOperation==1?"通常合体":"くり抜き")} / オフセット {this.CsgOffsetX:0.00}";
        }
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
    }
}
