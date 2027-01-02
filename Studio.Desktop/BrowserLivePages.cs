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
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 編集中のゲームを、開いているブラウザーのページへ配る。土台のファイルはそのまま使い、ゲームの dll だけをメモリから渡す。
/// 新しい版になったら、開いているページを読み直させる。前の版の記憶は、ページの読み直しですべて消える。
/// </summary>
/// <param name="Name">ゲームの dll の名前。拡張子は付けない。</param>
internal sealed class BrowserLivePages(string Name){
    private const string Folder="/aige-live";
    private const int LogLimit=64*1024;
    /// <summary>ゲームより先に動かし、読み直しの合図を待ち、ゲームの誤りを Studio へ送る。</summary>
    private const string Script="""
        <script>
        new EventSource("./aige-live/version?v={VERSION}").onmessage=()=>location.reload();
        (()=>{
            const text=part=>part?.stack?(part.stack.includes(part.message)?part.stack:String(part)+"\n"+part.stack):String(part);
            // 例外が付いていれば、ゲームが止まった。文だけなら、動いているゲームが書いた注意。
            const send=(stopped,...parts)=>fetch(`./aige-live/log?v={VERSION}&stopped=${stopped?1:0}`,{method:"POST",body:parts.map(text).join(" ")}).catch(()=>{});
            const print=console.error;
            console.error=(...parts)=>{print(...parts);send(parts.some(part=>part?.stack),...parts);};
            addEventListener("error",event=>send(true,event.error??event.message));
            addEventListener("unhandledrejection",event=>send(true,event.reason));
        })();
        </script>
        """;
    /// <summary>つながっているページと、その版。</summary>
    private readonly ConcurrentDictionary<Channel<bool>,int> Open=new();
    private byte[]? Assembly;
    /// <summary>何番目の版か。ページに書いておき、前の版のページからの知らせを見分ける。</summary>
    private int Version;
    /// <summary>この時刻までは、開いたか読み直させたページが、つながるのを待つ。</summary>
    private long ComingUntil;
    /// <summary>つながったページの、いちばん新しい版。</summary>
    private int Newest;
    /// <summary>これより前の版のページは、応答しないので数えない。</summary>
    private int Lost;
    /// <summary>開いたか読み直させたページを、あとどれだけ待つか。待っていなければ 0 以下。</summary>
    internal TimeSpan Coming=>TimeSpan.FromMilliseconds(Volatile.Read(ref this.ComingUntil)-Environment.TickCount64);
    private bool IsOpen=>this.Open.Values.Any(Page=>Page>=Volatile.Read(ref this.Lost));
    /// <summary>ページで起きた誤りと、動いているゲームが書いた注意。ゲームが止まったなら 2 つ目が真。裏のスレッドから届く。</summary>
    internal event Action<string,bool>? Wrote;

    /// <summary>次に読むページから、この版を配る。null なら、土台の dll がそのまま今の版。</summary>
    internal void Set(LiveAssembly? Code){
        Volatile.Write(ref this.Assembly,Code?.Assembly);
        Interlocked.Increment(ref this.Version);
    }
    /// <summary>ページを開いた。ブラウザーの起動に時間がかかっても、その間に 2 枚目を開かない。</summary>
    internal void Expect()=>Volatile.Write(ref this.ComingUntil,Environment.TickCount64+(long)OpeningTime.TotalMilliseconds);
    private static readonly TimeSpan OpeningTime=TimeSpan.FromSeconds(15);
    /// <summary>開いているページを、今の版で読み直させる。まだつながっていないページは、つながったときに版を比べる。つながったページがなければ偽。</summary>
    internal bool Reload(){
        if(!this.IsOpen){return false;}
        this.Expect();
        foreach(var Page in this.Open.Keys){Page.Writer.TryWrite(true);}
        return true;
    }
    /// <summary>今の版のページが、つながるのを待つ。時間までにつながらなければ偽。</summary>
    internal async Task<bool> Arrives(TimeSpan Limit,CancellationToken Token){
        for(var End=Environment.TickCount64+(long)Limit.TotalMilliseconds;Volatile.Read(ref this.Newest)!=Volatile.Read(ref this.Version);){
            if(Environment.TickCount64>=End){return false;}
            await Task.Delay(50,Token);
        }
        return true;
    }
    /// <summary>開けなかったか、応答しない。次の「実行」では、新しいページを開く。</summary>
    internal void GiveUp(){
        Volatile.Write(ref this.Lost,Volatile.Read(ref this.Version));
        Volatile.Write(ref this.ComingUntil,0);
    }

    internal void Map(WebApplication Host,string Root){
        var Stopping=Host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var Files=Path.Combine(Root,"_framework");
        Host.Use(async(Context,Next)=>{
            var Request=Context.Request;
            var PathName=Request.Path.Value??"";
            // 名前だけをこの PC に向けた、ほかのサイトには渡さない。
            if(Request.Host.Host is not ("127.0.0.1" or "localhost")){Context.Response.StatusCode=StatusCodes.Status403Forbidden;return;}
            _=int.TryParse(Request.Query["v"],System.Globalization.CultureInfo.InvariantCulture,out var From);
            var Same=From==Volatile.Read(ref this.Version);
            if(HttpMethods.IsPost(Request.Method)&&PathName==Folder+"/log"){
                // ほかのサイトのページからは受け取らない。
                if(Request.Headers.Origin!=$"{Request.Scheme}://{Request.Host}"){Context.Response.StatusCode=StatusCodes.Status403Forbidden;return;}
                var Text=await ReadText(Request.Body,Context.RequestAborted);
                if(Same){this.Wrote?.Invoke(Text,Request.Query["stopped"]=="1");}
                Context.Response.StatusCode=StatusCodes.Status204NoContent;
                return;
            }
            if(!HttpMethods.IsGet(Request.Method)){await Next(Context);return;}
            switch(PathName){
                case Folder+"/version":
                    using(var Either=CancellationTokenSource.CreateLinkedTokenSource(Context.RequestAborted,Stopping)){await this.Wait(Context.Response,From,Same,Either.Token);}
                    return;
                case "/" or "/index.html":
                    var Page=await File.ReadAllTextAsync(Path.Combine(Root,"index.html"),Context.RequestAborted);
                    // 目印は最初の script。なければ末尾に置く。
                    var At=Page.IndexOf("<script",StringComparison.OrdinalIgnoreCase);
                    await Send(Context,"text/html; charset=utf-8",Encoding.UTF8.GetBytes(Page.Insert(At<0?Page.Length:At,Script.Replace("{VERSION}",Volatile.Read(ref this.Version).ToString(System.Globalization.CultureInfo.InvariantCulture),StringComparison.Ordinal))));
                    return;
            }
            if(Volatile.Read(ref this.Assembly) is not {} Code){await Next(Context);return;}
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
        if(!Found.Success){throw new InvalidDataException(T("発行したブラウザー版の一覧に、ゲームの dll がありません。","The file list of the published browser version has no game dll.","La lista de la versión publicada para navegador no contiene el dll del juego.","已发布浏览器版的清单中没有游戏 dll。","발행한 브라우저 버전의 목록에 게임 dll이 없습니다."));}
        return string.Concat(Start.AsSpan(0,Found.Index),Found.Groups[1].Value,"sha256-"+Convert.ToBase64String(SHA256.HashData(Code)),Start.AsSpan(Found.Index+Found.Length));
    }
    private static async Task Send(HttpContext Context,string Type,byte[] Body){
        Context.Response.ContentType=Type;
        Context.Response.ContentLength=Body.Length;
        Context.Response.Headers.CacheControl="no-store";
        await Context.Response.Body.WriteAsync(Body,Context.RequestAborted);
    }
    /// <param name="From">ページの版。</param>
    /// <param name="Same">今の版のページか。前の版なら、すぐに読み直させる。</param>
    private async Task Wait(HttpResponse To,int From,bool Same,CancellationToken Token){
        var Page=Channel.CreateBounded<bool>(1);
        if(!Same){Page.Writer.TryWrite(true);}
        To.ContentType="text/event-stream";
        To.Headers.CacheControl="no-store";
        this.Open[Page]=From;
        if(Same){
            Volatile.Write(ref this.ComingUntil,0);
            Volatile.Write(ref this.Newest,From);
        }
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
