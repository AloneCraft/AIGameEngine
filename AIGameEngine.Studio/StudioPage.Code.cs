using System.Text.Json;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private CSharpSession?CodeSession;
    private string?OpenUri;
    private string?SentText;
    private int Version;
    private CancellationTokenSource?CompletionPending;
    private readonly SemaphoreSlim SyncGate=new(1,1);
    private sealed record Choice(string Label,Func<Task>Pick){public override string ToString()=>this.Label;}
    private bool CanAnalyze=>this.Game!=null&&this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true;
    private void HideSuggestions(){
        this.CompletionPending?.Cancel();
        if(this.Suggestions!=null){this.Suggestions.Visibility=Visibility.Collapsed;this.Suggestions.ItemsSource=null;}
    }
    private void CloseLanguage(){
        this.HideSuggestions();
        this.CodeSession?.Dispose();this.CodeSession=null;this.OpenUri=null;this.SentText=null;
    }
    private async Task<(CSharpSession Server,string Uri,string Text,int Cursor)>Context(CancellationToken Token){
        if(!this.CanAnalyze){throw new InvalidOperationException("C# ファイルを開いてください。");}
        var GameDir=this.Workspace.GameDirectory(this.Game!);
        var Uri=CSharpSession.UriOf(Path.Combine(GameDir,this.Current!.Path));
        var Text=this.Code.Text;var Cursor=Math.Clamp(this.Code.SelectionStart,0,Text.Length);
        await this.SyncGate.WaitAsync(Token);
        try{
            var Server=this.CodeSession??=new CSharpSession(GameDir);
            try{await Server.Ready.WaitAsync(Token);}catch when(Server.Ready.IsFaulted&&this.CodeSession==Server){this.CloseLanguage();throw;}
            if(this.OpenUri!=Uri){
                if(this.OpenUri!=null){await Server.Notify("textDocument/didClose",new{textDocument=new{uri=this.OpenUri}});}
                await Server.Notify("textDocument/didOpen",new{textDocument=new{uri=Uri,languageId="csharp",version=++this.Version,text=Text}});
            }else if(this.SentText!=Text){
                await Server.Notify("textDocument/didChange",new{textDocument=new{uri=Uri,version=++this.Version},contentChanges=new[]{new{text=Text}}});
            }
            this.OpenUri=Uri;this.SentText=Text;
            return(Server,Uri,Text,Cursor);
        }finally{this.SyncGate.Release();}
    }
    private async Task GuardCode(Func<Task>Work){
        try{await Work();}catch(OperationCanceledException){}catch(Exception Error){this.Status.Text=Error.GetBaseException().Message;}
    }
    private void Present(IEnumerable<Choice>Values){
        var Items=Values.ToArray();
        this.Suggestions.ItemsSource=Items;if(Items.Length==0){
            this.Suggestions.SelectedIndex=-1;
        }else{
            this.Suggestions.SelectedIndex=0;
        }
        if(Items.Length==0){
            this.Suggestions.Visibility=Visibility.Collapsed;
        }else{
            this.Suggestions.Visibility=Visibility.Visible;
        }
        if(Items.Length==0){this.Status.Text="該当する候補はありません。";}
    }
    private async void ChooseSuggestion(object Sender,ItemClickEventArgs Args){
        if(Args.ClickedItem is Choice Item){this.HideSuggestions();await this.GuardCode(Item.Pick);}
    }
    private async void CodeChanged(object Sender,TextChangedEventArgs Args){
        if(this.IsLoaded){this.UpdateDocumentState();}
        this.HideSuggestions();
        this.RefreshFlow();
        if(!this.CanAnalyze||!this.IsLoaded||!this.HasChanges){return;}
        var Pending=new CancellationTokenSource();this.CompletionPending=Pending;
        try{
            await Task.Delay(230,Pending.Token);
            int Cursor=this.Code.SelectionStart;
            if(Cursor<=0||Cursor>this.Code.Text.Length){return;}
            char Previous=this.Code.Text[Cursor-1];
            if(Previous is'('or','){await this.Signature(Pending.Token);}else if(Previous=='.'){await this.Complete(Pending.Token,".");}else if(char.IsLetterOrDigit(Previous)||Previous=='_'){await this.Complete(Pending.Token);}
        }catch(OperationCanceledException){}catch(Exception Error){if(!Pending.IsCancellationRequested){this.Status.Text=Error.GetBaseException().Message;}}finally{if(this.CompletionPending==Pending){this.CompletionPending=null;}Pending.Dispose();}
    }
    private async void CodeKeyDown(object Sender,KeyRoutedEventArgs Args){
        bool Ctrl=(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)&Windows.UI.Core.CoreVirtualKeyStates.Down)!=0;
        if(Ctrl&&Args.Key==VirtualKey.Space){Args.Handled=true;this.CompleteCode(Sender,Args);return;}
        if(Args.Key==VirtualKey.F12){Args.Handled=true;this.GoToDefinition(Sender,Args);return;}
        if(Args.Key==VirtualKey.F2){Args.Handled=true;this.RenameSymbol(Sender,Args);return;}
        if(this.Suggestions.Visibility!=Visibility.Visible){return;}
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.HideSuggestions();}
        if(Args.Key is VirtualKey.Down or VirtualKey.Up){
            Args.Handled=true;
            int Direction;
            if(Args.Key==VirtualKey.Down){
                Direction=1;
            }else{
                Direction=-1;
            }
            this.Suggestions.SelectedIndex=Math.Clamp(this.Suggestions.SelectedIndex+Direction,0,this.Suggestions.Items.Count-1);
            this.Suggestions.ScrollIntoView(this.Suggestions.SelectedItem);
        }
        if(Args.Key is VirtualKey.Tab or VirtualKey.Enter&&this.Suggestions.SelectedItem is Choice Item){
            Args.Handled=true;this.HideSuggestions();await this.GuardCode(Item.Pick);
        }
    }
    private async void CompleteCode(object Sender,RoutedEventArgs Args){this.HideSuggestions();await this.GuardCode(()=>this.Complete(this.Lifetime.Token));}
    private async Task Complete(CancellationToken Token,string?TriggerCharacter=null){
        var C=await this.Context(Token);
        int 選んだ値;
        if(TriggerCharacter==null){
            選んだ値=1;
        }else{
            選んだ値=2;
        }
        var Response=await C.Server.Request("textDocument/completion",new{textDocument=new{uri=C.Uri},
            position=CSharpSession.Position(C.Text,C.Cursor),
            context=new{triggerKind=選んだ値,triggerCharacter=TriggerCharacter}},Token);
        if(!this.Matches(C.Uri,C.Text)||this.Code.SelectionStart!=C.Cursor){return;}
        if(Response.ValueKind==JsonValueKind.Null){this.Present([]);return;}
        JsonElement Items;
        if(Response.ValueKind==JsonValueKind.Array){
            Items=Response;
        }else{
            Items=Response.GetProperty("items");
        }
        int Start=C.Cursor;
        while(Start>0&&(char.IsLetterOrDigit(C.Text[Start-1])||C.Text[Start-1]=='_')){Start--;}
        var Prefix=C.Text[Start..C.Cursor];
        this.Present(Items.EnumerateArray().Where(I=>I.GetProperty("label").GetString()!.Contains(Prefix,StringComparison.OrdinalIgnoreCase))
            .OrderBy(I=>{
                if(I.TryGetProperty("sortText",out var Sort)){
                    return Sort.GetString();
                }else{
                    return I.GetProperty("label").GetString();
                }
            },StringComparer.Ordinal)
            .Take(100).Select(I=>new Choice(I.GetProperty("label").GetString()!,async()=>{
                var Item=I;
                if(I.TryGetProperty("data",out _)){Item=await C.Server.Request("completionItem/resolve",I,this.Lifetime.Token);}
                if(!this.Matches(C.Uri,C.Text)){return;}
                string Replacement;
                if(Item.TryGetProperty("insertText",out var Insert)){
                    Replacement=Insert.GetString()!;
                }else{
                    Replacement=I.GetProperty("label").GetString()!;
                }
                var Range=JsonSerializer.SerializeToElement(new{start=CSharpSession.Position(C.Text,Start),end=CSharpSession.Position(C.Text,C.Cursor)});
                if(Item.TryGetProperty("textEdit",out var Edit)){
                    if(Edit.TryGetProperty("range",out var Standard)){
                        Range=Standard;
                    }else{
                        Range=Edit.GetProperty("replace");
                    }Replacement=Edit.GetProperty("newText").GetString()!;
                }
                var Changes=new List<JsonElement>{JsonSerializer.SerializeToElement(new{range=Range,newText=Replacement})};
                var Caret=CSharpSession.Offset(C.Text,Range.GetProperty("start"))+Replacement.Length;
                if(Item.TryGetProperty("additionalTextEdits",out var Additional)&&Additional.ValueKind==JsonValueKind.Array){
                    foreach(var E in Additional.EnumerateArray()){
                        Changes.Add(E);
                        var R=E.GetProperty("range");var End=CSharpSession.Offset(C.Text,R.GetProperty("end"));
                        if(End<=Start){Caret+=E.GetProperty("newText").GetString()!.Length-End+CSharpSession.Offset(C.Text,R.GetProperty("start"));}
                    }
                }
                this.Code.Text=CSharpSession.Edit(C.Text,Changes);this.Code.Select(Caret,0);this.Code.Focus(FocusState.Programmatic);
            })));
    }
    private bool Matches(string Uri,string Text)=>this.CanAnalyze&&this.OpenUri==Uri&&this.Code.Text==Text
        &&CSharpSession.UriOf(Path.Combine(this.Workspace.GameDirectory(this.Game!),this.Current!.Path))==Uri;
    private async void ShowSignature(object Sender,RoutedEventArgs Args)=>await this.GuardCode(()=>this.Signature(this.Lifetime.Token));
    private async Task Signature(CancellationToken Token){
        var C=await this.Context(Token);
        var R=await C.Server.Request("textDocument/signatureHelp",new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor)},Token);
        if(!this.Matches(C.Uri,C.Text)){return;}
        if(R.ValueKind==JsonValueKind.Object&&R.TryGetProperty("signatures",out var Items)){
            this.Status.Text=string.Join("  /  ",Items.EnumerateArray().Take(6).Select(I=>I.GetProperty("label").GetString()));
        }
    }
    private async void GoToDefinition(object Sender,RoutedEventArgs Args)=>await this.GuardCode(()=>this.Navigate(false));
    private async void FindReferences(object Sender,RoutedEventArgs Args)=>await this.GuardCode(()=>this.Navigate(true));
    private async Task Navigate(bool References){
        this.HideSuggestions();
        var C=await this.Context(this.Lifetime.Token);
        string 選んだ値;
        if(References){
            選んだ値="textDocument/references";
        }else{
            選んだ値="textDocument/definition";
        }
        var R=await C.Server.Request(選んだ値,
            new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor),context=new{includeDeclaration=true}},this.Lifetime.Token);
        if(!this.Matches(C.Uri,C.Text)){return;}
        var Locations=R.ValueKind switch{JsonValueKind.Array=>R.EnumerateArray().ToArray(),JsonValueKind.Object=>[R],_=>[]};
        var Choices=Locations.Select(L=>{
            JsonElement 選んだ値2;
            if(L.TryGetProperty("uri",out var U)){
                選んだ値2=U;
            }else{
                選んだ値2=L.GetProperty("targetUri");
            }
            var Uri=new Uri(選んだ値2.GetString()!);
            JsonElement 選んだ値3;
            if(L.TryGetProperty("range",out var Range)){
                選んだ値3=Range;
            }else{
                選んだ値3=L.GetProperty("targetSelectionRange");
            }
            var Position=選んだ値3.GetProperty("start");
            return new Choice($"{Path.GetFileName(Uri.LocalPath)} · {Position.GetProperty("line").GetInt32()+1}",()=>this.OpenLocation(Uri,Position));
        }).ToArray();
        if(Choices.Length==1&&!References){await Choices[0].Pick();}else{this.Present(Choices);}
    }
    private async Task OpenLocation(Uri Uri,JsonElement Position){
        if(!Uri.IsFile){throw new IOException("この定義は読み取り可能なローカルファイルにありません。");}
        var Relative=Path.GetRelativePath(this.Workspace.GameDirectory(this.Game!),Uri.LocalPath).Replace('\\','/');
        if(this.Files.Items.Contains(Relative)){
            this.Files.SelectedItem=Relative;
            if(this.Current?.Path!=Relative){return;}
            this.Code.Focus(FocusState.Programmatic);this.Code.Select(CSharpSession.Offset(this.Code.Text,Position),0);
        }else{
            var Lines=await File.ReadAllLinesAsync(Uri.LocalPath,this.Lifetime.Token);
            var At=Position.GetProperty("line").GetInt32();
            var Excerpt=string.Join("\n",Lines.Skip(Math.Max(0,At-4)).Take(16));
            await new ContentDialog{XamlRoot=this.XamlRoot,Title=$"{Path.GetFileName(Uri.LocalPath)} · {At+1}",Content=new TextBox{Text=Excerpt,IsReadOnly=true,AcceptsReturn=true},CloseButtonText="閉じる"}.ShowAsync();
        }
    }
    private async Task<JsonElement[]>CheckDiagnostics(CSharpSession Server,string Uri){
        if(Server.PullDiagnostics){
            var Report=await Server.Request("textDocument/diagnostic",new{textDocument=new{uri=Uri}},this.Lifetime.Token);
            if(Report.TryGetProperty("items",out var Items)){return Items.EnumerateArray().ToArray();}
        }
        if(Server.Diagnostics.TryGetValue(Uri,out var Existing)){return Existing.EnumerateArray().ToArray();}
        throw new InvalidOperationException("言語サーバーが解析中です。解析後に「検査」を選んでください。");
    }
    private async void InspectCode(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async()=>{
        this.HideSuggestions();
        var C=await this.Context(this.Lifetime.Token);
        var Issues=await this.CheckDiagnostics(C.Server,C.Uri);
        if(!this.Matches(C.Uri,C.Text)){return;}
        this.Present(Issues.Select(Issue=>{
            var Range=Issue.GetProperty("range");
            var Pos=Range.GetProperty("start");
            return new Choice($"{Pos.GetProperty("line").GetInt32()+1} · {Issue.GetProperty("message").GetString()}",()=>{
                if(this.Matches(C.Uri,C.Text)){this.Code.Focus(FocusState.Programmatic);var Offset=CSharpSession.Offset(C.Text,Pos);this.Code.Select(Offset,CSharpSession.Offset(C.Text,Range.GetProperty("end"))-Offset);}
                return Task.CompletedTask;
            });
        }));
        this.Status.Text=$"コード検査 · {Issues.Length} 件";
    });
    private Dictionary<string,Document>Snapshot(){
        return this.Workspace.Inspect(this.Game!).Files.Where(F=>F.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))
            .ToDictionary(F=>F,F=>this.Workspace.Read(this.Game!,F));
    }
    private async void RenameSymbol(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async()=>{
        this.HideSuggestions();var Caret=this.Code.SelectionStart;this.SavePending();this.Code.Select(Caret,0);
        var C=await this.Context(this.Lifetime.Token);
        var Name=new TextBox{Header="新しい識別子"};
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title="シンボルをリネーム",Content=Name,PrimaryButtonText="変更を確認",CloseButtonText="戻る"};
        if(await Dialog.ShowAsync()!=ContentDialogResult.Primary||string.IsNullOrWhiteSpace(Name.Text)){return;}
        var Before=this.Snapshot();
        var Edit=await C.Server.Request("textDocument/rename",new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor),newName=Name.Text},this.Lifetime.Token);
        if(this.Matches(C.Uri,C.Text)){await this.ApplyWorkspaceEdit(Edit,Before);}
    });
    private async void QuickFix(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async()=>{
        this.HideSuggestions();
        // Capture the selection before saving refreshes the editor.
        var Start=this.Code.SelectionStart;var Length=this.Code.SelectionLength;
        this.SavePending();this.Code.Select(Start,Length);
        var C=await this.Context(this.Lifetime.Token);
        var Before=this.Snapshot();
        var Issues=await this.CheckDiagnostics(C.Server,C.Uri);
        var Local=Issues.Where(I=>{
            var R=I.GetProperty("range");return CSharpSession.Offset(C.Text,R.GetProperty("start"))<=Start+Length
                &&CSharpSession.Offset(C.Text,R.GetProperty("end"))>=Start;
        }).ToArray();
        var Range=new{start=CSharpSession.Position(C.Text,Start),end=CSharpSession.Position(C.Text,Start+Length)};
        var R=await C.Server.Request("textDocument/codeAction",new{textDocument=new{uri=C.Uri},range=Range,context=new{diagnostics=Local}},this.Lifetime.Token);
        if(!this.Matches(C.Uri,C.Text)){return;}
        IEnumerable<Choice>選んだ値4;
        if(R.ValueKind!=JsonValueKind.Array){
            選んだ値4=[];
        }else{
            選んだ値4=R.EnumerateArray().Where(A=>A.TryGetProperty("edit",out _)||A.TryGetProperty("data",out _)).Select(A=>
            new Choice(A.GetProperty("title").GetString()!,async()=>{
                var Action=A;
                if(!Action.TryGetProperty("edit",out _)){Action=await C.Server.Request("codeAction/resolve",A,this.Lifetime.Token);}
                if(!Action.TryGetProperty("edit",out var Edit)){throw new IOException("この修正には別のエディターコマンドが必要です。");}
                if(this.Matches(C.Uri,C.Text)){await this.ApplyWorkspaceEdit(Edit,Before);}
            }));
        }
        this.Present(選んだ値4);
    });
    private async Task ApplyWorkspaceEdit(JsonElement Edit,Dictionary<string,Document>Before){
        if(Edit.ValueKind!=JsonValueKind.Object){this.Status.Text="変更箇所はありません。";return;}
        var Name=this.Game!;
        var Prepared=new List<(Document Before,string After)>();
        void Add(string Uri,JsonElement Edits){
            var FileUri=new Uri(Uri);
            if(!FileUri.IsFile){throw new IOException("ゲーム内の C# ファイルのみ変更できます。");}
            var Relative=Path.GetRelativePath(this.Workspace.GameDirectory(Name),FileUri.LocalPath).Replace('\\','/');
            if(!Before.TryGetValue(Relative,out var Doc)||Prepared.Any(P=>P.Before.Path==Relative)){throw new IOException("ゲーム外、または重複した編集対象です。 "+Relative);}
            Prepared.Add((Doc,CSharpSession.Edit(Doc.Text,Edits.EnumerateArray())));
        }
        if(Edit.TryGetProperty("documentChanges",out var Changes)){
            foreach(var Change in Changes.EnumerateArray()){
                if(!Change.TryGetProperty("textDocument",out var Doc)){throw new IOException("ファイルの作成・移動・削除を伴う修正には対応していません。");}
                Add(Doc.GetProperty("uri").GetString()!,Change.GetProperty("edits"));
            }
        }else if(Edit.TryGetProperty("changes",out var Files)){
            foreach(var Pair in Files.EnumerateObject()){Add(Pair.Name,Pair.Value);}
        }
        if(Prepared.Count==0){this.Status.Text="変更箇所はありません。";return;}
        var Summary=string.Join("\n",Prepared.Select(P=>P.Before.Path));
        if(await new ContentDialog{XamlRoot=this.XamlRoot,Title=$"{Prepared.Count} ファイルの変更を適用",Content=new TextBlock{Text=Summary,TextWrapping=TextWrapping.Wrap},PrimaryButtonText="適用",CloseButtonText="戻る"}.ShowAsync()!=ContentDialogResult.Primary){return;}
        if(Name!=this.Game||this.HasChanges){throw new IOException("編集中の内容が変わりました。もう一度実行してください。");}
        this.Workspace.SaveRefactoring(Name,Prepared);
        this.CloseLanguage();
        if(this.Current!=null){this.Display(this.Workspace.Read(Name,this.Current.Path));}
        this.Status.Text=$"{Prepared.Count} ファイルに反映しました";
        this.Feedback("saved",this.StatusPanel);
    }
}
