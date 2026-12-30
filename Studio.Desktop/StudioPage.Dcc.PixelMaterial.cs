using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Windows.UI;

namespace AIGameEngine.Studio;

/// <summary>
/// 2D ドット絵エディタ（ドット筆・塗りつぶし・左右ミラー・パレット切替・コマ送り・PNG 出力）。
/// <see cref="DccPixelCanvas"/> / <see cref="DccPixelLayer"/> / <see cref="DccSpriteTimeline"/> に直結する。
/// </summary>
internal sealed class DccPixelPane:UserControl {
    private static readonly DccRgba8[][] PalettePresets=[
        [new(0,0,0,0),new(28,24,42,255),new(244,238,252,255),new(138,98,236,255),new(86,186,238,255),new(112,214,148,255),new(246,196,86,255),new(236,92,118,255)],
        [new(0,0,0,0),new(24,36,28,255),new(232,244,212,255),new(146,196,108,255),new(82,138,76,255),new(196,142,88,255),new(124,78,52,255),new(238,108,82,255)],
    ];

    private readonly Func<string> ExportRoot;
    private readonly Action<string> Notify;
    private readonly DccPixelCanvas CanvasModel;
    private readonly DccSpriteAnimation Anim=new("IdleLoop",FrameCount:4,TicksPerFrame:15,Loop:true);
    private readonly ToggleButton PixelTab,TextureTab,BrushBtn,FillBtn,MirrorBtn;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly Border CanvasHost;
    private readonly StackPanel PaletteList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private bool TextureStudioMode;
    private DccTextureStudioRecipe TextureRecipe=DccTextureStudioRecipe.CreatePreset("stone");
    private DccGeneratedTextureSet? LastTextureSet;
    private bool FillMode;
    private bool MirrorX=true;
    private byte ActiveColor=3;
    private int PalettePresetIndex;
    private long PreviewTick;
    private bool Drawing;

    private readonly Func<DccPixelCanvas,string>? SaveToAssets;
    private readonly Func<DccTextureStudioRecipe,DccGeneratedTextureSet,DccSavedAssetResult>? SaveTextureStudio;

    internal DccPixelPane(
        Func<string> ExportRoot,
        Action<string> Notify,
        Func<DccPixelCanvas,string>? SaveToAssets=null,
        Func<DccTextureStudioRecipe,DccGeneratedTextureSet,DccSavedAssetResult>? SaveTextureStudio=null){
        this.ExportRoot=ExportRoot;
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        this.SaveTextureStudio=SaveTextureStudio;
        var Layer=new DccPixelLayer{Name="Main",Width=16,Height=16,Indices=new byte[16*16]};
        SeedSampleSprite(Layer);
        this.CanvasModel=new DccPixelCanvas{
            Width=16,Height=16,
            Palette=new DccPixelPalette{Colors=[..PalettePresets[0]]},
            Layers=[Layer]
        };

        this.PixelTab=MakeToggle("palette","ドット絵",()=>this.SetTextureStudioMode(false));
        this.TextureTab=MakeToggle("layers","シームレス・法線・9-Slice",()=>this.SetTextureStudioMode(true));
        this.BrushBtn=MakeToggle("brush","ドット筆",()=>{this.FillMode=false;this.SyncToolButtons();});
        this.FillBtn=MakeToggle("fill","塗りつぶし",()=>{this.FillMode=true;this.SyncToolButtons();});
        this.MirrorBtn=MakeToggle("sliders","左右対称",()=>{this.MirrorX=!this.MirrorX;this.RenderCanvas();});
        this.MirrorBtn.IsChecked=true;

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.PixelTab);
        TopBar.Children.Add(this.TextureTab);
        TopBar.Children.Add(this.BrushBtn);
        TopBar.Children.Add(this.FillBtn);
        TopBar.Children.Add(this.MirrorBtn);
        TopBar.Children.Add(Ui.Button("palette","パレット切替",this.CyclePalette));
        TopBar.Children.Add(Ui.Button("run","コマ送り",this.StepAnimation));
        TopBar.Children.Add(Ui.Button("export","PNG 出力",this.ExportPng));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",()=>{
            if(this.TextureStudioMode){
                this.SaveCurrentTextureStudio();
            }else if(this.SaveToAssets is { } Save){
                var SavedPath=Save(this.CanvasModel);
                this.SummaryText.Text=$"Assets 保存完了 · {SavedPath}";
                this.Notify($"ドット絵を保存しました · {SavedPath}");
            }else{this.ExportPng();}
        }));

        this.CanvasHost=new Border{
            Background=Ui.Brush("UiVoid"),
            BorderBrush=Ui.Brush("UiHover"),
            BorderThickness=new Thickness(1),
            Child=this.Preview
        };
        AutomationProperties.SetName(this.CanvasHost,"ドット絵キャンバス");
        this.CanvasHost.PointerPressed+=this.OnPointerPressed;
        this.CanvasHost.PointerMoved+=this.OnPointerMoved;
        this.CanvasHost.PointerReleased+=(_,Args)=>{this.Drawing=false;this.CanvasHost.ReleasePointerCapture(Args.Pointer);};

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        Body.Children.Add(this.CanvasHost);
        var Side=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),
            Padding=new Thickness(8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=this.PaletteList
        };
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SyncToolButtons();
        this.SetTextureStudioMode(false);
    }

    internal void SetTool(string ToolId){
        if(ToolId=="pixel.textures"){this.SetTextureStudioMode(true);return;}
        this.SetTextureStudioMode(false);
        if(ToolId=="pixel.fill"){this.FillMode=true;}
        else if(ToolId=="pixel.brush"){this.FillMode=false;}
        else if(ToolId=="pixel.palette"){this.CyclePalette();}
        this.SyncToolButtons();
    }

    internal void SetTextureStudioMode(bool Enabled){
        this.TextureStudioMode=Enabled;
        this.PixelTab.IsChecked=!Enabled;
        this.TextureTab.IsChecked=Enabled;
        if(Enabled){
            this.RebuildTextureStudioSide();
            this.RenderTextureStudio();
        }else{
            this.RebuildPaletteUi();
            this.RenderCanvas();
        }
    }

    private void RebuildTextureStudioSide(){
        this.PaletteList.Children.Clear();
        this.PaletteList.Children.Add(Ui.Line("layers","シームレス＆法線・9-Slice"));
        var Presets=new Grid{ColumnSpacing=4,RowSpacing=4};
        Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Presets.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Presets.RowDefinitions.Add(new(){Height=GridLength.Auto});
        void AddTexBtn(string Label,string Key,int Col,int Row){
            var Btn=Ui.Button("spark",Label,()=>{
                this.TextureRecipe=DccTextureStudioRecipe.CreatePreset(Key);
                this.RenderTextureStudio();
                this.Notify($"テクスチャ「{Label}」を生成しました");
            });
            Btn.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(Btn,Col);Grid.SetRow(Btn,Row);
            Presets.Children.Add(Btn);
        }
        AddTexBtn("石畳タイル","stone",0,0);
        AddTexBtn("木目ボード","wood",1,0);
        AddTexBtn("草原タイル","grass",0,1);
        AddTexBtn("9-Slice UI枠","nineslice",1,1);
        this.PaletteList.Children.Add(Presets);
        this.PaletteList.Children.Add(new TextBlock{
            Text="左：2×2 シームレス連結プレビュー / 右：自動生成されたタンジェント空間法線マップ。保存で Albedo / Normal / Roughness PNG（9-Slice は .cgeuitheme も）を出力します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });
    }

    private void RenderTextureStudio(){
        var Set=DccTextureStudioEngine.Generate(this.TextureRecipe);
        this.LastTextureSet=Set;
        var Tile=128;
        var W=Tile*4+16;
        var H=Tile*2;
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        var Dst=Bitmap.GetPixelSpan();
        // 左側：2×2 タイリング（シームレス確認）、右側：法線マップ 2×2
        static void BlitTile(byte[] SrcRgba,int SrcW,int SrcH,int TileSize,int DstW,int DstX,int DstY,Span<byte> DstSpan){
            for(var Y=0;Y<TileSize;Y++){
                var Sy=Y*SrcH/TileSize;
                for(var X=0;X<TileSize;X++){
                    var Sx=X*SrcW/TileSize;
                    var So=(Sy*SrcW+Sx)*4;
                    var Do=((DstY+Y)*DstW+(DstX+X))*4;
                    DstSpan[Do]=SrcRgba[So+2];
                    DstSpan[Do+1]=SrcRgba[So+1];
                    DstSpan[Do+2]=SrcRgba[So];
                    DstSpan[Do+3]=SrcRgba[So+3];
                }
            }
        }
        for(var Ty=0;Ty<2;Ty++){
            for(var Tx=0;Tx<2;Tx++){
                BlitTile(Set.AlbedoRgba,Set.Width,Set.Height,Tile,W,Tx*Tile,Ty*Tile,Dst);
                BlitTile(Set.NormalRgba,Set.Width,Set.Height,Tile,W,Tile*2+16+Tx*Tile,Ty*Tile,Dst);
            }
        }
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=Set.Summary;
    }

    private void SaveCurrentTextureStudio(){
        var Set=this.LastTextureSet??DccTextureStudioEngine.Generate(this.TextureRecipe);
        if(this.SaveTextureStudio is { } Save){
            var Saved=Save(this.TextureRecipe,Set);
            this.SummaryText.Text=$"テクスチャ＋法線＋ラフネス保存完了 · {Saved.RelativePath}";
            this.Notify($"シームレステクスチャを保存しました · {Saved.RelativePath}");
        }
    }

    private static ToggleButton MakeToggle(string Icon,string Label,Action OnClick){
        var Btn=new ToggleButton();
        Ui.SetIcon(Btn,Icon);
        Ui.SetLabel(Btn,Label);
        Btn.Click+=(_,_)=>OnClick();
        return Btn;
    }

    private static void SeedSampleSprite(DccPixelLayer Layer){
        for(var Y=4;Y<=11;Y++){
            for(var X=4;X<=7;X++){
                Layer.SetPixel(X,Y,(byte)(Y<=6?3:4),MirrorX:true);
            }
        }
        Layer.SetPixel(6,6,2,MirrorX:true);
        Layer.SetPixel(7,9,6,MirrorX:true);
    }

    private void SyncToolButtons(){
        this.BrushBtn.IsChecked=!this.FillMode;
        this.FillBtn.IsChecked=this.FillMode;
    }

    private void CyclePalette(){
        this.PalettePresetIndex=(this.PalettePresetIndex+1)%PalettePresets.Length;
        this.CanvasModel.Palette=new DccPixelPalette{Colors=[..PalettePresets[this.PalettePresetIndex]]};
        this.RebuildPaletteUi();
        this.RenderCanvas();
        this.Notify($"パレットをプリセット {this.PalettePresetIndex+1} に切り替えました");
    }

    private void StepAnimation(){
        this.PreviewTick+=this.Anim.TicksPerFrame;
        this.RenderCanvas();
    }

    private void ExportPng(){
        var Flat=this.CanvasModel.FlattenRgba8();
        var Rgba=new byte[Flat.Length*4];
        for(var I=0;I<Flat.Length;I++){
            Rgba[I*4]=Flat[I].R;Rgba[I*4+1]=Flat[I].G;Rgba[I*4+2]=Flat[I].B;Rgba[I*4+3]=Flat[I].A;
        }
        var PathOut=Path.Combine(this.ExportRoot(),$"sprite_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        DccVideoFileWriter.WritePngRgba8(PathOut,this.CanvasModel.Width,this.CanvasModel.Height,Rgba);
        this.SummaryText.Text=$"PNG 出力完了 · {PathOut}（パレット厳守: {(this.CanvasModel.HasOnlyPaletteColors(Flat)?"OK":"NG")}）";
        this.Notify("ドット絵 PNG を出力しました");
    }

    private void RebuildPaletteUi(){
        this.PaletteList.Children.Clear();
        this.PaletteList.Children.Add(Ui.Line("palette",$"パレット #{this.PalettePresetIndex+1}"));
        for(var Index=0;Index<this.CanvasModel.Palette.Colors.Count;Index++){
            var ColorIndex=(byte)Index;
            var C=this.CanvasModel.Palette.Colors[Index];
            var Row=new Button{HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
            var Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            var Swatch=new Border{
                Width=18,Height=18,
                Background=new SolidColorBrush(Color.FromArgb(C.A==0?(byte)40:C.A,C.R,C.G,C.B)),
                BorderBrush=Ui.Brush(ColorIndex==this.ActiveColor?"UiViolet":"UiHover"),
                BorderThickness=new Thickness(ColorIndex==this.ActiveColor?2:1)
            };
            Content.Children.Add(Swatch);
            Content.Children.Add(new TextBlock{Text=Index==0?"0: 透明":$"{Index}: #{C.R:X2}{C.G:X2}{C.B:X2}",VerticalAlignment=VerticalAlignment.Center});
            Row.Content=Content;
            AutomationProperties.SetName(Row,$"パレット色 {Index}");
            Row.Click+=(_,_)=>{this.ActiveColor=ColorIndex;this.RebuildPaletteUi();};
            this.PaletteList.Children.Add(Row);
        }
    }

    private (int X,int Y) PointToCell(Windows.Foundation.Point Pt){
        var W=Math.Max(1.0,this.CanvasHost.ActualWidth);
        var H=Math.Max(1.0,this.CanvasHost.ActualHeight);
        var Side=Math.Min(W,H);
        var OffX=(W-Side)*0.5;
        var OffY=(H-Side)*0.5;
        var Cx=(int)Math.Floor((Pt.X-OffX)/Side*this.CanvasModel.Width);
        var Cy=(int)Math.Floor((Pt.Y-OffY)/Side*this.CanvasModel.Height);
        return (Math.Clamp(Cx,0,this.CanvasModel.Width-1),Math.Clamp(Cy,0,this.CanvasModel.Height-1));
    }

    private void OnPointerPressed(object Sender,PointerRoutedEventArgs Args){
        var (X,Y)=this.PointToCell(Args.GetCurrentPoint(this.CanvasHost).Position);
        var Layer=this.CanvasModel.Layers[0];
        if(this.FillMode){
            Layer.FloodFill(X,Y,this.ActiveColor);
        }else{
            this.Drawing=true;
            this.CanvasHost.CapturePointer(Args.Pointer);
            Layer.SetPixel(X,Y,this.ActiveColor,this.MirrorX);
        }
        this.RenderCanvas();
    }

    private void OnPointerMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.Drawing||this.FillMode){return;}
        var (X,Y)=this.PointToCell(Args.GetCurrentPoint(this.CanvasHost).Position);
        this.CanvasModel.Layers[0].SetPixel(X,Y,this.ActiveColor,this.MirrorX);
        this.RenderCanvas();
    }

    private void RenderCanvas(){
        const int Cell=20;
        var W=this.CanvasModel.Width*Cell;
        var H=this.CanvasModel.Height*Cell;
        var Flat=this.CanvasModel.FlattenRgba8();
        var Frame=DccSpriteTimeline.EvaluateFrameIndex(this.Anim,this.PreviewTick);
        var BounceY=(Frame%2==1)?-4:0;

        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(18,16,24));
        using var CheckerA=new SKPaint{Color=new SKColor(28,26,36)};
        using var CheckerB=new SKPaint{Color=new SKColor(36,33,46)};
        using var GridPaint=new SKPaint{Color=new SKColor(46,42,60),StrokeWidth=1};

        for(var Y=0;Y<this.CanvasModel.Height;Y++){
            for(var X=0;X<this.CanvasModel.Width;X++){
                Canvas.DrawRect(X*Cell,Y*Cell,Cell,Cell,(X+Y)%2==0?CheckerA:CheckerB);
                var Px=Flat[Y*this.CanvasModel.Width+X];
                if(Px.A>0){
                    using var P=new SKPaint{Color=new SKColor(Px.R,Px.G,Px.B,Px.A)};
                    Canvas.DrawRect(X*Cell,Y*Cell+BounceY,Cell,Cell,P);
                }
            }
        }
        for(var I=0;I<=this.CanvasModel.Width;I++){Canvas.DrawLine(I*Cell,0,I*Cell,H,GridPaint);}
        for(var I=0;I<=this.CanvasModel.Height;I++){Canvas.DrawLine(0,I*Cell,W,I*Cell,GridPaint);}
        if(this.MirrorX){
            using var Axis=new SKPaint{Color=new SKColor(154,108,255,180),StrokeWidth=2};
            Canvas.DrawLine(W*0.5f,0,W*0.5f,H,Axis);
        }
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=$"16×16 ドット絵 · 色 #{this.ActiveColor} / 左右対称 {(this.MirrorX?"ON":"OFF")} / アニメ枠 {Frame+1}/{this.Anim.FrameCount} · パレット厳守 {(this.CanvasModel.HasOnlyPaletteColors(Flat)?"OK":"NG")}";
    }
}

/// <summary>
/// 材質レイヤー・ビジュアルシェーダーノード・ポストプロセス統合ワークスペース。
/// レイヤー材質（<see cref="DccMaterialCompiler"/>）、ノードグラフ（<see cref="DccShaderGraphCompiler"/>）、
/// ポストプロセス（<see cref="DccPostProcessCompiler"/>）を 1 画面で視覚編集し、WGSL / HLSL / GLSL へコンパイル・保存する。
/// </summary>
internal sealed class DccMaterialPane:UserControl {
    private readonly Action<string> Notify;
    private readonly DccMaterialRecipe Recipe=new(){
        Name="LayeredMetalMoss",
        PhysicsMaterialTag="Metal",
        AudioMaterialTag="MetalHeavy",
        ToonSteps=0,
        Layers=[
            new("ベース金属",new Vector3(0.32f,0.34f,0.40f),Roughness:0.35f,Metallic:0.85f,Vector3.Zero,DccMaskSource.Uniform,Opacity:1.0f),
            new("角の摩耗",new Vector3(0.84f,0.78f,0.68f),Roughness:0.22f,Metallic:0.95f,Vector3.Zero,DccMaskSource.Curvature,Opacity:0.65f),
            new("上面の苔",new Vector3(0.20f,0.52f,0.24f),Roughness:0.85f,Metallic:0.0f,Vector3.Zero,DccMaskSource.UpNormal,Opacity:0.55f),
        ]
    };
    private DccShaderGraphRecipe ShaderGraph=DccShaderGraphRecipe.CreatePreset("hologram");
    private DccPostProcessRecipe PostProcess=DccPostProcessRecipe.CreatePreset("cinematic");

    private readonly ToggleButton PreviewTab,NodeGraphTab,PostTab,ShaderTab;
    private readonly Grid PreviewHost=new();
    private readonly Image SphereImage=new(){Stretch=Stretch.Uniform};
    private readonly Image NodeGraphImage=new(){Stretch=Stretch.Uniform,Visibility=Visibility.Collapsed};
    private readonly TextBox ShaderCodeBox=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.NoWrap,Visibility=Visibility.Collapsed};
    private readonly StackPanel SideList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private int ActiveTab; // 0=プレビュー, 1=ノード図, 2=ポスト処理, 3=コード
    private int ShaderTarget; // 0=WGSL, 1=HLSL, 2=GLSL
    private bool UseShaderGraphPreview=true;
    private bool ApplyPostPreview=true;
    private float PreviewTimeSeconds=0.6f;

    private readonly Func<DccMaterialRecipe,string>? SaveToAssets;
    private readonly Func<DccShaderGraphRecipe,string>? SaveShaderGraphToAssets;
    private readonly Func<DccPostProcessRecipe,string>? SavePostProcessToAssets;

    internal DccMaterialPane(
        Action<string> Notify,
        Func<DccMaterialRecipe,string>? SaveToAssets=null,
        Func<DccShaderGraphRecipe,string>? SaveShaderGraphToAssets=null,
        Func<DccPostProcessRecipe,string>? SavePostProcessToAssets=null){
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        this.SaveShaderGraphToAssets=SaveShaderGraphToAssets;
        this.SavePostProcessToAssets=SavePostProcessToAssets;
        this.PreviewTab=MakeToggle("eye","プレビュー",()=>this.SetTabIndex(0));
        this.NodeGraphTab=MakeToggle("flow","ノード図",()=>this.SetTabIndex(1));
        this.PostTab=MakeToggle("spark","ポスト処理",()=>this.SetTabIndex(2));
        this.ShaderTab=MakeToggle("code","生成コード",()=>this.SetTabIndex(3));

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.PreviewTab);
        TopBar.Children.Add(this.NodeGraphTab);
        TopBar.Children.Add(this.PostTab);
        TopBar.Children.Add(this.ShaderTab);
        TopBar.Children.Add(Ui.Button("plus","レイヤー追加",this.AddLayer));
        TopBar.Children.Add(Ui.Button("sliders","WGSL / HLSL / GLSL",()=>{
            this.ShaderTarget=(this.ShaderTarget+1)%3;
            this.RefreshAll();
        }));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",this.SaveCurrentAsset));

        this.PreviewHost.Background=Ui.Brush("UiVoid");
        this.PreviewHost.Children.Add(this.SphereImage);
        this.PreviewHost.Children.Add(this.NodeGraphImage);
        this.PreviewHost.Children.Add(this.ShaderCodeBox);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(300)});
        Body.Children.Add(new Border{BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewHost});
        var Side=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.SideList
        };
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SetTabIndex(0);
    }

    internal void FocusTab(bool ShowShader)=>this.SetTabIndex(ShowShader?1:0);

    internal void SetTabIndex(int Index){
        this.ActiveTab=Math.Clamp(Index,0,3);
        this.PreviewTab.IsChecked=this.ActiveTab==0;
        this.NodeGraphTab.IsChecked=this.ActiveTab==1;
        this.PostTab.IsChecked=this.ActiveTab==2;
        this.ShaderTab.IsChecked=this.ActiveTab==3;
        this.SphereImage.Visibility=(this.ActiveTab==0||this.ActiveTab==2)?Visibility.Visible:Visibility.Collapsed;
        this.NodeGraphImage.Visibility=this.ActiveTab==1?Visibility.Visible:Visibility.Collapsed;
        this.ShaderCodeBox.Visibility=this.ActiveTab==3?Visibility.Visible:Visibility.Collapsed;
        this.RefreshAll();
    }

    private void SaveCurrentAsset(){
        if(this.ActiveTab==1&&this.SaveShaderGraphToAssets is { } SaveGraph){
            var SavedPath=SaveGraph(this.ShaderGraph);
            this.SummaryText.Text=$"シェーダーノード＋WGSL/HLSL/GLSL 保存完了 · {SavedPath}";
            this.Notify($"シェーダーノードを保存しました · {SavedPath}");
            return;
        }
        if(this.ActiveTab==2&&this.SavePostProcessToAssets is { } SavePost){
            var SavedPath=SavePost(this.PostProcess);
            this.SummaryText.Text=$"ポストプロセス＋WGSL/HLSL/GLSL 保存完了 · {SavedPath}";
            this.Notify($"ポストプロセスを保存しました · {SavedPath}");
            return;
        }
        if(this.SaveToAssets is { } Save){
            var SavedPath=Save(this.Recipe);
            this.SummaryText.Text=$"材質レシピ＋WGSL/HLSL/GLSL 保存完了 · {SavedPath}";
            this.Notify($"材質を保存しました · {SavedPath}");
        }
    }

    private static ToggleButton MakeToggle(string Icon,string Label,Action OnClick){
        var Btn=new ToggleButton();
        Ui.SetIcon(Btn,Icon);
        Ui.SetLabel(Btn,Label);
        Btn.Click+=(_,_)=>OnClick();
        return Btn;
    }

    private void AddLayer(){
        var Index=this.Recipe.Layers.Count+1;
        this.Recipe.Layers.Add(new DccMaterialLayer(
            $"追加レイヤー {Index}",
            new Vector3(0.68f,0.34f,0.82f),
            Roughness:0.45f,Metallic:0.25f,Vector3.Zero,
            DccMaskSource.AmbientOcclusion,Opacity:0.5f));
        this.UseShaderGraphPreview=false;
        this.RefreshAll();
        this.Notify($"材質レイヤー {Index} を追加しました");
    }

    private void RefreshAll(){
        this.RebuildSidePanel();
        var Lang=this.ShaderTarget switch{1=>"HLSL",2=>"GLSL",_=>"WGSL"};
        string Hash;
        if(this.ActiveTab==2){
            var Compiled=DccPostProcessCompiler.Compile(this.PostProcess);
            Hash=Compiled.StructureHash;
            this.ShaderCodeBox.Text=this.ShaderTarget switch{1=>Compiled.Hlsl,2=>Compiled.Glsl,_=>Compiled.Wgsl};
        }else if(this.UseShaderGraphPreview||this.ActiveTab==1){
            var Compiled=DccShaderGraphCompiler.Compile(this.ShaderGraph);
            Hash=Compiled.StructureHash;
            this.ShaderCodeBox.Text=this.ShaderTarget switch{1=>Compiled.Hlsl,2=>Compiled.Glsl,_=>Compiled.Wgsl};
        }else{
            var Compiled=DccMaterialCompiler.Compile(this.Recipe);
            Hash=Compiled.StructureHash;
            this.ShaderCodeBox.Text=this.ShaderTarget switch{1=>Compiled.Hlsl,2=>Compiled.Glsl,_=>Compiled.Wgsl};
        }
        if(this.ActiveTab==1){
            this.RenderNodeGraph();
        }else if(this.ActiveTab==0||this.ActiveTab==2){
            this.RenderSphere();
        }
        this.SummaryText.Text=this.ActiveTab switch{
            1=>$"シェーダーノード「{this.ShaderGraph.Name}」({this.ShaderGraph.Preset}) · {this.ShaderGraph.Nodes.Count}ノード / {this.ShaderGraph.Connections.Count}接続 / {Lang} / ハッシュ {Hash[..12]}",
            2=>$"ポストプロセス「{this.PostProcess.Name}」({this.PostProcess.Preset}) · {this.PostProcess.TonemapMode} / 露出 {this.PostProcess.ExposureEv:+0.00;-0.00}EV / ビネット {this.PostProcess.VignetteIntensity:0.00} / 色収差 {this.PostProcess.ChromaticAberration:0.00}",
            _=>$"材質 {(this.UseShaderGraphPreview?this.ShaderGraph.Name:this.Recipe.Name)} · ポスト処理 {(this.ApplyPostPreview?this.PostProcess.Preset:"OFF")} / {Lang} / ハッシュ {Hash[..12]}"
        };
    }

    private void RebuildSidePanel(){
        this.SideList.Children.Clear();
        if(this.ActiveTab==1){
            this.SideList.Children.Add(Ui.Line("flow","シェーダーノード構成"));
            var Presets=new Grid{ColumnSpacing=4,RowSpacing=4};
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Presets.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Presets.RowDefinitions.Add(new(){Height=GridLength.Auto});
            void AddPresetBtn(string Label,string Key,int Col,int Row){
                var Btn=Ui.Button("spark",Label,()=>{
                    this.ShaderGraph=DccShaderGraphRecipe.CreatePreset(Key);
                    this.UseShaderGraphPreview=true;
                    this.RefreshAll();
                    this.Notify($"シェーダーノード「{Label}」を読み込みました");
                });
                Btn.HorizontalAlignment=HorizontalAlignment.Stretch;
                Grid.SetColumn(Btn,Col);Grid.SetRow(Btn,Row);
                Presets.Children.Add(Btn);
            }
            AddPresetBtn("ホログラム","hologram",0,0);
            AddPresetBtn("溶岩マグマ","lava",1,0);
            AddPresetBtn("波紋水面","water",0,1);
            AddPresetBtn("トゥーン石","toon",1,1);
            this.SideList.Children.Add(Presets);

            this.AddSliderCard("発光ブースト (HDR)",0.0,3.5,0.1,this.ShaderGraph.EmissiveBoost,V=>{this.ShaderGraph.EmissiveBoost=(float)V;this.RenderNodeGraph();});
            this.AddSliderCard("ラフネス",0.04,1.0,0.04,this.ShaderGraph.BaseRoughness,V=>{this.ShaderGraph.BaseRoughness=(float)V;});
            this.AddSliderCard("プレビュー時刻 (秒)",0.0,10.0,0.2,this.PreviewTimeSeconds,V=>{this.PreviewTimeSeconds=(float)V;});

            foreach(var Node in this.ShaderGraph.Nodes){
                var Card=new StackPanel{Spacing=2,Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6)};
                Card.Children.Add(Ui.Line("flow",Node.Title,Node.Kind.ToString()));
                Card.Children.Add(new TextBlock{Text=$"ID: {Node.Id} · ParamA={Node.ParamA:0.##}, ParamB={Node.ParamB:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small});
                this.SideList.Children.Add(Card);
            }
            return;
        }

        if(this.ActiveTab==2){
            this.SideList.Children.Add(Ui.Line("spark","ポストプロセス視覚設定"));
            var Presets=new Grid{ColumnSpacing=4,RowSpacing=4};
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Presets.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Presets.RowDefinitions.Add(new(){Height=GridLength.Auto});
            void AddPostBtn(string Label,string Key,int Col,int Row){
                var Btn=Ui.Button("spark",Label,()=>{
                    this.PostProcess=DccPostProcessRecipe.CreatePreset(Key);
                    this.ApplyPostPreview=true;
                    this.RefreshAll();
                    this.Notify($"ポストプロセス「{Label}」を適用しました");
                });
                Btn.HorizontalAlignment=HorizontalAlignment.Stretch;
                Grid.SetColumn(Btn,Col);Grid.SetRow(Btn,Row);
                Presets.Children.Add(Btn);
            }
            AddPostBtn("シネマHDR","cinematic",0,0);
            AddPostBtn("サイバー","cyber",1,0);
            AddPostBtn("レトロCRT","retro",0,1);
            AddPostBtn("暖色幻想","warm",1,1);
            this.SideList.Children.Add(Presets);

            this.AddSliderCard("露出 (EV)",-2.0,2.0,0.05,this.PostProcess.ExposureEv,V=>{this.PostProcess.ExposureEv=(float)V;this.RenderSphere();});
            this.AddSliderCard("ブルーム強度",0.0,1.5,0.05,this.PostProcess.BloomIntensity,V=>{this.PostProcess.BloomIntensity=(float)V;this.RenderSphere();});
            this.AddSliderCard("ビネット",0.0,0.9,0.05,this.PostProcess.VignetteIntensity,V=>{this.PostProcess.VignetteIntensity=(float)V;this.RenderSphere();});
            this.AddSliderCard("色収差",0.0,1.0,0.05,this.PostProcess.ChromaticAberration,V=>{this.PostProcess.ChromaticAberration=(float)V;this.RenderSphere();});
            this.AddSliderCard("スキャンライン",0.0,0.8,0.05,this.PostProcess.ScanlineIntensity,V=>{this.PostProcess.ScanlineIntensity=(float)V;this.RenderSphere();});
            this.AddSliderCard("彩度 (LUT)",0.2,2.0,0.05,this.PostProcess.Saturation,V=>{this.PostProcess.Saturation=(float)V;this.RenderSphere();});
            return;
        }

        this.SideList.Children.Add(Ui.Line("layers","プレビュー・材質レイヤー"));
        var ToggleRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
        ToggleRow.Children.Add(Ui.Button("flow",this.UseShaderGraphPreview?"評価: ノード図":"評価: レイヤー",()=>{
            this.UseShaderGraphPreview=!this.UseShaderGraphPreview;
            this.RefreshAll();
        }));
        ToggleRow.Children.Add(Ui.Button("spark",this.ApplyPostPreview?"ポスト: ON":"ポスト: OFF",()=>{
            this.ApplyPostPreview=!this.ApplyPostPreview;
            this.RefreshAll();
        }));
        this.SideList.Children.Add(ToggleRow);
        this.AddSliderCard("時間スクロール (秒)",0.0,10.0,0.2,this.PreviewTimeSeconds,V=>{this.PreviewTimeSeconds=(float)V;this.RenderSphere();});

        for(var I=0;I<this.Recipe.Layers.Count;I++){
            var Index=I;
            var Layer=this.Recipe.Layers[I];
            var Card=new StackPanel{Spacing=4,Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6)};
            var Head=new Grid{ColumnSpacing=4};
            Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Head.Children.Add(Ui.Line("layers",Layer.Name,Layer.MaskSource.ToString()));
            if(this.Recipe.Layers.Count>1){
                var Del=Ui.IconButton("trash",$"{Layer.Name} を削除",()=>{this.Recipe.Layers.RemoveAt(Index);this.RefreshAll();});
                Grid.SetColumn(Del,1);
                Head.Children.Add(Del);
            }
            Card.Children.Add(Head);
            var OpacitySlider=new Slider{Minimum=0,Maximum=1,StepFrequency=0.05,Value=Layer.Opacity};
            AutomationProperties.SetName(OpacitySlider,$"{Layer.Name} 不透明度");
            OpacitySlider.ValueChanged+=(_,Args)=>{
                this.Recipe.Layers[Index]=this.Recipe.Layers[Index] with{Opacity=(float)Args.NewValue};
                this.UseShaderGraphPreview=false;
                this.RenderSphere();
            };
            Card.Children.Add(OpacitySlider);
            this.SideList.Children.Add(Card);
        }
    }

    private void AddSliderCard(string Label,double Min,double Max,double Step,double Value,Action<double> OnChanged){
        var Card=new StackPanel{Spacing=2,Background=Ui.Brush("UiCell"),Padding=new Thickness(8,5)};
        var ValText=new TextBlock{Text=$"{Label}: {Value:0.00}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var Slider=new Slider{Minimum=Min,Maximum=Max,StepFrequency=Step,Value=Math.Clamp(Value,Min,Max)};
        AutomationProperties.SetName(Slider,Label);
        Slider.ValueChanged+=(_,Args)=>{
            ValText.Text=$"{Label}: {Args.NewValue:0.00}";
            OnChanged(Args.NewValue);
        };
        Card.Children.Add(ValText);
        Card.Children.Add(Slider);
        this.SideList.Children.Add(Card);
    }

    private void RenderNodeGraph(){
        const int W=780;
        const int H=340;
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(18,16,24));

        // 方眼グリッド
        using var GridPaint=new SKPaint{Color=new SKColor(34,31,46),StrokeWidth=1};
        for(var X=0;X<W;X+=28){Canvas.DrawLine(X,0,X,H,GridPaint);}
        for(var Y=0;Y<H;Y+=28){Canvas.DrawLine(0,Y,W,Y,GridPaint);}

        var ById=this.ShaderGraph.Nodes.ToDictionary(static N=>N.Id,StringComparer.Ordinal);
        using var WirePaint=new SKPaint{Color=new SKColor(154,108,255,220),StrokeWidth=2.6f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        foreach(var Conn in this.ShaderGraph.Connections){
            if(!ById.TryGetValue(Conn.FromNodeId,out var From)||!ById.TryGetValue(Conn.ToNodeId,out var To)){continue;}
            var Start=new SKPoint(From.X+146,From.Y+34);
            var End=new SKPoint(To.X,To.Y+(Conn.ToInput=="Emissive"?50:30));
            using var Builder=new SKPathBuilder();
            Builder.MoveTo(Start);
            var MidX=(Start.X+End.X)*0.5f;
            Builder.CubicTo(MidX,Start.Y,MidX,End.Y,End.X,End.Y);
            using var Path=Builder.Detach();
            Canvas.DrawPath(Path,WirePaint);
        }

        using var CardBg=new SKPaint{Color=new SKColor(30,27,42),IsAntialias=true};
        using var CardBorder=new SKPaint{Color=new SKColor(122,92,224),StrokeWidth=1.6f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        using var HeaderBg=new SKPaint{Color=new SKColor(72,48,140),IsAntialias=true};
        using var JpFace=SKFontManager.Default.MatchCharacter('あ');
        using var TitleFont=JpFace!=null?new SKFont(JpFace,13):new SKFont{Size=13};
        using var SubFont=new SKFont{Size=11};
        using var TextPaint=new SKPaint{Color=SKColors.White,IsAntialias=true};
        using var SubPaint=new SKPaint{Color=new SKColor(190,184,214),IsAntialias=true};
        using var PinPaint=new SKPaint{Color=new SKColor(96,214,255),IsAntialias=true};

        foreach(var Node in this.ShaderGraph.Nodes){
            var Rect=new SKRect(Node.X,Node.Y,Node.X+146,Node.Y+72);
            Canvas.DrawRoundRect(Rect,8,8,CardBg);
            Canvas.DrawRoundRect(new SKRect(Node.X,Node.Y,Node.X+146,Node.Y+24),8,8,HeaderBg);
            Canvas.DrawRoundRect(Rect,8,8,CardBorder);
            var HeaderText=JpFace!=null?Node.Title:Node.Kind.ToString();
            Canvas.DrawText(HeaderText,Node.X+10,Node.Y+16,SKTextAlign.Left,TitleFont,TextPaint);
            Canvas.DrawText(Node.Kind.ToString(),Node.X+10,Node.Y+42,SKTextAlign.Left,SubFont,SubPaint);
            Canvas.DrawText($"A:{Node.ParamA:0.#} B:{Node.ParamB:0.#}",Node.X+10,Node.Y+58,SKTextAlign.Left,SubFont,SubPaint);
            Canvas.DrawCircle(Node.X,Node.Y+32,4.5f,PinPaint);
            Canvas.DrawCircle(Node.X+146,Node.Y+34,4.5f,PinPaint);
        }

        this.NodeGraphImage.Source=StudioPage.ToBitmap(Bitmap);
    }

    private void RenderSphere(){
        const int Size=260;
        using var Bitmap=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        var Pixels=Bitmap.GetPixelSpan();
        var Light=Vector3.Normalize(new Vector3(0.45f,0.68f,0.58f));
        var View=new Vector3(0f,0f,1f);
        var Half=Vector3.Normalize(Light+View);

        for(var Y=0;Y<Size;Y++){
            var Ny=1f-(Y/(float)Size)*2f;
            var UvY=Y/(float)Size;
            for(var X=0;X<Size;X++){
                var Nx=(X/(float)Size)*2f-1f;
                var UvX=X/(float)Size;
                var R2=Nx*Nx+Ny*Ny;
                var Off=(Y*Size+X)*4;
                Vector3 LinearHdr;
                if(R2>0.82f){
                    LinearHdr=new Vector3(0.025f,0.022f,0.036f);
                }else{
                    var Nz=MathF.Sqrt(MathF.Max(0.0001f,0.82f-R2));
                    var Normal=Vector3.Normalize(new Vector3(Nx,Ny,Nz));
                    var Curvature=Math.Clamp(R2*1.15f,0f,1f);
                    var Ao=Math.Clamp(0.4f+Normal.Y*0.35f+Normal.Z*0.25f,0f,1f);
                    var Eval=this.UseShaderGraphPreview
                        ?DccShaderGraphCompiler.EvaluateCpu(this.ShaderGraph,new DccShaderSample(new Vector2(UvX,UvY),Normal,View,this.PreviewTimeSeconds))
                        :DccMaterialCompiler.EvaluateCpu(this.Recipe,new DccSurfaceSample(Curvature,Ao,Normal));
                    var NdL=Math.Clamp(Vector3.Dot(Normal,Light),0f,1f);
                    if(!this.UseShaderGraphPreview&&this.Recipe.ToonSteps>0){
                        NdL=MathF.Floor(NdL*this.Recipe.ToonSteps+0.5f)/this.Recipe.ToonSteps;
                    }
                    var SpecPow=8f+(96f-8f)*(1f-Eval.Roughness);
                    var Spec=MathF.Pow(Math.Clamp(Vector3.Dot(Normal,Half),0f,1f),SpecPow)*(0.25f+Eval.Metallic*0.75f);
                    LinearHdr=Eval.LinearColor*(0.24f+NdL*0.76f)+new Vector3(Spec)+Eval.EmissiveLinear;
                }
                var Srgb=this.ApplyPostPreview
                    ?DccPostProcessCompiler.ApplyCpuPixel(this.PostProcess,LinearHdr,UvX,UvY,Y)
                    :new Vector3(
                        MathF.Pow(Math.Clamp(LinearHdr.X,0f,1f),1f/2.2f),
                        MathF.Pow(Math.Clamp(LinearHdr.Y,0f,1f),1f/2.2f),
                        MathF.Pow(Math.Clamp(LinearHdr.Z,0f,1f),1f/2.2f));
                Pixels[Off]=(byte)Math.Clamp(Srgb.Z*255f,0f,255f);
                Pixels[Off+1]=(byte)Math.Clamp(Srgb.Y*255f,0f,255f);
                Pixels[Off+2]=(byte)Math.Clamp(Srgb.X*255f,0f,255f);
                Pixels[Off+3]=255;
            }
        }
        this.SphereImage.Source=StudioPage.ToBitmap(Bitmap);
    }
}
