using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Windows.UI;
using static AIGameEngine.Contracts.UiText;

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
        this.Bar=new(T("ドット絵","Pixel art","Pixel art","像素画","도트 그림"),GameDirectory,DccPixelRecipe.Folder,DccPixelRecipe.Suffix,"DccSprite",Json=>this.Open(DccPixelRecipe.ReadJson(Json)),()=>this.Open(NewRecipe()),Notify);
        this.BrushTab=DccPaneParts.Toggle("brush",T("ドット筆","Pixel brush","Pincel de píxel","像素笔","도트 붓"),()=>this.SelectTool("brush"));
        this.FillTab=DccPaneParts.Toggle("fill",T("塗りつぶし","Fill","Rellenar","填充","채우기"),()=>this.SelectTool("fill"));
        this.EraseTab=DccPaneParts.Toggle("minus",T("消しゴム","Eraser","Borrador","橡皮擦","지우개"),()=>this.SelectTool("erase"));
        this.MirrorTab=DccPaneParts.Toggle("sliders",T("左右対称","Mirror","Simetría","左右对称","좌우 대칭"),this.Render);
        this.MirrorTab.IsChecked=true;
        this.PlayTab=DccPaneParts.Toggle("run",T("再生","Play","Reproducir","播放","재생"),this.TogglePlay);
        this.Timer=this.DispatcherQueue.CreateTimer();
        this.Timer.Tick+=(_,_)=>this.PlayNext();
        this.Unloaded+=(_,_)=>this.Stop();

        DccPaneParts.RedrawWhenResized(this.Preview,()=>this.DispatcherQueue.TryEnqueue(this.Render));
        this.CanvasHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview};
        AutomationProperties.SetName(this.CanvasHost,T("ドット絵キャンバス","Pixel art canvas","Lienzo de pixel art","像素画画布","도트 그림 캔버스"));
        this.CanvasHost.PointerPressed+=this.OnPressed;
        this.CanvasHost.PointerMoved+=this.OnMoved;
        this.CanvasHost.PointerReleased+=(_,Args)=>{
            this.EndStroke();
            this.CanvasHost.ReleasePointerCapture(Args.Pointer);
        };
        this.CanvasHost.PointerCaptureLost+=(_,_)=>this.EndStroke();
        this.Content=DccPaneParts.Layout([
            Chosen("palette",T("ドット絵","Pixel art","Pixel art","像素画","도트 그림")),
            Ui.Button("layers",T("画像・法線・9-Slice","Textures · normals · 9-slice","Imagen · normal · 9-Slice","图像·法线·9-Slice","이미지·노멀·9-Slice"),OpenTextures),
            this.BrushTab,this.FillTab,this.EraseTab,this.MirrorTab,
            Ui.Button("undo",T("元に戻す","Undo","Deshacer","撤销","되돌리기"),()=>this.Step(this.Session.Undo(),T("戻せる操作はありません。","Nothing to undo.","No hay nada que deshacer.","没有可撤销的操作。","되돌릴 작업이 없습니다."))),
            Ui.Button("redo",T("やり直す","Redo","Rehacer","重做","다시 실행"),()=>this.Step(this.Session.Redo(),T("やり直せる操作はありません。","Nothing to redo.","No hay nada que rehacer.","没有可重做的操作。","다시 실행할 작업이 없습니다."))),
            this.PlayTab,
            Ui.Button("save",T("Assets保存","Save to Assets","Guardar en Assets","保存到 Assets","Assets 저장"),()=>this.Save(Place:false)),
            Ui.PrimaryButton("save",T("保存＋配置","Save + place","Guardar y colocar","保存并放置","저장+배치"),()=>this.Save(Place:true))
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
            DccPaneParts.Number(T("幅","Width","Ancho","宽","폭"),Width,1,DccPixelRecipe.MaxSize,Value=>Width=Value),
            DccPaneParts.Number(T("高さ","Height","Alto","高","높이"),Height,1,DccPixelRecipe.MaxSize,Value=>Height=Value)));
        Items.Add(Ui.Button("size",T("大きさを変える","Resize","Cambiar tamaño","调整大小","크기 바꾸기"),()=>this.Edit(()=>this.Session.Resize(Width,Height))));
        Items.Add(Ui.Line("film",T($"コマ {this.Session.ActiveFrame+1} / {Recipe.Frames.Count}",$"Frame {this.Session.ActiveFrame+1} / {Recipe.Frames.Count}",$"Fotograma {this.Session.ActiveFrame+1} / {Recipe.Frames.Count}",$"帧 {this.Session.ActiveFrame+1} / {Recipe.Frames.Count}",$"프레임 {this.Session.ActiveFrame+1} / {Recipe.Frames.Count}")));
        Items.Add(DccPaneParts.Pairs(
            Ui.Button("back",T("前のコマ","Previous frame","Fotograma anterior","上一帧","이전 프레임"),()=>this.ShowFrame(this.Session.ActiveFrame-1)),
            Ui.Button("forward",T("次のコマ","Next frame","Fotograma siguiente","下一帧","다음 프레임"),()=>this.ShowFrame(this.Session.ActiveFrame+1)),
            Ui.Button("plus",T("空のコマ","Empty frame","Fotograma vacío","空白帧","빈 프레임"),()=>this.Edit(()=>this.Session.AddFrame(Copy:false))),
            Ui.Button("copy",T("コマを写す","Copy frame","Duplicar fotograma","复制帧","프레임 복사"),()=>this.Edit(()=>this.Session.AddFrame(Copy:true))),
            Ui.Button("trash",T("コマを消す","Delete frame","Borrar fotograma","删除帧","프레임 삭제"),()=>this.Edit(this.Session.RemoveFrame)),
            DccPaneParts.Check(T("くり返す","Loop","Bucle","循环","반복"),Recipe.Loop,Value=>{Recipe.Loop=Value;this.Bar.MarkChanged();})));
        Items.Add(DccPaneParts.Slider(T("1 秒のコマ数","Frames per second","Fotogramas por segundo","每秒帧数","초당 프레임 수"),1,30,1,Recipe.FramesPerSecond,Value=>{Recipe.FramesPerSecond=Value;this.Bar.MarkChanged();}));
        Items.Add(DccPaneParts.Slider(T("PNG での 1 点の画素数","PNG pixels per dot","Píxeles PNG por punto","PNG 中每点像素数","PNG에서 1점의 픽셀 수"),1,32,1,Recipe.ExportScale,Value=>{Recipe.ExportScale=(int)MathF.Round(Value);this.Bar.MarkChanged();}));
        var Read=Ui.Button("import",T("画像を読み込む","Load image","Cargar imagen","读取图片","이미지 불러오기"));
        Read.Click+=(_,_)=>DccRecipeBar.Attempt(this.Notify,()=>this.ShowPictures(Read));
        Items.Add(Read);
        Items.Add(Ui.Line("palette",T("色","Color","Color","颜色","색")));
        if(this.ActiveColor>0){
            Items.Add(DccPaneParts.Color(T($"{this.ActiveColor} 番の色",$"Color {this.ActiveColor}",$"Color {this.ActiveColor}",$"{this.ActiveColor} 号色",$"{this.ActiveColor}번 색"),DccColor.ToHex(Recipe.Palette[this.ActiveColor]),this.Notify,Hex=>{
                this.Session.SetColor(this.ActiveColor,DccColor.Parse(Hex));
                this.Bar.MarkChanged();
                this.DispatcherQueue.TryEnqueue(this.RebuildSide);
            }));
        }
        Items.Add(DccPaneParts.Pairs(
            Ui.Button("plus",T("色を足す","Add color","Añadir color","添加颜色","색 추가"),()=>this.Edit(()=>{
                this.Session.AddColor(Recipe.Palette[this.ActiveColor] with{A=255});
                this.ActiveColor=(byte)(Recipe.Palette.Count-1);
            })),
            Ui.Button("palette",T("パレット切替","Switch palette","Cambiar paleta","切换调色板","팔레트 전환"),this.CyclePalette)));
        for(var Index=0;Index<Recipe.Palette.Count;Index++){Items.Add(this.ColorRow((byte)Index,Recipe.Palette[Index]));}
        this.Render();
    }

    private Button ColorRow(byte Index,DccRgba8 Color_){
        var Chosen=Index==this.ActiveColor;
        var Label=T("0: 透明","0: transparent","0: transparente","0: 透明","0: 투명");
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
        AutomationProperties.SetName(Row,T($"パレット色 {Index}",$"Palette color {Index}",$"Color de paleta {Index}",$"调色板颜色 {Index}",$"팔레트 색 {Index}"));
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
        if(Files.Length==0){throw new InvalidOperationException(T("ゲームの Assets に PNG がありません。先に、画像を素材として取り込んでください。","The game's Assets has no PNG. Import an image as an asset first.","No hay PNG en Assets del juego. Importa antes una imagen como recurso.","游戏的 Assets 中没有 PNG。请先将图片作为素材导入。","게임의 Assets에 PNG가 없습니다. 먼저 이미지를 소재로 가져오세요."));}
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(new ScrollViewer{Content=Panel,MaxHeight=UiScale.Size(420)});
        Panel.Children.Add(DccPaneParts.Number(T("横に並んだコマの数","Frames in a row","Fotogramas en horizontal","横向排列的帧数","가로로 늘어선 프레임 수"),this.ImportColumns,1,DccPixelRecipe.MaxFrames,Value=>this.ImportColumns=Value));
        Panel.Children.Add(Ui.Text(T("今の絵と取り替えます。「元に戻す」で戻せます。","This replaces the current art. \"Undo\" restores it.","Sustituye el dibujo actual. «Deshacer» lo restaura.","将替换当前画面。可用“撤销”恢复。","지금 그림을 바꿉니다. \"되돌리기\"로 되돌릴 수 있습니다."),Quiet:true));
        foreach(var File_ in Files){
            Panel.Children.Add(Ui.Button("texture",Path.GetRelativePath(Root,File_).Replace('\\','/'),()=>{
                Popup.Hide();
                this.Edit(()=>this.ReadPicture(File_));
            }));
        }
        Popup.ShowAt(Anchor);
    }

    private void ReadPicture(string FullPath){
        using var Source=SKBitmap.Decode(FullPath)??throw new InvalidOperationException(T($"「{Path.GetFileName(FullPath)}」を画像として読めません。",$"Cannot read \"{Path.GetFileName(FullPath)}\" as an image.",$"No se puede leer «{Path.GetFileName(FullPath)}» como imagen.",$"无法将“{Path.GetFileName(FullPath)}”读取为图片。",$"\"{Path.GetFileName(FullPath)}\"을(를) 이미지로 읽을 수 없습니다."));
        using var Plain=new SKBitmap(new SKImageInfo(Source.Width,Source.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul));
        if(!Source.CopyTo(Plain,SKColorType.Rgba8888)){throw new InvalidOperationException(T($"「{Path.GetFileName(FullPath)}」を画像として読めません。",$"Cannot read \"{Path.GetFileName(FullPath)}\" as an image.",$"No se puede leer «{Path.GetFileName(FullPath)}» como imagen.",$"无法将“{Path.GetFileName(FullPath)}”读取为图片。",$"\"{Path.GetFileName(FullPath)}\"을(를) 이미지로 읽을 수 없습니다."));}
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
            this.Notify(T("コマが 1 つだけです。「コマを写す」で増やすと、動きを見られます。","There is only one frame. Add more with \"Copy frame\" to see motion.","Solo hay un fotograma. Añade más con «Duplicar fotograma» para ver movimiento.","只有一帧。用“复制帧”增加后即可看到动画。","프레임이 하나뿐입니다. \"프레임 복사\"로 늘리면 움직임을 볼 수 있습니다."));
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
        var Text=T("保存しました · ","Saved · ","Guardado · ","已保存 · ","저장했습니다 · ")+Saved.RelativePath;
        if(Placed){Text+=T("。シーンに、立てた絵として置きました",". Placed in the scene as a standing sprite",". Colocado en la escena como imagen en pie","。已作为立牌图片放入场景",". 씬에 세운 그림으로 놓았습니다");}
        else if(Place){Text+=T("。シーンを開いていないので、まだ置いていません",". No scene is open, so it was not placed",". No hay escena abierta; aún no se ha colocado","。未打开场景，尚未放置",". 씬을 열지 않아 아직 놓지 않았습니다");}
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
        this.SummaryText.Text=T($"{Recipe.Width}×{Recipe.Height} 点 · コマ {Shown+1} / {Recipe.Frames.Count} · シーンでの大きさ {Recipe.Width*DccPixelRecipe.MetersPerDot:0.##}×{Recipe.Height*DccPixelRecipe.MetersPerDot:0.##} m",$"{Recipe.Width}×{Recipe.Height} dots · frame {Shown+1} / {Recipe.Frames.Count} · size in scene {Recipe.Width*DccPixelRecipe.MetersPerDot:0.##}×{Recipe.Height*DccPixelRecipe.MetersPerDot:0.##} m",$"{Recipe.Width}×{Recipe.Height} puntos · fotograma {Shown+1} / {Recipe.Frames.Count} · tamaño en escena {Recipe.Width*DccPixelRecipe.MetersPerDot:0.##}×{Recipe.Height*DccPixelRecipe.MetersPerDot:0.##} m",$"{Recipe.Width}×{Recipe.Height} 点 · 帧 {Shown+1} / {Recipe.Frames.Count} · 场景中大小 {Recipe.Width*DccPixelRecipe.MetersPerDot:0.##}×{Recipe.Height*DccPixelRecipe.MetersPerDot:0.##} m",$"{Recipe.Width}×{Recipe.Height}점 · 프레임 {Shown+1} / {Recipe.Frames.Count} · 씬에서의 크기 {Recipe.Width*DccPixelRecipe.MetersPerDot:0.##}×{Recipe.Height*DccPixelRecipe.MetersPerDot:0.##} m");
    }
}
