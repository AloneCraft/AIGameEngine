using System.Text.Json;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary>2 つのファイルに共通の、値の形の検査。</summary>
internal static class UiShape {
    internal const string AssetsFolder="Assets/";
    /// <summary>エンジンに付いてくる字体のフォルダー。</summary>
    internal const string FontsFolder="Fonts/";
    internal static readonly string[]Images=[".png",".jpg",".jpeg"];
    /// <summary>一番外側が <c>{ }</c> で、<c>schema</c> が合うか。合わなければ、ほかの間違いは調べない。</summary>
    internal static bool IsSchema(UiJsonNode Json,string Schema,UiProblems Problems){
        if(!IsObject(Json,Problems)){ return false; }
        var Fix=$"\"schema\": \"{Schema}\" と書く。";
        if(Json.Find("schema") is not { }Written){
            Problems.Error(UiProblemKind.WrongSchema,Json.Location,"schema が無い。",Fix);
            return false;
        }
        if(Written.Kind==JsonValueKind.String&&Written.Text==Schema){ return true; }
        Problems.Error(UiProblemKind.WrongSchema,Written.Location,$"形式の名前 {Written.ToJson()} は読めない。",Fix);
        return false;
    }
    internal static bool IsObject(UiJsonNode Json,UiProblems Problems){
        if(Json.Kind==JsonValueKind.Object){ return true; }
        Wrong(Json,"ここには項目の集まりを書く","{ } の中に項目を書く。",Problems);
        return false;
    }
    /// <summary>素材の道。<paramref name="Extensions"/> のどれかで終わる。</summary>
    internal static bool IsPath(UiJsonNode Json,string[]Extensions,bool EngineFonts,UiProblems Problems){
        if(Json.Kind==JsonValueKind.String&&Extensions.Any(Extension=>Json.Text.EndsWith(Extension,StringComparison.OrdinalIgnoreCase))
            &&(Json.Text.StartsWith(AssetsFolder,StringComparison.Ordinal)||(EngineFonts&&Json.Text.StartsWith(FontsFolder,StringComparison.Ordinal)))
            &&!Json.Text.Contains('\\')&&!Json.Text.Split('/').Contains("..")){ return true; }
        var End=Extensions[0];
        if(Extensions.Length>1){ End=string.Join("、",Extensions)+" のどれか"; }
        var Example=$"\"{AssetsFolder}UI/名前{Extensions[0]}\" のように、{AssetsFolder} で始まり {End} で終わる道を、/ で区切って書く。";
        if(EngineFonts){ Example+=$"エンジンに付いてくる字体は {FontsFolder} から書く。"; }
        Wrong(Json,"ファイルの道の書き方が違う",Example,Problems);
        return false;
    }
    internal static bool IsFlag(UiJsonNode Json)=>Json.Kind is JsonValueKind.True or JsonValueKind.False;
    /// <summary>数として読め、とても大きい数でもない。</summary>
    internal static bool IsNumber(UiJsonNode Json)=>float.IsFinite(Json.Number);
    internal static void Wrong(UiJsonNode Json,string What,string Fix,UiProblems Problems)=>Problems.Error(UiProblemKind.WrongValue,Json.Location,$"{What}：{Shorten(Json)}。",Fix);
    /// <summary>長い値は、間違いの文に入れると読めないので切る。</summary>
    internal static string Shorten(UiJsonNode Json){
        var Text=Json.ToJson();
        if(Text.Length>40){ return Text[..40]+"…"; }
        return Text;
    }
}
