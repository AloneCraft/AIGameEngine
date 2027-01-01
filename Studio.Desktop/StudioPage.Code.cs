using System.Text.Json;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private CSharpSession? CodeSession;
    private string? OpenUri;
    private string? SentText;
    private int Version;
    private CancellationTokenSource? CompletionPending;
    private readonly SemaphoreSlim SyncGate=new(1,1);
    private sealed record Choice(string Label,Func<Task> Pick,Func<CancellationToken,Task<string?>>? Explain=null){public override string ToString()=>this.Label;}
    private bool CanAnalyze=>this.Game!=null&&this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true;
    private void HideSuggestions(){
        this.CompletionPending?.Cancel();
        if(this.CodeHint!=null){this.HideHover();}
        if(this.Suggestions!=null){this.Suggestions.Visibility=Visibility.Collapsed;this.Suggestions.ItemsSource=null;}
    }
    private void CloseLanguage(){
        this.HideSuggestions();
        this.CodeSession?.Dispose();this.CodeSession=null;this.OpenUri=null;this.SentText=null;
    }
    private async Task<(CSharpSession Server,string Uri,string Text,int Cursor)> Context(CancellationToken Token){
        if(!this.CanAnalyze){throw new InvalidOperationException("C# ファイルを開いてください。");}
        var GameDir=this.Workspace.GameDirectory(this.Game!);
        var Uri=CSharpSession.UriOf(Path.Combine(GameDir,this.Current!.Path));
        var Text=this.Code.Text;var Cursor=Math.Clamp(this.Code.SelectionStart,0,Text.Length);
        await this.SyncGate.WaitAsync(Token);
        try{
            var Server=this.CodeSession??=new CSharpSession(GameDir);
            try{await Server.Ready.WaitAsync(Token);}
            catch when(Server.Ready.IsFaulted&&this.CodeSession==Server){this.CloseLanguage();throw;}
            if(this.OpenUri!=Uri){
                if(this.OpenUri!=null){await Server.Notify("textDocument/didClose",new{textDocument=new{uri=this.OpenUri}});}
                await Server.Notify("textDocument/didOpen",new{textDocument=new{uri=Uri,languageId="csharp",version=++this.Version,text=Text}});
            }else if(this.SentText!=Text){
                await Server.Notify("textDocument/didChange",new{textDocument=new{uri=Uri,version=++this.Version},contentChanges=new[]{new{text=Text}}});
            }
            this.OpenUri=Uri;this.SentText=Text;
            return (Server,Uri,Text,Cursor);
        }finally{this.SyncGate.Release();}
    }
    private async Task GuardCode(Func<Task> Work){
        try{await Work();}
        catch(OperationCanceledException){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Status.Text=Error.GetBaseException().Message;}
    }
    private void Present(IEnumerable<Choice> Values){
        var Items=Values.ToArray();
        this.Suggestions.ItemsSource=Items;this.Suggestions.SelectedIndex=Items.Length==0?-1:0;
        this.Suggestions.Visibility=Items.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(Items.Length!=0){
            this.Suggestions.Measure(new Windows.Foundation.Size(double.PositiveInfinity,double.PositiveInfinity));
            this.Put(this.Suggestions,this.CaretPoint(this.Code.SelectionStart));
            this.DescribeSuggestion(this.Suggestions,null);
        }
        if(Items.Length==0){this.Status.Text="該当する候補はありません。";}
    }
    private async void DescribeSuggestion(object Sender,SelectionChangedEventArgs? Args){
        if(this.Suggestions.SelectedItem is not Choice{Explain:{} Explain} Item){return;}
        this.HoverPending?.Cancel();
        var Pending=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.HoverPending=Pending;
        try{
            var Text=await Explain(Pending.Token);
            if(Pending.IsCancellationRequested||this.Suggestions.SelectedItem!=(object)Item||this.Suggestions.Visibility!=Visibility.Visible){return;}
            if(Text==null){this.HideHint();return;}
            var Left=Canvas.GetLeft(this.Suggestions)+this.Suggestions.Width+2;
            // 右に場所がないときは、一覧の左に出す。
            if(Left+240>this.CodePopups.ActualWidth){Left=Math.Max(0,Canvas.GetLeft(this.Suggestions)-362);}
            this.ShowHint([new Microsoft.UI.Xaml.Documents.Run{Text=Text}],new(Left,Canvas.GetTop(this.Suggestions)),
                Math.Clamp(this.CodePopups.ActualWidth-Left,240,360));
        }catch(OperationCanceledException){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){if(!Pending.IsCancellationRequested){this.Status.Text=Error.GetBaseException().Message;}}
        finally{if(this.HoverPending==Pending){this.HoverPending=null;}Pending.Dispose();}
    }
    private async void ChooseSuggestion(object Sender,ItemClickEventArgs Args){
        if(Args.ClickedItem is Choice Item){this.HideSuggestions();await this.GuardCode(Item.Pick);}
    }
    private async void CodeChanged(object Sender,TextChangedEventArgs Args){
        this.HideSuggestions();
        this.RefreshFlow();
        this.RefreshBlocks();
        if(!(this.CanAnalyze||this.IsJson)||!this.IsLoaded||!this.HasChanges){return;}
        var Pending=new CancellationTokenSource();this.CompletionPending=Pending;
        try{
            await Task.Delay(230,Pending.Token);
            int Cursor=this.Code.SelectionStart;
            if(Cursor<=0||Cursor>this.Code.Text.Length){return;}
            char Previous=this.Code.Text[Cursor-1];
            if(this.IsJson){
                if(Previous=='"'||char.IsLetter(Previous)){this.CompleteJson(Typing:true);}
            }
            else if(Previous is '(' or ','){await this.Signature(Pending.Token);}
            else if(Previous=='.'||char.IsLetterOrDigit(Previous)||Previous=='_'){await this.Complete(Pending.Token);}
        }catch(OperationCanceledException){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){if(!Pending.IsCancellationRequested){this.Status.Text=Error.GetBaseException().Message;}}
        finally{if(this.CompletionPending==Pending){this.CompletionPending=null;}Pending.Dispose();}
    }
    private void CodeKeyDown(object Sender,KeyRoutedEventArgs Args){
        bool Ctrl=(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)&Windows.UI.Core.CoreVirtualKeyStates.Down)!=0;
        if(Ctrl&&Args.Key==VirtualKey.Space){this.Consume(Args,()=>this.CompleteCode(Sender,Args));return;}
        if(Args.Key==VirtualKey.F12){Args.Handled=true;this.GoToDefinition(Sender,Args);return;}
        if(Args.Key==VirtualKey.F2){Args.Handled=true;this.RenameSymbol(Sender,Args);return;}
        if(this.Suggestions.Visibility!=Visibility.Visible){
            if(Args.Key==VirtualKey.Escape&&this.CodeHint.Visibility==Visibility.Visible){this.Consume(Args,this.HideHover);}
            return;
        }
        if(Args.Key==VirtualKey.Escape){this.Consume(Args,this.HideSuggestions);}
        if(Args.Key is VirtualKey.Down or VirtualKey.Up){
            int Direction=Args.Key==VirtualKey.Down?1:-1;
            this.Consume(Args,()=>{
                this.Suggestions.SelectedIndex=Math.Clamp(this.Suggestions.SelectedIndex+Direction,0,this.Suggestions.Items.Count-1);
                this.Suggestions.ScrollIntoView(this.Suggestions.SelectedItem);
            });
        }
        if(Args.Key is VirtualKey.Tab or VirtualKey.Enter&&this.Suggestions.SelectedItem is Choice Item){
            this.Consume(Args,async ()=>{this.HideSuggestions();await this.GuardCode(Item.Pick);});
        }
    }
    private async void CompleteCode(object Sender,RoutedEventArgs Args){this.HideSuggestions();await this.GuardCode(()=>this.Complete(this.Lifetime.Token));}
    private async Task Complete(CancellationToken Token){
        if(this.IsJson){this.CompleteJson();return;}
        var C=await this.Context(Token);
        var Response=await C.Server.Request("textDocument/completion",new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor)},Token);
        if(!this.Matches(C.Uri,C.Text)||this.Code.SelectionStart!=C.Cursor){return;}
        if(Response.ValueKind==JsonValueKind.Null){this.Present([]);return;}
        var Items=Response.ValueKind==JsonValueKind.Array?Response:Response.GetProperty("items");
        int Start=C.Cursor;
        while(Start>0&&(char.IsLetterOrDigit(C.Text[Start-1])||C.Text[Start-1]=='_')){Start--;}
        var Prefix=C.Text[Start..C.Cursor];
        this.Present(Items.EnumerateArray().Where(I=>I.GetProperty("label").GetString()!.Contains(Prefix,StringComparison.OrdinalIgnoreCase))
            .OrderBy(I=>I.TryGetProperty("sortText",out var Sort)?Sort.GetString():I.GetProperty("label").GetString(),StringComparer.Ordinal)
            .Take(100).Select(I=>new Choice(I.GetProperty("label").GetString()!,async ()=>{
                var Item=I;
                if(I.TryGetProperty("data",out _)){Item=await C.Server.Request("completionItem/resolve",I,this.Lifetime.Token);}
                if(!this.Matches(C.Uri,C.Text)){return;}
                var Replacement=Item.TryGetProperty("insertText",out var Insert)?Insert.GetString()!:I.GetProperty("label").GetString()!;
                var Range=JsonSerializer.SerializeToElement(new{start=CSharpSession.Position(C.Text,Start),end=CSharpSession.Position(C.Text,C.Cursor)});
                if(Item.TryGetProperty("textEdit",out var Edit)){
                    Range=Edit.TryGetProperty("range",out var Standard)?Standard:Edit.GetProperty("replace");Replacement=Edit.GetProperty("newText").GetString()!;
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
            },async Cancel=>{
                var Item=await C.Server.Request("completionItem/resolve",I,Cancel);
                var Detail=Item.TryGetProperty("detail",out var D)?D.GetString():null;
                var Documentation=Item.TryGetProperty("documentation",out var Doc)?Plain(Doc):null;
                var Text=string.Join("\n",new[]{Detail,Documentation}.Where(Part=>!string.IsNullOrWhiteSpace(Part)));
                return Text.Length==0?null:Text;
            })));
    }
    private bool Matches(string Uri,string Text)=>this.CanAnalyze&&this.OpenUri==Uri&&this.Code.Text==Text
        &&CSharpSession.UriOf(Path.Combine(this.Workspace.GameDirectory(this.Game!),this.Current!.Path))==Uri;
    private async void ShowSignature(object Sender,RoutedEventArgs Args){this.HideSuggestions();await this.GuardCode(()=>this.Signature(this.Lifetime.Token));}
    private async Task Signature(CancellationToken Token){
        var C=await this.Context(Token);
        var R=await C.Server.Request("textDocument/signatureHelp",new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor)},Token);
        if(!this.Matches(C.Uri,C.Text)){return;}
        if(R.ValueKind!=JsonValueKind.Object||!R.TryGetProperty("signatures",out var Items)||Items.GetArrayLength()==0){
            this.HideHint();
            this.Status.Text="この場所に引数の説明はありません。";
            return;
        }
        var Active=R.TryGetProperty("activeSignature",out var S)&&S.ValueKind==JsonValueKind.Number?S.GetInt32():0;
        var Argument=R.TryGetProperty("activeParameter",out var P)&&P.ValueKind==JsonValueKind.Number?P.GetInt32():0;
        var Parts=new List<Microsoft.UI.Xaml.Documents.Inline>();
        foreach(var (Item,Index) in Items.EnumerateArray().Select((Item,Index)=>(Item,Index)).OrderBy(Pair=>Pair.Index!=Active).Take(6)){
            var Label=Item.GetProperty("label").GetString()!;
            var (Start,Length)=Index==Active?ParameterSpan(Item,Label,Argument):(0,0);
            if(Parts.Count!=0){Parts.Add(new Microsoft.UI.Xaml.Documents.LineBreak());}
            Parts.Add(new Microsoft.UI.Xaml.Documents.Run{Text=Label[..Start]});
            Parts.Add(new Microsoft.UI.Xaml.Documents.Run{Text=Label.Substring(Start,Length),FontWeight=Microsoft.UI.Text.FontWeights.Bold,Foreground=CodeBrushes[CodeKind.Variable]});
            Parts.Add(new Microsoft.UI.Xaml.Documents.Run{Text=Label[(Start+Length)..]});
        }
        this.ShowHint(Parts,this.CaretPoint(C.Cursor));
    }
    /// <summary>引数の説明の文字の中で、今書いている引数が占める範囲。分からなければ長さ 0。</summary>
    private static (int Start,int Length) ParameterSpan(JsonElement Signature,string Label,int Argument){
        if(!Signature.TryGetProperty("parameters",out var Parameters)||Argument<0||Argument>=Parameters.GetArrayLength()){return (0,0);}
        var Name=Parameters[Argument].GetProperty("label");
        if(Name.ValueKind==JsonValueKind.Array){return (Name[0].GetInt32(),Name[1].GetInt32()-Name[0].GetInt32());}
        var Start=Label.IndexOf(Name.GetString()!,StringComparison.Ordinal);
        return Start<0?(0,0):(Start,Name.GetString()!.Length);
    }
    private async void GoToDefinition(object Sender,RoutedEventArgs Args)=>await this.GuardCode(()=>this.Navigate(false));
    private async void FindReferences(object Sender,RoutedEventArgs Args)=>await this.GuardCode(()=>this.Navigate(true));
    private async Task Navigate(bool References){
        this.HideSuggestions();
        var C=await this.Context(this.Lifetime.Token);
        var R=await C.Server.Request(References?"textDocument/references":"textDocument/definition",
            new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor),context=new{includeDeclaration=true}},this.Lifetime.Token);
        if(!this.Matches(C.Uri,C.Text)){return;}
        var Locations=R.ValueKind switch{JsonValueKind.Array=>R.EnumerateArray().ToArray(),JsonValueKind.Object=>[R],_=>[]};
        var Choices=Locations.Select(L=>{
            var Uri=new Uri((L.TryGetProperty("uri",out var U)?U:L.GetProperty("targetUri")).GetString()!);
            var Position=(L.TryGetProperty("range",out var Range)?Range:L.GetProperty("targetSelectionRange")).GetProperty("start");
            return new Choice($"{Path.GetFileName(Uri.LocalPath)} · {Position.GetProperty("line").GetInt32()+1}",()=>this.OpenLocation(Uri,Position));
        }).ToArray();
        if(Choices.Length==1&&!References){await Choices[0].Pick();}else{this.Present(Choices);}
    }
    private async Task OpenLocation(Uri Uri,JsonElement Position){
        if(!Uri.IsFile){throw new IOException("この定義は読み取り可能なローカルファイルにありません。");}
        var Relative=Path.GetRelativePath(this.Workspace.GameDirectory(this.Game!),Uri.LocalPath).Replace('\\','/');
        if(this.LibraryFiles.Contains(Relative,StringComparer.OrdinalIgnoreCase)){
            if(!this.OpenFile(Relative)){return;}
            this.Code.Focus(FocusState.Programmatic);this.Code.Select(CSharpSession.Offset(this.Code.Text,Position),0);
        }else{
            var Lines=await File.ReadAllLinesAsync(Uri.LocalPath,this.Lifetime.Token);
            var At=Position.GetProperty("line").GetInt32();
            var Excerpt=string.Join("\n",Lines.Skip(Math.Max(0,At-4)).Take(16));
            await new UiDialog{XamlRoot=this.DialogRoot,Title=$"{Path.GetFileName(Uri.LocalPath)} · {At+1}",Content=new TextBox{Text=Excerpt,IsReadOnly=true,AcceptsReturn=true},CloseButtonText="閉じる"}.ShowAsync();
        }
    }
    private async Task<JsonElement[]> CheckDiagnostics(CSharpSession Server,string Uri){
        if(Server.PullDiagnostics){
            var Report=await Server.Request("textDocument/diagnostic",new{textDocument=new{uri=Uri}},this.Lifetime.Token);
            if(Report.TryGetProperty("items",out var Items)){return Items.EnumerateArray().ToArray();}
        }
        if(Server.Diagnostics.TryGetValue(Uri,out var Existing)){return Existing.EnumerateArray().ToArray();}
        throw new InvalidOperationException("言語サーバーが解析中です。解析後に「検査」を選んでください。");
    }
    private async void InspectCode(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async ()=>{
        this.HideSuggestions();
        if(this.IsJson){this.InspectJson();return;}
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
    private Dictionary<string,Document> Snapshot(){
        return this.Workspace.Inspect(this.Game!).Files.Where(F=>F.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))
            .ToDictionary(F=>F,F=>this.Workspace.Read(this.Game!,F));
    }
    private async void RenameSymbol(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async ()=>{
        this.HideSuggestions();var Caret=this.Code.SelectionStart;this.SavePending();this.Code.Select(Caret,0);
        var C=await this.Context(this.Lifetime.Token);
        var Name=new TextBox{Header="新しい識別子"};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title="シンボルをリネーム",Content=Name,PrimaryButtonText="変更を確認",CloseButtonText="戻る"};
        if(await Dialog.ShowAsync()!=ContentDialogResult.Primary||string.IsNullOrWhiteSpace(Name.Text)){return;}
        var Before=this.Snapshot();
        var Edit=await C.Server.Request("textDocument/rename",new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,C.Cursor),newName=Name.Text},this.Lifetime.Token);
        if(this.Matches(C.Uri,C.Text)){await this.ApplyWorkspaceEdit(Edit,Before);}
    });
    private async void QuickFix(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async ()=>{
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
        this.Present(R.ValueKind!=JsonValueKind.Array?[]:R.EnumerateArray().Where(A=>A.TryGetProperty("edit",out _)||A.TryGetProperty("data",out _)).Select(A=>
            new Choice(A.GetProperty("title").GetString()!,async ()=>{
                var Action=A;
                if(!Action.TryGetProperty("edit",out _)){Action=await C.Server.Request("codeAction/resolve",A,this.Lifetime.Token);}
                if(!Action.TryGetProperty("edit",out var Edit)){throw new IOException("この修正には別のエディターコマンドが必要です。");}
                if(this.Matches(C.Uri,C.Text)){await this.ApplyWorkspaceEdit(Edit,Before);}
            })));
    });
    private async Task ApplyWorkspaceEdit(JsonElement Edit,Dictionary<string,Document> Before){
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
        if(await new UiDialog{XamlRoot=this.DialogRoot,Title=$"{Prepared.Count} ファイルの変更を適用",Content=new TextBlock{Text=Summary,TextWrapping=TextWrapping.Wrap},PrimaryButtonText="適用",CloseButtonText="戻る"}.ShowAsync()!=ContentDialogResult.Primary){return;}
        if(Name!=this.Game||this.HasChanges){throw new IOException("編集中の内容が変わりました。もう一度実行してください。");}
        this.Workspace.SaveRefactoring(Name,Prepared);
        this.CloseLanguage();
        if(this.Current!=null){this.Display(this.Workspace.Read(Name,this.Current.Path));}
        this.Status.Text=$"{Prepared.Count} ファイルに反映しました";
        this.Feedback("saved",this.StatusPanel);
    }
}
