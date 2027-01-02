using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal sealed class BrowserGamePreview(WebApplication Host,string Url,PhysicalFileProvider Files,BrowserLivePages? Live):IAsyncDisposable{
    internal string Url{get;}=Url;
    /// <summary>編集中の版を配るときの、開いているページとのやり取り。配布用の形をそのまま配るときは null。</summary>
    internal BrowserLivePages? Live{get;}=Live;

    /// <param name="Live">編集中の版を配るなら、そのやり取り。</param>
    internal static async Task<BrowserGamePreview> Start(string Root,CancellationToken Token,bool ServeStudio=false,int Port=0,BrowserLivePages? Live=null){
        if(!File.Exists(Path.Combine(Root,"index.html"))){throw new FileNotFoundException(T("発行したブラウザー版の index.html が見つかりません。","index.html of the published browser version was not found.","No se encontró el index.html de la versión publicada para navegador.","找不到已发布浏览器版的 index.html。","발행한 브라우저 버전의 index.html을 찾을 수 없습니다."),Root);}
        var Files=new PhysicalFileProvider(Root);
        WebApplication? Host=null;
        try{
            var Types=new FileExtensionContentTypeProvider();
            Types.Mappings[".wasm"]="application/wasm";
            Types.Mappings[".mjs"]="text/javascript";
            Types.Mappings[".wgsl"]="text/plain";
            var Builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[],ContentRootPath=Root});
            Builder.WebHost.ConfigureKestrel(Server=>Server.Listen(IPAddress.Loopback,Port));
            Builder.Services.Configure<HostOptions>(Options=>Options.ShutdownTimeout=TimeSpan.FromSeconds(2));
            Host=Builder.Build();
            if(ServeStudio){BrowserStudioAi.Map(Host);}
            Live?.Map(Host,Root);
            Host.UseDefaultFiles(new DefaultFilesOptions{FileProvider=Files});
            Host.UseStaticFiles(new StaticFileOptions{
                FileProvider=Files,ContentTypeProvider=Types,ServeUnknownFileTypes=true,
                // 編集中は同じ土台を何度も読むので、変わっていないことだけを確かめて使い回させる。
                OnPrepareResponse=Response=>Response.Context.Response.Headers["Cache-Control"]=Live==null?"no-store":"no-cache"
            });
            await Host.StartAsync(Token);
            return new(Host,Host.Urls.Single(),Files,Live);
        }catch{
            if(Host!=null){await Host.DisposeAsync();}
            Files.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync(){
        try{await Host.StopAsync().ConfigureAwait(false);}
        finally{
            await Host.DisposeAsync().ConfigureAwait(false);
            Files.Dispose();
        }
    }
}
