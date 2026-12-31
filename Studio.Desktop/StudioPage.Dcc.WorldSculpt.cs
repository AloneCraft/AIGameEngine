using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// #2 ワールド・スカルプト（地形ペイント＋3D カーブで道・川・崖＋自動散布＋固定小数点コライダー＆世界観監査）ワークスペース。
/// </summary>
internal sealed class DccWorldSculptPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccWorldSculptRecipe,DccMeshData,DccWorldScatterOutput,DccSavedAssetResult> SaveAndPlace;
    private readonly Func<DccDungeonRecipe,DccDungeonBuildResult,DccSavedAssetResult>? SaveDungeon;

    private readonly ToggleButton RaiseTab,LowerTab,SmoothTab,RoadTab,RiverTab,DungeonTab;
    private readonly Image MapImage=new(){Stretch=Stretch.Uniform};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private DccWorldSculptRecipe Recipe=DccWorldSculptRecipe.CreateDefault();
    private DccDungeonRecipe DungeonRecipe=DccDungeonRecipe.CreatePreset(DccArchitectureTheme.StoneDungeon);
    private DccDungeonBuildResult? LastDungeon;
    private DccWorldScatterOutput? LastScatter;
    private string ActiveTool="raise";
    private float BrushRadius=3.0f;
    private float BrushStrength=0.55f;
    private bool Painting;

    internal DccWorldSculptPane(
        Action<string> Notify,
        Func<DccWorldSculptRecipe,DccMeshData,DccWorldScatterOutput,DccSavedAssetResult> SaveAndPlace,
        Func<DccDungeonRecipe,DccDungeonBuildResult,DccSavedAssetResult>? SaveDungeon=null){
        this.Notify=Notify;
        this.SaveAndPlace=SaveAndPlace;
        this.SaveDungeon=SaveDungeon;

        this.RaiseTab=MakeTab("plus","盛る",()=>this.SetTool("raise"));
        this.LowerTab=MakeTab("minus","削る",()=>this.SetTool("lower"));
        this.SmoothTab=MakeTab("brush","ならす",()=>this.SetTool("smooth"));
        this.RoadTab=MakeTab("curve","道カーブ",()=>this.SetTool("road"));
        this.RiverTab=MakeTab("layers","川カーブ",()=>this.SetTool("river"));
        this.DungeonTab=MakeTab("cube","建築・ダンジョン",()=>this.SetTool("dungeon"));

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.RaiseTab);
        TopBar.Children.Add(this.LowerTab);
        TopBar.Children.Add(this.SmoothTab);
        TopBar.Children.Add(this.RoadTab);
        TopBar.Children.Add(this.RiverTab);
        TopBar.Children.Add(this.DungeonTab);
        TopBar.Children.Add(Ui.Button("check","自動散布＆監査",()=>{
            if(this.ActiveTool=="dungeon"){this.DungeonRecipe.Seed++;this.RebuildDungeon();}else{this.RunScatter();}
        }));
        TopBar.Children.Add(Ui.PrimaryButton("save","GLB保存＋シーン配置",this.SaveWorld));

        var CanvasBorder=new Border{
            Background=Ui.Brush("UiVoid"),
            BorderBrush=Ui.Brush("UiHover"),
            BorderThickness=new Thickness(1),
            Child=this.MapImage
        };
        CanvasBorder.PointerPressed+=this.OnPointerPressed;
        CanvasBorder.PointerMoved+=this.OnPointerMoved;
        CanvasBorder.PointerReleased+=(_,_)=>this.Painting=false;

        var Options=new StackPanel{Spacing=UiScale.Gap};
        Options.Children.Add(Ui.Line("sliders","ワールド＆建築設定"));
        Options.Children.Add(MakeSlider("ブラシ半径 (m)",1.0,7.0,this.BrushRadius,V=>this.BrushRadius=(float)V));
        Options.Children.Add(MakeSlider("ブラシ強さ",0.1,1.5,this.BrushStrength,V=>this.BrushStrength=(float)V));
        Options.Children.Add(MakeSlider("石柱密度 (/100m²)",0.5,8.0,2.5,V=>{
            if(this.Recipe.ScatterRules.Count>0){this.Recipe.ScatterRules[0].DensityPer100Sqm=(float)V;if(this.ActiveTool!="dungeon"){this.RunScatter();}}
        }));
        Options.Children.Add(MakeSlider("ダンジョン部屋数",2,8,this.DungeonRecipe.RoomCount,V=>{
            this.DungeonRecipe.RoomCount=(int)Math.Round(V);
            if(this.ActiveTool=="dungeon"){this.RebuildDungeon();}
        }));
        var ThemeBox=new ComboBox{MinWidth=160};
        AutomationProperties.SetName(ThemeBox,"建築テーマ");
        ThemeBox.Items.Add("石造ダンジョン");
        ThemeBox.Items.Add("城の大広間");
        ThemeBox.Items.Add("村の民家");
        ThemeBox.Items.Add("古代神殿");
        ThemeBox.SelectedIndex=0;
        ThemeBox.SelectionChanged+=(_,_)=>{
            var Theme=ThemeBox.SelectedIndex switch{
                1=>DccArchitectureTheme.CastleHall,
                2=>DccArchitectureTheme.VillageHouse,
                3=>DccArchitectureTheme.RuinedTemple,
                _=>DccArchitectureTheme.StoneDungeon
            };
            this.DungeonRecipe=DccDungeonRecipe.CreatePreset(Theme);
            if(this.ActiveTool=="dungeon"){this.RebuildDungeon();}
        };
        Options.Children.Add(ThemeBox);
        Options.Children.Add(new TextBlock{
            Text="地形モードでは左ドラッグで盛る/削る、建築・ダンジョンモードでは固定小数点コライダー・扉ヒンジ・BFS到達検証付きの部屋＆廊下を一括生成します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(CanvasBorder);
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Options};
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SetTool("raise");
        this.RunScatter();
    }

    internal void SetDungeonMode(bool Enabled)=>this.SetTool(Enabled?"dungeon":"raise");

    private void SetTool(string Tool){
        this.ActiveTool=Tool;
        this.RaiseTab.IsChecked=Tool=="raise";
        this.LowerTab.IsChecked=Tool=="lower";
        this.SmoothTab.IsChecked=Tool=="smooth";
        this.RoadTab.IsChecked=Tool=="road";
        this.RiverTab.IsChecked=Tool=="river";
        this.DungeonTab.IsChecked=Tool=="dungeon";
        if(Tool=="dungeon"){this.RebuildDungeon();}else{this.RunScatter();}
    }

    private void RebuildDungeon(){
        this.LastDungeon=DccDungeonGenerator.Build(this.DungeonRecipe);
        const int Size=360;
        using var Bitmap=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(14,14,22));
        var W=this.LastDungeon.Width;
        var H=this.LastDungeon.Height;
        var Cw=(float)Size/W;
        var Ch=(float)Size/H;
        for(var Y=0;Y<H;Y++){
            for(var X=0;X<W;X++){
                var Cell=this.LastDungeon.Cells[Y*W+X];
                var Color=Cell switch{
                    DccDungeonCellKind.Wall=>new SKColor(96,90,118),
                    DccDungeonCellKind.Floor=>new SKColor(46,42,60),
                    DccDungeonCellKind.Door=>new SKColor(232,172,82),
                    DccDungeonCellKind.Stairs=>new SKColor(102,226,158),
                    DccDungeonCellKind.Torch=>new SKColor(255,124,78),
                    _=>new SKColor(16,15,24)
                };
                using var Paint=new SKPaint{Color=Color,Style=SKPaintStyle.Fill};
                Canvas.DrawRect(X*Cw+1,Y*Ch+1,Cw-2,Ch-2,Paint);
            }
        }
        this.MapImage.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=$"建築・ダンジョン ({this.DungeonRecipe.Name}) · {this.LastDungeon.RoomCount} 部屋 / 扉ヒンジ {this.LastDungeon.DoorCount} / 松明 {this.LastDungeon.TorchCount} / コライダー {this.LastDungeon.Colliders.Count} / BFS到達:{(this.LastDungeon.IsPathReachable?$"OK({this.LastDungeon.ShortestPathLength}歩)":"NG")}";
    }

    private void OnPointerPressed(object Sender,PointerRoutedEventArgs Args){
        if(Sender is not FrameworkElement Elem){return;}
        this.Painting=true;
        this.ApplyAtPointer(Elem,Args.GetCurrentPoint(Elem).Position);
    }

    private void OnPointerMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.Painting||Sender is not FrameworkElement Elem){return;}
        if(this.ActiveTool is "road" or "river"){return;}
        this.ApplyAtPointer(Elem,Args.GetCurrentPoint(Elem).Position);
    }

    private void ApplyAtPointer(FrameworkElement Elem,Windows.Foundation.Point Pt){
        var W=Math.Max(1.0,Elem.ActualWidth);
        var H=Math.Max(1.0,Elem.ActualHeight);
        var Span=(this.Recipe.GridSize-1)*this.Recipe.CellSizeMeters;
        var Half=Span*0.5f;
        var WorldX=(float)(Math.Clamp(Pt.X/W,0.0,1.0)*Span-Half);
        var WorldZ=(float)(Math.Clamp(Pt.Y/H,0.0,1.0)*Span-Half);

        if(this.ActiveTool is "road" or "river"){
            var Kind=this.ActiveTool=="river"?DccWorldPathKind.River:DccWorldPathKind.Road;
            var Curve=this.Recipe.PathCurves.FirstOrDefault(C=>C.Kind==Kind);
            if(Curve==null){
                Curve=new DccWorldPathCurve{Name=Kind==DccWorldPathKind.River?"River":"Road",Kind=Kind};
                this.Recipe.PathCurves.Add(Curve);
            }
            Curve.Points.Add(new DccWorldPoint2(WorldX,WorldZ));
        }else{
            var Brush=this.ActiveTool switch{
                "lower"=>DccTerrainBrushKind.Lower,
                "smooth"=>DccTerrainBrushKind.Smooth,
                _=>DccTerrainBrushKind.Raise
            };
            DccWorldSculptEngine.ApplyBrush(this.Recipe,WorldX,WorldZ,this.BrushRadius,this.BrushStrength,Brush);
        }
        this.RunScatter();
    }

    private void RunScatter(){
        this.LastScatter=DccWorldSculptEngine.EvaluateAndScatter(this.Recipe);
        this.RedrawTerrain();
        var AuditStatus=this.LastScatter.StyleAudit.Passed?"世界観チェック合格":"世界観注意あり";
        this.SummaryText.Text=$"ワールド造形: {this.Recipe.GridSize}x{this.Recipe.GridSize} 格子 · 道 {this.LastScatter.RoadCellCount} セル / 川 {this.LastScatter.RiverCellCount} セル · 自動散布 {this.LastScatter.Instances.Count} 個（固定小数点コライダー付）· {AuditStatus}";
    }

    private void SaveWorld(){
        if(this.ActiveTool=="dungeon"){
            var Built=this.LastDungeon??DccDungeonGenerator.Build(this.DungeonRecipe);
            if(this.SaveDungeon!=null){
                var SavedD=this.SaveDungeon(this.DungeonRecipe,Built);
                this.SummaryText.Text=$"建築・ダンジョン保存＋配置完了 · {SavedD.RelativePath} + {string.Join(" + ",SavedD.SidecarRelativePaths)}";
                this.Notify($"建築・ダンジョンを保存しました · {SavedD.RelativePath}");
            }
            return;
        }
        var Scatter=this.LastScatter??DccWorldSculptEngine.EvaluateAndScatter(this.Recipe);
        var Mesh=DccWorldSculptEngine.BuildTerrainMesh(this.Recipe);
        var Saved=this.SaveAndPlace(this.Recipe,Mesh,Scatter);
        this.SummaryText.Text=$"ワールド保存＋シーン配置完了 · {Saved.RelativePath} + {string.Join(" + ",Saved.SidecarRelativePaths)}（散布 {Scatter.Instances.Count} 個）";
        this.Notify($"ワールド・スカルプトを保存しました · {Saved.RelativePath}");
    }

    private void RedrawTerrain(){
        const int Size=360;
        using var Bitmap=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(14,16,22));

        var N=this.Recipe.GridSize;
        var CellPx=(float)Size/Math.Max(1,N-1);
        for(var Z=0;Z<N-1;Z++){
            for(var X=0;X<N-1;X++){
                var H=this.Recipe.Heights[Z*N+X];
                var Color=HeightToColor(H);
                using var Paint=new SKPaint{Color=Color,Style=SKPaintStyle.Fill};
                Canvas.DrawRect(X*CellPx,Z*CellPx,CellPx+0.8f,CellPx+0.8f,Paint);
            }
        }

        // 道・川カーブ描画
        var Span=(N-1)*this.Recipe.CellSizeMeters;
        var Half=Span*0.5f;
        float ToPx(float World)=>(World+Half)/Math.Max(0.1f,Span)*Size;
        foreach(var Curve in this.Recipe.PathCurves){
            if(Curve.Points.Count<2){continue;}
            using var PathPaint=new SKPaint{
                Color=Curve.Kind==DccWorldPathKind.River?new SKColor(68,168,245,220):Curve.Kind==DccWorldPathKind.Road?new SKColor(210,186,138,220):new SKColor(175,152,190,220),
                StrokeWidth=Math.Clamp(Curve.WidthMeters/Span*Size,3f,14f),
                Style=SKPaintStyle.Stroke,
                StrokeCap=SKStrokeCap.Round,
                IsAntialias=true
            };
            for(var I=0;I<Curve.Points.Count-1;I++){
                Canvas.DrawLine(ToPx(Curve.Points[I].X),ToPx(Curve.Points[I].Z),ToPx(Curve.Points[I+1].X),ToPx(Curve.Points[I+1].Z),PathPaint);
            }
        }

        // 散布アセットマーカー描画
        if(this.LastScatter!=null){
            using var PillarPaint=new SKPaint{Color=new SKColor(246,214,120),Style=SKPaintStyle.Fill,IsAntialias=true};
            using var TreePaint=new SKPaint{Color=new SKColor(102,226,138),Style=SKPaintStyle.Fill,IsAntialias=true};
            using var RockPaint=new SKPaint{Color=new SKColor(198,196,214),Style=SKPaintStyle.Fill,IsAntialias=true};
            foreach(var Inst in this.LastScatter.Instances){
                var Px=ToPx(Inst.PositionMm.X/1000f);
                var Pz=ToPx(Inst.PositionMm.Z/1000f);
                var Paint=Inst.AssetName.Contains("pillar",StringComparison.OrdinalIgnoreCase)?PillarPaint
                    :Inst.AssetName.Contains("tree",StringComparison.OrdinalIgnoreCase)?TreePaint:RockPaint;
                Canvas.DrawCircle(Px,Pz,3.5f*Inst.Scale,Paint);
            }
        }

        this.MapImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    private static SKColor HeightToColor(float H){
        if(H<-0.15f){return new SKColor(34,88,148);}
        var T=Math.Clamp((H+0.2f)/2.2f,0f,1f);
        var R=(byte)(46+T*118);
        var G=(byte)(98+T*90);
        var B=(byte)(62+T*66);
        return new SKColor(R,G,B);
    }

    private static ToggleButton MakeTab(string Icon,string Label,Action OnClick){
        var Btn=new ToggleButton();
        Ui.SetIcon(Btn,Icon);
        Ui.SetLabel(Btn,Label);
        AutomationProperties.SetName(Btn,Label);
        Btn.Click+=(_,_)=>OnClick();
        return Btn;
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var Slider=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/24.0,Value=Value};
        AutomationProperties.SetName(Slider,Label);
        Slider.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.##}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(Slider);
        return Box;
    }
}
