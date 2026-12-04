using System.Buffers;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
internal static partial class BrowserProjectStorage{
    [JSImport("readCoordinateDigits","aigeStudioStorage")]
    internal static partial Task<int>ReadCoordinateDigits();
    [JSImport("writeCoordinateDigits","aigeStudioStorage")]
    internal static partial Task WriteCoordinateDigits(int Digits);
    internal static async Task Initialize(){
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException("ブラウザーで作業フォルダーを開いてください。");}
        using var Page=JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        using var Module=await JSHost.ImportAsync("aigeStudioStorage",new Uri(BaseUri,"studio-storage.js").AbsoluteUri);
    }
    internal static async Task<string[]>List(){
        using var Data=JsonDocument.Parse(await ListFiles());
        return Data.RootElement.EnumerateArray().Select(Path=>Path.GetString()!).ToArray();
    }
    internal static async Task<string[]>CollisionModels(string ProjectPrefix){
        using var Data=JsonDocument.Parse(await ListCollisionModels(ProjectPrefix));
        return Data.RootElement.EnumerateArray().Select(Path=>Path.GetString()!).ToArray();
    }
    internal static async Task<Document>Read(string Path){
        using var Data=JsonDocument.Parse(await ReadText(Path));
        var Value=Data.RootElement;
        return new(Path,Value.GetProperty("text").GetString()!,Value.GetProperty("revision").GetString()!);
    }
    internal static async Task<Document>Save(string Path,string Text,string?Revision){
        return new(Path,Text,await SaveText(Path,Text,Revision));
    }
    internal static async Task<Document[]>SaveChanges(IReadOnlyList<(Document Before,string After)>Changes){
        if(Changes.Count==0){return[];}
        var Batch=Changes.ToArray();
        var Request=new ArrayBufferWriter<byte>();
        using(var Writer=new Utf8JsonWriter(Request)){
            Writer.WriteStartArray();
            foreach(var(Before,After)in Batch){
                Writer.WriteStartObject();
                Writer.WriteString("path",Before.Path);
                Writer.WriteString("text",After);
                Writer.WriteString("expectedRevision",Before.Revision);
                Writer.WriteEndObject();
            }
            Writer.WriteEndArray();
        }
        using var Data=JsonDocument.Parse(await SaveChangesJson(Encoding.UTF8.GetString(Request.WrittenSpan)));
        var Revisions=Data.RootElement;
        if(Revisions.GetArrayLength()!=Batch.Length){throw new IOException("保存結果の件数が変更一覧と一致しません。");}
        var Saved=new Document[Batch.Length];
        for(int Index=0;Index<Saved.Length;Index++){
            var(Before,After)=Batch[Index];
            Saved[Index]=new(Before.Path,After,Revisions[Index].GetString()??throw new IOException("保存結果にリビジョンが含まれていません。"));
        }
        return Saved;
    }
    internal static async Task<(string Name,string Text)?>Pick(){
        var Selected=await PickTextFile();
        if(Selected==null){return null;}
        using var Data=JsonDocument.Parse(Selected);
        var Value=Data.RootElement;
        return(Value.GetProperty("name").GetString()!,Value.GetProperty("text").GetString()!);
    }
    internal static async Task<(int Added,int Existing,int Skipped)?>ImportProjectFolder(){
        var Result=await ImportFolder();
        if(Result==null){return null;}
        using var Data=JsonDocument.Parse(Result);
        var Summary=Data.RootElement;
        return(Summary.GetProperty("added").GetInt32(),Summary.GetProperty("existing").GetInt32(),Summary.GetProperty("skipped").GetInt32());
    }
    internal static async Task<(string Project,int Added,bool Cancelled)?>ImportProjectZip(Action<int>Progress){
        var Result=await ImportZip(Progress);
        if(Result==null){return null;}
        using var Data=JsonDocument.Parse(Result);
        var Summary=Data.RootElement;
        if(Summary.TryGetProperty("cancelled",out _)){
            return("",0,true);
        }else{
            return(Summary.GetProperty("project").GetString()!,Summary.GetProperty("added").GetInt32(),false);
        }
    }
    internal static async Task<byte[]?>ReadModel(string Path,bool Thumbnail=false){
        using var Asset=await ReadGlb(Path,Thumbnail);
        if(Asset!=null){
            return GlbBytes(Asset);
        }else{
            return null;
        }
    }
    internal static async Task<byte[]?>ReadImage(string Path){
        using var Asset=await ReadPreviewImage(Path);
        if(Asset!=null){
            return GlbBytes(Asset);
        }else{
            return null;
        }
    }
    [JSImport("importPreviewFile","aigeStudioStorage")]
    internal static partial Task<string?>ImportPreviewFile(string Path,string?Project);
    [JSImport("playAudioPreview","aigeStudioStorage")]
    internal static partial Task<bool>PlayAudioPreview(string Path);
    [JSImport("stopAudioPreview","aigeStudioStorage")]
    internal static partial void StopAudioPreview();
    [JSImport("copyAudioReference","aigeStudioStorage")]
    internal static partial Task CopyAudioReference(string Path);
    [JSImport("saveModelCopy","aigeStudioStorage")]
    internal static partial Task SaveModelCopy(string Path,[JSMarshalAs<JSType.Array<JSType.Number>>]byte[]Bytes);
    internal static Task<bool>Export(string Project,Document?Draft,Action<int>Progress)=>
        ExportProject(Project,Progress,Draft?.Path,Draft?.Text,Draft?.Revision);
    [JSImport("listFiles","aigeStudioStorage")]
    private static partial Task<string>ListFiles();
    [JSImport("listCollisionModels","aigeStudioStorage")]
    private static partial Task<string>ListCollisionModels(string ProjectPrefix);
    [JSImport("readText","aigeStudioStorage")]
    private static partial Task<string>ReadText(string Path);
    [JSImport("saveText","aigeStudioStorage")]
    private static partial Task<string>SaveText(string Path,string Text,string?ExpectedRevision);
    [JSImport("saveChanges","aigeStudioStorage")]
    private static partial Task<string>SaveChangesJson(string Changes);
    [JSImport("pickTextFile","aigeStudioStorage")]
    private static partial Task<string?>PickTextFile();
    [JSImport("importFolder","aigeStudioStorage")]
    private static partial Task<string?>ImportFolder();
    [JSImport("importZip","aigeStudioStorage")]
    private static partial Task<string?>ImportZip([JSMarshalAs<JSType.Function<JSType.Number>>]Action<int>Progress);
    [JSImport("cancelZipImport","aigeStudioStorage")]
    internal static partial void CancelZipImport();
    [JSImport("exportProject","aigeStudioStorage")]
    private static partial Task<bool>ExportProject(string Project,[JSMarshalAs<JSType.Function<JSType.Number>>]Action<int>Progress,
        string?DraftPath,string?DraftText,string?DraftRevision);
    [JSImport("playtestProject","aigeStudioStorage")]
    internal static partial Task<string>PlaytestProject(string Project,string Endpoint,[JSMarshalAs<JSType.Function<JSType.Number>>]Action<int>Progress);
    [JSImport("readGlb","aigeStudioStorage")]
    private static partial Task<JSObject?>ReadGlb(string Path,bool Thumbnail);
    [JSImport("readPreviewImage","aigeStudioStorage")]
    private static partial Task<JSObject?>ReadPreviewImage(string Path);
    [JSImport("glbBytes","aigeStudioStorage")]
    [return:JSMarshalAs<JSType.Array<JSType.Number>>]
    private static partial byte[]GlbBytes(JSObject Asset);
}
