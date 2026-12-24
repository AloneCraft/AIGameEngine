using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>書き出した Web 版を、画面を出さないブラウザーで動かし、落ち着いた後の絵を撮る。</summary>
internal static class BrowserCapture{
    private static readonly Dictionary<string,string> Types=new(){
        [".html"]="text/html",[".js"]="text/javascript",[".json"]="application/json",[".wasm"]="application/wasm",[".wgsl"]="text/plain",[".css"]="text/css"
    };

    internal static PngImage Take(string Folder,int Width,int Height)=>TakeAsync(Folder,Width,Height).GetAwaiter().GetResult();

    private static async Task<PngImage> TakeAsync(string Folder,int Width,int Height){
        if(!File.Exists(Path.Combine(Folder,"index.html"))){throw new FileNotFoundException("Web 版が書き出されていません。",Folder);}
        using var Limit=new CancellationTokenSource(TimeSpan.FromSeconds(100));
        var (Server,Address)=Listen();
        using var Listener=Server;
        _=Serve(Listener,Path.GetFullPath(Folder));
        var Profile=Directory.CreateTempSubdirectory("camera-web-").FullName;
        var Info=new ProcessStartInfo(Browser()){UseShellExecute=false,CreateNoWindow=true};
        foreach(var Argument in new[]{"--headless=new","--no-first-run","--disable-extensions","--disable-background-networking","--disable-sync",
            "--remote-debugging-port=0","--enable-unsafe-webgpu","--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--use-gpu-in-tests",
            "--user-data-dir="+Profile,"about:blank"}){
            Info.ArgumentList.Add(Argument);
        }
        // 測定が強制終了されると finally は動かない。そのときもブラウザーを残さない。
        using var Job=new ChildProcessJob();
        using var Child=Process.Start(Info)!;
        try{
            Job.Add(Child);
            using var Page=await Connect(Profile,Limit.Token);
            await Page.Send("Runtime.enable",[],Limit.Token);
            await Page.Send("Emulation.setDeviceMetricsOverride",new(){["width"]=Width,["height"]=Height,["deviceScaleFactor"]=1,["mobile"]=false},Limit.Token);
            await Page.Send("Page.navigate",new(){["url"]=Address},Limit.Token);
            var Before="";
            while(true){
                await Task.Delay(1000,Limit.Token);
                var State=(string?)(await Page.Send("Runtime.evaluate",new(){["expression"]="document.querySelector('output')?.textContent||''"},Limit.Token))["result"]?["value"];
                var Shot=(string)(await Page.Send("Page.captureScreenshot",new(){["format"]="png"},Limit.Token))["data"]!;
                // 読み込みの表示が消え、続けて撮った 2 枚が同じになったら、落ち着いたとみなす。
                if(string.IsNullOrEmpty(State)&&Shot==Before){
                    var Image=PngImage.Read(Convert.FromBase64String(Shot));
                    if(HasPicture(Image)){return Image;}
                }
                Before=Shot;
                // 処理の遅れの警告もエラーとして出るので、画面に出た文で失敗を見分ける。
                if(!string.IsNullOrEmpty(State)&&!State.StartsWith("ゲームを読み込んで",StringComparison.Ordinal)){throw new InvalidOperationException("Web 版が動きません。"+State+"\n"+string.Join('\n',Page.Errors));}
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

    /// <summary>1 色だけの絵は、まだ描く前とみなす。</summary>
    private static bool HasPicture(PngImage Image)=>
        Enumerable.Range(0,Image.Width*Image.Height).Any(I=>Image.At(I%Image.Width,I/Image.Width)!=Image.At(0,0));

    private static (HttpListener Listener,string Address) Listen(){
        for(var Attempt=0;;Attempt++){
            var Address=$"http://localhost:{Random.Shared.Next(20000,60000)}/";
            var Listener=new HttpListener();
            Listener.Prefixes.Add(Address);
            try{
                Listener.Start();
                return (Listener,Address);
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
            var File=Path.GetFullPath(Path.Combine(Folder,Name));
            try{
                if(File.StartsWith(Folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&System.IO.File.Exists(File)){
                    Request.Response.ContentType=Types.GetValueOrDefault(Path.GetExtension(File),"application/octet-stream");
                    await Request.Response.OutputStream.WriteAsync(await System.IO.File.ReadAllBytesAsync(File));
                }else{
                    Request.Response.StatusCode=404;
                }
                Request.Response.Close();
            }catch(HttpListenerException){}
        }
    }

    private static string Browser(){
        foreach(var Root in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData}){
            foreach(var Name in new[]{@"Microsoft\Edge\Application\msedge.exe",@"Google\Chrome\Application\chrome.exe"}){
                var Program=Path.Combine(Environment.GetFolderPath(Root),Name);
                if(File.Exists(Program)){return Program;}
            }
        }
        throw new FileNotFoundException("Edge か Chrome が必要です。");
    }

    private static async Task<DevTools> Connect(string Profile,CancellationToken Token){
        var PortFile=Path.Combine(Profile,"DevToolsActivePort");
        string[] Lines=[];
        while(Lines.Length<2){
            await Task.Delay(200,Token);
            try{Lines=await File.ReadAllLinesAsync(PortFile,Token);}catch(IOException){}
        }
        using var Client=new HttpClient();
        while(true){
            var Pages=JsonNode.Parse(await Client.GetStringAsync($"http://127.0.0.1:{Lines[0]}/json/list",Token))!.AsArray();
            if(Pages.FirstOrDefault(Page=>(string?)Page!["type"]=="page") is { } Found){
                return await DevTools.Open((string)Found["webSocketDebuggerUrl"]!,Token);
            }
            await Task.Delay(200,Token);
        }
    }

    private sealed class DevTools:IDisposable{
        private readonly ClientWebSocket Socket=new();
        private int Serial;
        internal List<string> Errors{get;}=[];

        internal static async Task<DevTools> Open(string Address,CancellationToken Token){
            var Result=new DevTools();
            await Result.Socket.ConnectAsync(new Uri(Address),Token);
            return Result;
        }

        internal async Task<JsonNode> Send(string Method,JsonObject Parameters,CancellationToken Token){
            var Id=++this.Serial;
            var Text=new JsonObject{["id"]=Id,["method"]=Method,["params"]=Parameters}.ToJsonString();
            await this.Socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(Text),WebSocketMessageType.Text,true,Token);
            var Buffer=new byte[1<<16];
            while(true){
                using var Message=new MemoryStream();
                WebSocketReceiveResult Part;
                do{
                    Part=await this.Socket.ReceiveAsync(Buffer,Token);
                    Message.Write(Buffer,0,Part.Count);
                }while(!Part.EndOfMessage);
                var Reply=JsonNode.Parse(Message.ToArray())!;
                if((string?)Reply["method"]=="Runtime.exceptionThrown"||(string?)Reply["method"]=="Runtime.consoleAPICalled"&&(string?)Reply["params"]?["type"]=="error"){
                    this.Errors.Add(Reply["params"]!.ToJsonString());
                }
                if((int?)Reply["id"]!=Id){continue;}
                if(Reply["error"] is { } Error){throw new InvalidOperationException(Method+": "+Error.ToJsonString());}
                return Reply["result"]!;
            }
        }

        public void Dispose()=>this.Socket.Dispose();
    }
}
