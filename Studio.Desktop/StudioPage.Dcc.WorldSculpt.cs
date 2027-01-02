using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 地形の高さ、道と川、自動の散布、建築・ダンジョンを編集し、当たり付きでシーンに置く画面。
/// </summary>
internal sealed class DccWorldSculptPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccWorldSculptRecipe,DccWorldScatterOutput,(DccSavedAssetResult Saved,bool Placed)> SaveAndPlace;
    private readonly Func<DccDungeonRecipe,DccDungeonBuildResult,(DccSavedAssetResult Saved,bool Placed)> SaveDungeon;
    private readonly DccRecipeBar WorldBar,DungeonBar;
    private readonly Slider DensitySlider,RoomSlider;
    private readonly CheckBox WaterBox;
    private readonly ComboBox ThemeBox;
    private readonly Border Canvas;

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
    private bool ShowingLoaded;

    internal DccWorldSculptPane(
        Action<string> Notify,
        Func<string> GameDirectory,
        Func<DccWorldSculptRecipe,DccWorldScatterOutput,(DccSavedAssetResult Saved,bool Placed)> SaveAndPlace,
        Func<DccDungeonRecipe,DccDungeonBuildResult,(DccSavedAssetResult Saved,bool Placed)> SaveDungeon){
        this.Notify=Notify;
        this.SaveAndPlace=SaveAndPlace;
        this.SaveDungeon=SaveDungeon;

        this.RaiseTab=MakeTab("plus",T("盛る","Raise","Elevar","隆起","쌓기"),()=>this.SetTool("raise"));
        this.LowerTab=MakeTab("minus",T("削る","Lower","Rebajar","削低","깎기"),()=>this.SetTool("lower"));
        this.SmoothTab=MakeTab("brush",T("ならす","Smooth","Suavizar","平整","고르기"),()=>this.SetTool("smooth"));
        this.RoadTab=MakeTab("curve",T("道カーブ","Road curve","Curva de camino","道路曲线","길 곡선"),()=>this.SetTool("road"));
        this.RiverTab=MakeTab("layers",T("川カーブ","River curve","Curva de río","河流曲线","강 곡선"),()=>this.SetTool("river"));
        this.DungeonTab=MakeTab("cube",T("建築・ダンジョン","Buildings / dungeon","Edificios / mazmorra","建筑·地牢","건축·던전"),()=>this.SetTool("dungeon"));

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.RaiseTab);
        TopBar.Children.Add(this.LowerTab);
        TopBar.Children.Add(this.SmoothTab);
        TopBar.Children.Add(this.RoadTab);
        TopBar.Children.Add(this.RiverTab);
        TopBar.Children.Add(this.DungeonTab);
        TopBar.Children.Add(Ui.Button("check",T("自動散布＆監査","Auto scatter + audit","Esparcir y auditar","自动散布并检查","자동 흩뿌리기+감사"),()=>{
            if(this.ActiveTool=="dungeon"){this.DungeonRecipe.Seed++;this.DungeonBar!.MarkChanged();this.RebuildDungeon();}else{this.RunScatter();}
        }));
        TopBar.Children.Add(Ui.PrimaryButton("save",T("GLB保存＋シーン配置","Save GLB + place","Guardar GLB + colocar","保存 GLB 并放置","GLB 저장+씬 배치"),this.SaveWorld));

        this.Canvas=new Border{
            Background=Ui.Brush("UiVoid"),
            BorderBrush=Ui.Brush("UiHover"),
            BorderThickness=new Thickness(1),
            Child=this.MapImage
        };
        this.MapImage.SizeChanged+=(_,_)=>this.RedrawMap();
        this.Canvas.PointerPressed+=this.OnPointerPressed;
        this.Canvas.PointerMoved+=this.OnPointerMoved;
        this.Canvas.PointerReleased+=(_,_)=>this.Painting=false;

        var Options=new StackPanel{Spacing=UiScale.Gap};
        Options.Children.Add(Ui.Line("sliders",T("ワールド＆建築設定","World & building settings","Ajustes de mundo y edificios","世界与建筑设置","월드·건축 설정")));
        this.WorldBar=new DccRecipeBar(T("地形","Terrain","Terreno","地形","지형"),GameDirectory,"Assets/Worlds",".terrain.json",this.Recipe.Name,this.LoadWorld,()=>this.ShowWorld(DccWorldSculptRecipe.CreateDefault()),Notify);
        this.DungeonBar=new DccRecipeBar(T("ダンジョン","Dungeon","Mazmorra","地牢","던전"),GameDirectory,"Assets/Worlds",".dungeon.json",this.DungeonRecipe.Name,this.LoadDungeon,
            ()=>this.ShowDungeon(DccDungeonRecipe.CreatePreset(DccArchitectureTheme.StoneDungeon)),Notify);
        Options.Children.Add(this.WorldBar);
        Options.Children.Add(this.DungeonBar);
        Options.Children.Add(MakeSlider(T("ブラシ半径 (m)","Brush radius (m)","Radio del pincel (m)","笔刷半径 (m)","브러시 반지름 (m)"),1.0,7.0,this.BrushRadius,V=>this.BrushRadius=(float)V,out _));
        Options.Children.Add(MakeSlider(T("ブラシ強さ","Brush strength","Fuerza del pincel","笔刷强度","브러시 세기"),0.1,1.5,this.BrushStrength,V=>this.BrushStrength=(float)V,out _));
        Options.Children.Add(MakeSlider(T("石柱密度 (/100m²)","Pillar density (/100m²)","Densidad de pilares (/100m²)","石柱密度 (/100m²)","돌기둥 밀도 (/100m²)"),0.5,8.0,2.5,V=>{
            if(this.ShowingLoaded||this.PillarRule() is not {} Rule){return;}
            Rule.DensityPer100Sqm=(float)V;
            this.WorldBar.MarkChanged();
            if(this.ActiveTool!="dungeon"){this.RunScatter();}
        },out this.DensitySlider));
        this.WaterBox=new CheckBox{Content=T("低い所に水を張る","Fill low areas with water","Agua en zonas bajas","低处注水","낮은 곳에 물 채우기"),IsChecked=this.Recipe.HasWater};
        AutomationProperties.SetName(this.WaterBox,T("低い所に水を張る","Fill low areas with water","Agua en zonas bajas","低处注水","낮은 곳에 물 채우기"));
        this.WaterBox.Click+=(_,_)=>{
            this.Recipe.HasWater=this.WaterBox.IsChecked==true;
            this.WorldBar.MarkChanged();
            if(this.ActiveTool!="dungeon"){this.RunScatter();}
        };
        Options.Children.Add(this.WaterBox);
        Options.Children.Add(MakeSlider(T("ダンジョン部屋数","Dungeon rooms","Salas de mazmorra","地牢房间数","던전 방 수"),2,8,this.DungeonRecipe.RoomCount,V=>{
            if(this.ShowingLoaded){return;}
            this.DungeonRecipe.RoomCount=(int)Math.Round(V);
            this.DungeonBar.MarkChanged();
            if(this.ActiveTool=="dungeon"){this.RebuildDungeon();}
        },out this.RoomSlider));
        this.ThemeBox=new ComboBox{MinWidth=160};
        AutomationProperties.SetName(this.ThemeBox,T("建築テーマ","Building theme","Tema arquitectónico","建筑主题","건축 테마"));
        foreach(var (_,Label) in Themes){this.ThemeBox.Items.Add(Label);}
        this.ThemeBox.SelectedIndex=0;
        this.ThemeBox.SelectionChanged+=(_,_)=>{
            if(this.ShowingLoaded||this.ThemeBox.SelectedIndex<0){return;}
            this.ShowDungeon(DccDungeonRecipe.CreatePreset(Themes[this.ThemeBox.SelectedIndex].Theme));
            this.DungeonBar.MarkChanged();
        };
        Options.Children.Add(this.ThemeBox);
        Options.Children.Add(new TextBlock{
            Text=T("地形は左ドラッグで盛る・削る。道と川は、押した所まで線を延ばします。保存すると、歩ける当たり付きでシーンに置き、同じ名前の地形は置き直します。","Left-drag to raise or lower terrain. Roads and rivers extend to where you click. Saving places it in the scene with walkable collision, replacing terrain of the same name.","Arrastre con el botón izquierdo para elevar o rebajar. Caminos y ríos llegan hasta donde pulse. Al guardar se coloca con colisión transitable y reemplaza el terreno del mismo nombre.","地形用左键拖动隆起或削低。道路和河流延伸到点击处。保存后带可行走碰撞放入场景，同名地形会被替换。","지형은 왼쪽 끌기로 쌓고 깎습니다. 길과 강은 누른 곳까지 이어집니다. 저장하면 걸을 수 있는 충돌과 함께 씬에 놓고, 같은 이름의 지형은 다시 놓습니다."),
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(this.Canvas);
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
        this.WorldBar.Visibility=Tool=="dungeon"?Visibility.Collapsed:Visibility.Visible;
        this.DungeonBar.Visibility=Tool=="dungeon"?Visibility.Visible:Visibility.Collapsed;
        if(Tool=="dungeon"){this.RebuildDungeon();}else{this.RunScatter();}
    }

    /// <summary>絵が置かれた大きさに合わせて描き直す。</summary>
    private void RedrawMap(){
        if(this.ActiveTool!="dungeon"){this.RedrawTerrain();}
        else if(this.LastDungeon!=null){this.RedrawDungeon(this.LastDungeon);}
    }

    private void RebuildDungeon(){
        this.LastDungeon=DccDungeonGenerator.Build(this.DungeonRecipe);
        this.RedrawDungeon(this.LastDungeon);
        var Reach=this.LastDungeon.IsPathReachable?T($"OK({this.LastDungeon.ShortestPathLength}歩)",$"OK({this.LastDungeon.ShortestPathLength} steps)",$"OK({this.LastDungeon.ShortestPathLength} pasos)",$"OK({this.LastDungeon.ShortestPathLength}步)",$"OK({this.LastDungeon.ShortestPathLength}걸음)"):"NG";
        this.SummaryText.Text=T($"建築・ダンジョン ({this.DungeonRecipe.Name}) · {this.LastDungeon.RoomCount} 部屋 / 扉ヒンジ {this.LastDungeon.DoorCount} / 松明 {this.LastDungeon.TorchCount} / コライダー {this.LastDungeon.Colliders.Count} / BFS到達:{Reach}",$"Buildings / dungeon ({this.DungeonRecipe.Name}) · {this.LastDungeon.RoomCount} rooms / door hinges {this.LastDungeon.DoorCount} / torches {this.LastDungeon.TorchCount} / colliders {this.LastDungeon.Colliders.Count} / BFS reach:{Reach}",$"Edificios / mazmorra ({this.DungeonRecipe.Name}) · {this.LastDungeon.RoomCount} salas / bisagras {this.LastDungeon.DoorCount} / antorchas {this.LastDungeon.TorchCount} / colisionadores {this.LastDungeon.Colliders.Count} / Alcance BFS:{Reach}",$"建筑·地牢 ({this.DungeonRecipe.Name}) · {this.LastDungeon.RoomCount} 个房间 / 门铰链 {this.LastDungeon.DoorCount} / 火把 {this.LastDungeon.TorchCount} / 碰撞体 {this.LastDungeon.Colliders.Count} / BFS 到达:{Reach}",$"건축·던전 ({this.DungeonRecipe.Name}) · {this.LastDungeon.RoomCount} 개 방 / 문 경첩 {this.LastDungeon.DoorCount} / 횃불 {this.LastDungeon.TorchCount} / 콜라이더 {this.LastDungeon.Colliders.Count} / BFS 도달:{Reach}");
    }

    private void RedrawDungeon(DccDungeonBuildResult Dungeon){
        const int Size=360;
        using var Bitmap=DccPreview.Bitmap(this.MapImage,Size,Size);
        using var Canvas=DccPreview.Canvas(Bitmap,Size);
        Canvas.Clear(new SKColor(14,14,22));
        var W=Dungeon.Width;
        var H=Dungeon.Height;
        // マスは正方形なので、縦と横を同じ倍率にして真ん中に置く。
        var Side=(float)Size/Math.Max(W,H);
        var Left=(Size-Side*W)*0.5f;
        var Top=(Size-Side*H)*0.5f;
        for(var Y=0;Y<H;Y++){
            for(var X=0;X<W;X++){
                var Cell=Dungeon.Cells[Y*W+X];
                var Color=Cell switch{
                    DccDungeonCellKind.Wall=>new SKColor(96,90,118),
                    DccDungeonCellKind.Floor=>new SKColor(46,42,60),
                    DccDungeonCellKind.Door=>new SKColor(232,172,82),
                    DccDungeonCellKind.Stairs=>new SKColor(102,226,158),
                    DccDungeonCellKind.Torch=>new SKColor(255,124,78),
                    _=>new SKColor(16,15,24)
                };
                using var Paint=new SKPaint{Color=Color,Style=SKPaintStyle.Fill};
                Canvas.DrawRect(Left+X*Side+0.5f,Top+Y*Side+0.5f,Side-1,Side-1,Paint);
            }
        }
        this.MapImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    private static (DccArchitectureTheme Theme,string Label)[] Themes=>[
        (DccArchitectureTheme.StoneDungeon,T("石造ダンジョン","Stone dungeon","Mazmorra de piedra","石造地牢","석조 던전")),
        (DccArchitectureTheme.CastleHall,T("城の大広間","Castle hall","Gran salón del castillo","城堡大厅","성의 대연회장")),
        (DccArchitectureTheme.VillageHouse,T("村の民家","Village house","Casa de aldea","村庄民居","마을 민가")),
        (DccArchitectureTheme.RuinedTemple,T("古代神殿","Ancient temple","Templo antiguo","古代神殿","고대 신전"))
    ];

    private DccWorldScatterRule? PillarRule()=>this.Recipe.ScatterRules.FirstOrDefault(static Rule=>DccScatterModels.IsPillar(Rule.AssetName));

    private void LoadWorld(string Json)=>this.ShowWorld(DccWorldSculptRecipe.ReadJson(Json));
    private void LoadDungeon(string Json)=>this.ShowDungeon(DccDungeonRecipe.ReadJson(Json));

    private void ShowWorld(DccWorldSculptRecipe Next){
        this.Recipe=Next;
        this.ShowingLoaded=true;
        try{
            if(this.PillarRule() is {} Rule){this.DensitySlider.Value=Rule.DensityPer100Sqm;}
            this.WaterBox.IsChecked=Next.HasWater;
        }finally{this.ShowingLoaded=false;}
        if(this.ActiveTool!="dungeon"){this.RunScatter();}
    }

    private void ShowDungeon(DccDungeonRecipe Next){
        this.DungeonRecipe=Next;
        this.ShowingLoaded=true;
        try{
            this.RoomSlider.Value=Next.RoomCount;
            this.ThemeBox.SelectedIndex=Array.FindIndex(Themes,Entry=>Entry.Theme==Next.Theme);
        }finally{this.ShowingLoaded=false;}
        if(this.ActiveTool=="dungeon"){this.RebuildDungeon();}
    }

    private void OnPointerPressed(object Sender,PointerRoutedEventArgs Args){
        if(this.ActiveTool=="dungeon"){return;}
        this.Painting=true;
        this.ApplyAtPointer(Args.GetCurrentPoint(this.Canvas).Position);
    }

    private void OnPointerMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.Painting||this.ActiveTool is "road" or "river" or "dungeon"){return;}
        this.ApplyAtPointer(Args.GetCurrentPoint(this.Canvas).Position);
    }

    private void ApplyAtPointer(Windows.Foundation.Point Pt){
        // 地図は、1px の枠の内側の中央に、正方形で出ている。左右か上下の余白は地図の外として扱う。
        if(!DccWorldSculptEngine.TryMapToWorld(this.Recipe,Pt.X-1,Pt.Y-1,this.Canvas.ActualWidth-2,this.Canvas.ActualHeight-2,out var WorldX,out var WorldZ)){return;}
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
        this.WorldBar.MarkChanged();
        this.RunScatter();
    }

    private void RunScatter(){
        this.LastScatter=DccWorldSculptEngine.EvaluateAndScatter(this.Recipe);
        this.RedrawTerrain();
        var AuditStatus=this.LastScatter.StyleAudit.Passed?T("世界観チェック合格","Style check passed","Estilo correcto","世界观检查合格","세계관 검사 합격"):T("世界観注意あり","Style warning","Advertencia de estilo","世界观需注意","세계관 주의 있음");
        this.SummaryText.Text=T($"ワールド造形: {this.Recipe.GridSize}x{this.Recipe.GridSize} 格子 · 道 {this.LastScatter.RoadCellCount} セル / 川 {this.LastScatter.RiverCellCount} セル · 自動散布 {this.LastScatter.Instances.Count} 個（当たり付き）· {AuditStatus}",$"World sculpt: {this.Recipe.GridSize}x{this.Recipe.GridSize} grid · road {this.LastScatter.RoadCellCount} cells / river {this.LastScatter.RiverCellCount} cells · {this.LastScatter.Instances.Count} scattered (with collision) · {AuditStatus}",$"Mundo: rejilla {this.Recipe.GridSize}x{this.Recipe.GridSize} · camino {this.LastScatter.RoadCellCount} celdas / río {this.LastScatter.RiverCellCount} celdas · {this.LastScatter.Instances.Count} esparcidos (con colisión) · {AuditStatus}",$"世界造型: {this.Recipe.GridSize}x{this.Recipe.GridSize} 网格 · 道路 {this.LastScatter.RoadCellCount} 格 / 河流 {this.LastScatter.RiverCellCount} 格 · 自动散布 {this.LastScatter.Instances.Count} 个（带碰撞） · {AuditStatus}",$"월드 조형: {this.Recipe.GridSize}x{this.Recipe.GridSize} 격자 · 길 {this.LastScatter.RoadCellCount}칸 / 강 {this.LastScatter.RiverCellCount}칸 · 자동 배치 {this.LastScatter.Instances.Count}개(충돌 포함) · {AuditStatus}");
    }

    private void SaveWorld(){
        if(this.ActiveTool=="dungeon"){
            this.DungeonBar.Save(Name=>{
                this.DungeonRecipe.Name=Name;
                this.Report(this.SaveDungeon(this.DungeonRecipe,this.LastDungeon??DccDungeonGenerator.Build(this.DungeonRecipe)));
            });
            return;
        }
        this.WorldBar.Save(Name=>{
            this.Recipe.Name=Name;
            this.Report(this.SaveAndPlace(this.Recipe,this.LastScatter??DccWorldSculptEngine.EvaluateAndScatter(this.Recipe)));
        });
    }

    private void Report((DccSavedAssetResult Saved,bool Placed) Result){
        var Text=T($"保存しました · {Result.Saved.RelativePath}",$"Saved · {Result.Saved.RelativePath}",$"Guardado · {Result.Saved.RelativePath}",$"已保存 · {Result.Saved.RelativePath}",$"저장했습니다 · {Result.Saved.RelativePath}");
        if(Result.Placed){Text+=T(" · シーンに置きました。Ctrl+S でシーンも保存してください。"," · Placed in scene. Save the scene too with Ctrl+S."," · Colocado en la escena. Guarde la escena con Ctrl+S."," · 已放入场景。请按 Ctrl+S 保存场景。"," · 씬에 배치했습니다. Ctrl+S로 씬도 저장하세요.");}
        else{Text+=T(" · シーンを開いていないため、置いていません。"," · No scene open, so it was not placed."," · No hay escena abierta; no se colocó."," · 未打开场景，未放置。"," · 씬이 열려 있지 않아 놓지 않았습니다.");}
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private void RedrawTerrain(){
        const int Size=360;
        using var Bitmap=DccPreview.Bitmap(this.MapImage,Size,Size);
        using var Canvas=DccPreview.Canvas(Bitmap,Size);
        Canvas.Clear(new SKColor(14,16,22));

        var N=this.Recipe.GridSize;
        var Heights=(this.LastScatter?.Surface??DccWorldSculptEngine.EvaluateSurface(this.Recipe)).Heights;
        using var Ground=this.DrawGround(Heights,N);
        using(var GroundImage=SKImage.FromBitmap(Ground)){
            Canvas.DrawImage(GroundImage,new SKRect(0,0,Size,Size),new SKSamplingOptions(SKFilterMode.Linear));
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
                var Paint=DccScatterModels.IsPillar(Inst.AssetName)?PillarPaint
                    :DccScatterModels.IsTree(Inst.AssetName)?TreePaint:RockPaint;
                Canvas.DrawCircle(Px,Pz,3.5f*Inst.Scale,Paint);
            }
        }

        this.MapImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    /// <summary>高さを頂点の間でなめらかにつなぎ、左上からの光で陰を付けて塗る。</summary>
    private SKBitmap DrawGround(IReadOnlyList<float> Heights,int N){
        const int Side=512;
        var Pixels=new SKColor[Side*Side];
        var HasWater=this.Recipe.HasWater;
        var Level=this.Recipe.WaterLevelMeters;
        var Cell=Math.Max(0.01f,this.Recipe.CellSizeMeters);
        // 陰は頂点ごとに求めてからつなぐ。マスごとに求めると、境目が段に見える。
        var Lights=new float[N*N];
        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var (X0,X1,Z0,Z1)=(Math.Max(0,X-1),Math.Min(N-1,X+1),Math.Max(0,Z-1),Math.Min(N-1,Z+1));
                var SlopeX=(Heights[Z*N+X1]-Heights[Z*N+X0])/((X1-X0)*Cell);
                var SlopeZ=(Heights[Z1*N+X]-Heights[Z0*N+X])/((Z1-Z0)*Cell);
                Lights[Z*N+X]=Math.Clamp(1+(SlopeX+SlopeZ)*0.35f,0.6f,1.35f);
            }
        }
        for(var Py=0;Py<Side;Py++){
            var V=(Py+0.5f)/Side*(N-1);
            var Z=Math.Min((int)V,N-2);
            var Fz=V-Z;
            for(var Px=0;Px<Side;Px++){
                var U=(Px+0.5f)/Side*(N-1);
                var X=Math.Min((int)U,N-2);
                var Fx=U-X;
                var H=Between(Heights,N,X,Z,Fx,Fz);
                var Water=HasWater&&H<Level;
                var Color=HeightToColor(H,Water);
                float Light;
                if(Water){
                    Light=1-Math.Clamp((Level-H)*0.35f,0,0.45f);
                }else{
                    Light=Between(Lights,N,X,Z,Fx,Fz);
                }
                Pixels[Py*Side+Px]=new SKColor(Shade(Color.Red,Light),Shade(Color.Green,Light),Shade(Color.Blue,Light));
            }
        }
        return new SKBitmap(new SKImageInfo(Side,Side,SKColorType.Bgra8888,SKAlphaType.Premul)){Pixels=Pixels};
    }

    private static float Between(IReadOnlyList<float> Values,int N,int X,int Z,float Fx,float Fz){
        var Top=Values[Z*N+X]+(Values[Z*N+X+1]-Values[Z*N+X])*Fx;
        var Bottom=Values[(Z+1)*N+X]+(Values[(Z+1)*N+X+1]-Values[(Z+1)*N+X])*Fx;
        return Top+(Bottom-Top)*Fz;
    }

    private static byte Shade(byte Value,float Light)=>(byte)Math.Clamp(Value*Light,0,255);

    private static SKColor HeightToColor(float H,bool Water){
        if(Water){return new SKColor(34,88,148);}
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

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed,out Slider Slider){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        Slider=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/24.0,Value=Value};
        AutomationProperties.SetName(Slider,Label);
        Slider.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.##}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(Slider);
        return Box;
    }
}
