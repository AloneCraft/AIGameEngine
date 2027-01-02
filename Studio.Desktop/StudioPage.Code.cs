using System.Text.Json;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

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
        if(!this.CanAnalyze){throw new InvalidOperationException(T("C# ファイルを開いてください。","Open a C# file.","Abre un archivo C#.","请打开 C# 文件。","C# 파일을 여세요."));}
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
        if(Items.Length==0){this.Status.Text=T("該当する候補はありません。","No suggestions.","No hay sugerencias.","没有匹配的候选。","해당하는 후보가 없습니다.");}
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
            this.Status.Text=T("この場所に引数の説明はありません。","No parameter help here.","No hay ayuda de parámetros aquí.","此处没有参数说明。","이 위치에는 매개변수 설명이 없습니다.");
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
        if(!Uri.IsFile){throw new IOException(T("この定義は読み取り可能なローカルファイルにありません。","This definition is not in a readable local file.","La definición no está en un archivo local legible.","该定义不在可读取的本地文件中。","이 정의는 읽을 수 있는 로컬 파일에 없습니다."));}
        var Relative=Path.GetRelativePath(this.Workspace.GameDirectory(this.Game!),Uri.LocalPath).Replace('\\','/');
        if(this.LibraryFiles.Contains(Relative,StringComparer.OrdinalIgnoreCase)){
            if(!this.OpenFile(Relative)){return;}
            this.Code.Focus(FocusState.Programmatic);this.Code.Select(CSharpSession.Offset(this.Code.Text,Position),0);
        }else{
            var Lines=await File.ReadAllLinesAsync(Uri.LocalPath,this.Lifetime.Token);
            var At=Position.GetProperty("line").GetInt32();
            var Excerpt=string.Join("\n",Lines.Skip(Math.Max(0,At-4)).Take(16));
            await new UiDialog{XamlRoot=this.DialogRoot,Title=$"{Path.GetFileName(Uri.LocalPath)} · {At+1}",Content=new TextBox{Text=Excerpt,IsReadOnly=true,AcceptsReturn=true},CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기")}.ShowAsync();
        }
    }
    private async Task<JsonElement[]> CheckDiagnostics(CSharpSession Server,string Uri){
        if(Server.PullDiagnostics){
            var Report=await Server.Request("textDocument/diagnostic",new{textDocument=new{uri=Uri}},this.Lifetime.Token);
            if(Report.TryGetProperty("items",out var Items)){return Items.EnumerateArray().ToArray();}
        }
        if(Server.Diagnostics.TryGetValue(Uri,out var Existing)){return Existing.EnumerateArray().ToArray();}
        throw new InvalidOperationException(T("言語サーバーが解析中です。解析後に「検査」を選んでください。","The language server is analyzing. Choose \"Check\" after it finishes.","El servidor de lenguaje está analizando. Elige \"Revisar\" después.","语言服务器正在分析。完成后请选择“检查”。","언어 서버가 분석 중입니다. 분석 후 \"검사\"를 선택하세요."));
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
        this.Status.Text=T($"コード検査 · {Issues.Length} 件",$"Code check · {Issues.Length} issues",$"Revisión de código · {Issues.Length}",$"代码检查 · {Issues.Length} 项",$"코드 검사 · {Issues.Length}건");
    });
    private Dictionary<string,Document> Snapshot(){
        return this.Workspace.Inspect(this.Game!).Files.Where(F=>F.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))
            .ToDictionary(F=>F,F=>this.Workspace.Read(this.Game!,F));
    }
    private async void RenameSymbol(object Sender,RoutedEventArgs Args)=>await this.GuardCode(async ()=>{
        this.HideSuggestions();var Caret=this.Code.SelectionStart;this.SavePending();this.Code.Select(Caret,0);
        var C=await this.Context(this.Lifetime.Token);
        var Name=new TextBox{Header=T("新しい識別子","New identifier","Nuevo identificador","新标识符","새 식별자")};
        var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("シンボルをリネーム","Rename symbol","Renombrar símbolo","重命名符号","기호 이름 바꾸기"),Content=Name,PrimaryButtonText=T("変更を確認","Review changes","Revisar cambios","查看更改","변경 확인"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기")};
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
                if(!Action.TryGetProperty("edit",out var Edit)){throw new IOException(T("この修正には別のエディターコマンドが必要です。","This fix requires another editor command.","Esta corrección requiere otro comando del editor.","此修复需要其他编辑器命令。","이 수정에는 다른 편집기 명령이 필요합니다."));}
                if(this.Matches(C.Uri,C.Text)){await this.ApplyWorkspaceEdit(Edit,Before);}
            })));
    });
    private async Task ApplyWorkspaceEdit(JsonElement Edit,Dictionary<string,Document> Before){
        if(Edit.ValueKind!=JsonValueKind.Object){this.Status.Text=T("変更箇所はありません。","Nothing to change.","No hay cambios.","没有需要更改的内容。","변경할 곳이 없습니다.");return;}
        var Name=this.Game!;
        var Prepared=new List<(Document Before,string After)>();
        void Add(string Uri,JsonElement Edits){
            var FileUri=new Uri(Uri);
            if(!FileUri.IsFile){throw new IOException(T("ゲーム内の C# ファイルのみ変更できます。","Only C# files inside the game can be changed.","Solo se pueden cambiar archivos C# del juego.","只能修改游戏内的 C# 文件。","게임 안의 C# 파일만 변경할 수 있습니다."));}
            var Relative=Path.GetRelativePath(this.Workspace.GameDirectory(Name),FileUri.LocalPath).Replace('\\','/');
            if(!Before.TryGetValue(Relative,out var Doc)||Prepared.Any(P=>P.Before.Path==Relative)){throw new IOException(T("ゲーム外、または重複した編集対象です。 ","Edit target is outside the game or duplicated. ","Destino fuera del juego o duplicado. ","编辑目标在游戏外或重复。 ","게임 밖이거나 중복된 편집 대상입니다. ")+Relative);}
            Prepared.Add((Doc,CSharpSession.Edit(Doc.Text,Edits.EnumerateArray())));
        }
        if(Edit.TryGetProperty("documentChanges",out var Changes)){
            foreach(var Change in Changes.EnumerateArray()){
                if(!Change.TryGetProperty("textDocument",out var Doc)){throw new IOException(T("ファイルの作成・移動・削除を伴う修正には対応していません。","Fixes that create, move or delete files are not supported.","No se admiten correcciones que creen, muevan o borren archivos.","不支持会新建、移动或删除文件的修复。","파일 생성·이동·삭제가 필요한 수정은 지원하지 않습니다."));}
                Add(Doc.GetProperty("uri").GetString()!,Change.GetProperty("edits"));
            }
        }else if(Edit.TryGetProperty("changes",out var Files)){
            foreach(var Pair in Files.EnumerateObject()){Add(Pair.Name,Pair.Value);}
        }
        if(Prepared.Count==0){this.Status.Text=T("変更箇所はありません。","Nothing to change.","No hay cambios.","没有需要更改的内容。","변경할 곳이 없습니다.");return;}
        var Summary=string.Join("\n",Prepared.Select(P=>P.Before.Path));
        if(await new UiDialog{XamlRoot=this.DialogRoot,Title=T($"{Prepared.Count} ファイルの変更を適用",$"Apply changes to {Prepared.Count} files",$"Aplicar cambios a {Prepared.Count} archivos",$"应用 {Prepared.Count} 个文件的更改",$"파일 {Prepared.Count}개의 변경 적용"),Content=new TextBlock{Text=Summary,TextWrapping=TextWrapping.Wrap},PrimaryButtonText=T("適用","Apply","Aplicar","应用","적용"),CloseButtonText=T("戻る","Back","Volver","返回","돌아가기")}.ShowAsync()!=ContentDialogResult.Primary){return;}
        if(Name!=this.Game||this.HasChanges){throw new IOException(T("編集中の内容が変わりました。もう一度実行してください。","The content being edited changed. Run it again.","El contenido cambió. Vuelve a ejecutarlo.","编辑中的内容已变化。请重新执行。","편집 중인 내용이 바뀌었습니다. 다시 실행하세요."));}
        this.Workspace.SaveRefactoring(Name,Prepared);
        this.CloseLanguage();
        if(this.Current!=null){this.Display(this.Workspace.Read(Name,this.Current.Path));}
        this.Status.Text=T($"{Prepared.Count} ファイルに反映しました",$"Applied to {Prepared.Count} files",$"Aplicado a {Prepared.Count} archivos",$"已应用到 {Prepared.Count} 个文件",$"파일 {Prepared.Count}개에 반영했습니다");
        this.Feedback("saved",this.StatusPanel);
    }
}
