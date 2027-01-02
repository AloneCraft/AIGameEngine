using System.Diagnostics;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>「送信」の横に並べる、AI の接続先、モデル、考える深さ。</summary>
public sealed partial class StudioPage{
    private static string DefaultModelTitle=>T("既定モデル","Default model","Modelo predeterminado","默认模型","기본 모델");
    /// <summary>考える深さの欄は、値だけでは何の欄か分からないので、名前を前に付ける。</summary>
    private static string EffortPrefix=>T("エフォート：","Effort: ","Esfuerzo: ","思考强度：","에포트: ");
    private AiConnection Ai=new(AiService.Codex);
    private (string Id,string Title,string[] Efforts)[] AiModels=[];
    private string[] AiEfforts=[];
    private bool FillingAi,AiModelsRead;

    private void InitializeAi(){
        this.Ai=StudioSettings.ReadAi(AiService.Find(StudioSettings.AiService));
        this.ShowAi();
        // キーを使う接続先には、作者が一覧を開くまでつながない。
        if(this.Ai.Service.KeyVariable==null){_=this.ReadAiModels();}
    }

    /// <summary>窓が狭いときは、設定を「送信」の下の段へ移す。</summary>
    private void ArrangeSendRow(object Sender,SizeChangedEventArgs Args){
        var Narrow=Args.NewSize.Width<UiScale.Size(340);
        Grid.SetColumnSpan(this.SendPromptButton,Narrow?4:1);
        foreach(var Part in new FrameworkElement[]{this.AiServiceButton,this.AiModelChoice,this.AiEffortChoice}){Grid.SetRow(Part,Narrow?1:0);}
        this.SendRow.ColumnDefinitions[0].MinWidth=Narrow?0:UiScale.Size(64);
        this.SendRow.ColumnDefinitions[0].Width=Narrow?new(0):new(1,GridUnitType.Star);
        var Gap=new Thickness(0,Narrow?UiScale.Gap:0,0,0);
        this.AiServiceButton.Margin=Gap;
        this.AiModelChoice.Margin=Gap;
        this.AiEffortChoice.Margin=Gap;
    }

    private void UseAi(AiConnection Next){
        var Moved=Next.Service!=this.Ai.Service||Next.Root!=this.Ai.Root;
        this.Ai=Next;
        try{StudioSettings.SaveAi(Next);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
        if(Moved){
            this.AiModels=[];
            this.AiModelsRead=false;
        }
        this.ShowAi();
        if(!this.AiModelsRead){_=this.ReadAiModels();}
    }

    private async Task ReadAiModels(){
        var Asked=this.Ai;
        try{
            var Found=await AiChat.Models(Asked,AiKeyStore.Read(Asked.Service),this.Lifetime.Token);
            if(Asked.Service!=this.Ai.Service||Asked.Root!=this.Ai.Root){return;}
            this.AiModels=Found;
            this.AiModelsRead=true;
            this.ShowAi();
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            // 一覧を読めなくても、既定のモデルか、名前を入れたモデルは使える。
            Trace.WriteLine(Error.Message);
        }
    }

    private void ShowAi(){
        var Chosen=this.AiModels.FirstOrDefault(Item=>Item.Id==this.Ai.Model);
        if(this.Ai.Model.Length>0&&Chosen.Id==null){this.AiModels=[..this.AiModels,Chosen=(this.Ai.Model,this.Ai.Model,["low","medium","high","xhigh","max"])];}
        this.AiEfforts=Chosen.Id==null?["low","medium","high","xhigh","max"]:Chosen.Efforts;
        this.FillingAi=true;
        try{
            Ui.SetLabel(this.AiServiceButton,this.Ai.Service.Title);
            this.AiModelChoice.ItemsSource=this.AiModels.Select(static Item=>Item.Title).Prepend(DefaultModelTitle).ToArray();
            this.AiModelChoice.SelectedIndex=Array.FindIndex(this.AiModels,Item=>Item.Id==this.Ai.Model)+1;
            this.AiEffortChoice.ItemsSource=this.AiEfforts.Select(AiConnection.EffortTitle).Prepend(T("既定","Default","Predeterminado","默认","기본")).Select(static Title=>EffortPrefix+Title).ToArray();
            this.AiEffortChoice.SelectedIndex=Array.IndexOf(this.AiEfforts,this.Ai.Effort)+1;
            this.AiEffortChoice.IsEnabled=this.Ai.Service.HasEffort;
            ToolTipService.SetToolTip(this.AiModelChoice,T("AI のモデル　","AI model　","Modelo de IA　","AI 模型　","AI 모델　")+(this.AiModelChoice.SelectedItem as string));
        }finally{this.FillingAi=false;}
    }
    private void AiModelsOpened(object? Sender,object Args){
        if(!this.AiModelsRead){_=this.ReadAiModels();}
    }
    private void AiModelChanged(object Sender,SelectionChangedEventArgs Args){
        if(this.FillingAi||this.AiModelChoice.SelectedIndex<0){return;}
        var Model="";
        var Effort=this.Ai.Effort;
        if(this.AiModelChoice.SelectedIndex>0){
            var Chosen=this.AiModels[this.AiModelChoice.SelectedIndex-1];
            Model=Chosen.Id;
            if(!Chosen.Efforts.Contains(Effort)){Effort="";}
        }
        this.UseAi(this.Ai with{Model=Model,Effort=Effort});
    }
    private void AiEffortChanged(object Sender,SelectionChangedEventArgs Args){
        if(this.FillingAi||this.AiEffortChoice.SelectedIndex<0){return;}
        this.UseAi(this.Ai with{Effort=this.AiEffortChoice.SelectedIndex==0?"":this.AiEfforts[this.AiEffortChoice.SelectedIndex-1]});
    }

    /// <summary>送れる状態か確かめる。足りない物があれば、何をすればよいかを投げる。</summary>
    private async Task<AiConnection> ReadyConnection(CancellationToken Token){
        var Service=this.Ai.Service;
        if(Service.KeyVariable is {} Variable&&AiKeyStore.Read(Service)==null){
            throw new InvalidOperationException(T($"{Service.Title} の API キーがありません。「送信」の横の「{Service.Title}」を押して、キーを入れてください。環境変数 {Variable} でも渡せます。",$"No API key for {Service.Title}. Press “{Service.Title}” next to “Send” and enter the key. You can also set the {Variable} environment variable.",$"No hay clave de API de {Service.Title}. Pulsa “{Service.Title}” junto a “Enviar” e introdúcela. También sirve la variable de entorno {Variable}.",$"没有 {Service.Title} 的 API 密钥。请点“发送”旁的“{Service.Title}”输入密钥。也可用环境变量 {Variable} 提供。",$"{Service.Title}의 API 키가 없습니다. ‘보내기’ 옆의 ‘{Service.Title}’을(를) 눌러 키를 입력하세요. 환경 변수 {Variable}(으)로도 전달할 수 있습니다."));
        }
        if(Service!=AiService.LmStudio||this.Ai.Model.Length>0){return this.Ai;}
        try{
            var Found=await AiChat.Models(this.Ai,null,Token);
            if(Found.Length>0){return this.Ai with{Model=Found[0].Id};}
        }catch(HttpRequestException Error){
            throw new InvalidOperationException(T($"LM Studio（{this.Ai.Root}）につながりません。LM Studio を開いて、サーバーを動かしてください。",$"Cannot connect to LM Studio ({this.Ai.Root}). Open LM Studio and start the server.",$"No se puede conectar con LM Studio ({this.Ai.Root}). Abre LM Studio y arranca el servidor.",$"无法连接 LM Studio（{this.Ai.Root}）。请打开 LM Studio 并启动服务器。",$"LM Studio({this.Ai.Root})에 연결할 수 없습니다. LM Studio를 열고 서버를 실행하세요."),Error);
        }
        throw new InvalidOperationException(T("LM Studio にモデルがありません。LM Studio でモデルを読み込んでください。","LM Studio has no model. Load one in LM Studio.","LM Studio no tiene modelos. Carga uno en LM Studio.","LM Studio 中没有模型。请在 LM Studio 中加载模型。","LM Studio에 모델이 없습니다. LM Studio에서 모델을 불러오세요."));
    }

    private void OpenAiSettings(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Panel=new StackPanel{Spacing=UiScale.Gap,Width=UiScale.Size(300)};
        var Popup=Ui.Flyout(Panel);
        var Choice=new ComboBox{ItemsSource=AiService.All.Select(static Item=>Item.Title).ToArray(),Style=Ui.Style("UiChoice")};
        AutomationProperties.SetName(Choice,T("AI の接続先","AI connection","Conexión de IA","AI 连接目标","AI 연결 대상"));
        var Body=new StackPanel{Spacing=UiScale.Gap};
        Choice.SelectionChanged+=(_,_)=>{
            var Picked=AiService.All[Math.Max(0,Choice.SelectedIndex)];
            if(Picked!=this.Ai.Service){this.UseAi(StudioSettings.ReadAi(Picked));}
            this.ShowAiFields(Body,Popup);
        };
        Panel.Children.Add(Ui.Line("ai",T("AI の接続先","AI connection","Conexión de IA","AI 连接目标","AI 연결 대상")));
        Panel.Children.Add(Choice);
        Panel.Children.Add(Body);
        Choice.SelectedIndex=Array.IndexOf(AiService.All,this.Ai.Service);
        Popup.ShowAt((FrameworkElement)Sender);
    });

    private void ShowAiFields(StackPanel Body,Flyout Popup){
        var Service=this.Ai.Service;
        Body.Children.Clear();
        Body.Children.Add(Ui.Text(Service.Detail+T("。",".",".","。","."),Quiet:true));
        PasswordBox? Key=null;
        if(Service.KeyVariable is {} Variable){
            var Saved=AiKeyStore.ReadSaved(Service.Id)!=null;
            Key=new PasswordBox{PlaceholderText=Saved?T("保存済み（替えるときだけ入れる）","Saved (enter only to replace)","Guardada (escribe solo para cambiarla)","已保存（仅更换时输入）","저장됨(바꿀 때만 입력)"):T("API キー","API key","Clave de API","API 密钥","API 키"),MinHeight=UiScale.Row,Padding=new Thickness(1),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(0),Background=Ui.Brush("UiCell")};
            AutomationProperties.SetName(Key,Service.Title+T(" の API キー"," API key"," (clave de API)"," 的 API 密钥"," API 키"));
            Body.Children.Add(Key);
            Body.Children.Add(Ui.Text(T($"キーは Windows の資格情報マネージャーに保存します。保存しなければ、環境変数 {Variable} を使います。",$"The key is stored in Windows Credential Manager. Without it, the {Variable} environment variable is used.",$"La clave se guarda en el Administrador de credenciales de Windows. Si no, se usa la variable {Variable}.",$"密钥保存在 Windows 凭据管理器中。未保存时使用环境变量 {Variable}。",$"키는 Windows 자격 증명 관리자에 저장합니다. 저장하지 않으면 환경 변수 {Variable}을(를) 사용합니다."),Quiet:true));
            if(Saved){
                Body.Children.Add(Ui.Button("trash",T("保存したキーを消す","Delete saved key","Borrar clave guardada","删除保存的密钥","저장한 키 삭제"),()=>this.Command(Body,()=>{
                    AiKeyStore.Delete(Service.Id);
                    this.ShowAiFields(Body,Popup);
                    this.Status.Text=Service.Title+T(" の API キーを消しました"," API key deleted",": clave de API borrada"," 的 API 密钥已删除"," API 키를 삭제했습니다");
                })));
            }
        }
        TextBox? Address=null;
        if(Service.Address!=null){
            Address=new TextBox{Header=T("つなぐ先","Address","Dirección","连接地址","연결 주소"),Text=this.Ai.Root,Style=Ui.Style("UiInput")};
            Body.Children.Add(Address);
        }
        if(Service==AiService.LmStudio){Body.Children.Add(Ui.Text(T("LM Studio でモデルを読み込み、サーバーを動かしてから使います。この接続先には Claude Code が要ります。","Load a model in LM Studio and start its server first. This connection requires Claude Code.","Carga un modelo en LM Studio y arranca el servidor. Esta conexión requiere Claude Code.","请先在 LM Studio 中加载模型并启动服务器。此连接需要 Claude Code。","LM Studio에서 모델을 불러오고 서버를 실행한 뒤 사용하세요. 이 연결에는 Claude Code가 필요합니다."),Quiet:true));}
        var Model=new TextBox{Header=T("モデルの名前（一覧にない物を使うとき）","Model name (for one not listed)","Nombre del modelo (si no está en la lista)","模型名称（使用列表外模型时）","모델 이름(목록에 없을 때)"),Text=this.Ai.Model,PlaceholderText=DefaultModelTitle,Style=Ui.Style("UiInput")};
        Body.Children.Add(Model);
        Body.Children.Add(Ui.PrimaryButton("check",T("この設定にする","Use these settings","Usar esta configuración","使用此设置","이 설정 사용"),()=>this.Command(Body,()=>{
            var Root=Address?.Text.Trim().TrimEnd('/')??"";
            if(Address!=null){AiConnection.CheckAddress(Root,Service.KeyVariable!=null);}
            if(Root==Service.Address){Root="";}
            if(Key?.Password.Trim() is {Length:>0} Typed){AiKeyStore.Save(Service.Id,Typed);}
            this.AiModelsRead=false;
            this.UseAi(this.Ai with{Model=Model.Text.Trim(),Address=Root});
            Popup.Hide();
            this.Status.Text=T("AI の接続先を ","AI connection: ","Conexión de IA: ","AI 连接目标已设为 ","AI 연결 대상: ")+Service.Title+T(" にしました"," selected"," seleccionada",""," (설정됨)");
        })));
    }
}
