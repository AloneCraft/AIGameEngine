using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Http;
namespace AIGameEngine.Studio;
internal sealed class BrowserGamePreview(WebApplication Host,string Url,PhysicalFileProvider Files,BrowserStudioPlaytest?Playtest):IAsyncDisposable{
    internal string Url{get;}=Url;
    internal static async Task<BrowserGamePreview>Start(string Root,CancellationToken Token,bool ServeStudio=false,int Port=0,string?ProjectPath=null){
        if(!File.Exists(Path.Combine(Root,"index.html"))){throw new FileNotFoundException("発行したブラウザー版の index.html が見つかりません。",Root);}
        var Files=new PhysicalFileProvider(Root);
        WebApplication?Host=null;
        BrowserStudioPlaytest?Playtest=null;
        try{
            var Types=new FileExtensionContentTypeProvider();
            Types.Mappings[".wasm"]="application/wasm";
            Types.Mappings[".mjs"]="text/javascript";
            Types.Mappings[".wgsl"]="text/plain";
            var Builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[],ContentRootPath=Root});
            Builder.WebHost.ConfigureKestrel(Server=>Server.Listen(IPAddress.Loopback,Port));
            Builder.Services.Configure<HostOptions>(Options=>Options.ShutdownTimeout=TimeSpan.FromSeconds(2));
            Host=Builder.Build();
            if(ServeStudio){
                BrowserStudioAi.Map(Host);
                Playtest=new(Host);
            }
            void UseFiles(IApplicationBuilder App){
                App.UseDefaultFiles(new DefaultFilesOptions{FileProvider=Files});
                App.UseStaticFiles(new StaticFileOptions{
                    FileProvider=Files,ContentTypeProvider=Types,ServeUnknownFileTypes=true,
                    OnPrepareResponse=Response=>Response.Context.Response.Headers["Cache-Control"]="no-store"
                });
            }
            if(ProjectPath==null){UseFiles(Host);}else{
                Host.Use(async(Context,Next)=>{
                    if(Context.Request.Host.Host!="127.0.0.1"){Context.Response.StatusCode=404;return;}
                    await Next(Context);
                });
                Host.Map(new PathString(ProjectPath),UseFiles);
            }
            await Host.StartAsync(Token);
            string 前の値=Host.Urls.Single();
            string 選んだ値;
            if(ProjectPath==null){
                選んだ値="";
            }else{
                選んだ値=ProjectPath+"/";
            }
            var Url=前の値+選んだ値;
            return new(Host,Url,Files,Playtest);
        }catch{
            if(Host!=null){await Host.DisposeAsync();}
            if(Playtest!=null){await Playtest.DisposeAsync();}
            Files.Dispose();
            throw;
        }
    }
    public async ValueTask DisposeAsync(){
        try{await Host.StopAsync().ConfigureAwait(false);}finally{
            try{await Host.DisposeAsync().ConfigureAwait(false);}finally{
                try{if(Playtest!=null){await Playtest.DisposeAsync().ConfigureAwait(false);}}finally{Files.Dispose();}
            }
        }
    }
}
