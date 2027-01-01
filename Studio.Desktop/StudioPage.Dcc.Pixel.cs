using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Windows.UI;

namespace AIGameEngine.Studio;

/// <summary>2D の絵の画面。ドット絵と、タイルの画像・画面の枠を切り替える。</summary>
internal sealed class DccPixelPane:UserControl{
    private readonly DccDotEditor Dots;
    private readonly DccTextureEditor Textures;

    internal DccPixelPane(
        Action<string> Notify,
        Func<string> GameDirectory,
        Func<DccPixelRecipe,bool,(DccSavedAssetResult Saved,bool Placed)> SaveDots,
        Func<DccTextureStudioRecipe,DccGeneratedTextureSet,DccSavedAssetResult> SaveTexture,
        Func<string,string> ApplyMaterial){
        this.Dots=new DccDotEditor(Notify,GameDirectory,SaveDots,()=>this.SetTextureStudioMode(true));
        this.Textures=new DccTextureEditor(Notify,GameDirectory,SaveTexture,ApplyMaterial,()=>this.SetTextureStudioMode(false));
        this.Content=this.Dots;
    }

    internal void SetTool(string ToolId){
        this.SetTextureStudioMode(ToolId=="pixel.textures");
        if(ToolId!="pixel.textures"){this.Dots.SetTool(ToolId);}
    }

    internal void SetTextureStudioMode(bool Enabled){
        this.Dots.Stop();
        if(Enabled){this.Content=this.Textures;}
        else{this.Content=this.Dots;}
    }
}

/// <summary>ドット絵。コマを本当に 1 枚ずつ持ち、保存すると、横に並べた PNG と、続きから直すための編集データになる。</summary>
internal sealed class DccDotEditor:UserControl{
    private static readonly DccRgba8[][] Palettes=[
        [new(0,0,0,0),new(28,24,42,255),new(244,238,252,255),new(138,98,236,255),new(86,186,238,255),new(112,214,148,255),new(246,196,86,255),new(236,92,118,255)],
        [new(0,0,0,0),new(24,36,28,255),new(232,244,212,255),new(146,196,108,255),new(82,138,76,255),new(196,142,88,255),new(124,78,52,255),new(238,108,82,255)],
    ];
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly Func<DccPixelRecipe,bool,(DccSavedAssetResult Saved,bool Placed)> SaveDots;
    private readonly DccPixelSession Session=new(NewRecipe());
    private readonly DccRecipeBar Bar;
    private readonly ToggleButton BrushTab,FillTab,EraseTab,MirrorTab,PlayTab;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly Border CanvasHost;
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly DispatcherQueueTimer Timer;
    private string Tool="brush";
    private byte ActiveColor=3;
    private int PaletteNumber;
    private bool Drawing;
    private (int X,int Y)? LastDot;
    private int PlayedFrame;
    private int ImportColumns=1;

    internal DccDotEditor(Action<string> Notify,Func<string> GameDirectory,Func<DccPixelRecipe,bool,(DccSavedAssetResult Saved,bool Placed)> SaveDots,Action OpenTextures){
        this.Notify=Notify;
        this.GameDirectory=GameDirectory;
        this.SaveDots=SaveDots;
        this.Bar=new("ドット絵",GameDirectory,DccPixelRecipe.Folder,DccPixelRecipe.Suffix,"DccSprite",Json=>this.Open(DccPixelRecipe.ReadJson(Json)),()=>this.Open(NewRecipe()),Notify);
        this.BrushTab=DccPaneParts.Toggle("brush","ドット筆",()=>this.SelectTool("brush"));
        this.FillTab=DccPaneParts.Toggle("fill","塗りつぶし",()=>this.SelectTool("fill"));
        this.EraseTab=DccPaneParts.Toggle("minus","消しゴム",()=>this.SelectTool("erase"));
        this.MirrorTab=DccPaneParts.Toggle("sliders","左右対称",this.Render);
        this.MirrorTab.IsChecked=true;
        this.PlayTab=DccPaneParts.Toggle("run","再生",this.TogglePlay);
        this.Timer=this.DispatcherQueue.CreateTimer();
        this.Timer.Tick+=(_,_)=>this.PlayNext();
        this.Unloaded+=(_,_)=>this.Stop();

        DccPaneParts.RedrawWhenResized(this.Preview,()=>this.DispatcherQueue.TryEnqueue(this.Render));
        this.CanvasHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview};
        AutomationProperties.SetName(this.CanvasHost,"ドット絵キャンバス");
        this.CanvasHost.PointerPressed+=this.OnPressed;
        this.CanvasHost.PointerMoved+=this.OnMoved;
        this.CanvasHost.PointerReleased+=(_,Args)=>{
            this.EndStroke();
            this.CanvasHost.ReleasePointerCapture(Args.Pointer);
        };
        this.CanvasHost.PointerCaptureLost+=(_,_)=>this.EndStroke();
        this.Content=DccPaneParts.Layout([
            Chosen("palette","ドット絵"),
            Ui.Button("layers","画像・法線・9-Slice",OpenTextures),
            this.BrushTab,this.FillTab,this.EraseTab,this.MirrorTab,
            Ui.Button("undo","元に戻す",()=>this.Step(this.Session.Undo(),"戻せる操作はありません。")),
            Ui.Button("redo","やり直す",()=>this.Step(this.Session.Redo(),"やり直せる操作はありません。")),
            this.PlayTab,
            Ui.Button("save","Assets保存",()=>this.Save(Place:false)),
            Ui.PrimaryButton("save","保存＋配置",()=>this.Save(Place:true))
        ],this.CanvasHost,this.Side,250,this.SummaryText);
        this.SelectTool("brush");
        this.RebuildSide();
    }

    private static ToggleButton Chosen(string Icon,string Label){
        ToggleButton Made=null!;
        Made=DccPaneParts.Toggle(Icon,Label,()=>Made.IsChecked=true);
        Made.IsChecked=true;
        return Made;
    }

    private static DccPixelRecipe NewRecipe()=>DccPixelRecipe.Create("DccSprite",16,16,Palettes[0]);

    internal void SetTool(string ToolId){
        if(ToolId=="pixel.fill"){this.SelectTool("fill");}
        else if(ToolId=="pixel.palette"){this.CyclePalette();}
        else{this.SelectTool("brush");}
    }

    internal void Stop(){
        this.Timer.Stop();
        this.PlayTab.IsChecked=false;
    }

    private void Open(DccPixelRecipe Recipe){
        this.Stop();
        this.Session.Open(Recipe);
        this.ActiveColor=(byte)Math.Min((int)this.ActiveColor,Recipe.Palette.Count-1);
        this.RebuildSide();
    }

    private void SelectTool(string Next){
        this.Tool=Next;
        this.BrushTab.IsChecked=Next=="brush";
        this.FillTab.IsChecked=Next=="fill";
        this.EraseTab.IsChecked=Next=="erase";
        this.Render();
    }

    /// <summary>編集を 1 つ行い、画面と、保存していない印を新しくする。</summary>
    private void Edit(Action Work)=>DccRecipeBar.Attempt(this.Notify,()=>{
        this.Stop();
        Work();
        this.Bar.MarkChanged();
        this.RebuildSide();
    });

    private void Step(bool Done,string Otherwise){
        if(!Done){
            this.Notify(Otherwise);
            return;
        }
        this.Edit(()=>this.ActiveColor=(byte)Math.Min((int)this.ActiveColor,this.Session.Recipe.Palette.Count-1));
    }

    private void CyclePalette()=>this.Edit(()=>{
        this.PaletteNumber=(this.PaletteNumber+1)%Palettes.Length;
        this.Session.SetPalette(Palettes[this.PaletteNumber]);
    });

    private void RebuildSide(){
        var Recipe=this.Session.Recipe;
        var Items=this.Side.Children;
        Items.Clear();
        Items.Add(this.Bar);
        var (Width,Height)=(Recipe.Width,Recipe.Height);
        Items.Add(DccPaneParts.Pairs(
            DccPaneParts.Number("幅",Width,1,DccPixelRecipe.MaxSize,Value=>Width=Value),
            DccPaneParts.Number("高さ",Height,1,DccPixelRecipe.MaxSize,Value=>Height=Value)));
        Items.Add(Ui.Button("size","大きさを変える",()=>this.Edit(()=>this.Session.Resize(Width,Height))));
        Items.Add(Ui.Line("film",$"コマ {this.Session.ActiveFrame+1} / {Recipe.Frames.Count}"));
        Items.Add(DccPaneParts.Pairs(
            Ui.Button("back","前のコマ",()=>this.ShowFrame(this.Session.ActiveFrame-1)),
            Ui.Button("forward","次のコマ",()=>this.ShowFrame(this.Session.ActiveFrame+1)),
            Ui.Button("plus","空のコマ",()=>this.Edit(()=>this.Session.AddFrame(Copy:false))),
            Ui.Button("copy","コマを写す",()=>this.Edit(()=>this.Session.AddFrame(Copy:true))),
            Ui.Button("trash","コマを消す",()=>this.Edit(this.Session.RemoveFrame)),
            DccPaneParts.Check("くり返す",Recipe.Loop,Value=>{Recipe.Loop=Value;this.Bar.MarkChanged();})));
        Items.Add(DccPaneParts.Slider("1 秒のコマ数",1,30,1,Recipe.FramesPerSecond,Value=>{Recipe.FramesPerSecond=Value;this.Bar.MarkChanged();}));
        Items.Add(DccPaneParts.Slider("PNG での 1 点の画素数",1,32,1,Recipe.ExportScale,Value=>{Recipe.ExportScale=(int)MathF.Round(Value);this.Bar.MarkChanged();}));
        var Read=Ui.Button("import","画像を読み込む");
        Read.Click+=(_,_)=>DccRecipeBar.Attempt(this.Notify,()=>this.ShowPictures(Read));
        Items.Add(Read);
        Items.Add(Ui.Line("palette","色"));
        if(this.ActiveColor>0){
            Items.Add(DccPaneParts.Color($"{this.ActiveColor} 番の色",DccColor.ToHex(Recipe.Palette[this.ActiveColor]),this.Notify,Hex=>{
                this.Session.SetColor(this.ActiveColor,DccColor.Parse(Hex));
                this.Bar.MarkChanged();
                this.DispatcherQueue.TryEnqueue(this.RebuildSide);
            }));
        }
        Items.Add(DccPaneParts.Pairs(
            Ui.Button("plus","色を足す",()=>this.Edit(()=>{
                this.Session.AddColor(Recipe.Palette[this.ActiveColor] with{A=255});
                this.ActiveColor=(byte)(Recipe.Palette.Count-1);
            })),
            Ui.Button("palette","パレット切替",this.CyclePalette)));
        for(var Index=0;Index<Recipe.Palette.Count;Index++){Items.Add(this.ColorRow((byte)Index,Recipe.Palette[Index]));}
        this.Render();
    }

    private Button ColorRow(byte Index,DccRgba8 Color_){
        var Chosen=Index==this.ActiveColor;
        var Label="0: 透明";
        var Opacity=(byte)40;
        if(Index>0){
            Label=$"{Index}: {DccColor.ToHex(Color_)}";
            Opacity=Color_.A;
        }
        var Edge=Ui.Brush("UiHover");
        if(Chosen){Edge=Ui.Brush("UiViolet");}
        var Content_=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Content_.Children.Add(new Border{Width=UiScale.Size(18),Height=UiScale.Size(18),Background=new SolidColorBrush(Color.FromArgb(Opacity,Color_.R,Color_.G,Color_.B)),BorderBrush=Edge,BorderThickness=new Thickness(2)});
        Content_.Children.Add(new TextBlock{Text=Label,VerticalAlignment=VerticalAlignment.Center});
        var Row=new Button{HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,Content=Content_};
        AutomationProperties.SetName(Row,$"パレット色 {Index}");
        Row.Click+=(_,_)=>{
            this.ActiveColor=Index;
            this.RebuildSide();
        };
        return Row;
    }

    /// <summary>ゲームの Assets にある PNG から選ぶ。外の画像は、先に素材として取り込む。</summary>
    private void ShowPictures(FrameworkElement Anchor){
        var Root=Path.Combine(this.GameDirectory(),"Assets");
        string[] Files=[];
        if(Directory.Exists(Root)){Files=[..Directory.EnumerateFiles(Root,"*.png",SearchOption.AllDirectories).Order(StringComparer.Ordinal)];}
        if(Files.Length==0){throw new InvalidOperationException("ゲームの Assets に PNG がありません。先に、画像を素材として取り込んでください。");}
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(new ScrollViewer{Content=Panel,MaxHeight=UiScale.Size(420)});
        Panel.Children.Add(DccPaneParts.Number("横に並んだコマの数",this.ImportColumns,1,DccPixelRecipe.MaxFrames,Value=>this.ImportColumns=Value));
        Panel.Children.Add(Ui.Text("今の絵と取り替えます。「元に戻す」で戻せます。",Quiet:true));
        foreach(var File_ in Files){
            Panel.Children.Add(Ui.Button("texture",Path.GetRelativePath(Root,File_).Replace('\\','/'),()=>{
                Popup.Hide();
                this.Edit(()=>this.ReadPicture(File_));
            }));
        }
        Popup.ShowAt(Anchor);
    }

    private void ReadPicture(string FullPath){
        using var Source=SKBitmap.Decode(FullPath)??throw new InvalidOperationException($"「{Path.GetFileName(FullPath)}」を画像として読めません。");
        using var Plain=new SKBitmap(new SKImageInfo(Source.Width,Source.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul));
        if(!Source.CopyTo(Plain,SKColorType.Rgba8888)){throw new InvalidOperationException($"「{Path.GetFileName(FullPath)}」を画像として読めません。");}
        var Rgba=new byte[Plain.Width*Plain.Height*4];
        for(var Y=0;Y<Plain.Height;Y++){
            for(var X=0;X<Plain.Width;X++){
                var Dot=Plain.GetPixel(X,Y);
                var At=(Y*Plain.Width+X)*4;
                (Rgba[At],Rgba[At+1],Rgba[At+2],Rgba[At+3])=(Dot.Red,Dot.Green,Dot.Blue,Dot.Alpha);
            }
        }
        this.Session.Import(Plain.Width,Plain.Height,Rgba,this.ImportColumns);
        this.ActiveColor=(byte)Math.Min((int)this.ActiveColor,this.Session.Recipe.Palette.Count-1);
    }

    private void ShowFrame(int Frame){
        this.Stop();
        this.Session.SelectFrame(Frame);
        this.RebuildSide();
    }

    private void TogglePlay(){
        if(this.PlayTab.IsChecked!=true){
            this.Stop();
            this.Render();
            return;
        }
        if(this.Session.Recipe.Frames.Count<2){
            this.Stop();
            this.Notify("コマが 1 つだけです。「コマを写す」で増やすと、動きを見られます。");
            return;
        }
        this.PlayedFrame=0;
        this.Timer.Interval=TimeSpan.FromSeconds(1/Math.Max(1f,this.Session.Recipe.FramesPerSecond));
        this.Timer.Start();
        this.Render();
    }

    private void PlayNext(){
        this.PlayedFrame++;
        if(this.PlayedFrame>=this.Session.Recipe.Frames.Count){
            this.PlayedFrame=0;
            if(!this.Session.Recipe.Loop){this.Stop();}
        }
        this.Timer.Interval=TimeSpan.FromSeconds(1/Math.Max(1f,this.Session.Recipe.FramesPerSecond));
        this.Render();
    }

    private void Save(bool Place)=>this.Bar.Save(Name=>{
        this.Session.Recipe.Name=Name;
        var (Saved,Placed)=this.SaveDots(this.Session.Recipe,Place);
        var Text="保存しました · "+Saved.RelativePath;
        if(Placed){Text+="。シーンに、立てた絵として置きました";}
        else if(Place){Text+="。シーンを開いていないので、まだ置いていません";}
        this.SummaryText.Text=Text;
        this.Notify(Text);
    });

    private bool TryDot(PointerRoutedEventArgs Args,out (int X,int Y) Dot){
        var At=Args.GetCurrentPoint(this.CanvasHost).Position;
        var Recipe=this.Session.Recipe;
        var Inside=DccCanvasFit.TryLocate((float)At.X,(float)At.Y,(float)this.CanvasHost.ActualWidth,(float)this.CanvasHost.ActualHeight,Recipe.Width,Recipe.Height,out var Place);
        Dot=(Math.Min((int)(Place.X*Recipe.Width),Recipe.Width-1),Math.Min((int)(Place.Y*Recipe.Height),Recipe.Height-1));
        return Inside;
    }

    private byte BrushColor{get{
        if(this.Tool=="erase"){return 0;}
        return this.ActiveColor;
    }}

    private void OnPressed(object Sender,PointerRoutedEventArgs Args){
        if(!this.TryDot(Args,out var Dot)){return;}
        this.Stop();
        this.Bar.MarkChanged();
        var Mirror=this.MirrorTab.IsChecked==true;
        if(this.Tool=="fill"){
            this.Session.Fill(Dot.X,Dot.Y,this.ActiveColor,Mirror);
        }else{
            this.Drawing=true;
            this.LastDot=Dot;
            this.CanvasHost.CapturePointer(Args.Pointer);
            this.Session.BeginStroke();
            this.Session.Paint(Dot.X,Dot.Y,this.BrushColor,Mirror);
        }
        this.Render();
    }

    private void OnMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.Drawing){return;}
        if(!this.TryDot(Args,out var Dot)){
            //絵の外へ出て別の所から戻った時に、間を線でつながない
            this.LastDot=null;
            return;
        }
        if(this.LastDot==Dot){return;}
        var From=this.LastDot??Dot;
        this.Session.PaintLine(From.X,From.Y,Dot.X,Dot.Y,this.BrushColor,this.MirrorTab.IsChecked==true);
        this.LastDot=Dot;
        this.Render();
    }

    private void EndStroke(){
        if(!this.Drawing){return;}
        this.Drawing=false;
        this.LastDot=null;
        this.Session.EndStroke();
    }

    private void Render(){
        var Recipe=this.Session.Recipe;
        var Playing=this.Timer.IsRunning;
        var Shown=this.Session.ActiveFrame;
        if(Playing){Shown=this.PlayedFrame;}
        var (Width,Height)=(Recipe.Width,Recipe.Height);
        var Rgba=Recipe.FrameRgba(Shown);
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                //透明な所は市松を見せる
                var (R,G,B)=(36,33,46);
                if((X+Y)%2==0){(R,G,B)=(28,26,36);}
                var At=(Y*Width+X)*4;
                var Alpha=Rgba[At+3];
                byte Over(byte Front,int Back)=>(byte)((Front*Alpha+Back*(255-Alpha)+127)/255);
                (Rgba[At],Rgba[At+1],Rgba[At+2],Rgba[At+3])=(Over(Rgba[At],R),Over(Rgba[At+1],G),Over(Rgba[At+2],B),255);
            }
        }
        //座標は 1 点が 1。画面の画素数まで、ぼかさずに広げる
        using var Bitmap=DccPreview.Bitmap(this.Preview,Width,Height);
        using var Canvas=DccPreview.Canvas(Bitmap,Width);
        using var Dots=SKImage.FromPixelCopy(new SKImageInfo(Width,Height,SKColorType.Rgba8888,SKAlphaType.Opaque),Rgba);
        Canvas.DrawImage(Dots,new SKRect(0,0,Width,Height),new SKSamplingOptions(SKFilterMode.Nearest));
        var Cell=Bitmap.Width/(float)Width;
        using var Paint=new SKPaint();
        if(!Playing&&Cell>=6){
            //太さ 0 は、広げても 1 画素の線になる
            Paint.Color=new SKColor(46,42,60);
            for(var Line=0;Line<=Width;Line++){Canvas.DrawLine(Line,0,Line,Height,Paint);}
            for(var Line=0;Line<=Height;Line++){Canvas.DrawLine(0,Line,Width,Line,Paint);}
        }
        if(!Playing&&this.MirrorTab.IsChecked==true){
            Paint.Color=new SKColor(154,108,255,180);
            Paint.StrokeWidth=2/Cell;
            Canvas.DrawLine(Width*0.5f,0,Width*0.5f,Height,Paint);
        }
        Canvas.Flush();
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=$"{Recipe.Width}×{Recipe.Height} 点 · コマ {Shown+1} / {Recipe.Frames.Count} · シーンでの大きさ {Recipe.Width*DccPixelRecipe.MetersPerDot:0.##}×{Recipe.Height*DccPixelRecipe.MetersPerDot:0.##} m";
    }
}
