using System.Globalization;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 外のサービスに素材を作ってもらう画面。送る内容と金額を見せてから実行し、受け取った素材をゲームに保存する。鍵は環境変数の名前だけを扱う。
/// </summary>
internal sealed class DccExternalGenPane:UserControl{
    /// <summary>料金のかかる送信を、作者が承認するボタン。AI には押させない。</summary>
    internal static string ApproveLabel=>T("この内容で実行","Run with these details","Ejecutar así","按此内容执行","이 내용으로 실행");
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly Action Refresh;
    private readonly Func<DccHttpGeneratorConfig,IExternalGenerator> Connect;
    private readonly DccLocalPreviewGenerator LocalGenerator=new("LocalPreviewAI");
    private readonly StackPanel Form=new(){Spacing=UiScale.Gap},HistoryList=new(){Spacing=UiScale.Gap};
    private readonly Image ResultImage=new(){Stretch=Stretch.Uniform};
    private readonly Button RunButton,CancelButton;
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private bool UsesHttp;
    private string Endpoint="https://api.openai.com/v1/images/generations",Model="gpt-image-1",KeyName="AIGE_EXTERNAL_AI_KEY";
    private string AssetName="generated",Prompt=T("苔むした石畳のファンタジー門","Moss-covered stone fantasy gate","Puerta de fantasía de adoquines cubiertos de musgo","长满青苔的石砌奇幻大门","이끼 낀 돌길의 판타지 문"),License="",Cost="";
    private CancellationTokenSource? Running;

    /// <param name="Refresh">素材が増えた後に呼ぶ。</param>
    /// <param name="Connect">送り先を作る。試験では、手元の偽の応答に替える。</param>
    internal DccExternalGenPane(Action<string> Notify,Func<string> GameDirectory,Action Refresh,Func<DccHttpGeneratorConfig,IExternalGenerator>? Connect=null){
        this.Notify=Notify;
        this.GameDirectory=GameDirectory;
        this.Refresh=Refresh;
        this.Connect=Connect??(static Config=>new DccHttpExternalGenerator(Config));
        this.RunButton=Ui.PrimaryButton("run",T("内容と金額を確かめる","Check request and cost","Revisar petición y coste","确认内容和金额","내용과 금액 확인"));
        this.RunButton.Click+=(_,_)=>DccRecipeBar.Attempt(this.Tell,this.ShowConfirmation);
        this.CancelButton=Ui.Button("stop",T("待つのをやめる","Stop waiting","Dejar de esperar","停止等待","대기 중단"),()=>this.Running?.Cancel());
        this.CancelButton.IsEnabled=false;
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Top.Children.Add(this.RunButton);
        Top.Children.Add(this.CancelButton);
        var Main=new Grid{RowSpacing=UiScale.Gap};
        Main.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Main.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        AutomationProperties.SetName(this.ResultImage,T("受け取った絵","Received image","Imagen recibida","收到的图片","받은 그림"));
        Main.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.ResultImage});
        var History=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.HistoryList};
        Grid.SetRow(History,1);
        Main.Children.Add(History);
        this.Content=DccFields.Layout(Top,Main,this.Form,this.SummaryText,SideWidth:360);
        this.FillForm();
        this.FillHistory();
    }

    private void Tell(string Message){
        this.SummaryText.Text=Message;
        this.Notify(Message);
    }

    private void FillForm(){
        this.Form.Children.Clear();
        var Put=this.Form.Children;
        Put.Add(Ui.Line("ai",T("頼む内容","Request","Petición","请求内容","요청 내용")));
        Put.Add(DccFields.Choice(T("送り先","Destination","Destino","发送目标","보낼 곳"),[("local",T("送らずに流れだけ確かめる","Dry run (send nothing)","Probar sin enviar","不发送，仅检查流程","보내지 않고 흐름만 확인")),("http",T("外のサービス（OpenAI と同じ形式）","External service (OpenAI-compatible)","Servicio externo (formato OpenAI)","外部服务（OpenAI 兼容格式）","외부 서비스(OpenAI 호환 형식)"))],this.UsesHttp?"http":"local",Value=>{
            this.UsesHttp=Value=="http";
            this.FillForm();
        }));
        Put.Add(DccFields.Text(T("素材の名前","Asset name","Nombre del recurso","素材名称","소재 이름"),this.AssetName,Value=>this.AssetName=Value.Trim()));
        Put.Add(DccFields.Text(T("作る物の指示","What to make","Qué crear","生成指示","만들 것 지시"),this.Prompt,Value=>this.Prompt=Value,HasLines:true));
        Put.Add(DccFields.Text(T("使う条件の控え","Usage terms note","Nota de condiciones de uso","使用条件备忘","이용 조건 메모"),this.License,Value=>this.License=Value.Trim(),T("そのサービスの規約での扱い","Per the service's terms","Según las condiciones del servicio","按该服务条款的规定","해당 서비스 약관상의 취급")));
        if(!this.UsesHttp){
            Put.Add(DccFields.Note(T("確認用です。どこにも送らず、素材も作りません。記録だけが残ります。","Dry run: nothing is sent and no asset is made. Only a record is kept.","Modo de prueba: no se envía nada ni se crea el recurso. Solo queda el registro.","仅用于检查：不发送，也不生成素材，只留下记录。","확인용입니다. 아무 데도 보내지 않고 소재도 만들지 않습니다. 기록만 남습니다.")));
            return;
        }
        Put.Add(DccFields.Text("URL",this.Endpoint,Value=>this.Endpoint=Value.Trim(),"https://"));
        Put.Add(DccFields.Text(T("モデル","Model","Modelo","模型","모델"),this.Model,Value=>this.Model=Value.Trim()));
        Put.Add(DccFields.Text(T("およその金額（ドル）","Estimated cost (USD)","Coste aproximado (USD)","大约金额（美元）","예상 금액(달러)"),this.Cost,Value=>this.Cost=Value.Trim(),T("1 回分。サービスの料金表で確かめる","Per request; check the service's price list","Por petición; consulta las tarifas del servicio","单次费用，请查阅服务价目表","1회분. 서비스 요금표에서 확인")));
        Put.Add(DccFields.Text(T("鍵の環境変数の名前","Key environment variable name","Variable de entorno de la clave","密钥环境变量名","키 환경 변수 이름"),this.KeyName,Value=>this.KeyName=Value.Trim()));
        Put.Add(DccFields.Note(T("鍵そのものは、ここに書かないでください。Windows の環境変数に入れておくと、送るときだけ読みます。保存も表示もしません。送るのは、モデルの名前と指示だけです。","Do not type the key here. Put it in a Windows environment variable; it is read only when sending and is never saved or shown. Only the model name and instructions are sent.","No escribas aquí la clave. Ponla en una variable de entorno de Windows; solo se lee al enviar y no se guarda ni se muestra. Solo se envían el nombre del modelo y las instrucciones.","请勿在此填写密钥本身。放入 Windows 环境变量后，仅在发送时读取，不保存也不显示。只发送模型名称和指示。","키 자체는 여기에 쓰지 마세요. Windows 환경 변수에 넣어 두면 보낼 때만 읽으며, 저장하거나 표시하지 않습니다. 모델 이름과 지시만 보냅니다.")));
    }

    private void ShowConfirmation(){
        if(this.Prompt.Trim().Length==0){throw new InvalidOperationException(T("作る物の指示を書いてください。","Describe what to make.","Escribe qué crear.","请填写生成指示。","만들 것의 지시를 쓰세요."));}
        if(this.AssetName.Length==0){throw new InvalidOperationException(T("素材の名前を書いてください。","Enter an asset name.","Escribe el nombre del recurso.","请填写素材名称。","소재 이름을 쓰세요."));}
        IExternalGenerator Generator=this.LocalGenerator;
        var (Model,Price,Where)=("preview-v1",0m,T("どこにも送りません（確認用）","Sent nowhere (dry run)","No se envía (prueba)","不发送（检查用）","아무 데도 보내지 않음(확인용)"));
        if(this.UsesHttp){
            if(!decimal.TryParse(this.Cost,NumberStyles.Number,CultureInfo.InvariantCulture,out Price)||Price<0m){throw new InvalidOperationException(T("1 回分のおよその金額を、ドルの数で書いてください。分からないときは、サービスの料金表で確かめてください。","Enter the estimated cost per request in dollars. If unsure, check the service's price list.","Escribe el coste aproximado por petición en dólares. Si no lo sabes, consulta las tarifas.","请用美元数值填写单次大约金额。不清楚时请查阅服务价目表。","1회분 예상 금액을 달러 숫자로 쓰세요. 모르면 서비스 요금표를 확인하세요."));}
            if(this.Model.Length==0){throw new InvalidOperationException(T("モデルの名前を書いてください。","Enter a model name.","Escribe el nombre del modelo.","请填写模型名称。","모델 이름을 쓰세요."));}
            Generator=this.Connect(new DccHttpGeneratorConfig("HttpExternalAI",this.Endpoint,this.Model,this.KeyName));
            (Model,Where)=(this.Model,this.Endpoint);
        }
        var Request=new DccExternalGenerationRequest(Generator.ProviderName,Model,this.Prompt.Trim(),this.License,Price,AuthorApproved:true);
        var Name=this.AssetName;
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(420)};
        var Popup=Ui.Flyout(Panel);
        foreach(var Line in new[]{T("送り先：","Destination: ","Destino: ","发送目标：","보낼 곳: ")+Where,T("モデル：","Model: ","Modelo: ","模型：","모델: ")+Model,T("指示：","Instructions: ","Instrucciones: ","指示：","지시: ")+Request.Prompt,T($"およその金額：{Price.ToString("0.####",CultureInfo.InvariantCulture)} ドル",$"Estimated cost: {Price.ToString("0.####",CultureInfo.InvariantCulture)} USD",$"Coste aproximado: {Price.ToString("0.####",CultureInfo.InvariantCulture)} USD",$"大约金额：{Price.ToString("0.####",CultureInfo.InvariantCulture)} 美元",$"예상 금액: {Price.ToString("0.####",CultureInfo.InvariantCulture)}달러")}){Panel.Children.Add(Ui.Text(Line));}
        Panel.Children.Add(Ui.PrimaryButton("run",ApproveLabel,()=>{
            Popup.Hide();
            _=this.Generate(Generator,Request,Name);
        }));
        Popup.ShowAt(this.RunButton);
    }

    internal async Task Generate(IExternalGenerator Generator,DccExternalGenerationRequest Request,string Name){
        if(this.Running!=null){return;}
        using var Cancel=new CancellationTokenSource();
        this.Running=Cancel;
        this.RunButton.IsEnabled=false;
        this.CancelButton.IsEnabled=true;
        this.SummaryText.Text=T("返事を待っています…（ほかの作業を続けられます）","Waiting for a reply… (you can keep working)","Esperando respuesta… (puedes seguir trabajando)","正在等待回复…（可继续其他工作）","응답을 기다리는 중… (다른 작업을 계속할 수 있습니다)");
        try{
            // 待つ間にゲームを切り替えても、頼んだゲームに保存する。
            var Game=this.GameDirectory();
            var IsPreview=ReferenceEquals(Generator,this.LocalGenerator);
            var Result=await DccExternalGeneratorGateway.RunAsync(Generator,Request,DateTimeOffset.UtcNow,Cancel.Token);
            var Entry=DccAssetBridge.SaveGeneratedMedia(Game,Name,Request,Result,IsPreview);
            if(IsPreview){
                this.Tell(T("確認用：素材は作っていません。記録だけを残しました。","Dry run: no asset was made. Only a record was kept.","Prueba: no se creó el recurso. Solo se guardó el registro.","检查用：未生成素材，仅保留记录。","확인용: 소재는 만들지 않았습니다. 기록만 남겼습니다."));
            }else{
                this.Tell(T("保存しました · ","Saved · ","Guardado · ","已保存 · ","저장했습니다 · ")+string.Join(T("、",", ",", ","、",", "),Entry.Files));
                this.ShowPicture(Game,Entry);
                this.Refresh();
            }
            this.FillHistory();
        }catch(OperationCanceledException)when(Cancel.IsCancellationRequested){
            this.Tell(T("待つのをやめました。相手にはもう届いていて、料金がかかることがあります。","Stopped waiting. The request was already received and may be charged.","Se dejó de esperar. La petición ya llegó y puede cobrarse.","已停止等待。对方已收到请求，可能会产生费用。","대기를 중단했습니다. 이미 전달되어 요금이 청구될 수 있습니다."));
        }catch(OperationCanceledException){
            this.Tell(T("5 分待っても返事がないので、やめました。料金がかかっていることがあります。","No reply after 5 minutes, so stopped. You may have been charged.","Sin respuesta tras 5 minutos; se canceló. Puede que se haya cobrado.","等待 5 分钟无回复，已停止。可能已产生费用。","5분을 기다려도 응답이 없어 중단했습니다. 요금이 청구되었을 수 있습니다."));
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Tell(T("作れませんでした。","Could not create it. ","No se pudo crear. ","生成失败。","만들지 못했습니다. ")+Error.Message);
        }finally{
            this.Running=null;
            this.RunButton.IsEnabled=true;
            this.CancelButton.IsEnabled=false;
        }
    }

    private void ShowPicture(string Game,DccGenerationEntry Entry){
        this.ResultImage.Source=null;
        if(Entry.Files.FirstOrDefault(static File=>Path.GetExtension(File) is ".png" or ".jpg") is not {} Found){return;}
        using var Read=SKBitmap.Decode(Path.Combine(Game,Found));
        if(Read==null){return;}
        using var Shown=Read.Copy(SKColorType.Bgra8888);
        this.ResultImage.Source=StudioPage.ToBitmap(Shown);
    }

    private void FillHistory()=>DccRecipeBar.Attempt(this.Tell,()=>{
        var Game=this.GameDirectory();
        var Entries=DccAssetBridge.ReadGenerationLog(Game);
        this.HistoryList.Children.Clear();
        this.HistoryList.Children.Add(Ui.Line("log",T("このゲームの記録","This game's records","Registro de este juego","本游戏的记录","이 게임의 기록"),Entries.Count+T(" 件"," items"," entradas"," 条","건")));
        if(Entries.Count==0){this.HistoryList.Children.Add(DccFields.Note(T("まだ記録はありません。","No records yet.","Aún no hay registros.","还没有记录。","아직 기록이 없습니다.")));}
        foreach(var Entry in Entries){
            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
            Card.Children.Add(Ui.Line(Entry.IsPreview?"help":"ok",Entry.IsPreview?T("確認用（素材は作っていません）","Dry run (no asset made)","Prueba (sin recurso)","检查用（未生成素材）","확인용(소재 없음)"):string.Join(T("、",", ",", ","、",", "),Entry.Files),Entry.GeneratedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm",CultureInfo.InvariantCulture)));
            Card.Children.Add(DccFields.Note(T($"{Entry.ModelName} · およそ {Entry.EstimatedCostUsd.ToString("0.####",CultureInfo.InvariantCulture)} ドル · 指示：{Entry.Prompt}",$"{Entry.ModelName} · about {Entry.EstimatedCostUsd.ToString("0.####",CultureInfo.InvariantCulture)} USD · Instructions: {Entry.Prompt}",$"{Entry.ModelName} · aprox. {Entry.EstimatedCostUsd.ToString("0.####",CultureInfo.InvariantCulture)} USD · Instrucciones: {Entry.Prompt}",$"{Entry.ModelName} · 约 {Entry.EstimatedCostUsd.ToString("0.####",CultureInfo.InvariantCulture)} 美元 · 指示：{Entry.Prompt}",$"{Entry.ModelName} · 약 {Entry.EstimatedCostUsd.ToString("0.####",CultureInfo.InvariantCulture)}달러 · 지시: {Entry.Prompt}")+(Entry.LicenseTerms.Length>0?T(" · 条件："," · Terms: "," · Condiciones: "," · 条件："," · 조건: ")+Entry.LicenseTerms:"")));
            if(Entry.Files.Count>0){Card.Children.Add(Ui.Button("eye",T("絵を見る","View image","Ver imagen","查看图片","그림 보기"),()=>DccRecipeBar.Attempt(this.Tell,()=>this.ShowPicture(Game,Entry))));}
            this.HistoryList.Children.Add(Card);
        }
    });
}
