using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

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

    private IEnumerable<ToggleButton> Tabs(int Shown)=>DccPaneTabs.Make(Shown,Next=>this.SetBalanceMode(Next==1),("export",T("広報と監査","Publicity & audit","Difusión y auditoría","宣传与审核","홍보와 감사")),("sliders",T("バランス","Balance","Equilibrio","平衡","밸런스")));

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
    private static Dictionary<DccAuditState,(string Icon,string Label)> Marks=>new(){
        [DccAuditState.Passed]=("ok",T("合格","Passed","Correcto","合格","합격")),[DccAuditState.NeedsCheck]=("error",T("要確認","Check needed","Revisar","需确认","확인 필요")),[DccAuditState.NotMeasured]=("info",T("未測定","Not measured","Sin medir","未测量","미측정"))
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
    private readonly TextBlock Summary=DccPaneParts.Note(T("「検査する」で、残っている測定と試遊の記録、素材の中身を調べます。「素材を書き出す」で、今の 3D 画面の視点から看板と予告映像を作ります。","“Audit” checks remaining measurements, playtest records and assets. “Export materials” makes posters and a trailer from the current 3D view.","“Auditar” revisa mediciones pendientes, registros de pruebas y recursos. “Exportar material” crea carteles y un tráiler desde la vista 3D actual.","点“检查”可核对待测项、试玩记录和素材内容。点“导出素材”按当前 3D 画面视角制作海报和预告视频。","‘검사’로 남은 측정, 시연 기록, 소재 내용을 확인합니다. ‘소재 내보내기’로 현재 3D 화면 시점의 포스터와 예고 영상을 만듭니다."));
    private DccPublicityRecipe? Recipe;
    private DccReleaseAuditReport? Report;
    private CancellationTokenSource? Stop;
    private string CoverPath="";
    private string Guide="";

    internal DccReleaseView(Action<string> Notify,Func<string> GameDirectory,string GameName,DccReleaseActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.GameName,this.Actions)=(Notify,GameDirectory,GameName,Actions);
        this.Auditing=new(Notify);
        this.WriteButton=Ui.Button("video",T("素材を書き出す","Export materials","Exportar material","导出素材","소재 내보내기"),this.Write);
        var Main=new StackPanel{Spacing=UiScale.Gap};
        Main.Children.Add(this.Cover);
        Main.Children.Add(this.Written);
        Main.Children.Add(this.Checks);
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Main};
        this.Content=DccPaneParts.Layout([..Tabs,Ui.PrimaryButton("ok",T("検査する","Audit","Auditar","检查","검사"),this.Audit),Ui.Button("save",T("検査の結果を保存","Save audit results","Guardar resultados","保存检查结果","검사 결과 저장"),this.KeepAudit),Ui.Button("log",T("速さを測る画面へ","Go to speed measurement","Ir a medir velocidad","前往测速画面","속도 측정 화면으로"),Actions.OpenSpeed),this.WriteButton],Body,this.Side,UiScale.Size(270),this.Summary);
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
        Items.Add(Ui.Line("sliders",T("検査の基準","Audit criteria","Criterios","检查标准","검사 기준")));
        Items.Add(DccPaneParts.Choice(T("目標の速さ","Target speed","Velocidad objetivo","目标速度","목표 속도"),[..Speeds.Select(static Speed=>T($"1 秒に {Speed} 枚",$"{Speed} per second",$"{Speed} por segundo",$"每秒 {Speed} 帧",$"1초에 {Speed}장"))],Math.Max(0,Array.IndexOf(Speeds,Shown.TargetFps)),Index=>{
            Shown.TargetFps=Speeds[Index];
            this.DropReport();
        }));
        string[] Guides=[..DccRecipeFiles.List(Directory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix).Select(static Entry=>Entry.Name)];
        if(this.Guide.Length==0&&Guides.Length>0){this.Guide=Guides[0];}
        if(Guides.Length>0){
            Items.Add(DccPaneParts.Choice(T("世界観の基準","World style guide","Guía del mundo","世界观基准","세계관 기준"),[..Guides.Select(static Name=>T("世界観の基準: ","World style guide: ","Guía del mundo: ","世界观基准：","세계관 기준: ")+Name)],Math.Max(0,Array.IndexOf(Guides,this.Guide)),Index=>{
                this.Guide=Guides[Index];
                this.DropReport();
            }));
        }else{Items.Add(DccPaneParts.Note(T("世界観の基準がまだありません。「世界観チェッカー」で作ると、比べられます。","No style guide yet. Create one in “World checker” to compare.","Aún no hay guía del mundo. Créala en “Verificador de mundo” para comparar.","还没有世界观基准。用“世界观检查器”创建后即可比较。","세계관 기준이 아직 없습니다. ‘세계관 체커’에서 만들면 비교할 수 있습니다.")));}
        Items.Add(Ui.Line("video",T("広報素材","Publicity materials","Material de difusión","宣传素材","홍보 소재")));
        DccAsk.Field(this.Side,T("題名","Title","Título","标题","제목"),Box(Shown.Title,Text=>Shown.Title=Text));
        DccAsk.Field(this.Side,T("ひと言（空なら入れません）","Tagline (empty to omit)","Eslogan (vacío: ninguno)","一句话（留空则不放）","한마디(비우면 생략)"),Box(Shown.Tagline,Text=>Shown.Tagline=Text));
        string[] Cameras=this.Actions.Cameras();
        // 始めは、ゲームで見える景色に近い、シーンのカメラにする
        Shown.Camera??=Cameras.FirstOrDefault()??"";
        if(Shown.Camera.Length>0&&!Cameras.Contains(Shown.Camera)){
            this.Notify(T($"前に選んだカメラ「{Shown.Camera}」が開いているシーンにないので、今の 3D 画面の視点にしました。",$"The previously chosen camera “{Shown.Camera}” is not in the open scene, so the current 3D view is used.",$"La cámara elegida antes “{Shown.Camera}” no está en la escena abierta; se usa la vista 3D actual.",$"之前选的摄像机“{Shown.Camera}”不在当前场景中，已改用当前 3D 画面视角。",$"이전에 고른 카메라 ‘{Shown.Camera}’가 열린 씬에 없어 현재 3D 화면 시점으로 했습니다."));
            Shown.Camera="";
        }
        Items.Add(DccPaneParts.Choice(T("看板の視点","Poster viewpoint","Vista del cartel","海报视角","포스터 시점"),[T("今の 3D 画面の視点","Current 3D view","Vista 3D actual","当前 3D 画面视角","현재 3D 화면 시점"),..Cameras.Select(static Name=>T("カメラ: ","Camera: ","Cámara: ","摄像机：","카메라: ")+Name)],Array.IndexOf(Cameras,Shown.Camera)+1,Index=>Shown.Camera=Index==0?"":Cameras[Index-1]));
        string[] Timelines=[..DccRecipeFiles.List(Directory,DccTimelineDocument.Folder,DccTimelineDocument.Suffix).Select(static Entry=>Entry.Name)];
        if(Shown.Timeline.Length>0&&!Timelines.Contains(Shown.Timeline)){
            this.Notify(T($"前に選んだ演出「{Shown.Timeline}」がないので、看板の視点の映像にしました。",$"The previously chosen sequence “{Shown.Timeline}” no longer exists, so the video uses the poster viewpoint.",$"La secuencia elegida antes “{Shown.Timeline}” ya no existe; el vídeo usa la vista del cartel.",$"之前选的演出“{Shown.Timeline}”已不存在，视频改用海报视角。",$"이전에 고른 연출 ‘{Shown.Timeline}’가 없어 포스터 시점의 영상으로 했습니다."));
            Shown.Timeline="";
        }
        Items.Add(DccPaneParts.Choice(T("予告に使う演出","Trailer sequence","Secuencia del tráiler","预告用演出","예고편 연출"),[T("看板の視点からゆっくり動く","Slow move from poster viewpoint","Movimiento lento desde la vista del cartel","从海报视角缓慢移动","포스터 시점에서 천천히 이동"),..Timelines.Select(static Name=>T("演出: ","Sequence: ","Secuencia: ","演出：","연출: ")+Name)],Array.IndexOf(Timelines,Shown.Timeline)+1,Index=>{
            Shown.Timeline=Index==0?"":Timelines[Index-1];
            this.ShowSide();
        }));
        if(Shown.Timeline.Length==0){Items.Add(DccPaneParts.Slider(T("映像の長さ (秒)","Video length (s)","Duración del vídeo (s)","视频时长（秒）","영상 길이(초)"),1,60,1,Shown.Seconds,Value=>Shown.Seconds=(int)MathF.Round(Value)));}
        Items.Add(DccPaneParts.Slider(T("始めに題名を出す (秒)","Show title at start (s)","Título al inicio (s)","开头显示标题（秒）","처음에 제목 표시(초)"),0,10,0.5,Shown.TitleSeconds,Value=>Shown.TitleSeconds=Value));
        Items.Add(DccPaneParts.Note(T("看板は 1920×1080 と 1280×720 の 2 枚です。ゲームの規則と物理は進めずに描くので、遊び始めてから出る物は写りません。書き出し先は Exports/Release で、前の物は消しません。","Two posters: 1920×1080 and 1280×720. Rendered without advancing game rules or physics, so things that appear after play starts are not shown. Output goes to Exports/Release; earlier files are kept.","Dos carteles: 1920×1080 y 1280×720. Se dibujan sin avanzar reglas ni física, así que no salen cosas que aparecen al jugar. Se exporta a Exports/Release sin borrar lo anterior.","海报为 1920×1080 和 1280×720 两张。绘制时不推进游戏规则和物理，因此开始游玩后才出现的物体不会入画。导出到 Exports/Release，旧文件不删除。","포스터는 1920×1080과 1280×720 두 장입니다. 게임 규칙과 물리를 진행하지 않고 그리므로 플레이 시작 후 나타나는 것은 찍히지 않습니다. Exports/Release에 내보내며 이전 파일은 지우지 않습니다.")));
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
        this.Summary.Text=T("検査しています…","Auditing…","Auditando…","正在检查…","검사 중…");
        var (Speed,Guide,Work)=(this.Recipe!.TargetFps,this.Guide,this.Actions.Audit);
        this.Auditing.Run(()=>Work(Speed,Guide),Done=>{
            this.Report=Done;
            this.Checks.Children.Add(Ui.Line(Done.Ready?"ok":"info",T("公開の前の検査","Pre-release audit","Auditoría previa","发布前检查","공개 전 검사"),Done.Summary));
            foreach(var Item in Done.Items){
                var (Icon,Label)=Marks[Item.State];
                var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
                Card.Children.Add(Ui.Line(Icon,Item.Category,Label));
                Card.Children.Add(DccPaneParts.Note(Item.Message));
                this.Checks.Children.Add(Card);
            }
            this.Summary.Text=Done.Summary;
            this.Notify(Done.Summary);
        },()=>this.Summary.Text=T("検査できませんでした。理由は下の行にあります。","Audit failed. See the reason below.","No se pudo auditar. El motivo está abajo.","检查失败。原因见下方。","검사하지 못했습니다. 이유는 아래에 있습니다."));
    });

    private void KeepAudit()=>DccRecipeBar.Attempt(this.Notify,()=>{
        if(this.Report is not {} Found){throw new InvalidOperationException(T("先に「検査する」を押してください。","Run “Audit” first.","Pulsa antes “Auditar”.","请先点击“检查”。","먼저 ‘검사’를 누르세요."));}
        var Directory=this.GameDirectory();
        var Saved=DccReleaseAudit.Save(Directory,Found,this.Recipe!.NewFolder(Directory));
        this.Actions.Kept(Found,Saved);
        this.Notify(T("検査の結果を保存しました · ","Audit results saved · ","Resultados guardados · ","已保存检查结果 · ","검사 결과를 저장했습니다 · ")+Saved);
    });

    /// <summary>もう一度押すと、書き出しをやめる。</summary>
    private async void Write(){
        if(this.Stop is {} Running){
            Running.Cancel();
            this.Summary.Text=T("書き出しをやめています…","Cancelling export…","Cancelando la exportación…","正在停止导出…","내보내기를 중지하는 중…");
            return;
        }
        using var Mine=new CancellationTokenSource();
        this.Stop=Mine;
        Ui.SetLabel(this.WriteButton,T("書き出しをやめる","Stop export","Detener exportación","停止导出","내보내기 중지"));
        try{
            this.Begin();
            // 書き出している間に欄を変えても、途中から変わらないように写しを渡す
            var Asked=System.Text.Json.JsonSerializer.Deserialize(this.Recipe!.ToJson(),AIGameEngine.Authoring.Dcc.DccRecipeJsonContext.Default.DccPublicityRecipe)!;
            var Made=await this.Actions.Write(Asked,Text=>this.Summary.Text=Text,Mine.Token);
            this.CoverPath=Path.Combine(this.GameDirectory(),Made.LargeCover);
            this.Cover.Visibility=Visibility.Visible;
            this.ShowCover();
            this.Written.Children.Clear();
            this.Written.Children.Add(Ui.Line("folder",Made.Folder,Made.HasMp4?T($"看板 2 枚、{Made.FrameCount} 枚の映像、MP4",$"2 posters, {Made.FrameCount} video frames, MP4",$"2 carteles, {Made.FrameCount} fotogramas, MP4",$"海报 2 张，视频 {Made.FrameCount} 帧，MP4",$"포스터 2장, 영상 {Made.FrameCount}장, MP4"):T($"看板 2 枚、{Made.FrameCount} 枚の映像（MP4 なし）",$"2 posters, {Made.FrameCount} video frames (no MP4)",$"2 carteles, {Made.FrameCount} fotogramas (sin MP4)",$"海报 2 张，视频 {Made.FrameCount} 帧（无 MP4）",$"포스터 2장, 영상 {Made.FrameCount}장(MP4 없음)")));
            foreach(var Note in Made.Notes){this.Written.Children.Add(DccPaneParts.Note(Note));}
            this.Written.Children.Add(Ui.Button("folder",T("書き出した場所を開く","Open export folder","Abrir carpeta exportada","打开导出位置","내보낸 위치 열기"),()=>this.Actions.Reveal(Made.Folder)));
            this.Summary.Text=T($"書き出しました · {Made.Folder}",$"Exported · {Made.Folder}",$"Exportado · {Made.Folder}",$"已导出 · {Made.Folder}",$"내보냈습니다 · {Made.Folder}");
            this.Notify(this.Summary.Text);
        }catch(OperationCanceledException)when(Mine.IsCancellationRequested){
            this.Summary.Text=T("書き出しをやめました。書きかけの物は消しました。","Export cancelled. Partial files were deleted.","Exportación cancelada. Se borraron los archivos a medias.","已停止导出，未写完的内容已删除。","내보내기를 중지했습니다. 쓰다 만 파일은 지웠습니다.");
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Summary.Text=T("書き出せませんでした。","Export failed. ","No se pudo exportar. ","导出失败。","내보내지 못했습니다. ")+Error.Message;
            this.Notify(this.Summary.Text);
        }finally{
            this.Stop=null;
            Ui.SetLabel(this.WriteButton,T("素材を書き出す","Export materials","Exportar material","导出素材","소재 내보내기"));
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
