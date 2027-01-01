using System.Text.Json;
namespace AIGameEngine.Authoring;

/// <param name="Path">ゲームからのシーンの道。</param>
/// <param name="ClassName">生成されるシーンの型の、名前空間つきの名前。</param>
/// <param name="Startup">起動時に読み込むか。</param>
/// <param name="Boot">窓と描画の土台（AppHost、Level）を持つか。レベルの代わりに外せない。</param>
public sealed record ProfileLevel(string Path,string Name,string ClassName,bool Startup,bool Boot);

/// <param name="Name">測るレベルの名前。</param>
/// <param name="Scenes">起動時に読み込むシーンの名前。</param>
/// <param name="Variables">ゲームに渡して、レベルを差し替える環境変数。</param>
public sealed record ProfileLevelChoice(string Name,string[] Scenes,IReadOnlyDictionary<string,string> Variables);

/// <summary>
/// 速さを測るレベルを決める。起動時に読み込むシーンは、そのまま起動する。
/// ほかのシーンを選んだら、起動時のレベルの場所で、代わりに読み込む。
/// </summary>
public static class ProfileLevels{
    private static readonly JsonDocumentOptions Lenient=new(){CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true};

    /// <summary>ゲームのシーン。読めないファイルは含めない。</summary>
    public static IReadOnlyList<ProfileLevel> List(GameWorkspace Workspace,string Game){
        var Root=Workspace.GameDirectory(Game);
        var Folder=System.IO.Path.Combine(Root,"Scenes");
        List<ProfileLevel> Found=[];
        if(!Directory.Exists(Folder)){return Found;}
        foreach(var File_ in Directory.GetFiles(Folder,"*.json",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            try{
                using var Document=JsonDocument.Parse(File.ReadAllText(File_),Lenient);
                var Scene=Document.RootElement;
                if(!Scene.TryGetProperty("root",out var Node)){continue;}
                var Name=System.IO.Path.GetFileNameWithoutExtension(File_);
                var ClassName=Name;
                if(Scene.TryGetProperty("className",out var Class)&&Class.GetString() is {Length:>0} Given){ClassName=Given;}
                if(Scene.TryGetProperty("namespace",out var Space)&&Space.GetString() is {Length:>0} Namespace){ClassName=Namespace+"."+ClassName;}
                Found.Add(new(System.IO.Path.GetRelativePath(Root,File_).Replace('\\','/'),Name,ClassName,Scene.TryGetProperty("startupOrder",out _),HasBoot(Node)));
            }catch(Exception Error)when(Error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException){
                System.Diagnostics.Trace.WriteLine(File_+": "+Error.Message);
            }
        }
        return Found;
    }

    /// <summary>起動時のレベル。起動時に読み込むシーンから、土台を除いて選ぶ。なければ null。</summary>
    public static ProfileLevel? Main(IReadOnlyList<ProfileLevel> Levels){
        var Candidates=Levels.Where(static Item=>Item.Startup&&!Item.Boot).ToArray();
        if(Candidates.Length==0){Candidates=[..Levels.Where(static Item=>Item.Startup)];}
        var Path_=GameWorkspace.MainScene(Candidates.Select(static Item=>Item.Path));
        return Candidates.FirstOrDefault(Item=>Item.Path==Path_);
    }

    /// <param name="Level">シーンの名前か道。省くと起動時のレベル。</param>
    public static ProfileLevelChoice Choose(GameWorkspace Workspace,string Game,string? Level){
        var Levels=List(Workspace,Game);
        var Start=Main(Levels);
        var Chosen=Start;
        if(!string.IsNullOrWhiteSpace(Level)){
            var Asked=Level.Replace('\\','/');
            var Matches=Levels.Where(Item=>Item.Path.Equals(Asked,StringComparison.OrdinalIgnoreCase)||Item.Name.Equals(Asked,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(Matches.Length!=1){throw new InvalidDataException($"レベル「{Level}」が{(Matches.Length==0?"ありません":"2 つ以上あります。Scenes/ からの道で指定してください")}。");}
            Chosen=Matches[0];
        }
        var Startup=Levels.Where(static Item=>Item.Startup).Select(static Item=>Item.Name).ToList();
        Dictionary<string,string> Variables=[];
        if(Chosen is null){return new("起動時のシーン",[..Startup],Variables);}
        if(!Chosen.Startup){
            var At=Start??throw new InvalidDataException("起動時に読み込むシーンがないので、レベルを差し替えられません。");
            Variables["CGE_AUTOMATION_LEVEL"]=Chosen.ClassName;
            Variables["CGE_AUTOMATION_LEVEL_AT"]=At.ClassName;
            if(!At.Boot){
                //起動時のレベルは読み込まず、選んだレベルに差し替える。
                Variables["CGE_AUTOMATION_LEVEL_REPLACE"]="1";
                Startup[Startup.IndexOf(At.Name)]=Chosen.Name;
            }else{
                Startup.Add(Chosen.Name);
            }
        }
        return new(Chosen.Name,[..Startup],Variables);
    }

    private static bool HasBoot(JsonElement Node){
        if(Node.ValueKind!=JsonValueKind.Object){return false;}
        if(Node.TryGetProperty("components",out var Components)&&Components.ValueKind==JsonValueKind.Array){
            foreach(var Component in Components.EnumerateArray()){
                if(Component.TryGetProperty("type",out var Type)&&Type.GetString() is {} Name&&Name[(Name.LastIndexOf('.')+1)..] is "AppHost" or "Level"){return true;}
            }
        }
        return Node.TryGetProperty("children",out var Children)&&Children.ValueKind==JsonValueKind.Array&&Children.EnumerateArray().Any(HasBoot);
    }
}
