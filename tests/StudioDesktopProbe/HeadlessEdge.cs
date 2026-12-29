using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json.Nodes;

/// <summary>画面に出さない Edge。使う人の Edge とは別の設定フォルダーで動かし、終わったらこのプロセスだけを止める。試験が強制終了されたときも残さない。</summary>
internal sealed class HeadlessEdge:IAsyncDisposable {
    private readonly ChildProcessJob Job=new();
    private readonly Process Browser;
    private readonly ClientWebSocket Socket=new();
    private readonly Dictionary<int,TaskCompletionSource<JsonNode?>> Waiting=[];
    private readonly SemaphoreSlim Sending=new(1,1);
    private readonly CancellationTokenSource Lifetime=new();
    private int Id;
    /// <summary>ページが console に書いたもの。</summary>
    internal List<string> Lines{get;}=[];

    private readonly string Profile;

    private HeadlessEdge(ProcessStartInfo Info,string Profile){
        this.Profile=Profile;
        this.Browser=Process.Start(Info)!;
    }
    internal static async Task<HeadlessEdge> Start(){
        // 普段のブラウザーと同じく、利用者の一時フォルダーに置く。作業場所が HDD だと、読み直しの時間がその書き込みで決まってしまう。
        var Profile=Directory.CreateTempSubdirectory("aige-edge-").FullName;
        var Info=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Microsoft","Edge","Application","msedge.exe")){UseShellExecute=false,CreateNoWindow=true};
        foreach(var Item in new[]{"--headless=new","--no-first-run","--disable-extensions","--disable-background-networking","--disable-sync","--mute-audio","--remote-debugging-port=0",
            "--enable-unsafe-webgpu","--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--user-data-dir="+Profile,"about:blank"}){Info.ArgumentList.Add(Item);}
        var Made=new HeadlessEdge(Info,Profile);
        try{
            Made.Job.Add(Made.Browser);
            var PortFile=Path.Combine(Profile,"DevToolsActivePort");
            for(var Try=0;!File.Exists(PortFile)&&Try<150;Try++){await Task.Delay(200);}
            await Task.Delay(200);
            using var Http=new HttpClient();
            var Pages=JsonNode.Parse(await Http.GetStringAsync($"http://127.0.0.1:{File.ReadAllLines(PortFile)[0]}/json/list"))!.AsArray();
            await Made.Socket.ConnectAsync(new((string)Pages.First(Page=>(string?)Page!["type"]=="page")!["webSocketDebuggerUrl"]!),Made.Lifetime.Token);
            _=Made.Read();
            await Made.Send("Page.enable");
            await Made.Send("Runtime.enable");
            await Made.Send("Page.addScriptToEvaluateOnNewDocument",new(){["source"]="""
                window.probe={frames:0,id:Math.random()};
                if(typeof GPUQueue!=="undefined"){
                    const submit=GPUQueue.prototype.submit;
                    GPUQueue.prototype.submit=function(...items){probe.frames++;return submit.apply(this,items);};
                }
                """});
            return Made;
        }catch{
            await Made.DisposeAsync();
            throw;
        }
    }
    internal Task Open(string Url)=>this.Send("Page.navigate",new(){["url"]=Url});
    /// <summary>ページの中の値。ページが読み直している途中なら null。</summary>
    internal async Task<JsonNode?> Ask(string Script){
        try{return (await this.Send("Runtime.evaluate",new(){["expression"]=Script,["returnByValue"]=true}))?["result"]?["value"];}
        catch(InvalidDataException Error)when(Error.Message.Contains("Inspected target navigated or closed",StringComparison.Ordinal)){return null;}
    }
    private async Task<JsonNode?> Send(string Method,JsonObject? Values=null){
        var Answer=new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var Number=Interlocked.Increment(ref this.Id);
        lock(this.Waiting){this.Waiting[Number]=Answer;}
        await this.Sending.WaitAsync();
        try{await this.Socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(new JsonObject{["id"]=Number,["method"]=Method,["params"]=Values??[]}.ToJsonString()),WebSocketMessageType.Text,true,this.Lifetime.Token);}
        finally{this.Sending.Release();}
        return await Answer.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }
    private async Task Read(){
        var Part=new byte[1<<16];
        using var Whole=new MemoryStream();
        try{
            while(true){
                var Got=await this.Socket.ReceiveAsync(Part,this.Lifetime.Token).ConfigureAwait(false);
                if(Got.MessageType==WebSocketMessageType.Close){return;}
                Whole.Write(Part,0,Got.Count);
                if(!Got.EndOfMessage){continue;}
                var Message=JsonNode.Parse(Whole.ToArray())!;
                Whole.SetLength(0);
                if(Message["id"] is { } Number){
                    TaskCompletionSource<JsonNode?>? Answer;
                    lock(this.Waiting){this.Waiting.Remove((int)Number,out Answer);}
                    if(Message["error"] is { } Error){Answer?.TrySetException(new InvalidDataException(Error.ToJsonString()));}
                    else{Answer?.TrySetResult(Message["result"]?.DeepClone());}
                }else if((string?)Message["method"]=="Runtime.consoleAPICalled"){
                    lock(this.Lines){this.Lines.Add(string.Join(' ',Message["params"]!["args"]!.AsArray().Select(Item=>(Item!["value"]??Item["description"])?.ToString())));}
                }
            }
        }catch(Exception Error)when(Error is OperationCanceledException or WebSocketException or ObjectDisposedException){}
    }
    public async ValueTask DisposeAsync(){
        this.Lifetime.Cancel();
        this.Socket.Dispose();
        if(!this.Browser.HasExited){this.Browser.Kill(entireProcessTree:true);}
        this.Job.Dispose();
        await this.Browser.WaitForExitAsync();
        this.Browser.Dispose();
        // 子のプロセスが、少しの間ファイルをつかんでいることがある。
        for(var Try=0;Directory.Exists(this.Profile)&&Try<20;Try++){
            try{Directory.Delete(this.Profile,true);}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){await Task.Delay(250);}
        }
    }
}
