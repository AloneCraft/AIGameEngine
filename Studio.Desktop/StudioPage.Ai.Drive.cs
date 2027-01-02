using System.Diagnostics;
using System.Text;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>AI が、作者の代わりに画面のボタンや入力欄を使う。元に戻せない操作は、先に作者へ尋ねる。</summary>
public sealed partial class StudioPage{
    private const int MostShownControls=200;
    private TaskCompletionSource<bool>? AiAsk;

    /// <summary>画面の操作を止めている作業の数。AI が始めた作業は、AI の作業の中で重なる。</summary>
    private int Locks;
    internal void LockWork(){
        this.Locks++;
        this.WorkspaceGrid.IsHitTestVisible=false;
        this.WorkArea.IsEnabled=false;
    }
    internal void UnlockWork(){
        this.Locks--;
        this.ShowLock();
    }
    private void ShowLock(){
        this.WorkArea.IsEnabled=this.Locks==0;
        this.WorkspaceGrid.IsHitTestVisible=this.Locks==0;
    }
    /// <summary>止めている画面を、AI の 1 つの操作の間だけ使えるようにする。途中で作者の入力は入らない。</summary>
    private T WithHands<T>(Func<T> Work){
        this.WorkArea.IsEnabled=true;
        try{
            this.UpdateLayout();
            return Work();
        }finally{this.WorkArea.IsEnabled=this.Locks==0;}
    }
    /// <summary>欄に移り、値を入れて、離れる。離れたときに値を決める欄が多いため。</summary>
    private async Task Fill(FrameworkElement Element,string Value,CancellationToken Token){
        this.WorkArea.IsEnabled=true;
        try{
            (Element as Control)?.Focus(FocusState.Programmatic);
            await Task.Delay(30,Token);
            Assign(Element,Value);
            this.FindButton.Focus(FocusState.Programmatic);
            await Task.Delay(50,Token);
        }finally{this.WorkArea.IsEnabled=this.Locks==0;}
    }

    /// <summary>AI からの 1 つの命令に答える。</summary>
    internal async Task<string> DriveStudio(string[] Args,bool Teach,CancellationToken Token){
        if(Teach&&Args[0] is not (Mcp.StudioTools.ViewCommand or Mcp.StudioTools.ListCommand or Mcp.StudioTools.LookCommand or Mcp.StudioTools.GuideCommand or Mcp.StudioTools.MissingCommand)){
            throw new InvalidOperationException("今は「やり方を教える」です。自分では操作せず、studio_guide で手順を見せてください。");
        }
        switch(Args){
            case [Mcp.StudioTools.ListCommand,var Words]:return this.WithHands(()=>this.DescribeStudio(Words));
            case [Mcp.StudioTools.LookCommand]:{
                var Name=Path.Combine(this.AiStage??throw new InvalidOperationException("AI の作業は終わっています。"),".screen.png");
                return await this.Shot(Name);
            }
            case [Mcp.StudioTools.DoCommand,var Label]:{
                this.RequireNoQuestion();
                var Entry=this.Actions().FirstOrDefault(Item=>Item.Label==Label)??throw new ArgumentException($"操作「{Label}」はありません。studio_list_actions で名前を確かめてください。");
                await this.AskAuthor(Entry.Icon,Label,Entry.Target==this.CloseWindowButton,Token);
                return await this.Hand(()=>{
                    Entry.RequireUsable();
                    this.CloseSheets();
                    Entry.Run();
                },Token);
            }
            case [Mcp.StudioTools.ClickCommand,var Target]:{
                this.RequireNoQuestion();
                var (Element,Name)=this.WithHands(()=>this.AiControl(Target,static Item=>Item.Kind!="文"));
                var Final=Element==this.CloseWindowButton||Element==this.ExitButton||InDialog(Element);
                await this.AskAuthor(Ui.GetIcon(Element),Name,Final,Token);
                return await this.Hand(()=>this.Activate(Element),Token);
            }
            case [Mcp.StudioTools.SetCommand,var Target,var Value]:{
                this.RequireNoQuestion();
                var Field=this.WithHands(()=>this.AiControl(Target,static Item=>Item.Kind is "入力" or "数" or "選択" or "切替").Element);
                return await this.Hand(()=>this.Fill(Field,Value,Token),Token);
            }
            case [Mcp.StudioTools.DrawCommand,..var Points] when Points.Length==4:{
                this.RequireNoQuestion();
                var At=Points.Select(int.Parse).ToArray();
                return await this.Hand(()=>this.OpenMap().ControlDrag(At[0],At[1],At[2],At[3]),Token);
            }
            case [Mcp.StudioTools.GuideCommand,..var Steps]:return this.TakeGuide(Steps);
            case [Mcp.StudioTools.MissingCommand,var Request,var Reason]:{
                StudioSettings.AddAiMissing(this.Game??"",Request,Reason);
                this.AddTalk(T($"できなかったこと　{Request}　{Reason}\n\n",$"Could not do: {Request}　{Reason}\n\n",$"No se pudo hacer: {Request}　{Reason}\n\n",$"未能完成的事：{Request}　{Reason}\n\n",$"하지 못한 일　{Request}　{Reason}\n\n"));
                return "記録しました。作者にも、できなかったことと理由を伝えてください。";
            }
            default:return this.RunAiCommand(Args);
        }
    }

    private IEnumerable<FindEntry> Actions()=>this.FindEntries().TakeWhile(static Entry=>Entry.Note=="操作");

    private void RequireNoQuestion(){
        if(this.WaitingAsk!=null){throw new InvalidOperationException("作者が、画面の問いに答えるのを待っています。"+this.MapAskText.Text);}
    }

    /// <summary>1 つ操作し、始まった作業が終わるのを待って、今の様子を返す。失敗したら、その理由を投げる。</summary>
    private Task<string> Hand(Action Work,CancellationToken Token)=>this.Hand(()=>{
        this.WithHands(()=>{Work();return true;});
        return Task.CompletedTask;
    },Token);
    private async Task<string> Hand(Func<Task> Work,CancellationToken Token){
        this.ShowStatusIcon();
        var Before=this.Status.Text;
        await Work();
        // 押した後に始まる処理と、窓の並べ直しを待つ。
        await Task.Delay(150,Token);
        var From=Stopwatch.GetTimestamp();
        bool Busy()=>this.Locks>1||this.RunStop!=null||this.ProfileStop!=null||this.ViewportLoad!=null;
        while(Busy()&&this.WaitingAsk==null&&Stopwatch.GetElapsedTime(From)<TimeSpan.FromSeconds(50)){await Task.Delay(100,Token);}
        var State=this.ControlStatus();
        // 何も知らせない操作では、前の文が残る。
        if(State==Before){State="行いました。";}
        if(this.StatusIcon.Kind=="error"){throw new InvalidOperationException(State);}
        if(this.WaitingAsk!=null){return "作者に尋ねています。答えが決まるまで待ってください。"+State;}
        if(Busy()){State+="（まだ作業中です）";}
        var Small=string.Join(" / ",this.OpenPopups().SelectMany(static Child=>TextsIn(Child)).Take(20));
        return Small.Length==0?State:State+"\n小窓が開いています: "+Small;
    }

    private IEnumerable<FrameworkElement> OpenPopups()=>this.XamlRoot is not {} Root?[]:
        VisualTreeHelper.GetOpenPopupsForXamlRoot(Root).Select(static Popup=>Popup.Child).OfType<FrameworkElement>().Where(static Child=>Child is not ToolTip);
    private static IEnumerable<string> TextsIn(DependencyObject Node){
        if(Node is UIElement{Visibility:Visibility.Collapsed}){yield break;}
        if(Node is TextBlock{Text.Length:>0} Text){yield return Text.Text;yield break;}
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Node);Index++){
            foreach(var Inner in TextsIn(VisualTreeHelper.GetChild(Node,Index))){yield return Inner;}
        }
    }
    private static bool InDialog(DependencyObject Element){
        for(var Up=VisualTreeHelper.GetParent(Element);Up!=null;Up=VisualTreeHelper.GetParent(Up)){
            if(Up is ContentDialog){return true;}
        }
        return false;
    }

    // ---- AI に見せる部品 ----

    /// <summary>AI が使ってよい部品か。自分への確認に答えること、接続先を変えること、料金のかかる送信を承認することはできない。</summary>
    internal bool AiMayTouch(FrameworkElement Element)=>Element!=this.AiStopButton&&Ui.GetLabel(Element)!=DccExternalGenPane.ApproveLabel
        &&!new FrameworkElement[]{this.Docks.ContentOf(ChatPane),this.ReviewLayer,this.MapAskLayer,this.AiAskLayer,this.GuideLayer}.Any(Area=>Contains(Area,Element));

    private (FrameworkElement Element,string Name) AiControl(string Target,Func<ControlItem,bool> Fits){
        var Found=this.FindControl(Target,Fits);
        if(!this.AiMayTouch(Found)){throw new InvalidOperationException("その部品は、作者だけが使えます。");}
        return (Found,this.ControlItems(false).First(Item=>Item.Element==Found).Name);
    }

    private string DescribeStudio(string Words){
        var Parts=Words.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
        bool Fits(string Text)=>Parts.All(Word=>Text.Contains(Word,StringComparison.OrdinalIgnoreCase));
        var Made=new StringBuilder("操作（studio_run_action）\n");
        foreach(var Entry in this.Actions().Where(Item=>Fits(Item.Label+" "+Item.Keywords)).DistinctBy(static Item=>Item.Label)){
            Made.Append(Entry.Label).Append(Entry.Target is {IsEnabled:false}?"　今は使えない\n":"\n");
        }
        Made.Append("\n画面に出ている部品（studio_click、studio_set_value）\n番号\t種類\t名前\t値\n");
        // 番号は、命令で指すときの番号と同じにする。
        var Shown=this.ControlItems(false).Select(static(Item,Index)=>(Item,Index)).Where(Pair=>this.AiMayTouch(Pair.Item.Element)&&Fits(Pair.Item.Name)).ToArray();
        foreach(var (Item,Index) in Shown.Take(MostShownControls)){
            var Value=Item.Value.ReplaceLineEndings(" ");
            if(Value.Length>60){Value=Value[..60]+"…";}
            Made.Append($"#{Index}\t{Item.Kind}\t{Item.Name}\t{Value}{(Item.Element is Control{IsEnabled:false}?"　今は使えない":"")}\n");
        }
        if(Shown.Length>MostShownControls){Made.Append($"ほか {Shown.Length-MostShownControls} 個。言葉で絞ってください。\n");}
        return Made.ToString();
    }

    // ---- 作者への確認 ----

    /// <summary>元に戻せないことがある操作なら、作者が許すまで待つ。断られたら投げる。</summary>
    private async Task AskAuthor(string? Icon,string Label,bool Always,CancellationToken Token){
        if(!Always&&!AiGuard.NeedsAuthor(Icon,Label)){return;}
        var Ask=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var Stopped=Token.Register(()=>Ask.TrySetCanceled(Token));
        this.AiAsk=Ask;
        this.AiAskText.Text=T($"AI が「{Label}」を行おうとしています。元に戻せないことや、録音などを含む操作なので、先に確かめます。",$"AI wants to run “{Label}”. It cannot be undone or involves recording, so you are asked first.",$"La IA quiere ejecutar “{Label}”. No se puede deshacer o implica grabar, así que te preguntamos antes.",$"AI 想执行“{Label}”。该操作无法撤销或涉及录音等，请先确认。",$"AI가 ‘{Label}’ 작업을 하려 합니다. 되돌릴 수 없거나 녹음 등이 포함되어 먼저 확인합니다.")+(this.ActiveNodeId==null?"":T($"\n選んでいる物は「{this.EntityTitle.Text}」です。",$"\nSelected object: “{this.EntityTitle.Text}”.",$"\nObjeto seleccionado: “{this.EntityTitle.Text}”.",$"\n当前选中的是“{this.EntityTitle.Text}”。",$"\n선택한 대상은 ‘{this.EntityTitle.Text}’입니다."));
        this.AiAskLayer.Visibility=Visibility.Visible;
        this.AiAskRefuse.Focus(FocusState.Programmatic);
        this.Status.Text=T("AI が、あなたの返事を待っています","AI is waiting for your reply","La IA espera tu respuesta","AI 正在等待你的答复","AI가 답변을 기다리고 있습니다");
        try{
            var Allowed=await Ask.Task;
            this.AddTalk(T($"確認　「{Label}」を{(Allowed?"許しました":"断りました")}。\n\n",$"Check: {(Allowed?"Allowed":"Denied")} “{Label}”.\n\n",$"Confirmación: {(Allowed?"Permitido":"Rechazado")} “{Label}”.\n\n",$"确认　{(Allowed?"已允许":"已拒绝")}“{Label}”。\n\n",$"확인　‘{Label}’ 작업을 {(Allowed?"허용했습니다":"거절했습니다")}.\n\n"));
            if(!Allowed){throw new InvalidOperationException($"作者が「{Label}」を断りました。別の方法で同じことをしないでください。");}
        }finally{
            this.AiAsk=null;
            this.AiAskLayer.Visibility=Visibility.Collapsed;
            this.Status.Text=T("AI が作業中…","AI is working…","La IA está trabajando…","AI 工作中…","AI 작업 중…");
        }
    }
    private void AllowAi(object Sender,RoutedEventArgs Args)=>this.AiAsk?.TrySetResult(true);
    private void RefuseAi(object Sender,RoutedEventArgs Args)=>this.AiAsk?.TrySetResult(false);
    private void AiAskKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key!=Windows.System.VirtualKey.Escape){return;}
        Args.Handled=true;
        this.AiAsk?.TrySetResult(false);
    }

    private void ShowAiMissing(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Text=StudioSettings.AiMissing;
        this.Inspector.Text=Text.Length==0?T("AI ができなかった依頼は、まだありません。","No requests the AI could not complete yet.","Aún no hay peticiones que la IA no haya podido hacer.","还没有 AI 未能完成的请求。","AI가 하지 못한 요청은 아직 없습니다."):T("AI ができなかった依頼（日時、ゲーム、依頼、理由）\n","Requests the AI could not complete (date, game, request, reason)\n{0}","Peticiones que la IA no pudo hacer (fecha, juego, petición, motivo)\n{0}","AI 未能完成的请求（时间、游戏、请求、原因）\n{0}","AI가 하지 못한 요청(일시, 게임, 요청, 이유)\n{0}")+Text;
        this.ShowPane(LogPane);
    });
}
