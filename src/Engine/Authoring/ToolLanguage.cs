using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring;

/// <summary>
/// 画面のない道具（<c>cge</c>、MCP、取り込みの道具）の言語を決める。環境変数 <c>AIGE_LANGUAGE</c>（<c>ja</c>、<c>en</c>、<c>es</c>、<c>zh</c>、<c>ko</c>）があればそれ、
/// なければ Studio で選んだ言語、どちらもなければ日本語。
/// </summary>
public static class ToolLanguage{
    public static void Apply()=>UiText.Current=UiText.Parse(Environment.GetEnvironmentVariable("AIGE_LANGUAGE")??Chosen());

    private static string? Chosen(){
        var FileName=Environment.GetEnvironmentVariable("AIGE_STUDIO_SETTINGS")??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIGameEngine","studio-settings.json");
        try{
            if(!File.Exists(FileName)){return null;}
            return (string?)JsonNode.Parse(File.ReadAllText(FileName))?["language"];
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){
            //設定が読めなくても、道具は日本語で動かす。
            return null;
        }
    }
}
