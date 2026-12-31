using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using AIGameEngine.Runtime.Browser;

namespace AIGameEngine.Effects.Tests;

/// <summary>製品の <see cref="BrowserEffects"/> が書いた列を、製品の <c>effects.js</c> と <c>effects.wgsl</c> で、画面を出さないブラウザーに流す。</summary>
internal static class BrowserScreen{
    /// <summary>同時に動かすブラウザーの数。1 つがおよそ 1 コアと数百 MB を使い、起動だけで数秒かかる。</summary>
    private static readonly SemaphoreSlim Gate=new(Math.Clamp(Environment.ProcessorCount/4,2,6));

    internal static PortableAnswer Run(PortableScene Scene,(EffectBatch?Batch,EffectView View)[]Frames){
        var Effects=new BrowserEffects();
        var Words=new ArrayBufferWriter<uint>();
        foreach(var (Batch,View) in Frames){
            var Frame=Effects.Write(Batch,in View).Span;
            Words.Write([(uint)Frame.Length]);
            Words.Write(Frame);
        }
        var Texts=new List<string>();
        for(var Number=0;Number<Effects.TextCount;Number++){Texts.Add(Effects.TextOf(Number));}
        var Given=JsonSerializer.SerializeToUtf8Bytes(new{side=Scene.Side,color=new[]{Scene.Color.X,Scene.Color.Y,Scene.Color.Z},depths=new[]{Scene.DepthAt(0),Scene.DepthAt(Scene.Side-1)},texts=Texts});
        Gate.Wait();
        try{
            var Bytes=Ask(new(){["/scene.json"]=Given,["/frames.bin"]=MemoryMarshal.AsBytes(Words.WrittenSpan).ToArray(),["/index.html"]=Resource("effects.html"),["/effects.js"]=Resource("effects.js"),["/effects.wgsl"]=Resource("effects.wgsl")}).GetAwaiter().GetResult();
            return Parse(Bytes,Scene.Side);
        }finally{
            Gate.Release();
        }
    }
    private static byte[]Resource(string Name){
        using var From=typeof(BrowserScreen).Assembly.GetManifestResourceStream(Name)!;
        var Bytes=new byte[From.Length];
        From.ReadExactly(Bytes);
        return Bytes;
    }
    private static PortableAnswer Parse(byte[]Bytes,int Side){
        if(BitConverter.ToUInt32(Bytes)!=0u){throw new InvalidOperationException("ブラウザーで動きません。"+System.Text.Encoding.UTF8.GetString(Bytes.AsSpan(4)));}
        var Words=MemoryMarshal.Cast<byte,uint>(Bytes).ToArray();
        var At=2;
        uint[]Next(){
            var Count=(int)Words[At++];
            At+=Count;
            return Words[(At-Count)..At];
        }
        var Shown=new PortableShown[Words[1]];
        for(var Index=0;Index<Shown.Length;Index++){Shown[Index]=new(Next(),Next(),Next());}
        var Halves=MemoryMarshal.Cast<uint,Half>(Next()).ToArray();
        var Row=Halves.Length/Side;
        float Read(int Index,int Channel)=>(float)Halves[Index/Side*Row+Index%Side*4+Channel];
        float Decode(int Index,int Channel)=>(MathF.Pow(2f,Read(Index,Channel))-1f)/256f;
        return new(Shown,[..Enumerable.Range(0,Side*Side).Select(Index=>new Vector4(Decode(Index,0),Decode(Index,1),Decode(Index,2),Read(Index,3)))]);
    }
    private static async Task<byte[]>Ask(Dictionary<string,byte[]>Files){
        using var Limit=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var (Listener,Address)=Listen();
        using var Closing=Listener;
        var Profile=Directory.CreateTempSubdirectory("aige-effects-").FullName;
        var Info=new ProcessStartInfo(BrowserFiles.Program){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var Argument in new[]{"--headless=new","--no-first-run","--disable-extensions","--disable-background-networking","--disable-sync","--disable-component-update","--no-sandbox",
            "--enable-unsafe-webgpu","--enable-unsafe-swiftshader","--use-webgpu-adapter=swiftshader","--use-gpu-in-tests","--user-data-dir="+Profile,Address}){
            Info.ArgumentList.Add(Argument);
        }
        using var Child=Process.Start(Info)!;
        Child.OutputDataReceived+=static (_,_)=>{};
        Child.ErrorDataReceived+=static (_,_)=>{};
        Child.BeginOutputReadLine();
        Child.BeginErrorReadLine();
        try{
            while(true){
                var Request=await Listener.GetContextAsync().WaitAsync(Limit.Token);
                using var Response=Request.Response;
                var Name=Request.Request.Url!.AbsolutePath;
                if(Name=="/answer"){
                    var Answer=new MemoryStream();
                    await Request.Request.InputStream.CopyToAsync(Answer,Limit.Token);
                    return Answer.ToArray();
                }
                if(Name=="/"){Name="/index.html";}
                if(!Files.TryGetValue(Name,out var Bytes)){
                    Response.StatusCode=404;
                    continue;
                }
                Response.ContentType=Path.GetExtension(Name) switch{".html"=>"text/html",".js"=>"text/javascript",".json"=>"application/json",_=>"application/octet-stream"};
                await Response.OutputStream.WriteAsync(Bytes,Limit.Token);
            }
        }finally{
            Child.Kill(true);
            await Child.WaitForExitAsync();
            // 終わった直後は、ファイルが放されていないことがある。残っても試験には影響しない。
            try{Directory.Delete(Profile,true);}catch(Exception Error) when(Error is IOException or UnauthorizedAccessException){}
        }
    }
    private static (HttpListener Listener,string Address)Listen(){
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
}
