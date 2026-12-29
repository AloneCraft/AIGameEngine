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
    private readonly ToggleButton BrushBtn,FillBtn,MirrorBtn;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly Border CanvasHost;
    private readonly StackPanel PaletteList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private bool FillMode;
    private bool MirrorX=true;
    private byte ActiveColor=3;
    private int PalettePresetIndex;
    private long PreviewTick;
    private bool Drawing;

    private readonly Func<DccPixelCanvas,string>? SaveToAssets;

    internal DccPixelPane(Func<string> ExportRoot,Action<string> Notify,Func<DccPixelCanvas,string>? SaveToAssets=null){
        this.ExportRoot=ExportRoot;
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        var Layer=new DccPixelLayer{Name="Main",Width=16,Height=16,Indices=new byte[16*16]};
        SeedSampleSprite(Layer);
        this.CanvasModel=new DccPixelCanvas{
            Width=16,Height=16,
            Palette=new DccPixelPalette{Colors=[..PalettePresets[0]]},
            Layers=[Layer]
        };

        this.BrushBtn=MakeToggle("brush","ドット筆",()=>{this.FillMode=false;this.SyncToolButtons();});
        this.FillBtn=MakeToggle("fill","塗りつぶし",()=>{this.FillMode=true;this.SyncToolButtons();});
        this.MirrorBtn=MakeToggle("sliders","左右対称",()=>{this.MirrorX=!this.MirrorX;this.RenderCanvas();});
        this.MirrorBtn.IsChecked=true;

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.BrushBtn);
        TopBar.Children.Add(this.FillBtn);
        TopBar.Children.Add(this.MirrorBtn);
        TopBar.Children.Add(Ui.Button("palette","パレット切替",this.CyclePalette));
        TopBar.Children.Add(Ui.Button("run","コマ送り",this.StepAnimation));
        TopBar.Children.Add(Ui.Button("export","PNG 出力",this.ExportPng));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",()=>{
            if(this.SaveToAssets is { } Save){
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
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(220)});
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
        this.RebuildPaletteUi();
        this.RenderCanvas();
    }

    internal void SetTool(string ToolId){
        if(ToolId=="pixel.fill"){this.FillMode=true;}
        else if(ToolId=="pixel.brush"){this.FillMode=false;}
        else if(ToolId=="pixel.palette"){this.CyclePalette();}
        this.SyncToolButtons();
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
/// 材質レイヤー＆シェーダーワークスペース（<see cref="DccMaterialRecipe"/> / <see cref="DccMaterialCompiler"/>）。
/// CPU 評価によるリアルタイム球体プレビューと HLSL/WGSL/GLSL 出力を 1 画面で扱う。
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

    private readonly ToggleButton PreviewTab,ShaderTab;
    private readonly Grid PreviewHost=new();
    private readonly Image SphereImage=new(){Stretch=Stretch.Uniform};
    private readonly TextBox ShaderCodeBox=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.NoWrap,Visibility=Visibility.Collapsed};
    private readonly StackPanel LayerList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private int ShaderTarget; // 0=WGSL, 1=HLSL, 2=GLSL

    private readonly Func<DccMaterialRecipe,string>? SaveToAssets;

    internal DccMaterialPane(Action<string> Notify,Func<DccMaterialRecipe,string>? SaveToAssets=null){
        this.Notify=Notify;
        this.SaveToAssets=SaveToAssets;
        this.PreviewTab=MakeToggle("eye","プレビュー",()=>this.FocusTab(false));
        this.ShaderTab=MakeToggle("code","シェーダー図",()=>this.FocusTab(true));

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.PreviewTab);
        TopBar.Children.Add(this.ShaderTab);
        TopBar.Children.Add(Ui.Button("plus","レイヤーを追加",this.AddLayer));
        TopBar.Children.Add(Ui.Button("sliders","WGSL / HLSL / GLSL",()=>{
            this.ShaderTarget=(this.ShaderTarget+1)%3;
            this.RefreshAll();
        }));
        TopBar.Children.Add(Ui.Button("spark","トゥーン切替",()=>{
            this.Recipe.ToonSteps=this.Recipe.ToonSteps==0?3:0;
            this.RefreshAll();
        }));
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",()=>{
            if(this.SaveToAssets is { } Save){
                var SavedPath=Save(this.Recipe);
                this.SummaryText.Text=$"材質レシピ＋WGSL/HLSL/GLSL 保存完了 · {SavedPath}";
                this.Notify($"材質を保存しました · {SavedPath}");
            }
        }));

        this.PreviewHost.Background=Ui.Brush("UiVoid");
        this.PreviewHost.Children.Add(this.SphereImage);
        this.PreviewHost.Children.Add(this.ShaderCodeBox);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(280)});
        Body.Children.Add(new Border{BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewHost});
        var Side=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.LayerList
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
        this.FocusTab(false);
        this.RefreshAll();
    }

    internal void FocusTab(bool ShowShader){
        this.PreviewTab.IsChecked=!ShowShader;
        this.ShaderTab.IsChecked=ShowShader;
        this.SphereImage.Visibility=ShowShader?Visibility.Collapsed:Visibility.Visible;
        this.ShaderCodeBox.Visibility=ShowShader?Visibility.Visible:Visibility.Collapsed;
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
        this.RefreshAll();
        this.Notify($"材質レイヤー {Index} を追加しました");
    }

    private void RefreshAll(){
        this.RebuildLayerList();
        var Compiled=DccMaterialCompiler.Compile(this.Recipe);
        var Lang=this.ShaderTarget switch{1=>"HLSL",2=>"GLSL",_=>"WGSL"};
        this.ShaderCodeBox.Text=this.ShaderTarget switch{1=>Compiled.Hlsl,2=>Compiled.Glsl,_=>Compiled.Wgsl};
        this.RenderSphere();
        this.SummaryText.Text=$"材質 {this.Recipe.Name} · {this.Recipe.Layers.Count} レイヤー / トゥーン {(this.Recipe.ToonSteps==0?"OFF":$"{this.Recipe.ToonSteps}段")} / {Lang} / 構造ハッシュ {Compiled.StructureHash[..12]}";
    }

    private void RebuildLayerList(){
        this.LayerList.Children.Clear();
        this.LayerList.Children.Add(Ui.Line("layers","材質レイヤー一覧"));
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
                this.RenderSphere();
            };
            Card.Children.Add(OpacitySlider);
            this.LayerList.Children.Add(Card);
        }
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
            for(var X=0;X<Size;X++){
                var Nx=(X/(float)Size)*2f-1f;
                var R2=Nx*Nx+Ny*Ny;
                var Off=(Y*Size+X)*4;
                if(R2>0.82f){
                    Pixels[Off]=20;Pixels[Off+1]=16;Pixels[Off+2]=18;Pixels[Off+3]=255;
                    continue;
                }
                var Nz=MathF.Sqrt(MathF.Max(0.0001f,0.82f-R2));
                var Normal=Vector3.Normalize(new Vector3(Nx,Ny,Nz));
                var Curvature=Math.Clamp(R2*1.15f,0f,1f);
                var Ao=Math.Clamp(0.4f+Normal.Y*0.35f+Normal.Z*0.25f,0f,1f);
                var Eval=DccMaterialCompiler.EvaluateCpu(this.Recipe,new DccSurfaceSample(Curvature,Ao,Normal));
                var NdL=Math.Clamp(Vector3.Dot(Normal,Light),0f,1f);
                if(this.Recipe.ToonSteps>0){
                    NdL=MathF.Floor(NdL*this.Recipe.ToonSteps+0.5f)/this.Recipe.ToonSteps;
                }
                var SpecPow=8f+(96f-8f)*(1f-Eval.Roughness);
                var Spec=MathF.Pow(Math.Clamp(Vector3.Dot(Normal,Half),0f,1f),SpecPow)*(0.25f+Eval.Metallic*0.75f);
                var Col=Eval.LinearColor*(0.22f+NdL*0.78f)+new Vector3(Spec)+Eval.EmissiveLinear;
                Pixels[Off]=(byte)Math.Clamp(MathF.Pow(Math.Clamp(Col.Z,0f,1f),1f/2.2f)*255f,0f,255f);
                Pixels[Off+1]=(byte)Math.Clamp(MathF.Pow(Math.Clamp(Col.Y,0f,1f),1f/2.2f)*255f,0f,255f);
                Pixels[Off+2]=(byte)Math.Clamp(MathF.Pow(Math.Clamp(Col.X,0f,1f),1f/2.2f)*255f,0f,255f);
                Pixels[Off+3]=255;
            }
        }
        this.SphereImage.Source=StudioPage.ToBitmap(Bitmap);
    }
}
