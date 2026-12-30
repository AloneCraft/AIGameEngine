using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 書き出した Web 版を、画面を出さないブラウザーで動かし、絵が動かなくなった後に撮る。Windows でない環境でも動く。
/// ブラウザーは、環境変数 <c>AIGE_BROWSER</c>、Edge、Chrome の順に探す。
/// </summary>
internal static class WebGameRun{
    private const string Variable="AIGE_BROWSER";
    private static readonly TimeSpan Longest=TimeSpan.FromSeconds(80);

    internal static PngImage Take(string Folder,int Width,int Height)=>TakeAsync(Path.GetFullPath(Folder),Width,Height).GetAwaiter().GetResult();

    private static async Task<PngImage> TakeAsync(string Folder,int Width,int Height){
        if(!File.Exists(Path.Combine(Folder,"index.html"))){throw new FileNotFoundException("Web 版が書き出されていません。",Folder);}
        using var Limit=new CancellationTokenSource(Longest);
        using var Listener=Listen(out var Address);
        _=Serve(Listener,Folder);
        var Profile=Directory.CreateTempSubdirectory("web-game-").FullName;
        var Info=new ProcessStartInfo(Browser()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var Argument in new[]{"--headless=new","--no-first-run","--no-sandbox","--disable-extensions","--disable-background-networking","--disable-component-update","--disable-sync",
            "--remote-debugging-port=0","--enable-unsafe-webgpu","--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--use-gpu-in-tests","--user-data-dir="+Profile,"about:blank"}){
            Info.ArgumentList.Add(Argument);
        }
        if(OperatingSystem.IsLinux()){
            // 画面への表示も、ソフトウェアの Vulkan を通す。これがないと、canvas に出したときに GPU の接続が切れる。
            foreach(var Argument in new[]{"--use-angle=swiftshader","--use-vulkan=swiftshader","--enable-features=Vulkan"}){Info.ArgumentList.Add(Argument);}
        }
        using var Child=Process.Start(Info)!;
        Child.OutputDataReceived+=static (_,_)=>{};
        Child.ErrorDataReceived+=static (_,_)=>{};
        Child.BeginOutputReadLine();
        Child.BeginErrorReadLine();
        try{
            using var Page=await Connect(Profile,Limit.Token);
            await Page.Send("Runtime.enable",[],Limit.Token);
            await Page.Send("Emulation.setDeviceMetricsOverride",new(){["width"]=Width,["height"]=Height,["deviceScaleFactor"]=1,["mobile"]=false},Limit.Token);
            await Page.Send("Page.navigate",new(){["url"]=Address},Limit.Token);
            var Before="";
            while(true){
                await Task.Delay(1500,Limit.Token);
                var State=(string?)(await Page.Send("Runtime.evaluate",new(){["expression"]="document.querySelector('output')?.textContent||''"},Limit.Token))["result"]?["value"];
                var Shot=(string)(await Page.Send("Page.captureScreenshot",new(){["format"]="png"},Limit.Token))["data"]!;
                if(string.IsNullOrEmpty(State)&&Shot==Before){
                    var Image=PngImage.Read(Convert.FromBase64String(Shot));
                    // 1 色だけの絵は、まだ描く前とみなす。
                    if(Enumerable.Range(0,Image.Width*Image.Height).Any(I=>Image.At(I%Image.Width,I/Image.Width)!=Image.At(0,0))){return Image;}
                }
                Before=Shot;
                if(!string.IsNullOrEmpty(State)&&!State.StartsWith("ゲームを読み込んで",StringComparison.Ordinal)||Page.Errors.Count>0){throw new InvalidOperationException("Web 版が動きません。"+State+"\n"+string.Join('\n',Page.Errors.Take(4)));}
            }
        }finally{
            if(!Child.HasExited){
                Child.Kill(true);
                await Child.WaitForExitAsync();
            }
            // 終わった直後はファイルが放されていないことがある。残っても測定には影響しない。
            try{Directory.Delete(Profile,true);}catch(Exception Error) when(Error is IOException or UnauthorizedAccessException){}
        }
    }

    private static string Browser(){
        if(Environment.GetEnvironmentVariable(Variable) is {Length:>0} Given){return Given;}
        foreach(var Root in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData}.Select(Environment.GetFolderPath)){
            foreach(var Program in new[]{Path.Combine(Root,"Microsoft","Edge","Application","msedge.exe"),Path.Combine(Root,"Google","Chrome","Application","chrome.exe")}){
                if(File.Exists(Program)){return Program;}
            }
        }
        throw new FileNotFoundException($"Edge か Chrome が必要です。環境変数 {Variable} に場所を書けます。");
    }

    private static HttpListener Listen(out string Address){
        for(var Attempt=0;;Attempt++){
            Address=$"http://localhost:{Random.Shared.Next(20000,60000)}/";
            var Listener=new HttpListener();
            Listener.Prefixes.Add(Address);
            try{
                Listener.Start();
                return Listener;
            }catch(HttpListenerException) when(Attempt<20){}
        }
    }
    private static async Task Serve(HttpListener Listener,string Folder){
        while(Listener.IsListening){
            HttpListenerContext Request;
            try{Request=await Listener.GetContextAsync();}
            catch(Exception Error) when(Error is HttpListenerException or ObjectDisposedException){return;}
            var Name=Uri.UnescapeDataString(Request.Request.Url!.AbsolutePath).TrimStart('/');
            if(Name.Length==0){Name="index.html";}
            var Place=Path.GetFullPath(Path.Combine(Folder,Name));
            try{
                if(Place.StartsWith(Folder+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&File.Exists(Place)){
                    Request.Response.ContentType=Path.GetExtension(Place) switch{".html"=>"text/html",".js"=>"text/javascript",".json"=>"application/json",".wasm"=>"application/wasm",".css"=>"text/css",".wgsl"=>"text/plain",_=>"application/octet-stream"};
                    await Request.Response.OutputStream.WriteAsync(await File.ReadAllBytesAsync(Place));
                }else{
                    Request.Response.StatusCode=404;
                }
                Request.Response.Close();
            }catch(HttpListenerException){}
        }
    }

    private static async Task<Tab> Connect(string Profile,CancellationToken Token){
        var PortFile=Path.Combine(Profile,"DevToolsActivePort");
        string[] Lines=[];
        while(Lines.Length<2){
            await Task.Delay(200,Token);
            try{Lines=await File.ReadAllLinesAsync(PortFile,Token);}catch(IOException){}
        }
        using var Client=new HttpClient();
        while(true){
            var Pages=JsonNode.Parse(await Client.GetStringAsync($"http://127.0.0.1:{Lines[0]}/json/list",Token))!.AsArray();
            if(Pages.FirstOrDefault(static Page=>(string?)Page!["type"]=="page") is {} Found){return await Tab.Open((string)Found["webSocketDebuggerUrl"]!,Token);}
            await Task.Delay(200,Token);
        }
    }

    /// <summary>ブラウザーのタブ 1 つへの命令。</summary>
    private sealed class Tab:IDisposable{
        private readonly ClientWebSocket Socket=new();
        private int Serial;
        internal List<string> Errors{get;}=[];

        internal static async Task<Tab> Open(string Address,CancellationToken Token){
            var Result=new Tab();
            await Result.Socket.ConnectAsync(new(Address),Token);
            return Result;
        }
        internal async Task<JsonNode> Send(string Method,JsonObject Parameters,CancellationToken Token){
            var Id=++this.Serial;
            await this.Socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(new JsonObject{["id"]=Id,["method"]=Method,["params"]=Parameters}.ToJsonString()),WebSocketMessageType.Text,true,Token);
            var Buffer=new byte[1<<16];
            while(true){
                using var Message=new MemoryStream();
                WebSocketReceiveResult Part;
                do{
                    Part=await this.Socket.ReceiveAsync(Buffer,Token);
                    Message.Write(Buffer,0,Part.Count);
                }while(!Part.EndOfMessage);
                var Reply=JsonNode.Parse(Message.ToArray())!;
                if((string?)Reply["method"]=="Runtime.exceptionThrown"){this.Errors.Add(Reply["params"]!.ToJsonString());}
                if((int?)Reply["id"]!=Id){continue;}
                if(Reply["error"] is {} Error){throw new InvalidOperationException(Method+": "+Error.ToJsonString());}
                return Reply["result"]!;
            }
        }
        public void Dispose()=>this.Socket.Dispose();
    }
}
