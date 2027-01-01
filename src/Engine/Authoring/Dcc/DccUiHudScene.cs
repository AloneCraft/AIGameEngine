using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>書き出した画面を、シーンに置く。</summary>
internal static class DccUiHudScene{
    internal const string ScreenType="AIGameEngine.Runtime.Windows.UiScreen";

    /// <summary>画面を 1 枚置く。同じ名前の画面があれば、増やさずに更新する。</summary>
    /// <param name="GameDirectory">ゲームが自分で入力を画面へ渡しているかを調べる。</param>
    internal static (string Text,string Id) Place(Document Scene,string GameDirectory,DccUiHudRecipe Recipe,string ScreenPath){
        var Parts=new List<JsonObject>{
            SceneEditing.GeneratedComponent(ScreenType,new(){
                ["Screen"]=ScreenPath,["Look"]=ScreenPath+"theme",["Open"]=Recipe.OpensAtStart,["Layer"]=Recipe.Layer
            }),
            SceneEditing.GeneratedComponent(DccUiHudSource.Namespace+"."+DccUiHudSource.ValuesType(Recipe),new())
        };
        if(!GameWritesInput(GameDirectory)){Parts.Add(SceneEditing.GeneratedComponent(DccUiHudSource.InputType,new()));}
        return SceneEditing.PlaceNode(Scene,new(Recipe.Name,Parts,[]));
    }

    /// <summary>道具の外に、画面へ入力を渡す C# があるか。あれば二重に書かない。</summary>
    internal static bool GameWritesInput(string GameDirectory)=>SourcesOf(GameDirectory)
        .Any(static File_=>!File_.Relative.Equals(DccUiHudSource.InputPath,StringComparison.OrdinalIgnoreCase)&&File.ReadAllText(File_.Full).Contains("ref UiInput",StringComparison.Ordinal));

    /// <summary>その名前の合図を、ゲームが自分で宣言しているか。</summary>
    internal static bool GameDeclares(string GameDirectory,string Event)=>SourcesOf(GameDirectory)
        .Any(File_=>!File_.Relative.Equals(DccUiHudSource.EventPath(Event),StringComparison.OrdinalIgnoreCase)
            &&System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(File_.Full),$@"\bstruct\s+{System.Text.RegularExpressions.Regex.Escape(Event)}\b"));

    /// <summary>ゲームのシーンにある部品の全部。</summary>
    internal static IReadOnlyList<(string Type,JsonObject Members)> PartsInScenes(string GameDirectory){
        var Result=new List<(string Type,JsonObject Members)>();
        var Scenes=Path.Combine(GameDirectory,"Scenes");
        if(!Directory.Exists(Scenes)){return Result;}
        foreach(var Full in Directory.EnumerateFiles(Scenes,"*.json",SearchOption.AllDirectories)){
            try{Visit(JsonNode.Parse(File.ReadAllText(Full),documentOptions:new(){CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true}));}
            catch(JsonException){
                // 壊れたシーンは、ゲームのビルドが知らせる。
            }
        }
        return Result;
        void Visit(JsonNode? Node){
            if(Node is JsonArray List){
                foreach(var Item in List){Visit(Item);}
            }
            if(Node is not JsonObject Object){return;}
            if(Object["type"] is JsonValue Type&&Type.TryGetValue<string>(out var Name)&&Object["members"] is JsonObject Members){Result.Add((Name,Members));}
            foreach(var (_,Value) in Object){Visit(Value);}
        }
    }

    /// <summary>画面を並べる大きさ。ドット絵の画面のゲームでは、その点の数になる。ふつうは短い辺が 1080。</summary>
    internal static Vector2 CanvasOf(string GameDirectory){
        foreach(var (Type,Members) in PartsInScenes(GameDirectory)){
            if(Type=="AIGameEngine.Runtime.Windows.PixelScreen"&&Members["Width"] is JsonValue Width&&Members["Height"] is JsonValue Height
                &&Width.TryGetValue<float>(out var X)&&Height.TryGetValue<float>(out var Y)&&X>0f&&Y>0f){return new(X,Y);}
        }
        return Usual;
    }
    internal static readonly Vector2 Usual=new(1920f,1080f);

    internal static IEnumerable<(string Relative,string Full)> SourcesOf(string GameDirectory){
        foreach(var Full in Directory.EnumerateFiles(GameDirectory,"*.cs",SearchOption.AllDirectories)){
            var Relative=Path.GetRelativePath(GameDirectory,Full).Replace('\\','/');
            if(!Relative.StartsWith("obj/",StringComparison.OrdinalIgnoreCase)&&!Relative.StartsWith("bin/",StringComparison.OrdinalIgnoreCase)){yield return (Relative,Full);}
        }
    }
}
