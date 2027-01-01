using AIGameEngine.Authoring.Dcc;
using SkiaSharp;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private DccStylePane CreateStylePane()=>new(Text=>this.Status.Text=Text,this.CurrentGameDirectory,this.PickDccFile,this.SaveStyleToAssets,this.SaveStyleCopy);

    private DccSavedAssetResult SaveStyleToAssets(DccStyleRecipe Style){
        var Saved=DccAssetBridge.SaveStyle(this.CurrentGameDirectory(),Style);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Style","世界観の基準を保存: "+Style.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["SourceImage"]=Style.SourceImage});
        return Saved;
    }

    private DccHarmonizedCopy SaveStyleCopy(string RelativePath,DccStyleGuide Guide){
        var Made=DccAssetBridge.SaveHarmonizedCopy(this.CurrentGameDirectory(),RelativePath,Guide);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Style","世界観に寄せた写しを作成: "+Made.RelativePath,"Author",new Dictionary<string,string>{["LastAsset"]=Made.RelativePath,["Source"]=RelativePath});
        return Made;
    }
}

/// <summary>絵から色と範囲を取り出して世界観の基準を作り、ゲームの素材を実際に測って比べる。</summary>
internal sealed class DccStylePane:UserControl{
    private const int MostRows=200;
    private const int PictureWidth=256;
    private const int PictureHeight=144;
    private static readonly string[] Views=["外れと未測定","外れだけ","未測定だけ","範囲の中","全部"];
    private static readonly DccStyleState[][] StatesOf=[
        [DccStyleState.OutOfRange,DccStyleState.NotMeasured],[DccStyleState.OutOfRange],[DccStyleState.NotMeasured],[DccStyleState.InRange],
        [DccStyleState.OutOfRange,DccStyleState.NotMeasured,DccStyleState.InRange]
    ];
    private static readonly Dictionary<DccStyleState,(string Icon,string Title)> Titles=new(){
        [DccStyleState.OutOfRange]=("error","基準から外れた物"),[DccStyleState.NotMeasured]=("info","未測定"),[DccStyleState.InRange]=("ok","範囲の中")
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
    private readonly TextBlock Summary=DccPaneParts.Note("「ゲームを測る」で、ゲームの絵、材質、モデル、音を測ります。基準は、絵を選ぶと色から作れます。");
    private DccStyleRecipe Look=Fresh();
    private DccStyleSurveyReport? Report;
    private DccPicture? Picture;
    private int Shown;

    internal DccStylePane(Action<string> Notify,Func<string> GameDirectory,Func<string,string,Task<string?>> PickFile,Func<DccStyleRecipe,DccSavedAssetResult> SaveStyle,Func<string,DccStyleGuide,DccHarmonizedCopy> SaveCopy){
        (this.Notify,this.GameDirectory,this.PickFile,this.SaveStyle,this.SaveCopy)=(Notify,GameDirectory,PickFile,SaveStyle,SaveCopy);
        this.Extracting=new(Notify);
        this.Measuring=new(Notify);
        this.Bar=new("世界観の基準",GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix,"世界観",Json=>this.Open(DccStyleRecipe.ReadJson(Json)),()=>this.Open(Fresh()),Notify);
        var Inside=Ui.Button("asset","ゲームの絵から");
        Inside.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>this.PickInside(Inside));
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.List};
        this.Content=DccPaneParts.Layout([Inside,Ui.Button("folder","ほかの絵から",this.PickOutside),Ui.PrimaryButton("run","ゲームを測る",()=>this.Measure()),DccPaneParts.Choice("見る物",Views,0,Index=>{this.Shown=Index;this.ShowList();}),Ui.Button("save","基準と材質を保存",this.Save)],Body,this.Side,UiScale.Size(270),this.Summary);
        DccPaneParts.RedrawWhenResized(this.Preview,this.ShowPicture);
        this.ShowSide();
    }

    private static DccStyleRecipe Fresh()=>new(){Name="世界観",Guide=DccStyleGuide.Common};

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
        if(Pictures.Length==0){throw new InvalidOperationException("ゲームに絵がありません。「ほかの絵から」で、PC にある絵を選べます。");}
        DccPicker.Show(Anchor,"色を取り出す絵","asset",[..Pictures.Select(static Item=>(Item,"",Item))],this.Notify,Chosen=>this.Extract(Path.Combine(Directory,Chosen),Chosen));
    }

    private async void PickOutside(){
        try{
            if(await this.PickFile("色を取り出す絵",string.Join(";",DccPicture.Extensions.Select(static Item=>"*"+Item))) is {} Chosen){this.Extract(Chosen,Path.GetFileName(Chosen));}
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Notify(Error.Message);
        }
    }

    /// <summary>絵を選び直したら、前の絵から取り出した物は、失敗しても残さない。</summary>
    private void Extract(string Full,string Shown){
        this.Open(Fresh());
        this.Summary.Text=$"「{Shown}」の色を調べています…";
        this.Extracting.Run(()=>{
            var Loaded=DccPicture.Load(Full);
            return (Loaded,Style:DccInspirationExtractor.Extract(Path.GetFileNameWithoutExtension(Full),Shown,Loaded));
        },Done=>{
            (this.Picture,this.Look)=Done;
            this.Bar.StartAs(DccRecipeFiles.FreeName(this.GameDirectory(),DccStyleRecipe.Folder,DccStyleRecipe.Suffix,DccAssetBridge.SanitizeFileStem(this.Look.Name,"世界観")));
            this.ShowSide();
            this.Summary.Text=$"「{Shown}」から {this.Look.Palette.Count} 色を取り出しました。まだ保存していません。";
            this.Notify(this.Summary.Text);
        },()=>this.Summary.Text=$"「{Shown}」から色を取り出せませんでした。理由は下の行にあります。");
    }

    private void Edit(DccStyleGuide Next){
        this.Look.Guide=Next;
        this.Bar.MarkChanged();
        if(this.Report==null){return;}
        this.DropReport();
        this.Summary.Text="基準を変えました。「ゲームを測る」で比べ直してください。";
    }

    private void ShowSide(){
        var Items=this.Side.Children;
        Items.Clear();
        Items.Add(this.Bar);
        if(this.Picture!=null){
            Items.Add(this.Preview);
            this.ShowPicture();
        }
        if(this.Look.SourceImage.Length>0){Items.Add(DccPaneParts.Note($"元の絵: {this.Look.SourceImage}（鮮やかさ {this.Look.AverageSaturation:0.00}、明るさ {this.Look.AverageLuminance:0.00}）"));}
        foreach(var Entry in this.Look.Palette){
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(34))});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.Children.Add(new Border{Background=Ui.Tint(Entry.Hex),Height=UiScale.Size(18)});
            var Text=Ui.Line(null,Entry.Role,$"{Entry.Hex}　{Entry.Ratio*100:0}%");
            Grid.SetColumn(Text,1);
            Row.Children.Add(Text);
            Items.Add(Row);
        }
        if(this.Look.Palette.Count==0){Items.Add(DccPaneParts.Note("まだ絵を選んでいません。今の範囲は「よくある範囲」で、このゲームに合うとは限りません。"));}
        else{Items.Add(DccPaneParts.Note($"保存すると、この色の材質も作ります。曲の案: {this.Look.SuggestedBgmMood}、{this.Look.SuggestedBgmBpm} BPM"));}
        Items.Add(Ui.Line("sliders","基準の範囲"));
        var Guide=this.Look.Guide;
        Items.Add(DccPaneParts.Slider("鮮やかさの下限",0,1,0.01,Guide.MinSaturation,Value=>this.Edit(this.Look.Guide with{MinSaturation=Value})));
        Items.Add(DccPaneParts.Slider("鮮やかさの上限",0,1,0.01,Guide.MaxSaturation,Value=>this.Edit(this.Look.Guide with{MaxSaturation=Value})));
        Items.Add(DccPaneParts.Slider("明るさの下限",0,1,0.01,Guide.MinLuminance,Value=>this.Edit(this.Look.Guide with{MinLuminance=Value})));
        Items.Add(DccPaneParts.Slider("明るさの上限",0,1,0.01,Guide.MaxLuminance,Value=>this.Edit(this.Look.Guide with{MaxLuminance=Value})));
        Items.Add(DccPaneParts.Slider("輪郭線の下限 (mm)",0,20,0.1,Guide.MinOutlineWidthMm,Value=>this.Edit(this.Look.Guide with{MinOutlineWidthMm=Value})));
        Items.Add(DccPaneParts.Slider("輪郭線の上限 (mm)",0,20,0.1,Guide.MaxOutlineWidthMm,Value=>this.Edit(this.Look.Guide with{MaxOutlineWidthMm=Value})));
        Items.Add(DccPaneParts.Slider("音の大きさの下限 (LUFS)",-50,0,0.5,Guide.MinLoudnessLufs,Value=>this.Edit(this.Look.Guide with{MinLoudnessLufs=Value})));
        Items.Add(DccPaneParts.Slider("音の大きさの上限 (LUFS)",-50,0,0.5,Guide.MaxLoudnessLufs,Value=>this.Edit(this.Look.Guide with{MaxLoudnessLufs=Value})));
        Items.Add(DccPaneParts.Note("輪郭線と音の範囲は、絵からは決められません。音の響きは測っていません。"));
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
        this.Summary.Text="ゲームの素材を測っています…";
        this.Measuring.Run(()=>DccStyleSurvey.Scan(Directory,Guide),Done=>{
            this.Report=Done;
            this.ShowList();
            this.Summary.Text=Lead+Done.Summary;
            this.Notify(Done.Summary);
        },()=>this.Summary.Text="測れませんでした。理由は下の行にあります。");
    });

    private void ShowList(){
        this.List.Children.Clear();
        if(this.Report is not {} Found){return;}
        foreach(var State in StatesOf[this.Shown]){
            var Items=Found.Items.Where(Item=>Item.State==State).ToArray();
            var (Icon,Title)=Titles[State];
            this.List.Children.Add(Ui.Line(Icon,Title,$"{Items.Length:N0} 個"));
            foreach(var Item in Items.Take(MostRows)){this.List.Children.Add(this.Card(Item));}
            if(Items.Length>MostRows){this.List.Children.Add(DccPaneParts.Note($"ほかに {Items.Length-MostRows:N0} 個あります。"));}
        }
    }

    private StackPanel Card(DccStyleSurveyItem Item){
        var Made=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Head.Children.Add(Ui.Line(null,Item.RelativePath,$"{Item.Kind}　{ValuesOf(Item.Metrics)}"));
        if(Item.State==DccStyleState.OutOfRange&&Item.Kind is "絵" or "音"){
            var Copy=Ui.Button("spark","寄せた写しを作る",()=>DccRecipeBar.Attempt(this.Notify,()=>{
                var Result=this.SaveCopy(Item.RelativePath,this.Look.Guide);
                var Text=$"写しを作りました · {Result.RelativePath}（{ValuesOf(Result.Before)} → {ValuesOf(Result.After)}）。元は変えていません。";
                if(!Result.InRange){Text+="音割れや色の限界のため、まだ基準の外です。";}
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
        if(Found.Saturation is {} Saturation){Parts.Add($"鮮やかさ {Saturation:0.00}");}
        if(Found.Luminance is {} Luminance){Parts.Add($"明るさ {Luminance:0.00}");}
        if(Found.OutlineWidthMm is {} Outline){Parts.Add($"輪郭線 {Outline:0.0} mm");}
        if(Found.LoudnessLufs is {} Lufs){Parts.Add($"{Lufs:0.0} LUFS");}
        return string.Join("、",Parts);
    }

    private void Save()=>this.Bar.Save(Name=>{
        this.Look.Name=Name;
        this.Look.Guide=this.Look.Guide with{Name=Name};
        var Saved=this.SaveStyle(this.Look);
        var Text=$"保存しました · {Saved.RelativePath}";
        if(Saved.SidecarRelativePaths.Count>0){Text+=$" · 材質 {Saved.SidecarRelativePaths[0]}";}
        else{Text+="（絵を選んでいないので、材質は作っていません）";}
        this.Summary.Text=Text;
        this.Notify(Text);
    });
}
