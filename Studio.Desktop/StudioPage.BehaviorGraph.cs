using System.Text.Json;
using AIGameEngine.Authoring;
using Microsoft.UI.Dispatching;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 行動のグラフのタブ。正本は開いている C# の文字で、コードのタブと同じ文字を見る。
/// 場所のファイルは、C# と一緒に保存する。
/// </summary>
public sealed partial class StudioPage{
    private enum Center{Scene,Timeline,Code,Graph,Look}
    /// <summary>書くのが止まってから、型の間違いを調べるまでの時間。</summary>
    private static readonly TimeSpan GraphCheckPause=TimeSpan.FromMilliseconds(600);
    private readonly BehaviorGraphPane GraphPane=new();
    private string? GraphFile;
    private DispatcherQueueTimer? GraphTimer;
    private string? GraphWatched;
    private CancellationTokenSource? GraphCheck;

    private void InitializeGraph(){
        this.GraphDock.Children.Add(this.GraphPane);
        this.GraphPane.FindTypes=this.FindBehaviorTypes;
        this.GraphPane.Edited+=()=>{
            if(this.GraphPane.Editing is not {} Editing){return;}
            if(!SameLines(this.Code.Text,Editing.Text)){this.Code.Text=Editing.Text;}
            this.ShowUnsaved();
            this.CheckGraph();
        };
        this.GraphPane.CodeWanted+=Node=>{
            if(this.GraphPane.Editing is not {} Editing){return;}
            this.SetCenter(Center.Code);
            this.Code.Focus(FocusState.Programmatic);
            // 入力欄は、改行の文字の数を変えることがある。
            var Break=this.Code.Text.Contains("\r\n",StringComparison.Ordinal)?"\r\n":"\n";
            var Start=Editing.Text[..Node.Start].ReplaceLineEndings(Break).Length;
            this.Code.Select(Start,Editing.Text.Substring(Node.Start,Node.Length).ReplaceLineEndings(Break).Length);
        };
        this.Code.TextChanged+=(_,_)=>this.CodeChangedForGraph();
    }
    private static bool SameLines(string One,string Other)=>One.ReplaceLineEndings("\n")==Other.ReplaceLineEndings("\n");
    private static bool IsGraphSource(string? PathName,string Text)=>PathName?.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true&&BehaviorGraphEditing.HasGraph(Text);

    /// <summary>文書を開くか、保存した後に呼ぶ。</summary>
    private void OpenGraph(Document? Doc){
        if(Doc is null||this.Game is not {} Name||!IsGraphSource(Doc.Path,Doc.Text)){
            this.CloseGraph();
            return;
        }
        var File_=Name+"/"+Doc.Path;
        // 保存した後は同じ文字なので、元に戻す操作を、続けて使えるようにする。
        if(this.GraphFile!=File_||this.GraphPane.Editing?.Text!=Doc.Text){
            this.GraphFile=File_;
            this.GraphPane.Open(new BehaviorGraphEditing(Doc.Text,this.GraphPlaces(Name,Doc.Path)));
        }
        this.GraphTab.Visibility=Visibility.Visible;
    }
    private string? GraphPlaces(string Name,string Source){
        try{return BehaviorGraphFiles.ReadLayout(this.Workspace,Name,Source);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            this.ShowError(Error);
            return null;
        }
    }
    private void CloseGraph(){
        this.GraphCheck?.Cancel();
        this.GraphFile=null;
        if(this.GraphPane.Editing is not null){this.GraphPane.Open(null);}
        this.GraphTab.Visibility=Visibility.Collapsed;
        if(this.GraphTab.IsChecked==true){this.ShowSourcePart(Center.Code);}
    }
    private void CodeChangedForGraph(){
        if(this.Current is not {} Doc){return;}
        if(this.GraphPane.Editing is null){
            // コードのタブで、グラフを書き始めた。
            if(IsGraphSource(Doc.Path,this.Code.Text)){this.OpenGraph(Doc with{Text=this.CodeWithLineEnds(Doc)});}
            return;
        }
        if(this.GraphTab.IsChecked==true){this.SyncGraph();}
    }
    private string CodeWithLineEnds(Document Doc)=>GameWorkspace.WithBreaksOf(Doc.Text,this.Code.Text);
    /// <summary>コードのタブで書いた文字を、グラフへ移す。</summary>
    private void SyncGraph(){
        if(this.Current is not {} Doc||this.GraphPane.Editing is not {} Editing||SameLines(this.Code.Text,Editing.Text)){return;}
        Editing.Load(this.CodeWithLineEnds(Doc));
        this.GraphPane.Show();
    }
    /// <summary>保存する C# の文字。グラフで触っていない所は、改行の種類も含めて変えない。</summary>
    private string TextToSave(Document Doc){
        if(this.GraphPane.Editing is {} Editing&&SameLines(this.Code.Text,Editing.Text)){return Editing.Text;}
        return this.HasChanges?this.CodeWithLineEnds(Doc):Doc.Text;
    }
    private bool GraphPlacesChanged=>this.GraphPane.Editing?.PlacesChanged==true;
    private void SaveGraphPlaces(){
        if(this.GraphPane.Editing is not {} Editing){return;}
        BehaviorGraphFiles.SaveLayout(this.Workspace,this.Game!,this.Current!.Path,Editing.LayoutText);
        Editing.MarkSaved();
        this.ShowUnsaved();
    }
    private void ShowGraph(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.GraphPane.Editing is null){throw new InvalidOperationException(T("グラフを書いた C# のファイルを開いてください。","Open the C# file that contains the graph.","Abre el archivo C# que contiene el grafo.","请打开编写了图的 C# 文件。","그래프를 작성한 C# 파일을 여세요."));}
        this.SyncGraph();
        this.SetCenter(Center.Graph);
        this.GraphPane.Select(this.GraphPane.Selected??BehaviorGraphView.RootName,Focus:true);
        this.CheckGraph();
    });
    private async void AddGraph(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async()=>{
        if(!this.CanAnalyze){throw new InvalidOperationException(T("グラフを足す C# のファイルを開いてください。","Open the C# file to add the graph to.","Abre el archivo C# donde añadir el grafo.","请打开要添加图的 C# 文件。","그래프를 추가할 C# 파일을 여세요."));}
        var Name=new TextBox{Header=T("グラフの名前（部品の名前になります）","Graph name (becomes the component name)","Nombre del grafo (será el del componente)","图名称（将作为组件名）","그래프 이름(컴포넌트 이름이 됩니다)")};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("行動のグラフを足す","Add behavior graph","Añadir grafo de comportamiento","添加行为图","행동 그래프 추가"),Content=Name,PrimaryButtonText=T("足す","Add","Añadir","添加","추가"),CloseButtonText=T("戻る","Back","Volver","返回","뒤로")};
        if(await Dialog.ShowAsync()!=ContentDialogResult.Primary||string.IsNullOrWhiteSpace(Name.Text)||this.Current is not {} Doc){return;}
        this.SyncGraph();
        var Editing=this.GraphPane.Editing??new BehaviorGraphEditing(this.CodeWithLineEnds(Doc));
        Editing.AddGraph(Name.Text.Trim());
        this.Code.Text=Editing.Text;
        if(this.GraphPane.Editing is null){this.OpenGraph(Doc with{Text=Editing.Text});}else{this.GraphPane.Show();}
        this.ShowGraph(this.GraphTab,Args);
    });

    /// <summary>開いているゲームの、行動の部品とグラフ。保存していない分も入れる。</summary>
    private BehaviorTypeNames FindBehaviorTypes(){
        if(this.Game is not {} Name){return new([],[]);}
        try{
            return BehaviorGraphFiles.FindTypes(this.LibraryFiles.Where(static Item=>Item.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))
                .Select(Item=>Item==this.Current?.Path?this.Code.Text:this.Workspace.Read(Name,Item).Text));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or ArgumentException){
            this.ShowError(Error);
            return new([],[]);
        }
    }

    // ---- 型の間違い ----

    /// <summary>グラフの書き方の間違いはすぐに出る。式の中の型の間違いは、言語サーバーに尋ねて、後から同じノードに出す。</summary>
    private async void CheckGraph(){
        this.GraphCheck?.Cancel();
        if(!this.CanAnalyze||!this.IsLoaded||this.GraphPane.Editing is null){return;}
        using var Pending=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.GraphCheck=Pending;
        try{
            await Task.Delay(GraphCheckPause,Pending.Token);
            var C=await this.Context(Pending.Token);
            var Issues=await this.CheckDiagnostics(C.Server,C.Uri);
            if(Pending.IsCancellationRequested||!this.Matches(C.Uri,C.Text)){return;}
            this.ShowGraphDiagnostics(Issues.Select(Issue=>{
                var At=Issue.GetProperty("range").GetProperty("start");
                var Severity=Issue.TryGetProperty("severity",out var Level)?Level.GetInt32():1;
                return new CompilerDiagnostic(this.Current!.Path,At.GetProperty("line").GetInt32()+1,At.GetProperty("character").GetInt32()+1,Severity==1?"error":Severity==2?"warning":"info",
                    Issue.TryGetProperty("code",out var Code)?Code.ToString():"",Issue.GetProperty("message").GetString()!);
            }).Where(static Item=>Item.Severity!="info"));
        }catch(OperationCanceledException){}
        catch(Exception Error)when(Error is InvalidOperationException or IOException or JsonException){
            // 言語サーバーが使えなくても、書き方の間違いは出ているので、編集は続けられる。
            System.Diagnostics.Trace.WriteLine(Error.Message);
        }finally{
            if(this.GraphCheck==Pending){this.GraphCheck=null;}
        }
    }
    private void ShowGraphDiagnostics(IEnumerable<CompilerDiagnostic> Found){
        if(this.GraphPane.Editing is not {} Editing||this.Current is not {} Doc||!SameLines(this.Code.Text,Editing.Text)){return;}
        Editing.ShowDiagnostics(Doc.Path,Found);
        this.GraphPane.Commit();
        this.GraphPane.Show();
    }

    // ---- 実行中のノード ----

    private static string NewWatchFile()=>Path.Combine(Path.GetTempPath(),"aige-behavior-"+Guid.NewGuid().ToString("N")+".json");
    /// <summary>動いているゲームが書くファイルを読み続け、動いているノードに色を付ける。</summary>
    public void WatchGraph(string FileName){
        this.StopGraphWatch(this.GraphWatched);
        this.GraphWatched=FileName;
        if(this.GraphTimer is null){
            this.GraphTimer=this.DispatcherQueue.CreateTimer();
            this.GraphTimer.Interval=TimeSpan.FromMilliseconds(100);
            this.GraphTimer.Tick+=(_,_)=>{
                if(this.GraphTab.IsChecked==true&&this.GraphWatched is {} Now){this.GraphPane.ShowRunning(BehaviorGraphWatchFile.Read(Now));}
            };
        }
        this.GraphTimer.Start();
    }
    /// <summary>色を付けるのをやめる。書いているゲームは動いているかもしれないので、ファイルは残す。</summary>
    private void LeaveGraphWatch(){
        this.GraphTimer?.Stop();
        this.GraphWatched=null;
        this.GraphPane.ShowRunning([]);
    }
    /// <summary>そのファイルを見ていれば、やめる。後から始めた別のゲームは、見続ける。</summary>
    public void StopGraphWatch(string? FileName){
        if(FileName is null){return;}
        if(this.GraphWatched==FileName){this.LeaveGraphWatch();}
        try{File.Delete(FileName);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){System.Diagnostics.Trace.WriteLine(Error.Message);}
    }
}
