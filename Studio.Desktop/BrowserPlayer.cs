using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>ブラウザーの中だけでの「実行」。中身は wwwroot/studio-play.js。</summary>
internal static partial class BrowserPlayer{
    private static Task? Ready;

    private static Task Initialize()=>Ready??=Import();
    private static async Task Import(){
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException(T("ブラウザーで動かしてください。","Run this in a browser.","Ejecútelo en un navegador.","请在浏览器中运行。","브라우저에서 실행하세요."));}
        using var Page=JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        using var Module=await JSHost.ImportAsync("aigeStudioPlay",new Uri(BaseUri,"studio-play.js").AbsoluteUri);
    }

    /// <summary>ブラウザーで動かす準備ができているプロジェクトの名前。</summary>
    internal static async Task<string[]> Projects(){
        await Initialize();
        using var Data=JsonDocument.Parse(await Runnable());
        return Data.RootElement.EnumerateArray().Select(Name=>Name.GetString()!).ToArray();
    }
    /// <summary>今のファイルから、動かす版を用意する。返す JSON の形は studio-play.js の prepare を見る。</summary>
    internal static async Task<JsonElement> Prepare(string Project,Action<string,int> Progress){
        await Initialize();
        using var Data=JsonDocument.Parse(await PrepareRun(Project,Progress));
        return Data.RootElement.Clone();
    }
    /// <param name="Notify">種類（shown か log）、文、ゲームが止まったか。</param>
    internal static Task Start(string Project,string Run,Action<string,string,bool> Notify)=>StartRun(Project,Run,Notify);

    [JSImport("runnable","aigeStudioPlay")]
    private static partial Task<string> Runnable();
    [JSImport("prepare","aigeStudioPlay")]
    private static partial Task<string> PrepareRun(string Project,[JSMarshalAs<JSType.Function<JSType.String,JSType.Number>>] Action<string,int> Notify);
    [JSImport("start","aigeStudioPlay")]
    private static partial Task StartRun(string Project,string Run,[JSMarshalAs<JSType.Function<JSType.String,JSType.String,JSType.Boolean>>] Action<string,string,bool> Notify);
    [JSImport("place","aigeStudioPlay")]
    internal static partial void Place(double Left,double Top,double Width,double Height);
    [JSImport("stop","aigeStudioPlay")]
    internal static partial void Stop();
    [JSImport("cancel","aigeStudioPlay")]
    internal static partial void Cancel(string Project);
}
