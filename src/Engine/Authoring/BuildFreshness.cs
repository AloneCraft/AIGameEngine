using System.Security.Cryptography;
using System.Text.Json;

namespace AIGameEngine.Authoring;

/// <summary>最後のビルドから何が変わったか。後のものほど、することが多い。</summary>
public enum BuildNeed{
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
public sealed class BuildFreshness{
    /// <summary>これより大きなファイルは、中身を読まずに時刻と大きさだけで比べる。</summary>
    private const long HashLimit=1<<20;
    internal sealed record Entry(DateTime Written,long Length,string? Hash);
    /// <param name="Building">ビルドを始めて、まだ成功していない。途中で止めると、作りかけのものが残る。</param>
    /// <param name="Baked">シーンから作るデータを最後に作ったときの、すべてのシーンの中身。null なら、最後のビルドと同じ。</param>
    /// <param name="Taken">プロジェクトの設定が、決まったフォルダーの外から取り込む場所。</param>
    internal sealed record State(int Version,Entry Assembly,Dictionary<string,Entry> Files,bool Building=false,string? Baked=null,Source[]? Taken=null);
    /// <summary>設定が取り込むファイルのある場所。同じ種類のファイルが後から増えたことにも気づけるように、ファイルではなく場所で持つ。</summary>
    internal sealed record Source(string Folder,bool Deep,string Extension);
    /// <summary>始める前の様子。</summary>
    /// <param name="Recook">シーンから作るデータを、時刻によらず作り直す。</param>
    /// <param name="Touched">前のビルドより古い時刻だったので、時刻を今にしたファイル。</param>
    /// <param name="Sure">時刻を今にできないファイルがあれば偽。作ったものに入ったか分からないので、記録を残さない。</param>
    /// <param name="Unknown">今ある出力を何から作ったか分からないか、時刻を変えてはいけないファイルが古い時刻に替わった。出力を消してから作る。</param>
    internal sealed record Beginning(Dictionary<string,Entry> Files,DateTime At,bool Recook,string[] Touched,bool Sure,bool Unknown);
    private const int CurrentVersion=3;
    /// <summary>
    /// この部品があるシーンからは、普通のビルドが別のデータを作る（経路の地図と、割れた形）。
    /// 部品、作る工程、作ったものの一覧の名前は、プラグインの <c>.plugin.items</c> にあるものと同じ。
    /// </summary>
    internal static readonly (string Part,string Target,string Output)[] Bakes=[
        ("AIGameEngine.Navigation.NavMeshBounds","CgeCookNavigation","CgeNavigationOutput"),
        ("AIGameEngine.Destruction.Destructible","CgeCookDestruction","CgeDestructionOutput"),
    ];

    private readonly string Game;
    private readonly string EngineRoot;
    private readonly bool FromSource;
    /// <summary>ゲームの外にある、テンプレートの素材。普通のビルドは、ゲームの Assets と同じように扱う。</summary>
    private readonly string? SharedAssets;
    private readonly string StatePath;
    private readonly string ProjectName;
    public BuildFreshness(GameWorkspace Workspace,string Name,LivePlatform Platform=LivePlatform.Windows){
        this.Game=Workspace.GameDirectory(Name);
        this.EngineRoot=Workspace.EngineRoot;
        this.StatePath=Path.Combine(this.Game,".cge",Platform==LivePlatform.Windows?"build-state.json":"build-state-browser.json");
        if(TemplateAssets.SourceDirectory(this.Game) is {} Shared){this.SharedAssets=Path.Combine(Shared,"Assets");}
        this.ProjectName=Name+".csproj";
        var Project=Path.Combine(this.Game,this.ProjectName);
        // エンジンのソースから作るゲームは、エンジンの変更でも作り直す。SDK を使うゲームは、版が .csproj にある。
        this.FromSource=File.Exists(Project)&&File.ReadAllText(Project).Contains("AIGameEngine.Game.props",StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ビルドを始める前に呼び、戻り値を、成功した後の <see cref="Finish"/> に渡す。
    /// それまでは作りかけの印が残り、<see cref="Check"/> は必ず普通のビルドを求める。
    /// MSBuild は時刻だけで比べるので、中身が変わったのに前のビルドより古い時刻のファイルは、時刻を今にして気づかせる。
    /// ゲームとエンジンの外にあるファイルの時刻は変えない。ほかの道具が使っていることがある。
    /// </summary>
    /// <param name="Assembly">今ある、ゲームの dll。なければ null。</param>
    internal Beginning Begin(string? Assembly){
        var (At,Known)=(DateTime.UtcNow,this.Load());
        var Files=this.Inputs(Known?.Taken??[]).ToDictionary(Item=>Item.Key,Item=>Item.Value,StringComparer.OrdinalIgnoreCase);
        var Now=Describe(Files,Known);
        var (Touched,Sure,Recook)=(new List<string>(),true,true);
        var Unknown=Known==null||(!Known.Building&&!IsBuilt(Known,Assembly));
        if(Known!=null){
            var Recorded=File.GetLastWriteTimeUtc(this.StatePath);
            var Changed=Now.Where(Item=>!Known.Files.TryGetValue(Item.Key,out var Old)||!SameContent(Item.Value,Old)||(Known.Building&&Old.Written!=Item.Value.Written)).Select(Item=>Item.Key).ToArray();
            var Removed=Known.Files.Keys.Where(Key=>!Now.ContainsKey(Key)).ToArray();
            // 前のビルドが途中で止まったなら、どこまで作ったか分からない。その間に変えて戻したファイルも、変わったとみなす。
            Recook=Known.Building||Known.Baked!=null||Changed.Concat(Removed).Any(FeedsBakes);
            var Late=Changed.Where(Key=>Known.Building||Now[Key].Written<=Recorded||(Known.Files.TryGetValue(Key,out var Old)&&Now[Key].Written<=Old.Written));
            // なくなったことは、残ったファイルの時刻からは分からない。設定が変わったことにする。
            if(Removed.Length>0&&Files.ContainsKey(this.ProjectName)){Late=Late.Append(this.ProjectName).Distinct();}
            foreach(var Key in Late.ToArray()){
                if(Key.StartsWith(Outside,StringComparison.Ordinal)||Key.StartsWith(Shared,StringComparison.Ordinal)||Key.StartsWith(Parents,StringComparison.Ordinal)){
                    Unknown=true;
                    continue;
                }
                var Time=At;
                if(Known.Files.TryGetValue(Key,out var Old)&&Old.Written>=At){Time=Old.Written.AddSeconds(1);}
                if(Touch(Files[Key],Time)){
                    Touched.Add(Key);
                    Now[Key]=Now[Key] with{Written=File.GetLastWriteTimeUtc(Files[Key].FullName)};
                }else{
                    // 次のビルドでも、気づかせられたかを確かめる。
                    Sure=false;
                    Now[Key]=new(default,-1,null);
                }
            }
        }
        Recook|=Unknown;
        this.Write(new(CurrentVersion,new(default,0,null),Now,Building:true,Taken:Known?.Taken));
        return new(Now,At,Recook,[..Touched],Sure,Unknown);
    }
    private static bool IsBuilt(State Known,string? Assembly)=>Assembly!=null&&new FileInfo(Assembly) is {Exists:true} Now&&Known.Assembly.Written==Now.LastWriteTimeUtc&&Known.Assembly.Length==Now.Length;
    private static bool Touch(FileInfo Item,DateTime Time){
        try{
            var Locked=Item.IsReadOnly;
            if(Locked){Item.IsReadOnly=false;}
            try{File.SetLastWriteTimeUtc(Item.FullName,Time);}
            finally{if(Locked){Item.IsReadOnly=true;}}
            return true;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return false;}
    }
    private static bool SameContent(Entry Now,Entry Old)=>Now.Length==Old.Length&&(Now.Written==Old.Written||(Now.Hash!=null&&Now.Hash==Old.Hash));
    private static bool FeedsBakes(string Key)=>Under(Key,"Scenes/")||Under(Key,"Assets/")||Under(Key,"Plugins/")||Key.StartsWith(Shared,StringComparison.Ordinal)||Key.StartsWith(Engine,StringComparison.Ordinal);
    /// <summary>ビルドが成功した。その間に触られたファイルは、元に戻してあっても、次に作り直す。どちらの中身を使ったか分からないためである。</summary>
    /// <param name="Taken">ビルドした設定が、決まったフォルダーの外から取り込む場所。</param>
    internal void Finish(Beginning Before,string Assembly,Source[]? Taken=null){
        if(!Before.Sure){return;}
        var After=Describe(this.Inputs(Taken??[]),this.Load());
        var Files=Before.Files.Where(Item=>!Item.Key.StartsWith(Outside,StringComparison.Ordinal)||After.ContainsKey(Item.Key))
            .ToDictionary(Item=>Item.Key,Item=>After.TryGetValue(Item.Key,out var Now)&&Now.Written==Item.Value.Written&&Now.Length==Item.Value.Length?Item.Value:new(default,-1,null),StringComparer.OrdinalIgnoreCase);
        // 今回はじめて分かった場所のファイル。始める前からあったものは、ビルドに入っている。
        foreach(var (Key,Now) in After){
            if(Key.StartsWith(Outside,StringComparison.Ordinal)){Files.TryAdd(Key,Now.Written<Before.At?Now:new(default,-1,null));}
        }
        var Info=new FileInfo(Assembly);
        this.Write(new(CurrentVersion,new(Info.LastWriteTimeUtc,Info.Length,null),Files,Taken:Taken));
    }
    private static Dictionary<string,Entry> Describe(IEnumerable<KeyValuePair<string,FileInfo>> Files,State? Before)=>
        Files.AsParallel().WithDegreeOfParallelism(8).Select(Item=>(Item.Key,Entry:Describe(Item.Value,Before?.Files.GetValueOrDefault(Item.Key))))
            .ToDictionary(Item=>Item.Key,Item=>Item.Entry,StringComparer.OrdinalIgnoreCase);
    private void Write(State Now){
        Directory.CreateDirectory(Path.GetDirectoryName(this.StatePath)!);
        var Temporary=this.StatePath+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllBytes(Temporary,JsonSerializer.SerializeToUtf8Bytes(Now));
            Patiently(()=>{File.Move(Temporary,this.StatePath,overwrite:true);return true;});
        }catch{
            File.Delete(Temporary);
            throw;
        }
    }
    /// <summary>ほかの Studio や道具が、同じ記録を一瞬だけ開いていることがある。</summary>
    internal static T Patiently<T>(Func<T> Work){
        for(var Left=20;;Left--){
            try{return Work();}
            catch(Exception Error)when(Left>0&&Error is (IOException and not (FileNotFoundException or DirectoryNotFoundException)) or UnauthorizedAccessException){Thread.Sleep(25);}
        }
    }

    /// <param name="Assembly">作ってあるゲームの dll。なければ null。</param>
    public BuildNeed Check(string? Assembly){
        if(Assembly==null||!File.Exists(Assembly)){return BuildNeed.Full;}
        // 記録がないか、Visual Studio などほかの道具で作ったビルドは、何から作ったか分からない。
        // 時刻だけでは、消したファイルと、古い時刻のまま入れたファイルに気づけない。変わっていなければ、普通のビルドもすぐ終わる。
        if(this.Load() is not {Building:false} Known||!IsBuilt(Known,Assembly)){return BuildNeed.Full;}
        var Need=BuildNeed.None;
        var Left=new HashSet<string>(Known.Files.Keys,StringComparer.OrdinalIgnoreCase);
        foreach(var (Key,Info) in this.Inputs(Known.Taken??[])){
            Left.Remove(Key);
            if(Known.Files.TryGetValue(Key,out var Old)&&Same(Key,Info,Old)){continue;}
            Need=Max(Need,this.NeedOf(Key));
        }
        foreach(var Key in Left){Need=Max(Need,this.NeedOf(Key));}
        return Need;
    }
    /// <summary>終わらなかったビルドの後、何も変わっていないか。変わっていなければ、作り直しても同じ所で失敗する。</summary>
    internal bool IsAsBegun(){
        if(this.Load() is not {Building:true} Known){return false;}
        var Now=this.Inputs(Known.Taken??[]).ToDictionary(Item=>Item.Key,Item=>Item.Value,StringComparer.OrdinalIgnoreCase);
        return Now.Count==Known.Files.Count&&Now.All(Item=>Known.Files.TryGetValue(Item.Key,out var Old)&&Same(Item.Key,Item.Value,Old));
    }
    /// <summary>割れた形を作る道具は、エンジンの物理のソースから作る。</summary>
    private const string Physics=Engine+"src/Engine/Physics/";
    /// <summary>
    /// シーンから作るデータのうち、ゲームを動かす前に作り直すもの（<see cref="Bakes"/> の番号）。普通のビルドが要らないと分かった後に調べる。
    /// 3D 画面はそのデータを使わないので、編集のたびには作らない。作るときはほかのシーンの形も読むので、どのシーンが変わっても作り直す。
    /// </summary>
    internal (int[] Bakes,string Scenes) CheckBakes(){
        var Folder=new DirectoryInfo(Path.Combine(this.Game,"Scenes"));
        if(!Folder.Exists||this.Load() is not {} Known){return ([],"");}
        var (Found,Now)=(new HashSet<int>(),new SortedDictionary<string,string?>(StringComparer.OrdinalIgnoreCase));
        // プラグインの場面は、ゲームの場面の中に置いて使う。選び方は plugins/*/*.plugin.items と合わせる。
        var Placed=new DirectoryInfo(Path.Combine(this.Game,"Plugins"));
        var Folders=(Placed.Exists?Placed.EnumerateDirectories():[]).Select(Plugin=>new DirectoryInfo(Path.Combine(Plugin.FullName,"Scenes"))).Where(Scenes=>Scenes.Exists).Prepend(Folder);
        foreach(var File in Folders.SelectMany(Files).Where(File=>IsScene(File.Name))){
            var Key=Path.GetRelativePath(this.Game,File.FullName).Replace('\\','/');
            Now[Key]=Mark(Describe(File,Known.Files.GetValueOrDefault(Key)));
            var Text=System.IO.File.ReadAllText(File.FullName);
            for(var Index=0;Index<Bakes.Length;Index++){
                if(Text.Contains(Bakes[Index].Part,StringComparison.Ordinal)){Found.Add(Index);}
            }
        }
        var Sources=new DirectoryInfo(Path.Combine(this.EngineRoot,"src","Engine","Physics"));
        if(this.FromSource&&Sources.Exists){
            foreach(var File in Files(Sources)){
                var Key=Engine+Path.GetRelativePath(this.EngineRoot,File.FullName).Replace('\\','/');
                Now[Key]=Mark(Describe(File,Known.Files.GetValueOrDefault(Key)));
            }
        }
        var Scenes=Join(Now);
        return Scenes==BakedFrom(Known)?([],Scenes):([..Found.Order()],Scenes);
    }
    private static string Mark(Entry File)=>File.Hash??File.Written.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static string Join(IEnumerable<KeyValuePair<string,string?>> Scenes)=>string.Join('\n',Scenes.Select(Item=>Item.Key+" "+Item.Value));
    /// <summary>今あるデータを、何から作ったか。</summary>
    private static string BakedFrom(State Known)=>Known.Baked??Join(Known.Files.Where(Item=>IsPlacedScene(Item.Key)||Under(Item.Key,Physics)).OrderBy(Item=>Item.Key,StringComparer.OrdinalIgnoreCase).Select(Item=>KeyValuePair.Create<string,string?>(Item.Key,Mark(Item.Value))));
    /// <summary>データを作る道具が、今あるデータを作ったときのままか。シーンだけが変わったなら、道具をビルドしなくてよい。</summary>
    /// <param name="Scenes"><see cref="CheckBakes"/> が返したもの。</param>
    internal bool HasBakeTools(string Scenes){
        static string Tools(string From)=>string.Join('\n',From.Split('\n').Where(Line=>Line.StartsWith(Engine,StringComparison.Ordinal)));
        return this.Load() is {Building:false} Known&&Tools(Scenes)==Tools(BakedFrom(Known));
    }
    internal void SaveBaked(string Scenes){
        if(this.Load() is {} Known){this.Write(Known with{Baked=Scenes});}
    }
    /// <summary>ゲームの場面か、プラグインの場面。</summary>
    private static bool IsPlacedScene(string Key)=>IsScene(Key)&&(Under(Key,"Scenes/")||(Under(Key,"Plugins/")&&Key.Split('/') is [_,_,var Folder,_,..]&&Folder.Equals("Scenes",StringComparison.OrdinalIgnoreCase)));
    private static bool IsScene(string Name)=>Name.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
    private static BuildNeed Max(BuildNeed A,BuildNeed B)=>A>B?A:B;
    private State? Load(){
        try{
            var Found=JsonSerializer.Deserialize<State>(Patiently(()=>{
                using var From=new FileStream(this.StatePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                var Bytes=new byte[From.Length];
                From.ReadExactly(Bytes);
                return Bytes;
            }));
            return Found is {Version:CurrentVersion}?Found with{Files=new(Found.Files,StringComparer.OrdinalIgnoreCase)}:null;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    private static bool Same(string Key,FileInfo Now,Entry Old){
        if(Now.Length==Old.Length&&Now.LastWriteTimeUtc==Old.Written){return true;}
        // シーンは整形で大きさが変わる。ほかのファイルは、大きさが違えば読まずに違うと分かる。
        return Old.Hash!=null&&(Now.Length==Old.Length||(Under(Key,"Scenes/")&&IsScene(Key)))&&Now.Length<=HashLimit&&Hash(Now.FullName)==Old.Hash;
    }
    private static Entry Describe(FileInfo Now,Entry? Old){
        if(Old!=null&&Old.Length==Now.Length&&Old.Written==Now.LastWriteTimeUtc){return Old;}
        return new(Now.LastWriteTimeUtc,Now.Length,Now.Length<=HashLimit?Hash(Now.FullName):null);
    }
    private static string? Hash(string PathName){
        try{
            using var From=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(IsScene(PathName)){
                // Studio は保存するときに字下げをそろえる。値が同じなら、同じものとして扱う。
                try{
                    using var Text=JsonDocument.Parse(From);
                    return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Text.RootElement)));
                }catch(JsonException){From.Position=0;}
            }
            return Convert.ToHexString(SHA256.HashData(From));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return null;}
    }

    // ---- 入力のファイル。名前はゲームからの相対で、エンジンのファイルは "engine:"、外の素材は "shared:" を付ける ----

    private const string Engine="engine:";
    private const string Shared="shared:";
    private const string Outside="outside:";
    private const string Parents="parent:";
    private BuildNeed NeedOf(string Key){
        if(Key.StartsWith(Shared,StringComparison.Ordinal)||Key.StartsWith(Outside,StringComparison.Ordinal)||Key.StartsWith(Parents,StringComparison.Ordinal)){return BuildNeed.Full;}
        if(Key.StartsWith(Engine,StringComparison.Ordinal)){
            // この 2 つのフォルダーの C# は、ゲームの dll の中へ直接コンパイルされる。
            return Key.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)&&(Under(Key,Physics)||Key.StartsWith(Engine+"src/Engine/Effects/",StringComparison.OrdinalIgnoreCase)||Key.StartsWith(Engine+"src/Engine/Runtime.",StringComparison.OrdinalIgnoreCase)||Key.StartsWith(Engine+"src/Engine/Entities/",StringComparison.OrdinalIgnoreCase))
                ?BuildNeed.Code:BuildNeed.Full;
        }
        if(Under(Key,"Assets/")||Under(Key,"Plugins/")||Under(Key,"Properties/")){return BuildNeed.Full;}
        if(Key.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){return BuildNeed.Code;}
        return Under(Key,"Scenes/")?BuildNeed.Scene:BuildNeed.Full;
    }
    private static bool Under(string Key,string Folder)=>Key.StartsWith(Folder,StringComparison.OrdinalIgnoreCase);
    /// <summary>ゲームより上のフォルダーにあり、自動で読み込まれる設定。</summary>
    internal static IEnumerable<string> ParentSettings(string Game){
        for(var Parent=Directory.GetParent(Game);Parent!=null;Parent=Parent.Parent){
            foreach(var Name in new[]{"Directory.Build.props","Directory.Build.targets","Directory.Packages.props","global.json","nuget.config",".editorconfig"}){
                var PathName=Path.Combine(Parent.FullName,Name);
                if(File.Exists(PathName)){yield return PathName;}
            }
        }
    }
    /// <summary>設定が、決まったフォルダーの外から取り込むファイル。</summary>
    internal string[] Taken()=>[..this.TakenFiles(this.Load()?.Taken??[]).Select(File=>File.FullName).Order(StringComparer.Ordinal)];
    private IEnumerable<FileInfo> TakenFiles(Source[] From)=>From.Where(Item=>Directory.Exists(Item.Folder)).SelectMany(Item=>{
        var Folder=new DirectoryInfo(Item.Folder);
        return (Item.Deep?Files(Folder):Folder.EnumerateFiles()).Where(File=>Item.Extension.Length==0||File.Extension.Equals(Item.Extension,StringComparison.OrdinalIgnoreCase));
    }).Where(File=>!ProjectSources.Watched(this.Game,File.FullName,IsCode(File))).DistinctBy(File=>File.FullName,StringComparer.OrdinalIgnoreCase);

    /// <summary>設定が取り込む場所を調べるもの。</summary>
    internal ProjectSources Sources()=>new(this.Game,this.InEngine);
    /// <summary>エンジンのファイルとして見ているか。</summary>
    private bool InEngine(string PathName)=>this.FromSource&&(EngineSettings.Any(Name=>PathName.Equals(Path.Combine(this.EngineRoot,Name),StringComparison.OrdinalIgnoreCase))
        ||EngineFolders.Any(Name=>ProjectSources.Inside(PathName,Path.GetFullPath(Path.Combine(this.EngineRoot,Name)))));
    private static readonly string[] EngineSettings=["Directory.Build.props","Directory.Build.targets","global.json"];
    private static readonly string[] EngineFolders=["src","build","assets/Shaders","assets/Fonts","tools/Cge","tools/Cook.Cli","tools/Bridge.Hosting","tools/Shared","plugins"];

    private IEnumerable<KeyValuePair<string,FileInfo>> Inputs(Source[] Taken){
        foreach(var File in new DirectoryInfo(this.Game).EnumerateFiles()){
            if(IsCode(File)||IsResource(File)||IsProject(File)||File.Name==".editorconfig"){yield return new(File.Name,File);}
        }
        foreach(var File in ParentSettings(this.Game)){yield return new(Parents+File,new(File));}
        foreach(var File in this.TakenFiles(Taken)){yield return new(Outside+File.FullName,File);}
        foreach(var Folder in new DirectoryInfo(this.Game).EnumerateDirectories()){
            if(Folder.Name is "bin" or "obj"||Folder.Name.StartsWith('.')){continue;}
            // 素材とシーンはすべて、ほかは C# だけを見る。資料や画面の写しが増えても作り直さない。
            var Every=Folder.Name.ToLowerInvariant() is "assets" or "scenes" or "plugins" or "properties";
            foreach(var File in Files(Folder)){
                if(Every||IsCode(File)||IsResource(File)){yield return new(Path.GetRelativePath(this.Game,File.FullName).Replace('\\','/'),File);}
            }
        }
        if(Directory.Exists(this.SharedAssets)){
            foreach(var File in Files(new(this.SharedAssets))){yield return new(Shared+Path.GetRelativePath(this.SharedAssets,File.FullName).Replace('\\','/'),File);}
        }
        if(!this.FromSource){yield break;}
        foreach(var Name in EngineSettings){
            var File=new FileInfo(Path.Combine(this.EngineRoot,Name));
            if(File.Exists){yield return new(Engine+Name,File);}
        }
        foreach(var Name in EngineFolders){
            var Folder=new DirectoryInfo(Path.Combine(this.EngineRoot,Name));
            if(!Folder.Exists){continue;}
            foreach(var File in Files(Folder)){yield return new(Engine+Path.GetRelativePath(this.EngineRoot,File.FullName).Replace('\\','/'),File);}
        }
    }
    /// <summary>フォルダーの下のすべてのファイル。ビルドが作る bin と obj、名前が点で始まるものは除く。</summary>
    internal static IEnumerable<FileInfo> Files(DirectoryInfo Folder){
        foreach(var File in Folder.EnumerateFiles()){
            if(!File.Name.StartsWith('.')){yield return File;}
        }
        foreach(var Child in Folder.EnumerateDirectories()){
            if(Child.Name is "bin" or "obj"||Child.Name.StartsWith('.')){continue;}
            foreach(var File in Files(Child)){yield return File;}
        }
    }
    private static bool IsCode(FileInfo File)=>File.Extension.Equals(".cs",StringComparison.OrdinalIgnoreCase);
    /// <summary>どのフォルダーにあっても、dll に埋め込まれる。</summary>
    private static bool IsResource(FileInfo File)=>File.Extension.Equals(".resx",StringComparison.OrdinalIgnoreCase);
    private static bool IsProject(FileInfo File)=>File.Extension.ToLowerInvariant() is ".csproj" or ".props" or ".targets"||File.Name.ToLowerInvariant() is "game.json" or "global.json" or "nuget.config";
}
