using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using AIGameEngine.Authoring;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
namespace AIGameEngine.Studio;
internal sealed class BrowserStudioPlaytest:IAsyncDisposable{
    private const string Endpoint="/.aige/studio/playtest";
    private const int PreviewPort=5129;
    private const long ArchiveLimit=4L*1024*1024*1024-1;
    private readonly SemaphoreSlim Active=new(1);
    private readonly CancellationToken Shutdown;
    private readonly ILogger Logger;
    private Run?Current;
    private sealed record Run(BrowserGamePreview Preview,string Directory,string Root,string ProjectPath);
    internal BrowserStudioPlaytest(WebApplication Host){
        this.Shutdown=Host.Lifetime.ApplicationStopping;
        this.Logger=Host.Logger;
        Host.MapMethods(Endpoint,[HttpMethods.Head],(Delegate)CheckAvailability);
        Host.MapPost(Endpoint,(Delegate)this.Publish);
    }
    private static bool IsLocalStudio(HttpContext Context){
        Context.Response.Headers.CacheControl="no-store";
        return Context.Request.Host.Host=="127.0.0.1"&&Context.Request.Headers["X-Aige-Studio"]=="playtest";
    }
    private static IResult CheckAvailability(HttpContext Context){
        if(!IsLocalStudio(Context)){
            return Results.StatusCode(403);
        }else if(OperatingSystem.IsWindows()){
            return Results.NoContent();
        }else{
            return Results.StatusCode(503);
        }
    }
    private async Task<IResult>Publish(HttpContext Context){
        var Request=Context.Request;
        if(!IsLocalStudio(Context)||Request.Headers.Origin.ToString()!=$"http://{Request.Host}"){return Results.StatusCode(403);}
        if(!OperatingSystem.IsWindows()){return Results.StatusCode(503);}
        var Target=Request.Query["target"].ToString();
        if(Target is not(""or"android"or"android-vulkan")){return Results.BadRequest(new{message="実行先には WebGPU、Android または Android · Vulkan を選んでください。"});}
        if(Request.ContentType!="application/zip"){return Results.StatusCode(415);}
        if(Request.ContentLength is not(>0 and<=ArchiveLimit)){return Results.BadRequest(new{message="実行用 ZIP は 4 GiB 未満にしてください。"});}
        if(Context.Features.Get<IHttpMaxRequestBodySizeFeature>()is{IsReadOnly:false}Size){Size.MaxRequestBodySize=ArchiveLimit;}
        using var Linked=CancellationTokenSource.CreateLinkedTokenSource(Context.RequestAborted,this.Shutdown);
        var Token=Linked.Token;
        if(!await this.Active.WaitAsync(0,Token)){return Results.StatusCode(429);}
        string?Temp=null;
        try{
            Temp=Directory.CreateTempSubdirectory("aige-studio-playtest-").FullName;
            var Options=WorkspaceOptions.Parse([])with{Games=Path.Combine(Temp,"Games")};
            var Workspace=Options.Open();
            GameInfo Game;
            await using(var Archive=new FileStream(Path.Combine(Temp,"project.zip"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,
                bufferSize:65536,FileOptions.Asynchronous|FileOptions.DeleteOnClose)){
                await Request.Body.CopyToAsync(Archive,Token);
                Archive.Position=0;
                Game=Workspace.ImportArchive(Archive,Token);
            }
            var Output=Path.Combine(Temp,"publish");
            bool Android=Target is"android"or"android-vulkan";
            BuildResult Result;
            if(Android){
                Result=await Workspace.DeployAndroid(Game.Name,Token,Aot:false,Vulkan:Target=="android-vulkan");
            }else{
                Result=await Workspace.PublishBrowserPreview(Game.Name,Output,Token);
            }
            if(Result.ExitCode!=0){
                var ProjectDirectory=Path.TrimEndingDirectorySeparator(Workspace.GameDirectory(Game.Name));
                var OutputLog=Result.Output.Replace(ProjectDirectory+"\\","",StringComparison.OrdinalIgnoreCase)
                    .Replace(ProjectDirectory.Replace('\\','/')+"/","",StringComparison.OrdinalIgnoreCase);
                return Results.UnprocessableEntity(new{message=OutputLog[Math.Max(0,OutputLog.Length-16000)..]});
            }
            if(Android){return Results.Ok(new{launched=true});}
            var Root=Path.Combine(Output,"wwwroot");
            if(!File.Exists(Path.Combine(Root,"index.html"))){throw new FileNotFoundException("発行したブラウザー版の index.html が見つかりません。");}
            Token.ThrowIfCancellationRequested();
            var ProjectPath="/.aige/preview/"+Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Game.Name)));
            var Preview=await this.ReplacePreview(Temp,Root,ProjectPath);
            Temp=null;
            return Results.Ok(new{url=Preview.Url});
        }catch(Exception Error)when(Error is IOException or InvalidDataException or JsonException or ArgumentException){
            return Results.BadRequest(new{message=Error.Message});
        }finally{
            try{if(Temp!=null){Directory.Delete(Temp,recursive:true);}}finally{this.Active.Release();}
        }
    }
    private async Task<BrowserGamePreview>ReplacePreview(string DirectoryName,string Root,string ProjectPath){
        var Previous=this.Current;
        this.Current=null;
        if(Previous!=null){await Previous.Preview.DisposeAsync();}
        BrowserGamePreview Preview;
        try{
            Preview=await BrowserGamePreview.Start(Root,this.Shutdown,Port:PreviewPort,ProjectPath:ProjectPath);
        }catch{
            if(Previous!=null&&!this.Shutdown.IsCancellationRequested){
                try{
                    var Restored=await BrowserGamePreview.Start(Previous.Root,this.Shutdown,Port:PreviewPort,ProjectPath:Previous.ProjectPath);
                    this.Current=Previous with{Preview=Restored};
                }catch(Exception Error){
                    this.Logger.LogWarning(Error,"前の WebGPU プレビューを再開できませんでした。");
                    this.DeletePreviewFiles(Previous.Directory);
                }
            }else if(Previous!=null){this.DeletePreviewFiles(Previous.Directory);}
            throw;
        }
        this.Current=new Run(Preview,DirectoryName,Root,ProjectPath);
        if(Previous!=null){this.DeletePreviewFiles(Previous.Directory);}
        return Preview;
    }
    private void DeletePreviewFiles(string Folder){
        try{Directory.Delete(Folder,recursive:true);}catch(IOException Error){this.Logger.LogWarning(Error,"前の WebGPU プレビューを削除できませんでした。");}catch(UnauthorizedAccessException Error){this.Logger.LogWarning(Error,"前の WebGPU プレビューを削除できませんでした。");}
    }
    public async ValueTask DisposeAsync(){
        await this.Active.WaitAsync();
        try{if(this.Current!=null){await DisposeRun(this.Current);}}finally{this.Active.Dispose();}
    }
    private static async Task DisposeRun(Run Value){
        try{await Value.Preview.DisposeAsync();}finally{Directory.Delete(Value.Directory,recursive:true);}
    }
}
