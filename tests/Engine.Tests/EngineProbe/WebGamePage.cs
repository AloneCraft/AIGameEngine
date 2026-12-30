using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 書き出した Web 版を、画面を出さないブラウザーで動かし続け、絵を撮り、押す。console に出た行も集める。
/// ブラウザーは、環境変数 <c>AIGE_BROWSER</c>、Edge、Chrome の順に探す。
/// </summary>
internal sealed class WebGamePage:IPortableGame{
    private const string Variable="AIGE_BROWSER";
    private readonly CancellationTokenSource Limit=new(TimeSpan.FromMinutes(12));
    private readonly HttpListener Listener;
    private readonly ChildProcessJob Job=new();
    private readonly Process Child;
    private readonly string Profile=Directory.CreateTempSubdirectory("web-page-").FullName;
    private readonly ClientWebSocket Socket=new();
    private readonly List<string> Said=[];
    /// <summary>画面の画素の数を、ブラウザーの長さの単位で割った数。</summary>
    private readonly double Ratio;
    private int Serial;
    public string Name=>"Web";
    public IReadOnlyList<string> Lines{
        get{
            this.Ask("1");
            return this.Said;
        }
    }

    internal WebGamePage(string Folder,int Width,int Height,double Ratio){
        Folder=Path.GetFullPath(Folder);
        if(!File.Exists(Path.Combine(Folder,"index.html"))){throw new FileNotFoundException("Web 版が書き出されていません。",Folder);}
        this.Ratio=Ratio;
        this.Listener=Listen(out var Address);
        _=Serve(this.Listener,Folder);
        var Info=new ProcessStartInfo(Browser()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var Argument in new[]{"--headless=new","--no-first-run","--no-sandbox","--disable-extensions","--disable-background-networking","--disable-component-update","--disable-sync",
            "--remote-debugging-port=0","--enable-unsafe-webgpu","--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--use-gpu-in-tests","--user-data-dir="+this.Profile,"about:blank"}){
            Info.ArgumentList.Add(Argument);
        }
        this.Child=Process.Start(Info)!;
        this.Job.Add(this.Child);
        this.Child.OutputDataReceived+=static (_,_)=>{};
        this.Child.ErrorDataReceived+=static (_,_)=>{};
        this.Child.BeginOutputReadLine();
        this.Child.BeginErrorReadLine();
        try{
            this.Connect().GetAwaiter().GetResult();
            this.Send("Runtime.enable",[]);
            this.Send("Emulation.setDeviceMetricsOverride",new(){["width"]=(int)Math.Round(Width/Ratio),["height"]=(int)Math.Round(Height/Ratio),["deviceScaleFactor"]=Ratio,["mobile"]=false});
            this.Send("Page.navigate",new(){["url"]=Address});
        }catch{
            this.Dispose();
            throw;
        }
    }

    public byte[] Shot()=>Convert.FromBase64String((string)this.Send("Page.captureScreenshot",new(){["format"]="png"})["data"]!);
    /// <summary>描くフレームが確かに進むまで待つ。</summary>
    public void Rest()=>this.Ask("new Promise(Done=>{let Left=6;const Next=()=>{if(Left--)requestAnimationFrame(Next);else Done(1);};Next();})");
    public void Touch(int X,int Y){
        this.Send("Input.dispatchTouchEvent",new(){["type"]="touchStart",["touchPoints"]=new JsonArray(new JsonObject{["x"]=X/this.Ratio,["y"]=Y/this.Ratio})});
        this.Rest();
        this.Send("Input.dispatchTouchEvent",new(){["type"]="touchEnd",["touchPoints"]=new JsonArray()});
        this.Rest();
    }
    public void Click(int X,int Y){
        foreach(var Kind in new[]{"mouseMoved","mousePressed","mouseReleased"}){
            var Pressed=0;
            if(Kind=="mousePressed"){Pressed=1;}
            var Button="left";
            if(Kind=="mouseMoved"){Button="none";}
            this.Send("Input.dispatchMouseEvent",new(){["type"]=Kind,["x"]=X/this.Ratio,["y"]=Y/this.Ratio,["button"]=Button,["buttons"]=Pressed,["clickCount"]=1});
            this.Rest();
        }
    }
    public void Dispose(){
        if(!this.Child.HasExited){
            this.Child.Kill(true);
            this.Child.WaitForExit();
        }
        this.Child.Dispose();
        this.Job.Dispose();
        this.Socket.Dispose();
        ((IDisposable)this.Listener).Dispose();
        this.Limit.Dispose();
        // 終わった直後はファイルが放されていないことがある。残っても測定には影響しない。
        try{Directory.Delete(this.Profile,true);}catch(Exception Error) when(Error is IOException or UnauthorizedAccessException){}
    }

    private JsonNode? Ask(string Expression){
        var Reply=this.Send("Runtime.evaluate",new(){["expression"]=Expression,["awaitPromise"]=true});
        // 止まったゲームは、理由を画面に出す。
        var State=(string?)this.Send("Runtime.evaluate",new(){["expression"]="document.querySelector('output')?.textContent||''"})["result"]?["value"];
        if(!string.IsNullOrEmpty(State)&&!State.StartsWith("ゲームを読み込んで",StringComparison.Ordinal)){throw new InvalidOperationException("Web 版が動きません。"+State+"\n"+string.Join('\n',this.Said.TakeLast(6)));}
        return Reply["result"]?["value"];
    }
    private JsonNode Send(string Method,JsonObject Parameters)=>this.SendAsync(Method,Parameters).GetAwaiter().GetResult();
    private async Task<JsonNode> SendAsync(string Method,JsonObject Parameters){
        var Id=++this.Serial;
        await this.Socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(new JsonObject{["id"]=Id,["method"]=Method,["params"]=Parameters}.ToJsonString()),WebSocketMessageType.Text,true,this.Limit.Token);
        var Buffer=new byte[1<<16];
        while(true){
            using var Message=new MemoryStream();
            WebSocketReceiveResult Part;
            do{
                Part=await this.Socket.ReceiveAsync(Buffer,this.Limit.Token);
                Message.Write(Buffer,0,Part.Count);
            }while(!Part.EndOfMessage);
            var Reply=JsonNode.Parse(Message.ToArray())!;
            if((string?)Reply["method"]=="Runtime.exceptionThrown"){throw new InvalidOperationException("Web 版で例外が出ました。"+Reply["params"]!.ToJsonString());}
            if((string?)Reply["method"]=="Runtime.consoleAPICalled"){this.Said.AddRange(string.Join(' ',Reply["params"]!["args"]!.AsArray().Select(static Word=>Word!["value"]?.ToString()??Word["description"]?.ToString()??"")).Split('\n'));}
            if((int?)Reply["id"]!=Id){continue;}
            if(Reply["error"] is {} Error){throw new InvalidOperationException(Method+": "+Error.ToJsonString());}
            return Reply["result"]!;
        }
    }
    private async Task Connect(){
        var PortFile=Path.Combine(this.Profile,"DevToolsActivePort");
        string[] Lines=[];
        while(Lines.Length<2){
            await Task.Delay(200,this.Limit.Token);
            try{Lines=await File.ReadAllLinesAsync(PortFile,this.Limit.Token);}catch(IOException){}
        }
        using var Client=new HttpClient();
        while(true){
            var Pages=JsonNode.Parse(await Client.GetStringAsync($"http://127.0.0.1:{Lines[0]}/json/list",this.Limit.Token))!.AsArray();
            if(Pages.FirstOrDefault(static Page=>(string?)Page!["type"]=="page") is {} Found){
                await this.Socket.ConnectAsync(new((string)Found["webSocketDebuggerUrl"]!),this.Limit.Token);
                return;
            }
            await Task.Delay(200,this.Limit.Token);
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
            Address=string.Create(CultureInfo.InvariantCulture,$"http://localhost:{Random.Shared.Next(20000,60000)}/");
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
}
