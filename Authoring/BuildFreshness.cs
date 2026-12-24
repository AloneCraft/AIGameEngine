using System.Security.Cryptography;
using System.Text.Json;

namespace AIGameEngine.Authoring;

/// <summary>最後のビルドから何が変わったか。後のものほど、することが多い。</summary>
public enum BuildNeed {
    /// <summary>変わっていない。作ってある dll をそのまま使える。</summary>
    None,
    /// <summary>シーンだけが変わった。素材とシェーダーは作ってあるものを使える。</summary>
    Scene,
    /// <summary>C# も変わった。素材とシェーダーは作ってあるものを使える。</summary>
    Code,
    /// <summary>素材、設定、プラグイン、エンジンのどれかが変わった。普通のビルドが要る。</summary>
    Full,
}

/// <summary>
/// 作ってあるビルドが、今のファイルに合っているかを調べる。時刻と大きさが同じなら同じとみなし、違うときは中身で比べる。
/// 結果はゲームの <c>.cge</c> に残すので、Studio を開き直しても使える。
/// </summary>
public sealed class BuildFreshness {
    /// <summary>これより大きなファイルは、中身を読まずに時刻と大きさだけで比べる。</summary>
    private const long HashLimit=1<<20;
    internal sealed record Entry(DateTime Written,long Length,string? Hash);
    internal sealed record State(int Version,Entry Assembly,Dictionary<string,Entry> Files);
    private const int CurrentVersion=1;

    private readonly string Game;
    private readonly string EngineRoot;
    private readonly bool FromSource;
    private readonly string StatePath;
    public BuildFreshness(GameWorkspace Workspace,string Name,LivePlatform Platform=LivePlatform.Windows){
        this.Game=Workspace.GameDirectory(Name);
        this.EngineRoot=Workspace.EngineRoot;
        this.StatePath=Path.Combine(this.Game,".cge",Platform==LivePlatform.Windows?"build-state.json":"build-state-browser.json");
        var Project=Path.Combine(this.Game,Name+".csproj");
        // エンジンのソースから作るゲームは、エンジンの変更でも作り直す。SDK を使うゲームは、版が .csproj にある。
        this.FromSource=File.Exists(Project)&&File.ReadAllText(Project).Contains("CSharpGameEngine.Game.props",StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>今のファイルの様子。ビルドを始める前に取り、成功したら <see cref="Save"/> に渡す。ビルド中の編集を見落とさないためである。</summary>
    internal Dictionary<string,Entry> Take(){
        var Before=this.Load();
        return this.Inputs().AsParallel().WithDegreeOfParallelism(8).Select(Item=>(Item.Key,Entry:Describe(Item.Value,Before?.Files.GetValueOrDefault(Item.Key))))
            .ToDictionary(Item=>Item.Key,Item=>Item.Entry,StringComparer.OrdinalIgnoreCase);
    }
    internal void Save(Dictionary<string,Entry> Files,string Assembly){
        var Info=new FileInfo(Assembly);
        Directory.CreateDirectory(Path.GetDirectoryName(this.StatePath)!);
        var Temporary=this.StatePath+"."+Guid.NewGuid().ToString("N");
        File.WriteAllBytes(Temporary,JsonSerializer.SerializeToUtf8Bytes(new State(CurrentVersion,new(Info.LastWriteTimeUtc,Info.Length,null),Files)));
        File.Move(Temporary,this.StatePath,overwrite:true);
    }

    /// <param name="Assembly">作ってあるゲームの dll。なければ null。</param>
    public BuildNeed Check(string? Assembly){
        if(Assembly==null||!File.Exists(Assembly)){return BuildNeed.Full;}
        var Built=new FileInfo(Assembly);
        var Known=this.Load();
        if(Known==null||Known.Assembly.Written!=Built.LastWriteTimeUtc||Known.Assembly.Length!=Built.Length){
            // Visual Studio など、ほかの道具で作ったビルド。すべての入力より新しければ使える。
            var Now=this.Take();
            if(Now.Values.Any(File=>File.Written>Built.LastWriteTimeUtc)){return BuildNeed.Full;}
            this.Save(Now,Assembly);
            return BuildNeed.None;
        }
        var Need=BuildNeed.None;
        var Left=new HashSet<string>(Known.Files.Keys,StringComparer.OrdinalIgnoreCase);
        foreach(var (Key,Info) in this.Inputs()){
            Left.Remove(Key);
            if(Known.Files.TryGetValue(Key,out var Old)&&Same(Info,Old)){continue;}
            Need=Max(Need,this.NeedOf(Key));
        }
        foreach(var Key in Left){Need=Max(Need,this.NeedOf(Key));}
        return Need;
    }
    private static BuildNeed Max(BuildNeed A,BuildNeed B)=>A>B?A:B;
    private State? Load(){
        try{
            var Found=JsonSerializer.Deserialize<State>(File.ReadAllBytes(this.StatePath));
            return Found is {Version:CurrentVersion}?Found with {Files=new(Found.Files,StringComparer.OrdinalIgnoreCase)}:null;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    private static bool Same(FileInfo Now,Entry Old)=>Now.Length==Old.Length&&(Now.LastWriteTimeUtc==Old.Written||(Old.Hash!=null&&Hash(Now.FullName)==Old.Hash));
    private static Entry Describe(FileInfo Now,Entry? Old){
        if(Old!=null&&Old.Length==Now.Length&&Old.Written==Now.LastWriteTimeUtc){return Old;}
        return new(Now.LastWriteTimeUtc,Now.Length,Now.Length<=HashLimit?Hash(Now.FullName):null);
    }
    private static string? Hash(string PathName){
        try{
            using var From=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(From));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return null;}
    }

    // ---- 入力のファイル。名前はゲームからの相対で、エンジンのファイルは "engine:" を付ける ----

    private const string Engine="engine:";
    private BuildNeed NeedOf(string Key){
        if(Key.StartsWith(Engine,StringComparison.Ordinal)){
            // この 2 つのフォルダーの C# は、ゲームの dll の中へ直接コンパイルされる。
            return Key.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)&&(Key.StartsWith(Engine+"src/Runtime/",StringComparison.OrdinalIgnoreCase)||Key.StartsWith(Engine+"src/Entities/",StringComparison.OrdinalIgnoreCase))
                ?BuildNeed.Code:BuildNeed.Full;
        }
        if(Under(Key,"Assets/")||Under(Key,"Plugins/")||Under(Key,"Properties/")){return BuildNeed.Full;}
        if(Key.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){return BuildNeed.Code;}
        return Under(Key,"Scenes/")?BuildNeed.Scene:BuildNeed.Full;
    }
    private static bool Under(string Key,string Folder)=>Key.StartsWith(Folder,StringComparison.OrdinalIgnoreCase);
    private IEnumerable<KeyValuePair<string,FileInfo>> Inputs(){
        foreach(var File in new DirectoryInfo(this.Game).EnumerateFiles()){
            if(IsCode(File)||IsProject(File)||File.Name==".editorconfig"){yield return new(File.Name,File);}
        }
        foreach(var Folder in new DirectoryInfo(this.Game).EnumerateDirectories()){
            if(Folder.Name is "bin" or "obj"||Folder.Name.StartsWith('.')){continue;}
            // 素材とシーンはすべて、ほかは C# だけを見る。資料や画面の写しが増えても作り直さない。
            var Every=Folder.Name.ToLowerInvariant() is "assets" or "scenes" or "plugins" or "properties";
            foreach(var File in Files(Folder)){
                if(Every||IsCode(File)){yield return new(Path.GetRelativePath(this.Game,File.FullName).Replace('\\','/'),File);}
            }
        }
        if(!this.FromSource){yield break;}
        foreach(var Name in new[]{"src","build","assets/Shaders","assets/Fonts","tools/Cge","plugins"}){
            var Folder=new DirectoryInfo(Path.Combine(this.EngineRoot,Name));
            if(!Folder.Exists){continue;}
            foreach(var File in Files(Folder)){yield return new(Engine+Path.GetRelativePath(this.EngineRoot,File.FullName).Replace('\\','/'),File);}
        }
    }
    /// <summary>フォルダーの下のすべてのファイル。ビルドが作る bin と obj、名前が点で始まるものは除く。</summary>
    private static IEnumerable<FileInfo> Files(DirectoryInfo Folder){
        foreach(var File in Folder.EnumerateFiles()){
            if(!File.Name.StartsWith('.')){yield return File;}
        }
        foreach(var Child in Folder.EnumerateDirectories()){
            if(Child.Name is "bin" or "obj"||Child.Name.StartsWith('.')){continue;}
            foreach(var File in Files(Child)){yield return File;}
        }
    }
    private static bool IsCode(FileInfo File)=>File.Extension.Equals(".cs",StringComparison.OrdinalIgnoreCase);
    private static bool IsProject(FileInfo File)=>File.Extension.ToLowerInvariant() is ".csproj" or ".props" or ".targets"||File.Name.Equals("game.json",StringComparison.OrdinalIgnoreCase);
}
