using AIGameEngine.Authoring.Dcc;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private DccStylePane CreateStylePane()=>new(Text=>this.Status.Text=Text,this.CurrentGameDirectory,this.PickDccFile,this.SaveStyleToAssets,this.SaveStyleCopy);

    private DccSavedAssetResult SaveStyleToAssets(DccStyleRecipe Style){
        var Saved=DccAssetBridge.SaveStyle(this.CurrentGameDirectory(),Style);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Style",T("世界観の基準を保存: ","Save world style standard: ","Guardar estándar de estilo: ","保存世界观基准：","세계관 기준 저장: ")+Style.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["SourceImage"]=Style.SourceImage});
        return Saved;
    }

    private DccHarmonizedCopy SaveStyleCopy(string RelativePath,DccStyleGuide Guide){
        var Made=DccAssetBridge.SaveHarmonizedCopy(this.CurrentGameDirectory(),RelativePath,Guide);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Style",T("世界観に寄せた写しを作成: ","Made a copy matched to the world style: ","Copia ajustada al estilo del mundo creada: ","已创建贴合世界观的副本：","세계관에 맞춘 사본 생성: ")+Made.RelativePath,"Author",new Dictionary<string,string>{["LastAsset"]=Made.RelativePath,["Source"]=RelativePath});
        return Made;
    }
}

/// <summary>絵から色と範囲を取り出して世界観の基準を作り、ゲームの素材を実際に測って比べる。</summary>
internal sealed class DccStylePane:UserControl{
    private const int MostRows=200;
    private const int PictureWidth=256;
    private const int PictureHeight=144;
    private static string[] Views=>[T("外れと未測定","Out of range & unmeasured","Fuera y sin medir","超出与未测量","벗어남·미측정"),T("外れだけ","Out of range only","Solo fuera","仅超出","벗어난 것만"),T("未測定だけ","Unmeasured only","Solo sin medir","仅未测量","미측정만"),T("範囲の中","In range","Dentro del rango","范围内","범위 안"),T("全部","All","Todo","全部","전부")];
    private static readonly DccStyleState[][] StatesOf=[
        [DccStyleState.OutOfRange,DccStyleState.NotMeasured],[DccStyleState.OutOfRange],[DccStyleState.NotMeasured],[DccStyleState.InRange],
        [DccStyleState.OutOfRange,DccStyleState.NotMeasured,DccStyleState.InRange]
    ];
    private static Dictionary<DccStyleState,(string Icon,string Title)> Titles=>new(){
        [DccStyleState.OutOfRange]=("error",T("基準から外れた物","Outside the standard","Fuera del estándar","偏离基准的项目","기준을 벗어난 것")),[DccStyleState.NotMeasured]=("info",T("未測定","Unmeasured","Sin medir","未测量","미측정")),[DccStyleState.InRange]=("ok",T("範囲の中","In range","Dentro del rango","范围内","범위 안"))
    };
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly Func<string,string,Task<string?>> PickFile;
    private readonly Func<DccStyleRecipe,DccSavedAssetResult> SaveStyle;
    private readonly Func<string,DccStyleGuide,DccHarmonizedCopy> SaveCopy;
    private readonly DccRecipeBar Bar;
    private readonly DccPaneWork Extracting;
    private readonly DccPaneWork Measuring;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform,Height=UiScale.Size(PictureHeight)};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly StackPanel List=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note(T("「ゲームを測る」で、ゲームの絵、材質、モデル、音を測ります。基準は、絵を選ぶと色から作れます。","\"Measure game\" measures the game's images, materials, models and sounds. You can create the standard from an image's colors.","«Medir juego» mide imágenes, materiales, modelos y sonidos del juego. El estándar se puede crear con los colores de una imagen.","点击“测量游戏”可测量游戏的图片、材质、模型和声音。基准可以从所选图片的颜色生成。","\"게임 측정\"으로 게임의 그림, 재질, 모델, 소리를 측정합니다. 기준은 그림을 고르면 색에서 만들 수 있습니다."));
    private DccStyleRecipe Look=Fresh();
    private DccStyleSurveyReport? Report;
    private DccPicture? Picture;
    private int Shown;

    internal DccStylePane(Action<string> Notify,Func<string> GameDirectory,Func<string,string,Task<string?>> PickFile,Func<DccStyleRecipe,DccSavedAssetResult> SaveStyle,Func<string,DccStyleGuide,DccHarmonizedCopy> SaveCopy){
        (this.Notify,this.GameDirectory,this.PickFile,this.SaveStyle,this.SaveCopy)=(Notify,GameDirectory,PickFile,SaveStyle,SaveCopy);
        this.Extracting=new(Notify);
        this.Measuring=new(Notify);
        this.Bar=new(T("世界観の基準","World style standard","Estándar de estilo","世界观基准","세계관 기준"),GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix,T("世界観","World style","Estilo del mundo","世界观","세계관"),Json=>this.Open(DccStyleRecipe.ReadJson(Json)),()=>this.Open(Fresh()),Notify);
        var Inside=Ui.Button("asset",T("ゲームの絵から","From game image","De imagen del juego","从游戏图片","게임 그림에서"));
        Inside.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>this.PickInside(Inside));
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.List};
        this.Content=DccPaneParts.Layout([Inside,Ui.Button("folder",T("ほかの絵から","From other image","De otra imagen","从其他图片","다른 그림에서"),this.PickOutside),Ui.PrimaryButton("run",T("ゲームを測る","Measure game","Medir juego","测量游戏","게임 측정"),()=>this.Measure()),DccPaneParts.Choice(T("見る物","Show","Mostrar","查看","볼 항목"),Views,0,Index=>{this.Shown=Index;this.ShowList();}),Ui.Button("save",T("基準と材質を保存","Save standard & material","Guardar estándar y material","保存基准和材质","기준과 재질 저장"),this.Save)],Body,this.Side,UiScale.Size(270),this.Summary);
        DccPaneParts.RedrawWhenResized(this.Preview,this.ShowPicture);
        this.ShowSide();
    }

    private static DccStyleRecipe Fresh()=>new(){Name=T("世界観","World style","Estilo del mundo","世界观","세계관"),Guide=DccStyleGuide.Common};

    private void Open(DccStyleRecipe Next){
        this.Extracting.Forget();
        this.Look=Next;
        this.Picture=null;
        this.DropReport();
        this.ShowSide();
    }

    private void DropReport(){
        this.Measuring.Forget();
        this.Report=null;
        this.List.Children.Clear();
    }

    private void PickInside(FrameworkElement Anchor){
        var Directory=this.GameDirectory();
        var Pictures=DccAiCommandService.AssetsOf(Directory,DccPicture.Extensions);
        if(Pictures.Length==0){throw new InvalidOperationException(T("ゲームに絵がありません。「ほかの絵から」で、PC にある絵を選べます。","The game has no images. Use \"From other image\" to pick one from your PC.","El juego no tiene imágenes. Con «De otra imagen» puedes elegir una del PC.","游戏中没有图片。可通过“从其他图片”选择电脑里的图片。","게임에 그림이 없습니다. \"다른 그림에서\"로 PC의 그림을 고를 수 있습니다."));}
        DccPicker.Show(Anchor,T("色を取り出す絵","Image to take colors from","Imagen de la que tomar colores","提取颜色的图片","색을 추출할 그림"),"asset",[..Pictures.Select(static Item=>(Item,"",Item))],this.Notify,Chosen=>this.Extract(Path.Combine(Directory,Chosen),Chosen));
    }

    private async void PickOutside(){
        try{
            if(await this.PickFile(T("色を取り出す絵","Image to take colors from","Imagen de la que tomar colores","提取颜色的图片","색을 추출할 그림"),string.Join(";",DccPicture.Extensions.Select(static Item=>"*"+Item))) is {} Chosen){this.Extract(Chosen,Path.GetFileName(Chosen));}
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Notify(Error.Message);
        }
    }

    /// <summary>絵を選び直したら、前の絵から取り出した物は、失敗しても残さない。</summary>
    private void Extract(string Full,string Shown){
        this.Open(Fresh());
        this.Summary.Text=T($"「{Shown}」の色を調べています…",$"Reading colors of \"{Shown}\"…",$"Analizando los colores de «{Shown}»…",$"正在分析“{Shown}”的颜色…",$"\"{Shown}\"의 색을 확인하는 중…");
        this.Extracting.Run(()=>{
            var Loaded=DccPicture.Load(Full);
            return (Loaded,Style:DccInspirationExtractor.Extract(Path.GetFileNameWithoutExtension(Full),Shown,Loaded));
        },Done=>{
            (this.Picture,this.Look)=Done;
            this.Bar.StartAs(DccRecipeFiles.FreeName(this.GameDirectory(),DccStyleRecipe.Folder,DccStyleRecipe.Suffix,DccAssetBridge.SanitizeFileStem(this.Look.Name,T("世界観","World style","Estilo del mundo","世界观","세계관"))));
            this.ShowSide();
            this.Summary.Text=T($"「{Shown}」から {this.Look.Palette.Count} 色を取り出しました。まだ保存していません。",$"Extracted {this.Look.Palette.Count} colors from \"{Shown}\". Not saved yet.",$"{this.Look.Palette.Count} colores extraídos de «{Shown}». Aún sin guardar.",$"已从“{Shown}”提取 {this.Look.Palette.Count} 种颜色，尚未保存。",$"\"{Shown}\"에서 {this.Look.Palette.Count}색을 추출했습니다. 아직 저장하지 않았습니다.");
            this.Notify(this.Summary.Text);
        },()=>this.Summary.Text=T($"「{Shown}」から色を取り出せませんでした。理由は下の行にあります。",$"Could not extract colors from \"{Shown}\". See the line below for the reason.",$"No se pudieron extraer colores de «{Shown}». El motivo está en la línea de abajo.",$"无法从“{Shown}”提取颜色。原因见下方。",$"\"{Shown}\"에서 색을 추출하지 못했습니다. 이유는 아래 줄에 있습니다."));
    }

    private void Edit(DccStyleGuide Next){
        this.Look.Guide=Next;
        this.Bar.MarkChanged();
        if(this.Report==null){return;}
        this.DropReport();
        this.Summary.Text=T("基準を変えました。「ゲームを測る」で比べ直してください。","Standard changed. Compare again with \"Measure game\".","Estándar cambiado. Vuelve a comparar con «Medir juego».","基准已更改。请用“测量游戏”重新比较。","기준을 바꿨습니다. \"게임 측정\"으로 다시 비교하세요.");
    }

    private void ShowSide(){
        var Items=this.Side.Children;
        Items.Clear();
        Items.Add(this.Bar);
        if(this.Picture!=null){
            Items.Add(this.Preview);
            this.ShowPicture();
        }
        if(this.Look.SourceImage.Length>0){Items.Add(DccPaneParts.Note(T($"元の絵: {this.Look.SourceImage}（鮮やかさ {this.Look.AverageSaturation:0.00}、明るさ {this.Look.AverageLuminance:0.00}）",$"Source image: {this.Look.SourceImage} (saturation {this.Look.AverageSaturation:0.00}, brightness {this.Look.AverageLuminance:0.00})",$"Imagen original: {this.Look.SourceImage} (saturación {this.Look.AverageSaturation:0.00}, brillo {this.Look.AverageLuminance:0.00})",$"原图：{this.Look.SourceImage}（饱和度 {this.Look.AverageSaturation:0.00}，亮度 {this.Look.AverageLuminance:0.00}）",$"원본 그림: {this.Look.SourceImage} (채도 {this.Look.AverageSaturation:0.00}, 밝기 {this.Look.AverageLuminance:0.00})")));}
        foreach(var Entry in this.Look.Palette){
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(34))});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.Children.Add(new Border{Background=Ui.Tint(Entry.Hex),Height=UiScale.Size(18)});
            var Text=Ui.Line(null,Entry.Role,T($"{Entry.Hex}　{Entry.Ratio*100:0}%",$"{Entry.Hex}　{Entry.Ratio*100:0}%",$"{Entry.Hex}　{Entry.Ratio*100:0}%",$"{Entry.Hex}　{Entry.Ratio*100:0}%",$"{Entry.Hex}　{Entry.Ratio*100:0}%"));
            Grid.SetColumn(Text,1);
            Row.Children.Add(Text);
            Items.Add(Row);
        }
        if(this.Look.Palette.Count==0){Items.Add(DccPaneParts.Note(T("まだ絵を選んでいません。今の範囲は「よくある範囲」で、このゲームに合うとは限りません。","No image selected yet. The current ranges are common defaults and may not suit this game.","Aún no hay imagen. Los rangos actuales son genéricos y quizá no encajen con este juego.","尚未选择图片。当前范围是“常见范围”，不一定适合本游戏。","아직 그림을 고르지 않았습니다. 지금 범위는 \"일반적인 범위\"라 이 게임에 맞지 않을 수 있습니다.")));}
        else{Items.Add(DccPaneParts.Note(T($"保存すると、この色の材質も作ります。曲の案: {this.Look.SuggestedBgmMood}、{this.Look.SuggestedBgmBpm} BPM",$"Saving also creates a material in these colors. Suggested music: {this.Look.SuggestedBgmMood}, {this.Look.SuggestedBgmBpm} BPM",$"Al guardar se crea también un material con estos colores. Música sugerida: {this.Look.SuggestedBgmMood}, {this.Look.SuggestedBgmBpm} BPM",$"保存时还会生成此配色的材质。音乐建议：{this.Look.SuggestedBgmMood}，{this.Look.SuggestedBgmBpm} BPM",$"저장하면 이 색의 재질도 만듭니다. 곡 제안: {this.Look.SuggestedBgmMood}, {this.Look.SuggestedBgmBpm} BPM")));}
        Items.Add(Ui.Line("sliders",T("基準の範囲","Standard ranges","Rangos del estándar","基准范围","기준 범위")));
        var Guide=this.Look.Guide;
        Items.Add(DccPaneParts.Slider(T("鮮やかさの下限","Saturation min","Saturación mínima","饱和度下限","채도 하한"),0,1,0.01,Guide.MinSaturation,Value=>this.Edit(this.Look.Guide with{MinSaturation=Value})));
        Items.Add(DccPaneParts.Slider(T("鮮やかさの上限","Saturation max","Saturación máxima","饱和度上限","채도 상한"),0,1,0.01,Guide.MaxSaturation,Value=>this.Edit(this.Look.Guide with{MaxSaturation=Value})));
        Items.Add(DccPaneParts.Slider(T("明るさの下限","Brightness min","Brillo mínimo","亮度下限","밝기 하한"),0,1,0.01,Guide.MinLuminance,Value=>this.Edit(this.Look.Guide with{MinLuminance=Value})));
        Items.Add(DccPaneParts.Slider(T("明るさの上限","Brightness max","Brillo máximo","亮度上限","밝기 상한"),0,1,0.01,Guide.MaxLuminance,Value=>this.Edit(this.Look.Guide with{MaxLuminance=Value})));
        Items.Add(DccPaneParts.Slider(T("輪郭線の下限 (mm)","Outline min (mm)","Contorno mínimo (mm)","轮廓线下限 (mm)","외곽선 하한 (mm)"),0,20,0.1,Guide.MinOutlineWidthMm,Value=>this.Edit(this.Look.Guide with{MinOutlineWidthMm=Value})));
        Items.Add(DccPaneParts.Slider(T("輪郭線の上限 (mm)","Outline max (mm)","Contorno máximo (mm)","轮廓线上限 (mm)","외곽선 상한 (mm)"),0,20,0.1,Guide.MaxOutlineWidthMm,Value=>this.Edit(this.Look.Guide with{MaxOutlineWidthMm=Value})));
        Items.Add(DccPaneParts.Slider(T("音の大きさの下限 (LUFS)","Loudness min (LUFS)","Volumen mínimo (LUFS)","响度下限 (LUFS)","음량 하한 (LUFS)"),-50,0,0.5,Guide.MinLoudnessLufs,Value=>this.Edit(this.Look.Guide with{MinLoudnessLufs=Value})));
        Items.Add(DccPaneParts.Slider(T("音の大きさの上限 (LUFS)","Loudness max (LUFS)","Volumen máximo (LUFS)","响度上限 (LUFS)","음량 상한 (LUFS)"),-50,0,0.5,Guide.MaxLoudnessLufs,Value=>this.Edit(this.Look.Guide with{MaxLoudnessLufs=Value})));
        Items.Add(DccPaneParts.Note(T("輪郭線と音の範囲は、絵からは決められません。音の響きは測っていません。","Outline and sound ranges cannot be derived from images. Timbre is not measured.","Los rangos de contorno y sonido no se pueden deducir de imágenes. El timbre no se mide.","轮廓线和声音范围无法从图片得出。未测量音色。","외곽선과 소리 범위는 그림으로 정할 수 없습니다. 소리의 음색은 측정하지 않습니다.")));
    }

    private void ShowPicture(){
        if(this.Picture is not {} Loaded){return;}
        using var Bitmap=DccPreview.Bitmap(this.Preview,PictureWidth,PictureHeight);
        using var Canvas=DccPreview.Canvas(Bitmap,PictureWidth);
        Canvas.Clear(SKColors.Transparent);
        using var Source=SKImage.FromPixelCopy(new SKImageInfo(Loaded.Width,Loaded.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul),Loaded.Rgba8);
        var Scale=Math.Min(PictureWidth/(float)Loaded.Width,PictureHeight/(float)Loaded.Height);
        var (Width,Height)=(Loaded.Width*Scale,Loaded.Height*Scale);
        Canvas.DrawImage(Source,SKRect.Create((PictureWidth-Width)/2f,(PictureHeight-Height)/2f,Width,Height),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));
        Canvas.Flush();
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
    }

    private void Measure(string Lead="")=>DccRecipeBar.Attempt(this.Notify,()=>{
        var (Directory,Guide)=(this.GameDirectory(),this.Look.Guide with{Name=this.Bar.AssetName});
        if(this.Look.Guide==DccStyleGuide.Common){Guide=DccStyleGuide.Common;}
        Guide.Validate();
        this.DropReport();
        this.Summary.Text=T("ゲームの素材を測っています…","Measuring game assets…","Midiendo recursos del juego…","正在测量游戏素材…","게임 소재를 측정하는 중…");
        this.Measuring.Run(()=>DccStyleSurvey.Scan(Directory,Guide),Done=>{
            this.Report=Done;
            this.ShowList();
            this.Summary.Text=Lead+Done.Summary;
            this.Notify(Done.Summary);
        },()=>this.Summary.Text=T("測れませんでした。理由は下の行にあります。","Measurement failed. See the line below for the reason.","No se pudo medir. El motivo está en la línea de abajo.","测量失败。原因见下方。","측정하지 못했습니다. 이유는 아래 줄에 있습니다."));
    });

    private void ShowList(){
        this.List.Children.Clear();
        if(this.Report is not {} Found){return;}
        foreach(var State in StatesOf[this.Shown]){
            var Items=Found.Items.Where(Item=>Item.State==State).ToArray();
            var (Icon,Title)=Titles[State];
            this.List.Children.Add(Ui.Line(Icon,Title,T($"{Items.Length:N0} 個",$"{Items.Length:N0}",$"{Items.Length:N0}",$"{Items.Length:N0} 个",$"{Items.Length:N0}개")));
            foreach(var Item in Items.Take(MostRows)){this.List.Children.Add(this.Card(Item));}
            if(Items.Length>MostRows){this.List.Children.Add(DccPaneParts.Note(T($"ほかに {Items.Length-MostRows:N0} 個あります。",$"{Items.Length-MostRows:N0} more.",$"Hay {Items.Length-MostRows:N0} más.",$"另有 {Items.Length-MostRows:N0} 个。",$"그 밖에 {Items.Length-MostRows:N0}개가 있습니다.")));}
        }
    }

    private StackPanel Card(DccStyleSurveyItem Item){
        var Made=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Head.Children.Add(Ui.Line(null,Item.RelativePath,T($"{Item.Kind}　{ValuesOf(Item.Metrics)}",$"{Item.Kind}　{ValuesOf(Item.Metrics)}",$"{Item.Kind}　{ValuesOf(Item.Metrics)}",$"{Item.Kind}　{ValuesOf(Item.Metrics)}",$"{Item.Kind}　{ValuesOf(Item.Metrics)}")));
        if(Item.State==DccStyleState.OutOfRange&&DccStyleSurvey.IsMeasured(Item.Kind)){
            var Copy=Ui.Button("spark",T("寄せた写しを作る","Make matched copy","Crear copia ajustada","生成匹配副本","맞춘 사본 만들기"),()=>DccRecipeBar.Attempt(this.Notify,()=>{
                var Result=this.SaveCopy(Item.RelativePath,this.Look.Guide);
                var Text=T($"写しを作りました · {Result.RelativePath}（{ValuesOf(Result.Before)} → {ValuesOf(Result.After)}）。元は変えていません。",$"Copy created · {Result.RelativePath} ({ValuesOf(Result.Before)} → {ValuesOf(Result.After)}). The original is unchanged.",$"Copia creada · {Result.RelativePath} ({ValuesOf(Result.Before)} → {ValuesOf(Result.After)}). El original no cambia.",$"已生成副本 · {Result.RelativePath}（{ValuesOf(Result.Before)} → {ValuesOf(Result.After)}）。原文件未更改。",$"사본을 만들었습니다 · {Result.RelativePath} ({ValuesOf(Result.Before)} → {ValuesOf(Result.After)}). 원본은 바꾸지 않았습니다.");
                if(!Result.InRange){Text+=T("音割れや色の限界のため、まだ基準の外です。","Still out of range due to clipping or color limits.","Sigue fuera del estándar por recorte o límites de color.","受削波或颜色极限限制，仍超出基准。","클리핑이나 색 한계 때문에 아직 기준을 벗어납니다.");}
                this.Notify(Text);
                this.Measure(Text);
            }));
            Grid.SetColumn(Copy,1);
            Head.Children.Add(Copy);
        }
        Made.Children.Add(Head);
        foreach(var Note in Item.Notes){Made.Children.Add(DccPaneParts.Note(Note));}
        return Made;
    }

    private static string ValuesOf(DccAssetStyleMetrics Found){
        var Parts=new List<string>();
        if(Found.Saturation is {} Saturation){Parts.Add(T($"鮮やかさ {Saturation:0.00}",$"Saturation {Saturation:0.00}",$"Saturación {Saturation:0.00}",$"饱和度 {Saturation:0.00}",$"채도 {Saturation:0.00}"));}
        if(Found.Luminance is {} Luminance){Parts.Add(T($"明るさ {Luminance:0.00}",$"Brightness {Luminance:0.00}",$"Brillo {Luminance:0.00}",$"亮度 {Luminance:0.00}",$"밝기 {Luminance:0.00}"));}
        if(Found.OutlineWidthMm is {} Outline){Parts.Add(T($"輪郭線 {Outline:0.0} mm",$"Outline {Outline:0.0} mm",$"Contorno {Outline:0.0} mm",$"轮廓线 {Outline:0.0} mm",$"외곽선 {Outline:0.0} mm"));}
        if(Found.LoudnessLufs is {} Lufs){Parts.Add($"{Lufs:0.0} LUFS");}
        return string.Join(T("、",", ",", ","、",", "),Parts);
    }

    private void Save()=>this.Bar.Save(Name=>{
        this.Look.Name=Name;
        this.Look.Guide=this.Look.Guide with{Name=Name};
        var Saved=this.SaveStyle(this.Look);
        var Text=T($"保存しました · {Saved.RelativePath}",$"Saved · {Saved.RelativePath}",$"Guardado · {Saved.RelativePath}",$"已保存 · {Saved.RelativePath}",$"저장했습니다 · {Saved.RelativePath}");
        if(Saved.SidecarRelativePaths.Count>0){Text+=T($" · 材質 {Saved.SidecarRelativePaths[0]}",$" · Material {Saved.SidecarRelativePaths[0]}",$" · Material {Saved.SidecarRelativePaths[0]}",$" · 材质 {Saved.SidecarRelativePaths[0]}",$" · 재질 {Saved.SidecarRelativePaths[0]}");}
        else{Text+=T("（絵を選んでいないので、材質は作っていません）"," (no image selected, so no material was created)"," (sin imagen elegida, no se creó material)","（未选择图片，未生成材质）","(그림을 고르지 않아 재질은 만들지 않았습니다)");}
        this.Summary.Text=Text;
        this.Notify(Text);
    });
}
