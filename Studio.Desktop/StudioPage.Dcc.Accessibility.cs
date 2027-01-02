using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Ui;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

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

    private static (DccColorBlindMode Mode,string Label)[] Sights=>[
        (DccColorBlindMode.Normal,T("ふつうの見え方","Normal vision","Visión normal","正常视觉","보통 시각")),
        (DccColorBlindMode.Protanopia,T("赤が見えにくい","Red weakness","Dificultad con el rojo","难以辨红","빨강이 잘 안 보임")),
        (DccColorBlindMode.Deuteranopia,T("緑が見えにくい","Green weakness","Dificultad con el verde","难以辨绿","초록이 잘 안 보임")),
        (DccColorBlindMode.Tritanopia,T("青が見えにくい","Blue weakness","Dificultad con el azul","难以辨蓝","파랑이 잘 안 보임"))
    ];

    /// <param name="Applied">ゲームのファイルを直した後に呼ぶ。</param>
    internal DccAccessibilityPane(Action<string> Notify,Func<string> GameDirectory,string EngineRoot,Action<DccAccessibilityFixes> Applied){
        this.Notify=Notify;
        this.GameDirectory=GameDirectory;
        this.EngineRoot=EngineRoot;
        this.Applied=Applied;
        this.CheckButton=Ui.PrimaryButton("search",T("ゲームを調べる","Check game","Revisar juego","检查游戏","게임 확인"),()=>_=this.Check());
        this.PlanButton=Ui.Button("edit",T("直し方の案を見る","View fix proposals","Ver correcciones","查看修改方案","수정안 보기"),()=>_=this.Plan());
        AutomationProperties.SetName(this.ScreenBox,T("見る画面","Screen to view","Pantalla","查看的画面","볼 화면"));
        AutomationProperties.SetName(this.SightBox,T("色の見え方","Color vision","Visión del color","色觉","색 보임"));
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
        this.Results.Children.Add(DccFields.Note(T("「ゲームを調べる」を押すと、ゲームの画面、見た目、操作の割り当てを読んで調べます。","\"Check game\" reads the game's screens, look and input bindings.","«Revisar juego» lee las pantallas, el aspecto y la asignación de controles.","点击“检查游戏”会读取游戏的画面、外观和操作分配并检查。","\"게임 확인\"을 누르면 게임의 화면, 모양, 조작 할당을 읽어 확인합니다.")));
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
        await this.Run(T("調べています…","Checking…","Revisando…","正在检查…","확인하는 중…"),Game=>{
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
        foreach(var (State,Icon,Label) in new[]{(DccAccessibilityState.Failed,"error",T("要改善","Needs work","A mejorar","需改进","개선 필요")),(DccAccessibilityState.Unmeasured,"help",T("未測定（試遊で確かめる）","Unmeasured (verify by playtest)","Sin medir (probar jugando)","未测量（试玩确认）","미측정(플레이로 확인)")),(DccAccessibilityState.Passed,"ok",T("合格","Passed","Correcto","合格","합격"))}){
            var Found=Report.Findings.Where(Finding=>Finding.State==State).ToArray();
            if(Found.Length==0){continue;}
            this.Results.Children.Add(Ui.Line(Icon,Label,Found.Length+T(" 件"," "," "," 项","건")));
            foreach(var Group in Found.GroupBy(static Finding=>Finding.Check)){
                var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
                Card.Children.Add(Ui.Text(Group.Key));
                foreach(var Finding in Group){Card.Children.Add(DccFields.Note(Finding.Message));}
                this.Results.Children.Add(Card);
            }
        }
        this.SummaryText.Text=T("調べました · ","Checked · ","Revisado · ","检查完成 · ","확인했습니다 · ")+Report.Summary;
        if(Report.LowestContrast is {} Lowest){this.SummaryText.Text+=T($" · 一番読みにくい字の明るさの比 {Lowest:0.0}",$" · lowest text contrast ratio {Lowest:0.0}",$" · contraste mínimo del texto {Lowest:0.0}",$" · 最难读文字的亮度比 {Lowest:0.0}",$" · 가장 읽기 어려운 글자의 명암비 {Lowest:0.0}");}
    }

    internal Task Plan()=>this.Run(T("直し方を探しています…","Looking for fixes…","Buscando correcciones…","正在查找修改方法…","수정 방법을 찾는 중…"),Game=>DccAccessibilityAuditor.PlanFixes(Game,this.EngineRoot),Fixes=>{
        this.Results.Children.Clear();
        if(Fixes.Changes.Count==0){
            this.SummaryText.Text=T("自動で直せる所はありません · ","Nothing can be fixed automatically · ","Nada que corregir automáticamente · ","没有可自动修复处 · ","자동으로 고칠 곳이 없습니다 · ")+Fixes.After.Summary;
            this.Results.Children.Add(DccFields.Note(T("自動で直せる所はありません。「要改善」が残っていれば、理由を読んで手で直してください。","Nothing can be fixed automatically. If \"Needs work\" items remain, read the reasons and fix them by hand.","Nada que corregir automáticamente. Si quedan puntos «A mejorar», lee el motivo y corrígelos a mano.","没有可自动修复处。如仍有“需改进”项，请阅读理由后手动修改。","자동으로 고칠 곳이 없습니다. \"개선 필요\"가 남아 있으면 이유를 읽고 직접 고치세요.")));
            return;
        }
        this.SummaryText.Text=T($"{Fixes.Changes.Count} か所を直せます · 直した後：{Fixes.After.Summary}",$"{Fixes.Changes.Count} items can be fixed · after fixing: {Fixes.After.Summary}",$"Se pueden corregir {Fixes.Changes.Count} · después: {Fixes.After.Summary}",$"可修复 {Fixes.Changes.Count} 处 · 修复后：{Fixes.After.Summary}",$"{Fixes.Changes.Count}곳을 고칠 수 있습니다 · 수정 후: {Fixes.After.Summary}");
        this.Results.Children.Add(Ui.Line("edit",T("変える内容","Changes","Cambios","更改内容","바뀌는 내용")));
        foreach(var Change in Fixes.Changes){this.Results.Children.Add(DccFields.Note(Change));}
        this.Results.Children.Add(Ui.Line("file",T("書き直すファイル","Files to rewrite","Archivos a reescribir","要改写的文件","다시 쓸 파일")));
        foreach(var File in Fixes.Files){this.Results.Children.Add(DccFields.Note(File));}
        this.Results.Children.Add(Ui.PrimaryButton("check",T("この内容で直す","Apply these fixes","Corregir así","按此修复","이 내용으로 고치기"),()=>{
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
