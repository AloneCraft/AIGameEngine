using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

// One stdio session belongs to one game. All positions on this connection are UTF-16.
internal sealed class CSharpSession:IDisposable{
    private readonly Process Server;
    private readonly Stream Input;
    private readonly BufferedStream Output;
    private readonly SemaphoreSlim Writer=new(1,1);
    private readonly CancellationTokenSource Lifetime=new();
    private readonly ConcurrentDictionary<int,TaskCompletionSource<JsonElement>> Pending=new();
    private readonly TaskCompletionSource WorkspaceLoaded=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? LoadToken;
    private int Sequence;
    private bool Disposed;
    private readonly Action<string>? Trace;
    internal string Root{get;}
    internal Task Ready{get;}
    internal bool PullDiagnostics{get;private set;}
    /// <summary>semanticTokens の種類の番号に対応する名前。サーバーが対応しないときは空。</summary>
    internal string[] TokenTypes{get;private set;}=[];
    internal ConcurrentDictionary<string,JsonElement> Diagnostics{get;}=new();
    internal static string UriOf(string FileName)=>new Uri(Path.GetFullPath(FileName)).AbsoluteUri;

    internal CSharpSession(string Root,Action<string>? Trace=null){
        this.Root=Root;
        this.Trace=Trace;
        var Dll=Path.Combine(AppContext.BaseDirectory,"language-server","CSharpLanguageServer.dll");
        if(!File.Exists(Dll)){throw new FileNotFoundException(T("C# 言語サーバーが見つかりません。Studio.Desktop を復元してビルドしてください。","The C# language server was not found. Restore and build Studio.Desktop.","No se encontró el servidor de C#. Restaure y compile Studio.Desktop.","找不到 C# 语言服务器。请还原并构建 Studio.Desktop。","C# 언어 서버를 찾을 수 없습니다. Studio.Desktop을 복원해 빌드하세요."),Dll);}
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        Info.ArgumentList.Add(Dll);
        Info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";
        Info.Environment["MSBUILDDISABLENODEREUSE"]="1";
        Info.Environment["EnableWindowsTargeting"]="true";
        // 解析部品の DLL をつかんだままにしてビルドを止めないように、コピーを読み込ませる。
        Info.Environment["CustomAfterMicrosoftCommonTargets"]=Path.Combine(Path.GetDirectoryName(Dll)!,"ShadowAnalyzers.targets");
        Info.Environment["CgeShadowAnalyzerDirectory"]=ShadowAnalyzerDirectory();
        this.Server=Process.Start(Info)??throw new IOException(T("C# 言語サーバーを開始できません。","Cannot start the C# language server.","No se puede iniciar el servidor de C#.","无法启动 C# 语言服务器。","C# 언어 서버를 시작할 수 없습니다."));
        this.Server.ErrorDataReceived+=(_,E)=>{if(E.Data!=null){Debug.WriteLine(E.Data);Trace?.Invoke(E.Data);}};
        this.Server.BeginErrorReadLine();
        this.Input=this.Server.StandardInput.BaseStream;
        this.Output=new(this.Server.StandardOutput.BaseStream);
        _=Task.Run(this.Listen);
        this.Ready=this.Initialize();
    }
    private static string ShadowAnalyzerDirectory(){
        var Folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AIGameEngine","analyzers"));
        // 前に作ったコピーを片付ける。別の Studio が使用中のものは消せないので残す。
        foreach(var Old in Folder.GetDirectories().Where(Item=>Item.CreationTimeUtc<DateTime.UtcNow.AddDays(-1))){
            try{Old.Delete(true);}catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){}
        }
        return Folder.FullName;
    }
    private async Task Initialize(){
        if(!File.Exists(Path.Combine(this.Root,"obj","project.assets.json"))){
            var Project=Path.Combine(this.Root,Path.GetFileName(this.Root)+".csproj");
            var Config=new ProcessStartInfo("dotnet"){WorkingDirectory=this.Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var Arg in new[]{"restore",Project,"-p:EnableWindowsTargeting=true","--verbosity","quiet"}){Config.ArgumentList.Add(Arg);}
            using var Restore=Process.Start(Config)??throw new IOException(T("コード解析に必要な参照を復元できません。","Cannot restore the references needed for code analysis.","No se pueden restaurar las referencias para el análisis.","无法还原代码分析所需的引用。","코드 분석에 필요한 참조를 복원할 수 없습니다."));
            using var Stopping=Restore.KillWith(this.Lifetime.Token);
            var Log=Restore.StandardOutput.ReadToEndAsync();var Errors=Restore.StandardError.ReadToEndAsync();
            try{await Restore.WaitForExitAsync(this.Lifetime.Token).ConfigureAwait(false);}
            finally{if(!Restore.HasExited){Restore.Kill(true);await Restore.WaitForExitAsync().ConfigureAwait(false);}}
            if(Restore.ExitCode!=0){throw new IOException(T("参照の復元に失敗しました。 ","Restoring references failed. ","Falló la restauración de referencias. ","还原引用失败。","참조 복원에 실패했습니다. ")+await Log+await Errors);}
        }
        var Folder=new LspWorkspaceFolder(UriOf(this.Root),Path.GetFileName(this.Root));
        var Capabilities=new LspClientCapabilities(
            new LspWindowCapabilities(WorkDoneProgress:true),
            new LspGeneralCapabilities(["utf-16"]),
            new LspWorkspaceCapabilities(Configuration:true,WorkspaceFolders:true,new LspWorkspaceEditCapabilities(DocumentChanges:true)),
            new LspTextDocumentCapabilities(
                new LspSemanticTokensCapabilities(
                    new LspSemanticTokensRequests(Full:true),
                    ["relative"],
                    Array.Empty<string>(),
                    ["namespace","type","class","enum","interface","struct","typeParameter","parameter","variable","property","enumMember","event","function","method","macro","keyword","modifier","comment","string","number","regexp","operator"]),
                new LspHoverCapabilities(["plaintext","markdown"]),
                new LspCompletionCapabilities(new LspCompletionItemCapabilities(SnippetSupport:false,new LspResolveSupport(["additionalTextEdits","textEdit","documentation"]))),
                new LspCodeActionCapabilities(new LspCodeActionLiteralSupport(new LspCodeActionKindSupport(["quickfix","refactor"])),new LspResolveSupport(["edit"])),
                new LspDiagnosticCapabilities(DynamicRegistration:false),
                new LspPublishDiagnosticsCapabilities(RelatedInformation:true)));
        var InitParams=new LspInitializeParams(Environment.ProcessId,Folder.Uri,[Folder],Capabilities,new LspInitializationOptions(new LspCSharpConfiguration(AnalyzersEnabled:true)));
        var Result=await this.Request("initialize",InitParams,this.Lifetime.Token).ConfigureAwait(false);
        this.PullDiagnostics=Result.GetProperty("capabilities").TryGetProperty("diagnosticProvider",out var D)&&D.ValueKind is JsonValueKind.Object or JsonValueKind.True;
        if(Result.GetProperty("capabilities").TryGetProperty("semanticTokensProvider",out var Tokens)){
            this.TokenTypes=Tokens.GetProperty("legend").GetProperty("tokenTypes").EnumerateArray().Select(Item=>Item.GetString()!).ToArray();
        }
        await this.Notify("initialized",new LspEmptyParams()).ConfigureAwait(false);
    }
    internal async Task Notify(string Method,object Parameters){
        await this.Write(new LspNotificationMessage("2.0",Method,Parameters)).ConfigureAwait(false);
        if(Method=="textDocument/didOpen"&&!this.WorkspaceLoaded.Task.IsCompleted){
            var Document=JsonSerializer.SerializeToElement(Parameters).GetProperty("textDocument");
            await this.Request("textDocument/documentSymbol",new LspDocumentSymbolParams(new LspTextDocumentIdentifier(Document.GetProperty("uri").GetString())),this.Lifetime.Token).ConfigureAwait(false);
            await this.WorkspaceLoaded.Task.WaitAsync(TimeSpan.FromMinutes(3),this.Lifetime.Token).ConfigureAwait(false);
        }
    }
    internal async Task<JsonElement> Request(string Method,object Parameters,CancellationToken Token){
        using var Limit=CancellationTokenSource.CreateLinkedTokenSource(Token,this.Lifetime.Token);
        Limit.CancelAfter(TimeSpan.FromSeconds(90));
        var Id=Interlocked.Increment(ref this.Sequence);
        var Reply=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.Pending[Id]=Reply;
        try{
            await this.Write(new LspRequestMessage("2.0",Id,Method,Parameters)).ConfigureAwait(false);
            return await Reply.Task.WaitAsync(Limit.Token).ConfigureAwait(false);
        }catch(OperationCanceledException)when(!this.Lifetime.IsCancellationRequested){
            await this.Notify("$/cancelRequest",new LspCancelParams(Id)).ConfigureAwait(false);
            throw;
        }finally{this.Pending.TryRemove(Id,out _);}
    }
    private async Task Write(object Message){
        var Body=JsonSerializer.SerializeToUtf8Bytes(Message);
        var Header=Encoding.ASCII.GetBytes($"Content-Length: {Body.Length}\r\n\r\n");
        await this.Writer.WaitAsync(this.Lifetime.Token).ConfigureAwait(false);
        try{
            await this.Input.WriteAsync(Header,this.Lifetime.Token).ConfigureAwait(false);
            await this.Input.WriteAsync(Body,this.Lifetime.Token).ConfigureAwait(false);
            await this.Input.FlushAsync(this.Lifetime.Token).ConfigureAwait(false);
        }finally{this.Writer.Release();}
    }
    private async Task Listen(){
        try{
            while(!this.Lifetime.IsCancellationRequested){
                var Line=new StringBuilder();
                var Length=-1;
                while(true){
                    var Byte=this.Output.ReadByte();
                    if(Byte<0){throw new EndOfStreamException(T("C# 言語サーバーが終了しました。","The C# language server exited.","El servidor de C# se cerró.","C# 语言服务器已退出。","C# 언어 서버가 종료되었습니다."));}
                    if(Byte!='\n'){if(Byte!='\r'){Line.Append((char)Byte);}if(Line.Length>4096){throw new InvalidDataException();}continue;}
                    if(Line.Length==0){break;}
                    var Header=Line.ToString();Line.Clear();
                    if(Header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)){Length=int.Parse(Header.AsSpan(15).Trim());}
                }
                if(Length is <0 or >64*1024*1024){throw new InvalidDataException(T("無効な LSP メッセージ長です。","Invalid LSP message length.","Longitud de mensaje LSP no válida.","无效的 LSP 消息长度。","잘못된 LSP 메시지 길이입니다."));}
                var Bytes=new byte[Length];
                this.Output.ReadExactly(Bytes);
                using var Packet=JsonDocument.Parse(Bytes);
                var Data=Packet.RootElement;
                if(Data.TryGetProperty("method",out var Method)){
                    if(Method.GetString()=="window/logMessage"&&this.Trace!=null){this.Trace(Data.GetProperty("params").GetProperty("message").GetString()!);}
                    if(Method.GetString()=="$/progress"){
                        var P=Data.GetProperty("params");
                        var Token=P.GetProperty("token").GetRawText();
                        var Value=P.GetProperty("value");
                        if(Value.TryGetProperty("kind",out var Kind)){
                            if(Kind.GetString()=="begin"&&Value.GetProperty("title").GetString()!.StartsWith("Loading workspace folder",StringComparison.Ordinal)){this.LoadToken=Token;}
                            if(Kind.GetString()=="end"&&Token==this.LoadToken){this.WorkspaceLoaded.TrySetResult();}
                        }
                    }
                    if(Method.GetString()=="textDocument/publishDiagnostics"){
                        var P=Data.GetProperty("params");this.Diagnostics[P.GetProperty("uri").GetString()!]=P.GetProperty("diagnostics").Clone();
                    }
                    if(Data.TryGetProperty("id",out var ServerId)){
                        object? Result=Method.GetString() switch{
                            "workspace/workspaceFolders"=>new[]{new LspWorkspaceFolder(UriOf(this.Root),Path.GetFileName(this.Root))},
                            "workspace/configuration"=>Data.GetProperty("params").GetProperty("items").EnumerateArray().Select(I=>
                                I.TryGetProperty("section",out var Section)&&Section.GetString()=="csharp"?(object?)new LspCSharpConfiguration(AnalyzersEnabled:true):null).ToArray(),
                            _=>null};
                        await this.Write(new LspResponseMessage("2.0",ServerId,Result)).ConfigureAwait(false);
                    }
                }else if(Data.TryGetProperty("id",out var Id)&&Id.TryGetInt32(out var Key)&&this.Pending.TryGetValue(Key,out var Tcs)){
                    if(Data.TryGetProperty("error",out var Error)){Tcs.TrySetException(new InvalidOperationException(Error.GetProperty("message").GetString()));}
                    else{Tcs.TrySetResult(Data.GetProperty("result").Clone());}
                }
            }
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            foreach(var Request in this.Pending.Values){Request.TrySetException(Error);}
            this.Lifetime.Cancel();
        }
    }
    internal static LspPosition Position(string Text,int Cursor){
        var Start=0;var Line=0;
        for(var I=0;I<Cursor;I++){if(Text[I]=='\n'){Start=I+1;Line++;}else if(Text[I]=='\r'&&(I+1==Text.Length||Text[I+1]!='\n')){Start=I+1;Line++;}}
        return new LspPosition(Line,Cursor-Start);
    }
    internal static int Offset(string Text,JsonElement Position){
        var Line=Position.GetProperty("line").GetInt32();var Column=Position.GetProperty("character").GetInt32();int Start=0;
        if(Line<0||Column<0){throw new InvalidDataException(T("無効な編集位置です。","Invalid edit position.","Posición de edición no válida.","无效的编辑位置。","잘못된 편집 위치입니다."));}
        for(var I=0;I<Line;I++){
            var End=Text.IndexOfAny(['\r','\n'],Start);
            if(End<0){throw new InvalidDataException(T("行の範囲外です。","Line out of range.","Línea fuera de rango.","行超出范围。","행이 범위를 벗어났습니다."));}
            Start=End+1;
            if(Text[End]=='\r'&&Start<Text.Length&&Text[Start]=='\n'){Start++;}
        }
        var Limit=Text.IndexOfAny(['\r','\n'],Start);
        if(Column>(Limit<0?Text.Length:Limit)-Start){throw new InvalidDataException(T("列の範囲外です。","Column out of range.","Columna fuera de rango.","列超出范围。","열이 범위를 벗어났습니다."));}
        return Start+Column;
    }
    internal static string Edit(string Text,IEnumerable<JsonElement> Changes){
        var Edits=Changes.Select(Change=>{
            var Range=Change.GetProperty("range");
            return (Start:Offset(Text,Range.GetProperty("start")),End:Offset(Text,Range.GetProperty("end")),Value:Change.GetProperty("newText").GetString()!);
        }).OrderByDescending(e=>e.Start).ThenByDescending(e=>e.End);
        var Updated=new StringBuilder(Text);var Limit=Text.Length;
        foreach(var E in Edits){
            if(E.End>Limit||E.End<E.Start){throw new IOException(T("編集範囲が重なっています。","The edit ranges overlap.","Los rangos de edición se superponen.","编辑范围重叠。","편집 범위가 겹칩니다."));}
            Updated.Remove(E.Start,E.End-E.Start).Insert(E.Start,E.Value);Limit=E.Start;
        }
        return Updated.ToString();
    }
    public void Dispose(){
        if(this.Disposed){return;}this.Disposed=true;this.Lifetime.Cancel();
        try{if(!this.Server.HasExited){this.Server.Kill(true);}}catch(InvalidOperationException){}
        this.Server.Dispose();
    }
}
