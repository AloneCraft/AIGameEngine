using AIGameEngine.Contracts;
using AIGameEngine.Editor;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Studio;

/// <summary>この PC だけの画面の設定。ゲームのフォルダーには書かない。</summary>
internal static class StudioSettings{
    private const string TextPercentKey="textPercent",MotionKey="motion",GameViewKey="gameView",EffectsKey="viewEffects",
        DocksKey="docks",PresetKey="dockPreset",MyPresetsKey="dockPresets",HomeKey="startAtHome",GameKey="lastGame",SpeedKey="cameraSpeed",TileKey="contentTile",FavoritesKey="contentFavorites",CollectionsKey="contentCollections",
        AiServiceKey="aiService",AiChoicesKey="aiConnections",LanguageKey="language";
    /// <summary>試験では <c>AIGE_STUDIO_SETTINGS</c> で保存先を分ける。</summary>
    private static string FileName=>Environment.GetEnvironmentVariable("AIGE_STUDIO_SETTINGS") is {Length:>0} Named?Named:
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIGameEngine","studio-settings.json");

    private static string AiMissingFile=>Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FileName))!,"studio-ai-missing.txt");
    /// <summary>AI ができなかった依頼。1 行に 1 件。足りない操作を後から足すために残す。</summary>
    internal static string AiMissing=>File.Exists(AiMissingFile)?File.ReadAllText(AiMissingFile):"";
    internal static void AddAiMissing(string Game,string Request,string Reason){
        Directory.CreateDirectory(Path.GetDirectoryName(AiMissingFile)!);
        File.AppendAllText(AiMissingFile,string.Join('\t',new[]{DateTime.Now.ToString("yyyy-MM-dd HH:mm",System.Globalization.CultureInfo.InvariantCulture),Game,Request,Reason}.Select(static Part=>Part.ReplaceLineEndings(" ").Replace('\t',' ')))+"\n");
    }

    private static JsonObject Read(){
        if(!File.Exists(FileName)){return [];}
        try{return JsonNode.Parse(File.ReadAllText(FileName)) as JsonObject??[];}
        catch(JsonException){return [];}
    }

    internal static int TextPercent{
        get=>Read()[TextPercentKey] is JsonValue Value&&Value.TryGetValue<int>(out var Percent)?Percent:100;
    }

    /// <summary>選択、フォーカス、動作中を動きで示すか。</summary>
    internal static bool Motion{
        get=>Read()[MotionKey] is not JsonValue Value||!Value.TryGetValue<bool>(out var On)||On;
        set=>Save(MotionKey,value);
    }

    /// <summary>3D 画面を、ゲームと同じ描画で出すか。</summary>
    internal static bool GameView{
        get=>Read()[GameViewKey] is not JsonValue Value||!Value.TryGetValue<bool>(out var On)||On;
        set=>Save(GameViewKey,value);
    }

    /// <summary>ゲームと同じ描画で見せる効果。</summary>
    internal static RenderPreviewEffects Effects{
        get=>Read()[EffectsKey] is JsonValue Value&&Value.TryGetValue<int>(out var Shown)?(RenderPreviewEffects)Shown&RenderPreviewEffects.All:RenderPreviewEffects.All;
        set=>Save(EffectsKey,(int)value);
    }

    /// <summary>窓の並び。まだ変えていないか、読めなければ null。</summary>
    internal static DockLayout? Docks{
        get=>Read()[DocksKey] is JsonValue Value&&Value.TryGetValue<string>(out var Text)?DockLayout.Parse(Text):null;
        set=>Save(DocksKey,value?.ToJson()??"");
    }
    /// <summary>選んでいる窓の並びの番号。</summary>
    internal static string DockPreset{
        get=>Read()[PresetKey] is JsonValue Value&&Value.TryGetValue<string>(out var Id)?Id:DockPresets.Standard.Id;
        set=>Save(PresetKey,value);
    }
    /// <summary>作者が名前を付けて保存した窓の並び。保存した順。読めない物は除く。</summary>
    internal static DockPreset[] MyDockPresets{
        get=>Read()[MyPresetsKey] is JsonObject Sets
            ?[..Sets.Select(static Item=>Item.Value is JsonValue Value&&Value.TryGetValue<string>(out var Text)&&DockLayout.Parse(Text) is {} Layout
                ?new DockPreset(DockPresets.MineId(Item.Key),Item.Key,"user",Layout):null).OfType<DockPreset>()]:[];
        set{
            var Sets=new JsonObject();
            foreach(var Item in value){Sets[Item.Title]=Item.Layout.ToJson();}
            Save(MyPresetsKey,Sets);
        }
    }
    /// <summary>起動したときに、レベルではなくホームを出すか。</summary>
    internal static bool StartAtHome{
        get=>Read()[HomeKey] is not JsonValue Value||!Value.TryGetValue<bool>(out var On)||On;
        set=>Save(HomeKey,value);
    }
    internal static string? LastGame{
        get=>Read()[GameKey] is JsonValue Value&&Value.TryGetValue<string>(out var Name)?Name:null;
        set=>Save(GameKey,value??"");
    }
    /// <summary>3D 画面で視点を動かす速さの倍率。</summary>
    internal static float CameraSpeed{
        get=>Read()[SpeedKey] is JsonValue Value&&Value.TryGetValue<float>(out var Speed)&&Speed>0&&float.IsFinite(Speed)?Speed:1;
        set=>Save(SpeedKey,value);
    }
    /// <summary>コンテンツブラウザのタイルの大きさ。0 が小、1 が中、2 が大。</summary>
    internal static int ContentTile{
        get=>Read()[TileKey] is JsonValue Value&&Value.TryGetValue<int>(out var Size)?Math.Clamp(Size,0,2):1;
        set=>Save(TileKey,value);
    }
    /// <summary>選んでいる AI の接続先の番号。</summary>
    internal static string? AiService=>Text(Read()[AiServiceKey]);
    /// <summary>接続先ごとに覚えた、モデルと考える深さとつなぐ先。API キーはここに書かない。</summary>
    internal static AiConnection ReadAi(AiService Service){
        var Saved=(Read()[AiChoicesKey] as JsonObject)?[Service.Id] as JsonObject;
        return new(Service,Text(Saved?["model"])??"",Text(Saved?["effort"])??"",Text(Saved?["address"])??"");
    }
    internal static void SaveAi(AiConnection Chosen){
        var All=Read()[AiChoicesKey]?.DeepClone() as JsonObject??[];
        All[Chosen.Service.Id]=new JsonObject{["model"]=Chosen.Model,["effort"]=Chosen.Effort,["address"]=Chosen.Address};
        Save(AiChoicesKey,All);
        Save(AiServiceKey,Chosen.Service.Id);
    }
    /// <summary>画面の表示言語。</summary>
    /// <summary>ノードと値の名前を API の名前（英語）で出すか。</summary>
    internal static bool ApiNames{get=>Read()["apiNames"] is JsonValue Value&&Value.TryGetValue<bool>(out var On)&&On;set=>Save("apiNames",value);}
    internal static UiLanguage Language{
        get=>UiText.Parse(Text(Read()[LanguageKey]));
        set=>Save(LanguageKey,UiText.Code(value));
    }
    private static string? Text(JsonNode? Item)=>Item is JsonValue Value&&Value.TryGetValue<string>(out var Found)?Found:null;
    /// <summary>コンテンツブラウザのお気に入り。ゲームごとに持つ。</summary>
    internal static string[] Favorites(string Game)=>Texts((Read()[FavoritesKey] as JsonObject)?[Game]);
    internal static void SaveFavorites(string Game,IEnumerable<string> Paths){
        var All=Read()[FavoritesKey]?.DeepClone() as JsonObject??[];
        All[Game]=new JsonArray([..Paths.Select(static Item=>(JsonNode)Item)]);
        Save(FavoritesKey,All);
    }
    /// <summary>コンテンツブラウザのコレクション。ゲームごとに、名前と中身の場所を持つ。</summary>
    internal static Dictionary<string,string[]> Collections(string Game){
        var Found=new Dictionary<string,string[]>(StringComparer.Ordinal);
        if((Read()[CollectionsKey] as JsonObject)?[Game] is JsonObject Sets){
            foreach(var (Name,Paths) in Sets){Found[Name]=Texts(Paths);}
        }
        return Found;
    }
    internal static void SaveCollections(string Game,IReadOnlyDictionary<string,string[]> Sets){
        var All=Read()[CollectionsKey]?.DeepClone() as JsonObject??[];
        var Mine=new JsonObject();
        foreach(var (Name,Paths) in Sets){Mine[Name]=new JsonArray([..Paths.Select(static Item=>(JsonNode)Item)]);}
        All[Game]=Mine;
        Save(CollectionsKey,All);
    }
    private static string[] Texts(JsonNode? Items)=>Items is JsonArray Found
        ?[..Found.Select(static Item=>Item is JsonValue Value&&Value.TryGetValue<string>(out var Text)?Text:null).OfType<string>()]:[];

    internal static void SaveTextPercent(int Percent)=>Save(TextPercentKey,Percent);
    private static void Save(string Key,JsonNode Value){
        var Settings=Read();
        Settings[Key]=Value;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FileName))!);
        File.WriteAllText(FileName,Settings.ToJsonString());
    }
}
