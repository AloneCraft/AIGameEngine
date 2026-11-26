using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace AIGameEngine.Studio;

internal sealed class BrowserGamePreview(WebApplication Host,string Url,PhysicalFileProvider Files):IAsyncDisposable {
    internal string Url{get;}=Url;

    internal static async Task<BrowserGamePreview> Start(string Root,CancellationToken Token,bool ServeStudio=false,int Port=0){
        if(!File.Exists(Path.Combine(Root,"index.html"))){throw new FileNotFoundException("発行したブラウザー版の index.html が見つかりません。",Root);}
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
            Host.UseDefaultFiles(new DefaultFilesOptions{FileProvider=Files});
            Host.UseStaticFiles(new StaticFileOptions{
                FileProvider=Files,ContentTypeProvider=Types,ServeUnknownFileTypes=true,
                OnPrepareResponse=Response=>Response.Context.Response.Headers["Cache-Control"]="no-store"
            });
            await Host.StartAsync(Token);
            return new(Host,Host.Urls.Single(),Files);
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
