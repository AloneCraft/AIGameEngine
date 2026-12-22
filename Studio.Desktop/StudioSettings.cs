using CSharpGameEngine.Contracts;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Studio;

/// <summary>この PC だけの画面の設定。ゲームのフォルダーには書かない。</summary>
internal static class StudioSettings {
    private const string TextPercentKey="textPercent",MotionKey="motion",GameViewKey="gameView",EffectsKey="viewEffects";
    /// <summary>試験では <c>AIGE_STUDIO_SETTINGS</c> で保存先を分ける。</summary>
    private static string FileName=>Environment.GetEnvironmentVariable("AIGE_STUDIO_SETTINGS") is {Length:>0} Named?Named:
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIGameEngine","studio-settings.json");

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

    internal static void SaveTextPercent(int Percent)=>Save(TextPercentKey,Percent);
    private static void Save(string Key,JsonNode Value){
        var Settings=Read();
        Settings[Key]=Value;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FileName))!);
        File.WriteAllText(FileName,Settings.ToJsonString());
    }
}
