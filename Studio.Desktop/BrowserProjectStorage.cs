using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal static partial class BrowserProjectStorage{
    internal static async Task Initialize(){
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException(T("ブラウザーで作業フォルダーを開いてください。","Open the work folder in a browser.","Abra la carpeta de trabajo en un navegador.","请在浏览器中打开工作文件夹。","브라우저에서 작업 폴더를 여세요."));}
        using var Page=JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        using var Module=await JSHost.ImportAsync("aigeStudioStorage",new Uri(BaseUri,"studio-storage.js").AbsoluteUri);
    }

    internal static async Task<string[]> List(){
        using var Data=JsonDocument.Parse(await ListFiles());
        return Data.RootElement.EnumerateArray().Select(Path=>Path.GetString()!).ToArray();
    }

    internal static async Task<Document> Read(string Path){
        using var Data=JsonDocument.Parse(await ReadText(Path));
        var Value=Data.RootElement;
        return new(Path,Value.GetProperty("text").GetString()!,Value.GetProperty("revision").GetString()!);
    }

    internal static async Task<Document> Save(string Path,string Text,string? Revision){
        return new(Path,Text,await SaveText(Path,Text,Revision));
    }

    internal static async Task<(string Name,string Text)?> Pick(){
        var Selected=await PickTextFile();
        if(Selected==null){return null;}
        using var Data=JsonDocument.Parse(Selected);
        var Value=Data.RootElement;
        return (Value.GetProperty("name").GetString()!,Value.GetProperty("text").GetString()!);
    }

    internal static async Task<(int Added,int Existing,int Skipped)?> ImportProjectFolder(){
        var Result=await ImportFolder();
        if(Result==null){return null;}
        using var Data=JsonDocument.Parse(Result);
        var Summary=Data.RootElement;
        return (Summary.GetProperty("added").GetInt32(),Summary.GetProperty("existing").GetInt32(),Summary.GetProperty("skipped").GetInt32());
    }

    internal static async Task<byte[]?> ReadModel(string Path){
        using var Asset=await ReadGlb(Path);
        return Asset!=null?GlbBytes(Asset):null;
    }

    internal static Task<bool> Export(string Project,Action<int> Progress)=>ExportProject(Project,Progress);

    [JSImport("askBeforeLeaving","aigeStudioStorage")]
    internal static partial void AskBeforeLeaving(bool Ask);
    [JSImport("listFiles","aigeStudioStorage")]
    private static partial Task<string> ListFiles();
    [JSImport("readText","aigeStudioStorage")]
    private static partial Task<string> ReadText(string Path);
    [JSImport("saveText","aigeStudioStorage")]
    private static partial Task<string> SaveText(string Path,string Text,string? ExpectedRevision);
    [JSImport("pickTextFile","aigeStudioStorage")]
    private static partial Task<string?> PickTextFile();
    [JSImport("importFolder","aigeStudioStorage")]
    private static partial Task<string?> ImportFolder();
    [JSImport("exportProject","aigeStudioStorage")]
    private static partial Task<bool> ExportProject(string Project,[JSMarshalAs<JSType.Function<JSType.Number>>] Action<int> Progress);
    [JSImport("readGlb","aigeStudioStorage")]
    private static partial Task<JSObject?> ReadGlb(string Path);
    [JSImport("glbBytes","aigeStudioStorage")]
    [return:JSMarshalAs<JSType.Array<JSType.Number>>]
    private static partial byte[] GlbBytes(JSObject Asset);
}
