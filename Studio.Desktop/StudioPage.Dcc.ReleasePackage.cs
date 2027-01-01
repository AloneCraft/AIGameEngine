using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <param name="Audit">目標の速さと世界観の基準の名前で、ゲームを検査する。</param>
/// <param name="Kept">検査の結果を保存したことを伝える。</param>
/// <param name="Cameras">開いているシーンに置いたカメラの名前。</param>
/// <param name="OpenSpeed">速さを測る画面を開く。</param>
/// <param name="Reveal">ゲームの中のフォルダーを、エクスプローラーで示す。</param>
internal sealed record DccReleaseActions(
    Func<int,string,DccReleaseAuditReport> Audit,
    Action<DccReleaseAuditReport,string> Kept,
    Func<DccPublicityRecipe,Action<string>,CancellationToken,Task<DccPublicityFiles>> Write,
    Func<string[]> Cameras,
    Action OpenSpeed,
    Action<string> Reveal);

/// <summary>公開の前の検査と広報素材の画面と、バランスの画面。</summary>
internal sealed class DccReleasePackagePane:UserControl{
    private readonly DccReleaseView Release;
    private readonly DccBalanceView Balance;

    internal DccReleasePackagePane(Action<string> Notify,Func<string> GameDirectory,string GameName,DccReleaseActions ReleaseActions,DccBalanceActions BalanceActions){
        this.Release=new(Notify,GameDirectory,GameName,ReleaseActions,this.Tabs(0));
        this.Balance=new(Notify,GameDirectory,BalanceActions,this.Tabs(1));
        this.Content=this.Release;
    }

    private IEnumerable<ToggleButton> Tabs(int Shown)=>DccPaneTabs.Make(Shown,Next=>this.SetBalanceMode(Next==1),("export","広報と監査"),("sliders","バランス"));

    internal void SetBalanceMode(bool Enabled){
        if(Enabled){
            this.Content=this.Balance;
            this.Balance.Begin();
        }else{
            this.Content=this.Release;
            this.Release.Begin();
        }
    }
}

/// <summary>ゲームを検査し、本物の画面から看板と予告映像を作る。</summary>
internal sealed class DccReleaseView:UserControl{
    private const int PictureWidth=640;
    private const int PictureHeight=360;
    private static readonly int[] Speeds=[30,60,120];
    private static readonly Dictionary<DccAuditState,(string Icon,string Label)> Marks=new(){
        [DccAuditState.Passed]=("ok","合格"),[DccAuditState.NeedsCheck]=("error","要確認"),[DccAuditState.NotMeasured]=("info","未測定")
    };
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly string GameName;
    private readonly DccReleaseActions Actions;
    private readonly DccPaneWork Auditing;
    private readonly Button WriteButton;
    private readonly Image Cover=new(){Stretch=Stretch.Uniform,Height=UiScale.Size(200),HorizontalAlignment=HorizontalAlignment.Left,Visibility=Visibility.Collapsed};
    private readonly StackPanel Written=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Checks=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note("「検査する」で、残っている測定と試遊の記録、素材の中身を調べます。「素材を書き出す」で、今の 3D 画面の視点から看板と予告映像を作ります。");
    private DccPublicityRecipe? Recipe;
    private DccReleaseAuditReport? Report;
    private CancellationTokenSource? Stop;
    private string CoverPath="";
    private string Guide="";

    internal DccReleaseView(Action<string> Notify,Func<string> GameDirectory,string GameName,DccReleaseActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.GameName,this.Actions)=(Notify,GameDirectory,GameName,Actions);
        this.Auditing=new(Notify);
        this.WriteButton=Ui.Button("video","素材を書き出す",this.Write);
        var Main=new StackPanel{Spacing=UiScale.Gap};
        Main.Children.Add(this.Cover);
        Main.Children.Add(this.Written);
        Main.Children.Add(this.Checks);
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Main};
        this.Content=DccPaneParts.Layout([..Tabs,Ui.PrimaryButton("ok","検査する",this.Audit),Ui.Button("save","検査の結果を保存",this.KeepAudit),Ui.Button("log","速さを測る画面へ",Actions.OpenSpeed),this.WriteButton],Body,this.Side,UiScale.Size(270),this.Summary);
        DccPaneParts.RedrawWhenResized(this.Cover,this.ShowCover);
    }

    /// <summary>設定を読み、演出と基準の一覧を今の物にする。</summary>
    internal void Begin()=>DccRecipeBar.Attempt(this.Notify,()=>{
        this.Recipe??=DccPublicityRecipe.Load(this.GameDirectory(),this.GameName);
        this.ShowSide();
    });

    private void ShowSide(){
        var (Items,Shown,Directory)=(this.Side.Children,this.Recipe!,this.GameDirectory());
        Items.Clear();
        Items.Add(Ui.Line("sliders","検査の基準"));
        Items.Add(DccPaneParts.Choice("目標の速さ",[..Speeds.Select(static Speed=>$"1 秒に {Speed} 枚")],Math.Max(0,Array.IndexOf(Speeds,Shown.TargetFps)),Index=>{
            Shown.TargetFps=Speeds[Index];
            this.DropReport();
        }));
        string[] Guides=[..DccRecipeFiles.List(Directory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix).Select(static Entry=>Entry.Name)];
        if(this.Guide.Length==0&&Guides.Length>0){this.Guide=Guides[0];}
        if(Guides.Length>0){
            Items.Add(DccPaneParts.Choice("世界観の基準",[..Guides.Select(static Name=>"世界観の基準: "+Name)],Math.Max(0,Array.IndexOf(Guides,this.Guide)),Index=>{
                this.Guide=Guides[Index];
                this.DropReport();
            }));
        }else{Items.Add(DccPaneParts.Note("世界観の基準がまだありません。「世界観チェッカー」で作ると、比べられます。"));}
        Items.Add(Ui.Line("video","広報素材"));
        DccAsk.Field(this.Side,"題名",Box(Shown.Title,Text=>Shown.Title=Text));
        DccAsk.Field(this.Side,"ひと言（空なら入れません）",Box(Shown.Tagline,Text=>Shown.Tagline=Text));
        string[] Cameras=this.Actions.Cameras();
        // 始めは、ゲームで見える景色に近い、シーンのカメラにする
        Shown.Camera??=Cameras.FirstOrDefault()??"";
        if(Shown.Camera.Length>0&&!Cameras.Contains(Shown.Camera)){
            this.Notify($"前に選んだカメラ「{Shown.Camera}」が開いているシーンにないので、今の 3D 画面の視点にしました。");
            Shown.Camera="";
        }
        Items.Add(DccPaneParts.Choice("看板の視点",["今の 3D 画面の視点",..Cameras.Select(static Name=>"カメラ: "+Name)],Array.IndexOf(Cameras,Shown.Camera)+1,Index=>Shown.Camera=Index==0?"":Cameras[Index-1]));
        string[] Timelines=[..DccRecipeFiles.List(Directory,DccTimelineDocument.Folder,DccTimelineDocument.Suffix).Select(static Entry=>Entry.Name)];
        if(Shown.Timeline.Length>0&&!Timelines.Contains(Shown.Timeline)){
            this.Notify($"前に選んだ演出「{Shown.Timeline}」がないので、看板の視点の映像にしました。");
            Shown.Timeline="";
        }
        Items.Add(DccPaneParts.Choice("予告に使う演出",["看板の視点からゆっくり動く",..Timelines.Select(static Name=>"演出: "+Name)],Array.IndexOf(Timelines,Shown.Timeline)+1,Index=>{
            Shown.Timeline=Index==0?"":Timelines[Index-1];
            this.ShowSide();
        }));
        if(Shown.Timeline.Length==0){Items.Add(DccPaneParts.Slider("映像の長さ (秒)",1,60,1,Shown.Seconds,Value=>Shown.Seconds=(int)MathF.Round(Value)));}
        Items.Add(DccPaneParts.Slider("始めに題名を出す (秒)",0,10,0.5,Shown.TitleSeconds,Value=>Shown.TitleSeconds=Value));
        Items.Add(DccPaneParts.Note("看板は 1920×1080 と 1280×720 の 2 枚です。ゲームの規則と物理は進めずに描くので、遊び始めてから出る物は写りません。書き出し先は Exports/Release で、前の物は消しません。"));
    }

    private static TextBox Box(string Value,Action<string> Changed){
        var Made=new TextBox{Text=Value};
        Made.TextChanged+=(_,_)=>Changed(Made.Text.Trim());
        return Made;
    }

    private void DropReport(){
        this.Auditing.Forget();
        this.Report=null;
        this.Checks.Children.Clear();
    }

    private void Audit()=>DccRecipeBar.Attempt(this.Notify,()=>{
        this.Begin();
        this.DropReport();
        this.Summary.Text="検査しています…";
        var (Speed,Guide,Work)=(this.Recipe!.TargetFps,this.Guide,this.Actions.Audit);
        this.Auditing.Run(()=>Work(Speed,Guide),Done=>{
            this.Report=Done;
            this.Checks.Children.Add(Ui.Line(Done.Ready?"ok":"info","公開の前の検査",Done.Summary));
            foreach(var Item in Done.Items){
                var (Icon,Label)=Marks[Item.State];
                var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
                Card.Children.Add(Ui.Line(Icon,Item.Category,Label));
                Card.Children.Add(DccPaneParts.Note(Item.Message));
                this.Checks.Children.Add(Card);
            }
            this.Summary.Text=Done.Summary;
            this.Notify(Done.Summary);
        },()=>this.Summary.Text="検査できませんでした。理由は下の行にあります。");
    });

    private void KeepAudit()=>DccRecipeBar.Attempt(this.Notify,()=>{
        if(this.Report is not {} Found){throw new InvalidOperationException("先に「検査する」を押してください。");}
        var Directory=this.GameDirectory();
        var Saved=DccReleaseAudit.Save(Directory,Found,this.Recipe!.NewFolder(Directory));
        this.Actions.Kept(Found,Saved);
        this.Notify("検査の結果を保存しました · "+Saved);
    });

    /// <summary>もう一度押すと、書き出しをやめる。</summary>
    private async void Write(){
        if(this.Stop is {} Running){
            Running.Cancel();
            this.Summary.Text="書き出しをやめています…";
            return;
        }
        using var Mine=new CancellationTokenSource();
        this.Stop=Mine;
        Ui.SetLabel(this.WriteButton,"書き出しをやめる");
        try{
            this.Begin();
            // 書き出している間に欄を変えても、途中から変わらないように写しを渡す
            var Asked=System.Text.Json.JsonSerializer.Deserialize(this.Recipe!.ToJson(),AIGameEngine.Authoring.Dcc.DccRecipeJsonContext.Default.DccPublicityRecipe)!;
            var Made=await this.Actions.Write(Asked,Text=>this.Summary.Text=Text,Mine.Token);
            this.CoverPath=Path.Combine(this.GameDirectory(),Made.LargeCover);
            this.Cover.Visibility=Visibility.Visible;
            this.ShowCover();
            this.Written.Children.Clear();
            this.Written.Children.Add(Ui.Line("folder",Made.Folder,Made.HasMp4?$"看板 2 枚、{Made.FrameCount} 枚の映像、MP4":$"看板 2 枚、{Made.FrameCount} 枚の映像（MP4 なし）"));
            foreach(var Note in Made.Notes){this.Written.Children.Add(DccPaneParts.Note(Note));}
            this.Written.Children.Add(Ui.Button("folder","書き出した場所を開く",()=>this.Actions.Reveal(Made.Folder)));
            this.Summary.Text=$"書き出しました · {Made.Folder}";
            this.Notify(this.Summary.Text);
        }catch(OperationCanceledException)when(Mine.IsCancellationRequested){
            this.Summary.Text="書き出しをやめました。書きかけの物は消しました。";
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Summary.Text="書き出せませんでした。"+Error.Message;
            this.Notify(this.Summary.Text);
        }finally{
            this.Stop=null;
            Ui.SetLabel(this.WriteButton,"素材を書き出す");
        }
    }

    private void ShowCover(){
        if(this.CoverPath.Length==0||!File.Exists(this.CoverPath)){return;}
        using var Source=SKImage.FromEncodedData(this.CoverPath);
        if(Source==null){return;}
        using var Bitmap=DccPreview.Bitmap(this.Cover,PictureWidth,PictureHeight);
        using var Canvas=DccPreview.Canvas(Bitmap,PictureWidth);
        Canvas.DrawImage(Source,new SKRect(0,0,PictureWidth,PictureHeight),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));
        Canvas.Flush();
        this.Cover.Source=StudioPage.ToBitmap(Bitmap);
    }
}
