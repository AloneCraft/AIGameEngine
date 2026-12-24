using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using AIGameEngine.Authoring;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AIGameEngine.Studio;

/// <summary>
/// 編集中のゲームを、開いているブラウザーのページへ配る。土台のファイルはそのまま使い、ゲームの dll だけをメモリから渡す。
/// 新しい版になったら、開いているページを読み直させる。前の版の記憶は、ページの読み直しですべて消える。
/// </summary>
/// <param name="Name">ゲームの dll の名前。拡張子は付けない。</param>
internal sealed class BrowserLivePages(string Name) {
    private const string Folder="/aige-live";
    private const int LogLimit=64*1024;
    /// <summary>ゲームより先に動かし、読み直しの合図を待ち、ゲームの誤りを Studio へ送る。</summary>
    private const string Script="""
        <script>
        new EventSource("./aige-live/version").onmessage=()=>location.reload();
        (()=>{
            const send=(...parts)=>fetch("./aige-live/log",{method:"POST",body:parts.map(part=>part?.stack??String(part)).join(" ")}).catch(()=>{});
            const print=console.error;
            console.error=(...parts)=>{print(...parts);send(...parts);};
            addEventListener("error",event=>send(event.error??event.message));
            addEventListener("unhandledrejection",event=>send(event.reason));
        })();
        </script>
        """;
    private readonly ConcurrentDictionary<Channel<bool>,bool> Open=new();
    private byte[]? Assembly;
    /// <summary>開いているページの数。</summary>
    internal int Count=>this.Open.Count;
    /// <summary>ページで起きた誤り。裏のスレッドから届く。</summary>
    internal event Action<string>? Failed;

    /// <summary>次に読むページから、この版を配る。null なら、土台の dll がそのまま今の版。</summary>
    internal void Set(LiveAssembly? Code)=>Volatile.Write(ref this.Assembly,Code?.Assembly);
    internal void Reload(){
        foreach(var Page in this.Open.Keys){Page.Writer.TryWrite(true);}
    }

    internal void Map(WebApplication Host,string Root){
        var Stopping=Host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var Files=Path.Combine(Root,"_framework");
        Host.Use(async(Context,Next)=>{
            var Request=Context.Request;
            var PathName=Request.Path.Value??"";
            if(HttpMethods.IsPost(Request.Method)&&PathName==Folder+"/log"){
                // ほかのサイトのページからは受け取らない。
                if(Request.Headers.Origin!=$"{Request.Scheme}://{Request.Host}"){Context.Response.StatusCode=StatusCodes.Status403Forbidden;return;}
                this.Failed?.Invoke(await ReadText(Request.Body,Context.RequestAborted));
                Context.Response.StatusCode=StatusCodes.Status204NoContent;
                return;
            }
            if(!HttpMethods.IsGet(Request.Method)){await Next(Context);return;}
            switch(PathName){
                case Folder+"/version":
                    using(var Either=CancellationTokenSource.CreateLinkedTokenSource(Context.RequestAborted,Stopping)){await this.Wait(Context.Response,Either.Token);}
                    return;
                case "/" or "/index.html":
                    var Page=await File.ReadAllTextAsync(Path.Combine(Root,"index.html"),Context.RequestAborted);
                    // 目印は最初の script。なければ末尾に置く。
                    var At=Page.IndexOf("<script",StringComparison.OrdinalIgnoreCase);
                    await Send(Context,"text/html; charset=utf-8",Encoding.UTF8.GetBytes(Page.Insert(At<0?Page.Length:At,Script)));
                    return;
            }
            if(Volatile.Read(ref this.Assembly) is not { } Code){await Next(Context);return;}
            if(PathName==$"/_framework/{Name}.dll"){await Send(Context,"application/octet-stream",Code);}
            else if(PathName=="/_framework/dotnet.js"){
                // 読み込む側は、dll の中身をこの一覧の印と比べる。
                var Start=await File.ReadAllTextAsync(Path.Combine(Files,"dotnet.js"),Context.RequestAborted);
                await Send(Context,"text/javascript",Encoding.UTF8.GetBytes(WithHash(Start,Name,Code)));
            }else{await Next(Context);}
        });
    }
    internal static string WithHash(string Start,string Name,byte[] Code){
        var Found=Regex.Match(Start,$$"""("name":\s*"{{Regex.Escape(Name)}}\.dll",\s*"hash":\s*")[^"]+""");
        if(!Found.Success){throw new InvalidDataException("発行したブラウザー版の一覧に、ゲームの dll がありません。");}
        return string.Concat(Start.AsSpan(0,Found.Index),Found.Groups[1].Value,"sha256-"+Convert.ToBase64String(SHA256.HashData(Code)),Start.AsSpan(Found.Index+Found.Length));
    }
    private static async Task Send(HttpContext Context,string Type,byte[] Body){
        Context.Response.ContentType=Type;
        Context.Response.ContentLength=Body.Length;
        Context.Response.Headers.CacheControl="no-store";
        await Context.Response.Body.WriteAsync(Body,Context.RequestAborted);
    }
    private async Task Wait(HttpResponse To,CancellationToken Token){
        var Page=Channel.CreateBounded<bool>(1);
        To.ContentType="text/event-stream";
        To.Headers.CacheControl="no-store";
        this.Open[Page]=true;
        try{
            await To.WriteAsync(": \n\n",Token);
            await To.Body.FlushAsync(Token);
            await foreach(var _ in Page.Reader.ReadAllAsync(Token)){
                await To.WriteAsync("data: \n\n",Token);
                await To.Body.FlushAsync(Token);
            }
        }catch(OperationCanceledException){
            // ページが閉じたか、配るのをやめた。
        }finally{this.Open.TryRemove(Page,out _);}
    }
    private static async Task<string> ReadText(Stream From,CancellationToken Token){
        var Bytes=new byte[LogLimit];
        return Encoding.UTF8.GetString(Bytes,0,await From.ReadAtLeastAsync(Bytes,Bytes.Length,throwOnEndOfStream:false,Token));
    }
}
