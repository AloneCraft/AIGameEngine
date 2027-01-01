using System.Diagnostics;
using System.Text.Json;
using System.Text;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Input;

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
        this.Status.Text="AI を中止しています…";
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
        this.Status.Text="AI が作業中…";
        this.AddTalk($"あなた　{Request}\n\n");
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
            this.AddTalk($"トークン　{Reply.Usage}\n\n");
            this.ShowAiTotal();
            this.Prompt.Text="";
            if(Copying==null||Teach){this.Status.Text="AI の応答を受信しました";}
            else{await this.TakeAiChanges(Name,Request,await Copying);}
        }catch(OperationCanceledException)when(Stop.IsCancellationRequested){
            this.NextGuide=null;
            this.AddTalk("中止しました。\n\n");
            this.Status.Text="AI を中止しました";
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.NextGuide=null;
            this.AddTalk($"エラー　{Error.Message}\n\n");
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
        if(Changes.Length+Assets.Length==0){this.Status.Text="AI の応答を受信しました";return;}
        this.AiStopButton.Visibility=Visibility.Collapsed;
        this.Reviewing=true;
        this.WorkArea.IsEnabled=true;
        try{
            var Selected=await this.ReviewChanges(Changes,Assets);
            if(Selected.Documents.Length+Selected.Assets.Length==0){this.Status.Text="AI の変更を適用せずに終了しました";return;}
            this.ApplyAiReview(Review,Selected.Documents,Selected.Assets,Request);
        }finally{this.Reviewing=false;this.WorkArea.IsEnabled=false;}
        // AI が別のゲームへ切り替えていたら、その画面を前のゲームの物で塗り替えない。
        if(this.Game!=Name){this.Status.Text=$"承認した AI の変更を「{Name}」に適用しました";return;}
        var Previous=this.Current?.Path;
        var Info=this.Workspace.Inspect(Name);
        this.LibraryFiles=Info.Files.ToArray();
        this.RefreshContent();
        this.Display(Previous!=null&&Info.Files.Contains(Previous)?this.Workspace.Read(Name,Previous):null);
        this.Status.Text="承認した AI の変更を適用しました";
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
                this.AddTalk($"AI　{Said.Text}\n\n");
                break;
            case AiStep.Called Called:
                this.AiCalls[Called.Id]=(Called.Tool,Stopwatch.GetTimestamp());
                this.AddTalk($"道具　{Called.Tool}　{Shorten(Called.Arguments)}\n",$"道具　{Called.Tool}　{Called.Arguments}\n");
                this.Status.Text="AI が道具を使っています… "+Called.Tool;
                break;
            case AiStep.Answered Answered:
                var Head="　→　";
                if(this.AiCalls.Remove(Answered.Id,out var Call)){Head+=$"{Call.Tool}（{Stopwatch.GetElapsedTime(Call.Start).TotalSeconds:0.0} 秒）　";}
                if(!Answered.Ok){Head+="失敗　";}
                this.AddTalk(Head+Shorten(Answered.Text)+"\n\n",Head+Answered.Text+"\n\n");
                this.Status.Text="AI が作業中…";
                break;
        }
    }
    private static string Shorten(string Text){
        if(Text.Length<=ShownLogText){return Text;}
        return Text[..ShownLogText]+$"…（ほか {Text.Length-ShownLogText:N0} 字）";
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
        this.AiTotalText.Text=$"トークン計　{this.AiTotal.Input+this.AiTotal.Output:N0}";
        ToolTipService.SetToolTip(this.AiTotalText,"この会話で使ったトークン。"+this.AiTotal);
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
        if(!this.ViewportVisible||this.SceneGeometry==null){throw new InvalidOperationException("3D 画面にシーンが出ていません。シーンを開いてください。");}
        switch(Args){
            case [Mcp.StudioTools.ViewCommand]:break;
            case [Mcp.StudioTools.MoveCommand,..var Values] when Values.Length==5:{
                var Move=Numbers(Values);
                if(this.NavigationPreview.Lens.IsFlat&&(Move[3]!=0||Move[4]!=0)){throw new InvalidOperationException("今は平行投影の表示なので、向きを変えられません。");}
                this.NavigationPreview.MoveView(new(Move[0],Move[1],Move[2]),Move[3],Move[4]);
                break;
            }
            case [Mcp.StudioTools.PlaceCommand,..var Values] when Values.Length==6:{
                var Place=Numbers(Values);
                this.NavigationPreview.PlaceView(new(Place[0],Place[1],Place[2]),new(Place[3],Place[4],Place[5]));
                break;
            }
            case [Mcp.StudioTools.SelectCommand,var Id,var Focus]:{
                if(this.FindNode(Id)==null){throw new ArgumentException($"開いているシーンに、ID「{Id}」の物はありません。");}
                this.SelectNode(Id);
                if(Focus=="true"&&!this.FocusSelectedNode()){throw new InvalidOperationException(this.Status.Text);}
                break;
            }
            default:throw new ArgumentException("使えない命令です: "+string.Join(' ',Args));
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
            return Read.All(static Item=>MathF.Abs(Item)<=1e6f)?Read:throw new ArgumentException("値が大きすぎます。");
        }
    }
}
