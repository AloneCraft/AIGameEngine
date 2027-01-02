using System.Diagnostics;
using System.Text.Json;
using System.Text;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Input;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>AI への依頼。送った文、道具の呼び出しと結果、使ったトークンを、起きた順に会話欄へ出す。</summary>
public sealed partial class StudioPage{
    private const int ShownLogText=400,KeptTalk=6000,KeptLog=400_000;
    private CancellationTokenSource? AiStop;
    /// <summary>AI の作業コピーの置き場。作業が終わるか、画面を閉じるときに消す。</summary>
    private string? AiStage;
    private AiUsage AiTotal;
    /// <summary>これまでの会話。次の依頼に付けて、続きの話ができるようにする。</summary>
    private string AiTalk="";
    private readonly StringBuilder AiLog=new();

    private bool AiRunning=>this.AiStop!=null;

    private void PromptKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key!=Windows.System.VirtualKey.Enter||!KeyHeld(Windows.System.VirtualKey.Control)){return;}
        Args.Handled=true;
        if(this.SendPromptButton.IsEnabled){this.SendPrompt(this.SendPromptButton,new RoutedEventArgs());}
    }
    private void StopAi(object Sender,RoutedEventArgs Args){
        this.AiStop?.Cancel();
        this.Status.Text=T("AI を中止しています…","Stopping AI…","Deteniendo la IA…","正在中止 AI…","AI를 중지하는 중…");
    }
    private async void SendPrompt(object Sender,RoutedEventArgs Args){
        var Request=this.Prompt.Text.Trim();
        if(Request.Length==0||this.Reviewing||this.AiRunning){return;}
        var Teach=this.Teaching;
        if(!Teach&&this.TryHandleDccAiPrompt(Request)){return;}
        await this.Run(Sender,Name=>this.AskAi(Name,Request,Teach));
        this.StartNextGuide();
    }

    private async Task AskAi(string Name,string Request,bool Teach){
        this.StopGuide();
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.AiStop=Stop;
        this.AiStopButton.Visibility=Visibility.Visible;
        this.Status.Text=T("AI が作業中…","AI is working…","La IA está trabajando…","AI 正在工作…","AI 작업 중…");
        this.AddTalk(T($"あなた　{Request}\n\n",$"You　{Request}\n\n",$"Usted　{Request}\n\n",$"你　{Request}\n\n",$"나　{Request}\n\n"));
        Task<GameChangeReview>? Copying=null;
        try{
            var Connection=await this.ReadyConnection(Stop.Token);
            var Stage=GameChangeReview.NewStage(this.Workspace);
            this.AiStage=Stage;
            Directory.CreateDirectory(Stage);
            var Pipe="aigameengine-ai-"+Guid.NewGuid().ToString("N");
            async Task<string> Answer(string[] Command){
                if(Command is not [Mcp.StudioTools.PrepareCommand]){return await this.DriveStudio(Command,Teach,Stop.Token);}
                // 素材を写して調べるのに時間がかかるので、画面を止めない。
                var Review=await (Copying??=Task.Run(()=>new GameChangeReview(this.Options,this.Workspace,Name,Stage)));
                return Review.UncopiedAssets.Count==0?"":"大きいため作業コピーに入れていない素材（同じ名前で作らないこと） "+string.Join("、",Review.UncopiedAssets.Take(20));
            }
            _=this.ServePipe(Pipe,Answer,Stop.Token);
            var Reply=await AiChat.Send(new(Connection,AiKeyStore.Read(Connection.Service),this.Options with{Games=Stage},Name,this.DescribeRequest(Request,Teach),Pipe),this.ShowAiStep,Stop.Token);
            this.AiTalk+=$"作者: {Request}\nAI: {Reply.Text}\n";
            if(this.AiTalk.Length>KeptTalk){this.AiTalk=this.AiTalk[^KeptTalk..];}
            this.AiTotal+=Reply.Usage;
            this.AddTalk(T($"トークン　{Reply.Usage}\n\n",$"Tokens　{Reply.Usage}\n\n",$"Tokens　{Reply.Usage}\n\n",$"令牌　{Reply.Usage}\n\n",$"토큰　{Reply.Usage}\n\n"));
            this.ShowAiTotal();
            this.Prompt.Text="";
            if(Copying==null||Teach){this.Status.Text=T("AI の応答を受信しました","Received AI response","Respuesta de la IA recibida","已收到 AI 回复","AI 응답을 받았습니다");}
            else{await this.TakeAiChanges(Name,Request,await Copying);}
        }catch(OperationCanceledException)when(Stop.IsCancellationRequested){
            this.NextGuide=null;
            this.AddTalk(T("中止しました。\n\n","Stopped.\n\n","Detenido.\n\n","已中止。\n\n","중지했습니다.\n\n"));
            this.Status.Text=T("AI を中止しました","AI stopped","IA detenida","已中止 AI","AI를 중지했습니다");
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.NextGuide=null;
            this.AddTalk(T($"エラー　{Error.Message}\n\n",$"Error　{Error.Message}\n\n",$"Error　{Error.Message}\n\n",$"错误　{Error.Message}\n\n",$"오류　{Error.Message}\n\n"));
            throw;
        }finally{
            Stop.Cancel();
            this.AiStop=null;
            this.AiStopButton.Visibility=Visibility.Collapsed;
            // 写している途中で消すと、消した後にまた書かれる。
            if(Copying!=null){await Task.WhenAny(Copying);}
            await Task.Run(this.DropAiStage);
        }
    }

    private async Task TakeAiChanges(string Name,string Request,GameChangeReview Review){
        var Changes=Review.Changes();
        var Assets=await Task.Run(Review.AssetChanges);
        if(Changes.Length+Assets.Length==0){this.Status.Text=T("AI の応答を受信しました","Received AI response","Respuesta de la IA recibida","已收到 AI 回复","AI 응답을 받았습니다");return;}
        this.AiStopButton.Visibility=Visibility.Collapsed;
        this.Reviewing=true;
        this.WorkArea.IsEnabled=true;
        try{
            var Selected=await this.ReviewChanges(Changes,Assets);
            if(Selected.Documents.Length+Selected.Assets.Length==0){this.Status.Text=T("AI の変更を適用せずに終了しました","Finished without applying AI changes","Terminado sin aplicar cambios de la IA","已结束，未应用 AI 的更改","AI 변경을 적용하지 않고 끝냈습니다");return;}
            this.ApplyAiReview(Review,Selected.Documents,Selected.Assets,Request);
        }finally{this.Reviewing=false;this.WorkArea.IsEnabled=false;}
        // AI が別のゲームへ切り替えていたら、その画面を前のゲームの物で塗り替えない。
        if(this.Game!=Name){this.Status.Text=T($"承認した AI の変更を「{Name}」に適用しました",$"Applied approved AI changes to “{Name}”",$"Cambios aprobados de la IA aplicados a «{Name}»",$"已将批准的 AI 更改应用到“{Name}”",$"승인한 AI 변경을 ‘{Name}’에 적용했습니다");return;}
        var Previous=this.Current?.Path;
        var Info=this.Workspace.Inspect(Name);
        this.LibraryFiles=Info.Files.ToArray();
        this.RefreshContent();
        this.Display(Previous!=null&&Info.Files.Contains(Previous)?this.Workspace.Read(Name,Previous):null);
        this.Status.Text=T("承認した AI の変更を適用しました","Applied approved AI changes","Cambios aprobados de la IA aplicados","已应用批准的 AI 更改","승인한 AI 변경을 적용했습니다");
        this.Feedback("saved",this.StatusPanel);
    }

    private void DropAiStage(){
        if(Interlocked.Exchange(ref this.AiStage,null) is not {} Stage){return;}
        try{GameChangeReview.DeleteStage(Stage);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
    }

    private string DescribeRequest(string Request,bool Teach){
        var Context=new List<string>();
        if(this.AiTalk.Length>0){Context.Add("これまでの会話\n"+this.AiTalk);}
        if(this.Current is {} Doc){Context.Add("開いているファイル "+Doc.Path);}
        if(this.OpenScenePath is {} Scene){Context.Add("シーン "+Scene);}
        if(this.ActiveNodeId is {} Id){Context.Add("選択中のノード "+this.EntityTitle.Text+" · ID "+Id);}
        if(Teach){Context.Add("作者は「やり方を教える」を選んでいます。自分では何も変えず、studio_guide で手順を見せてください。");}
        Context.Add("今回の依頼\n"+Request);
        return string.Join("\n",Context);
    }

    // ---- 会話欄と記録 ----

    private readonly Dictionary<string,(string Tool,long Start)> AiCalls=new(StringComparer.Ordinal);

    private void ShowAiStep(AiStep Step){
        switch(Step){
            case AiStep.Said Said:
                this.AddTalk(T($"AI　{Said.Text}\n\n",$"AI　{Said.Text}\n\n",$"IA　{Said.Text}\n\n",$"AI　{Said.Text}\n\n",$"AI　{Said.Text}\n\n"));
                break;
            case AiStep.Called Called:
                this.AiCalls[Called.Id]=(Called.Tool,Stopwatch.GetTimestamp());
                this.AddTalk(T($"道具　{Called.Tool}　{Shorten(Called.Arguments)}\n",$"Tool　{Called.Tool}　{Shorten(Called.Arguments)}\n",$"Herramienta　{Called.Tool}　{Shorten(Called.Arguments)}\n",$"工具　{Called.Tool}　{Shorten(Called.Arguments)}\n",$"도구　{Called.Tool}　{Shorten(Called.Arguments)}\n"),T($"道具　{Called.Tool}　{Called.Arguments}\n",$"Tool　{Called.Tool}　{Called.Arguments}\n",$"Herramienta　{Called.Tool}　{Called.Arguments}\n",$"工具　{Called.Tool}　{Called.Arguments}\n",$"도구　{Called.Tool}　{Called.Arguments}\n"));
                this.Status.Text=T("AI が道具を使っています… ","AI is using a tool… ","La IA usa una herramienta… ","AI 正在使用工具… ","AI가 도구를 쓰는 중… ")+Called.Tool;
                break;
            case AiStep.Answered Answered:
                var Head="　→　";
                if(this.AiCalls.Remove(Answered.Id,out var Call)){Head+=T($"{Call.Tool}（{Stopwatch.GetElapsedTime(Call.Start).TotalSeconds:0.0} 秒）　",$"{Call.Tool} ({Stopwatch.GetElapsedTime(Call.Start).TotalSeconds:0.0} s)　",$"{Call.Tool} ({Stopwatch.GetElapsedTime(Call.Start).TotalSeconds:0.0} s)　",$"{Call.Tool}（{Stopwatch.GetElapsedTime(Call.Start).TotalSeconds:0.0} 秒）　",$"{Call.Tool}({Stopwatch.GetElapsedTime(Call.Start).TotalSeconds:0.0}초)　");}
                if(!Answered.Ok){Head+=T("失敗　","Failed　","Error　","失败　","실패　");}
                this.AddTalk(Head+Shorten(Answered.Text)+"\n\n",Head+Answered.Text+"\n\n");
                this.Status.Text=T("AI が作業中…","AI is working…","La IA está trabajando…","AI 正在工作…","AI 작업 중…");
                break;
        }
    }
    private static string Shorten(string Text){
        if(Text.Length<=ShownLogText){return Text;}
        return Text[..ShownLogText]+T($"…（ほか {Text.Length-ShownLogText:N0} 字）",$"…({Text.Length-ShownLogText:N0} more chars)",$"…({Text.Length-ShownLogText:N0} caracteres más)",$"…（还有 {Text.Length-ShownLogText:N0} 字）",$"…(외 {Text.Length-ShownLogText:N0}자)");
    }
    /// <summary>会話欄の末尾に足し、見える所まで送る。長い結果は会話欄では縮め、記録には全部残す。</summary>
    private void AddTalk(string Shown,string? Full=null){
        this.History.Text+=Shown;
        this.AiLog.Append(Full??Shown);
        if(this.AiLog.Length>KeptLog){this.AiLog.Remove(0,this.AiLog.Length-KeptLog);}
        this.AiLogRow.Visibility=Visibility.Visible;
        // 足した文の高さが決まるのは、次に画面を並べた後。
        this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            this.History.UpdateLayout();
            if(FindScroller(this.History) is {} Scroller){Scroller.ChangeView(null,Scroller.ScrollableHeight,null,disableAnimation:true);}
        });
        static ScrollViewer? FindScroller(DependencyObject Node){
            if(Node is ScrollViewer Found){return Found;}
            var Count=VisualTreeHelper.GetChildrenCount(Node);
            for(var Index=0;Index<Count;Index++){
                if(FindScroller(VisualTreeHelper.GetChild(Node,Index)) is {} Inner){return Inner;}
            }
            return null;
        }
    }
    private void ShowAiTotal(){
        this.AiTotalText.Text=T($"トークン計　{this.AiTotal.Input+this.AiTotal.Output:N0}",$"Total tokens　{this.AiTotal.Input+this.AiTotal.Output:N0}",$"Tokens totales　{this.AiTotal.Input+this.AiTotal.Output:N0}",$"令牌合计　{this.AiTotal.Input+this.AiTotal.Output:N0}",$"토큰 합계　{this.AiTotal.Input+this.AiTotal.Output:N0}");
        ToolTipService.SetToolTip(this.AiTotalText,T("この会話で使ったトークン。","Tokens used in this conversation. ","Tokens usados en esta conversación. ","本次对话使用的令牌。","이 대화에서 쓴 토큰. ")+this.AiTotal);
    }
    private void ShowAiLog(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.Inspector.Text=this.AiLog.ToString();
        this.ShowPane(LogPane);
    });
    private void ForgetAiTalk(){
        this.History.Text="";
        this.AiTalk="";
        this.AiLog.Clear();
        this.AiTotal=default;
        this.AiTotalText.Text="";
        this.AiLogRow.Visibility=Visibility.Collapsed;
    }

    // ---- AI が動かす画面 ----

    private string RunAiCommand(string[] Args){
        if(!this.ViewportVisible||this.SceneGeometry==null){throw new InvalidOperationException(T("3D 画面にシーンが出ていません。シーンを開いてください。","The 3D view shows no scene. Open a scene.","La vista 3D no muestra ninguna escena. Abra una.","3D 画面中没有场景。请打开场景。","3D 화면에 씬이 없습니다. 씬을 여세요."));}
        switch(Args){
            case [Mcp.StudioTools.ViewCommand]:break;
            case [Mcp.StudioTools.MoveCommand,..var Values] when Values.Length==5:{
                var Move=Numbers(Values);
                if(this.NavigationPreview.Lens.IsFlat&&(Move[3]!=0||Move[4]!=0)){throw new InvalidOperationException(T("今は平行投影の表示なので、向きを変えられません。","The view is in parallel projection, so you can't rotate.","La vista es proyección paralela; no se puede girar.","当前为平行投影，无法改变朝向。","지금은 평행 투영이라 방향을 바꿀 수 없습니다."));}
                this.NavigationPreview.MoveView(new(Move[0],Move[1],Move[2]),Move[3],Move[4]);
                break;
            }
            case [Mcp.StudioTools.PlaceCommand,..var Values] when Values.Length==6:{
                var Place=Numbers(Values);
                this.NavigationPreview.PlaceView(new(Place[0],Place[1],Place[2]),new(Place[3],Place[4],Place[5]));
                break;
            }
            case [Mcp.StudioTools.SelectCommand,var Id,var Focus]:{
                if(this.FindNode(Id)==null){throw new ArgumentException(T($"開いているシーンに、ID「{Id}」の物はありません。",$"The open scene has no object with ID “{Id}”.",$"La escena abierta no tiene ningún objeto con ID «{Id}».",$"打开的场景中没有 ID 为“{Id}”的物体。",$"열린 씬에 ID ‘{Id}’인 물체가 없습니다."));}
                this.SelectNode(Id);
                if(Focus=="true"&&!this.FocusSelectedNode()){throw new InvalidOperationException(this.Status.Text);}
                break;
            }
            default:throw new ArgumentException(T("使えない命令です: ","Unknown command: ","Comando no válido: ","无法使用的命令: ","쓸 수 없는 명령: ")+string.Join(' ',Args));
        }
        var (At,_)=this.NavigationPreview.ViewPose;
        // 画面の中では下を向くほうが正。外へは、上を向くほうを正にして、度で伝える。
        var (Yaw,Pitch)=this.NavigationPreview.ViewAngles;
        return JsonSerializer.Serialize(new{
            position=new{r=At.X,u=At.Y,f=At.Z},yaw=Yaw*180/MathF.PI,pitch=-Pitch*180/MathF.PI,flat=this.NavigationPreview.Lens.IsFlat,
            scene=this.OpenScenePath,selected=this.ActiveNodeId
        });
        static float[] Numbers(string[] Values){
            var Read=Values.Select(static Item=>float.Parse(Item,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            return Read.All(static Item=>MathF.Abs(Item)<=1e6f)?Read:throw new ArgumentException(T("値が大きすぎます。","Value is too large.","El valor es demasiado grande.","数值过大。","값이 너무 큽니다."));
        }
    }
}
