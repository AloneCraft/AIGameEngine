using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Ui;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>ゲームの実際の画面と操作を調べ、直し方の案を見せてから、ゲームのファイルを直す画面。</summary>
internal sealed class DccAccessibilityPane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly string EngineRoot;
    private readonly Action<DccAccessibilityFixes> Applied;
    private readonly Button CheckButton,PlanButton;
    private readonly ComboBox ScreenBox=new(){MinWidth=180},SightBox=new(){MinWidth=150};
    private readonly Image PreviewImage=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel Results=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private IReadOnlyList<(string Screen,string Look)> Screens=[];
    private (Vector2 Canvas,IReadOnlyList<UiDraw> Draws)? Picture;
    private DccUiDrawPainter? Painter;
    private DccUiHudFiles? Files;
    private bool IsBusy;

    private static readonly (DccColorBlindMode Mode,string Label)[] Sights=[
        (DccColorBlindMode.Normal,"ふつうの見え方"),
        (DccColorBlindMode.Protanopia,"赤が見えにくい"),
        (DccColorBlindMode.Deuteranopia,"緑が見えにくい"),
        (DccColorBlindMode.Tritanopia,"青が見えにくい")
    ];

    /// <param name="Applied">ゲームのファイルを直した後に呼ぶ。</param>
    internal DccAccessibilityPane(Action<string> Notify,Func<string> GameDirectory,string EngineRoot,Action<DccAccessibilityFixes> Applied){
        this.Notify=Notify;
        this.GameDirectory=GameDirectory;
        this.EngineRoot=EngineRoot;
        this.Applied=Applied;
        this.CheckButton=Ui.PrimaryButton("search","ゲームを調べる",()=>_=this.Check());
        this.PlanButton=Ui.Button("edit","直し方の案を見る",()=>_=this.Plan());
        AutomationProperties.SetName(this.ScreenBox,"見る画面");
        AutomationProperties.SetName(this.SightBox,"色の見え方");
        foreach(var (_,Label) in Sights){this.SightBox.Items.Add(Label);}
        this.SightBox.SelectedIndex=0;
        this.SightBox.SelectionChanged+=(_,_)=>this.Redraw();
        this.ScreenBox.SelectionChanged+=(_,_)=>{
            if(this.IsBusy){return;}
            this.LoadPicture();
        };
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{this.CheckButton,this.PlanButton,this.ScreenBox,this.SightBox}){Top.Children.Add(Item);}
        var Board=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewImage};
        Board.SizeChanged+=(_,_)=>this.Redraw();
        this.Results.Children.Add(DccFields.Note("「ゲームを調べる」を押すと、ゲームの画面、見た目、操作の割り当てを読んで調べます。"));
        this.Content=DccFields.Layout(Top,Board,this.Results,this.SummaryText,SideWidth:380);
    }

    /// <summary>時間のかかる仕事を裏で行う。その間も画面は動く。</summary>
    private async Task Run<T>(string Doing,Func<string,T> Work,Action<T> Show){
        if(this.IsBusy){return;}
        this.IsBusy=true;
        this.CheckButton.IsEnabled=this.PlanButton.IsEnabled=false;
        this.SummaryText.Text=Doing;
        try{
            var Game=this.GameDirectory();
            Show(await Task.Run(()=>Work(Game)));
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.SummaryText.Text=Error.Message;
            this.Notify(Error.Message);
        }finally{
            this.IsBusy=false;
            this.CheckButton.IsEnabled=this.PlanButton.IsEnabled=true;
        }
    }

    internal async Task Check(){
        await this.Run("調べています…",Game=>{
            var Files=new DccUiHudFiles(Game,this.EngineRoot);
            return (Report:DccAccessibilityAuditor.Audit(Game,this.EngineRoot),Screens:DccAccessibilityAuditor.ScreensOf(Game,out _),Files);
        },Found=>{
            this.Painter?.Dispose();
            (this.Files,this.Painter,this.Screens)=(Found.Files,new DccUiDrawPainter(Found.Files),Found.Screens);
            var Before=this.ScreenBox.SelectedItem;
            this.ScreenBox.Items.Clear();
            foreach(var (Screen,_) in Found.Screens){this.ScreenBox.Items.Add(Screen);}
            this.ScreenBox.SelectedItem=Before;
            if(this.ScreenBox.SelectedIndex<0&&this.ScreenBox.Items.Count>0){this.ScreenBox.SelectedIndex=0;}
            this.ShowReport(Found.Report);
        });
        this.LoadPicture();
    }
    private void ShowReport(DccAccessibilityReport Report){
        this.Results.Children.Clear();
        foreach(var (State,Icon,Label) in new[]{(DccAccessibilityState.Failed,"error","要改善"),(DccAccessibilityState.Unmeasured,"help","未測定（試遊で確かめる）"),(DccAccessibilityState.Passed,"ok","合格")}){
            var Found=Report.Findings.Where(Finding=>Finding.State==State).ToArray();
            if(Found.Length==0){continue;}
            this.Results.Children.Add(Ui.Line(Icon,Label,Found.Length+" 件"));
            foreach(var Group in Found.GroupBy(static Finding=>Finding.Check)){
                var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
                Card.Children.Add(Ui.Text(Group.Key));
                foreach(var Finding in Group){Card.Children.Add(DccFields.Note(Finding.Message));}
                this.Results.Children.Add(Card);
            }
        }
        this.SummaryText.Text="調べました · "+Report.Summary;
        if(Report.LowestContrast is {} Lowest){this.SummaryText.Text+=$" · 一番読みにくい字の明るさの比 {Lowest:0.0}";}
    }

    internal Task Plan()=>this.Run("直し方を探しています…",Game=>DccAccessibilityAuditor.PlanFixes(Game,this.EngineRoot),Fixes=>{
        this.Results.Children.Clear();
        if(Fixes.Changes.Count==0){
            this.SummaryText.Text="自動で直せる所はありません · "+Fixes.After.Summary;
            this.Results.Children.Add(DccFields.Note("自動で直せる所はありません。「要改善」が残っていれば、理由を読んで手で直してください。"));
            return;
        }
        this.SummaryText.Text=$"{Fixes.Changes.Count} か所を直せます · 直した後：{Fixes.After.Summary}";
        this.Results.Children.Add(Ui.Line("edit","変える内容"));
        foreach(var Change in Fixes.Changes){this.Results.Children.Add(DccFields.Note(Change));}
        this.Results.Children.Add(Ui.Line("file","書き直すファイル"));
        foreach(var File in Fixes.Files){this.Results.Children.Add(DccFields.Note(File));}
        this.Results.Children.Add(Ui.PrimaryButton("check","この内容で直す",()=>{
            if(!DccRecipeBar.Attempt(this.Tell,()=>{
                Fixes.Apply();
                this.Applied(Fixes);
            })){return;}
            _=this.Check();
        }));
    });
    private void Tell(string Message){
        this.SummaryText.Text=Message;
        this.Notify(Message);
    }

    private void LoadPicture()=>DccRecipeBar.Attempt(this.Notify,()=>{
        this.Picture=null;
        if(this.Files!=null&&this.ScreenBox.SelectedIndex>=0&&this.ScreenBox.SelectedIndex<this.Screens.Count){
            var (Screen,Look)=this.Screens[this.ScreenBox.SelectedIndex];
            this.Picture=DccAccessibilityAuditor.PictureOf(this.Files,Screen,Look);
        }
        this.Redraw();
    });
    private void Redraw(){
        if(this.Picture is not var (Size,Draws)||this.Painter==null){
            this.PreviewImage.Source=null;
            return;
        }
        var (W,H)=((int)Size.X,(int)Size.Y);
        using var Bitmap=DccPreview.Bitmap(this.PreviewImage,W,H);
        using var Canvas=DccPreview.Canvas(Bitmap,W);
        using var Sight=SightOf(Sights[Math.Max(0,this.SightBox.SelectedIndex)].Mode);
        using var Paint=new SKPaint{ColorFilter=Sight};
        Canvas.SaveLayer(Paint);
        // 後ろはゲームの絵になる所。実際の色ではない。
        Canvas.Clear(new SKColor(58,66,78));
        this.Painter.Paint(Canvas,Draws);
        Canvas.Restore();
        Canvas.Flush();
        this.PreviewImage.Source=StudioPage.ToBitmap(Bitmap);
    }
    /// <summary>検査と同じ計算で、絵の色を変える。</summary>
    private static SKColorFilter SightOf(DccColorBlindMode Mode){
        var R=DccAccessibilityAuditor.SimulateColorBlind(Vector3.UnitX,Mode);
        var G=DccAccessibilityAuditor.SimulateColorBlind(Vector3.UnitY,Mode);
        var B=DccAccessibilityAuditor.SimulateColorBlind(Vector3.UnitZ,Mode);
        return SKColorFilter.CreateColorMatrix([
            R.X,G.X,B.X,0f,0f,
            R.Y,G.Y,B.Y,0f,0f,
            R.Z,G.Z,B.Z,0f,0f,
            0f,0f,0f,1f,0f
        ]);
    }
}
