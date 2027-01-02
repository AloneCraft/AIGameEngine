using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary>2 つのファイルに共通の、値の形の検査。</summary>
internal static class UiShape{
    internal const string AssetsFolder="Assets/";
    /// <summary>エンジンに付いてくる字体のフォルダー。</summary>
    internal const string FontsFolder="Fonts/";
    internal static readonly string[]Images=[".png",".jpg",".jpeg"];
    /// <summary>一番外側が <c>{ }</c> で、<c>schema</c> が合うか。合わなければ、ほかの間違いは調べない。</summary>
    internal static bool IsSchema(UiJsonNode Json,string Schema,UiProblems Problems){
        if(!IsObject(Json,Problems)){return false;}
        var Fix=T($"\"schema\": \"{Schema}\" と書く。",$"Write \"schema\": \"{Schema}\".",$"Escribe \"schema\": \"{Schema}\".",$"请写 \"schema\": \"{Schema}\"。",$"\"schema\": \"{Schema}\"이라고 쓰세요.");
        if(Json.Find("schema") is not {}Written){
            Problems.Error(UiProblemKind.WrongSchema,Json.Location,T("schema が無い。","schema is missing.","Falta schema.","缺少 schema。","schema가 없습니다."),Fix);
            return false;
        }
        if(Written.Kind==JsonValueKind.String&&Written.Text==Schema){return true;}
        Problems.Error(UiProblemKind.WrongSchema,Written.Location,T($"形式の名前 {Written.ToJson()} は読めない。",$"Cannot read the format name {Written.ToJson()}.",$"No se puede leer el nombre de formato {Written.ToJson()}.",$"无法读取格式名称 {Written.ToJson()}。",$"형식 이름 {Written.ToJson()}은(는) 읽을 수 없습니다."),Fix);
        return false;
    }
    internal static bool IsObject(UiJsonNode Json,UiProblems Problems){
        if(Json.Kind==JsonValueKind.Object){return true;}
        Wrong(Json,T("ここには項目の集まりを書く","A set of entries is expected here","Aquí se espera un conjunto de entradas","这里应写一组项目","여기에는 항목 모음을 씁니다"),T("{ } の中に項目を書く。","Write the entries inside { }.","Escribe las entradas dentro de { }.","请在 { } 中写项目。","{ } 안에 항목을 쓰세요."),Problems);
        return false;
    }
    /// <summary>素材の道。<paramref name="Extensions"/> のどれかで終わる。</summary>
    internal static bool IsPath(UiJsonNode Json,string[]Extensions,bool EngineFonts,UiProblems Problems){
        if(Json.Kind==JsonValueKind.String&&Extensions.Any(Extension=>Json.Text.EndsWith(Extension,StringComparison.OrdinalIgnoreCase))
            &&(Json.Text.StartsWith(AssetsFolder,StringComparison.Ordinal)||(EngineFonts&&Json.Text.StartsWith(FontsFolder,StringComparison.Ordinal)))
            &&!Json.Text.Contains('\\')&&!Json.Text.Split('/').Contains("..")){return true;}
        var End=Extensions[0];
        if(Extensions.Length>1){End=string.Join(T("、",", ",", ","、",", "),Extensions)+T(" のどれか","one of {0}","una de {0}","{0} 之一","{0} 중 하나");}
        var Example=T($"\"{AssetsFolder}UI/名前{Extensions[0]}\" のように、{AssetsFolder} で始まり {End} で終わる道を、/ で区切って書く。",$"Write a path that starts with {AssetsFolder} and ends with {AssetsFolder}, separated by /, such as \"{AssetsFolder}UI/name{Extensions[0]}\".",$"Escribe una ruta separada por / que empiece por {AssetsFolder} y termine en {AssetsFolder}, como \"{AssetsFolder}UI/nombre{Extensions[0]}\".",$"请像 \"{AssetsFolder}UI/名称{Extensions[0]}\" 这样，用 / 分隔写出以 {AssetsFolder} 开头、以 {AssetsFolder} 结尾的路径。",$"\"{AssetsFolder}UI/이름{Extensions[0]}\"처럼 {AssetsFolder}(으)로 시작하고 {AssetsFolder}(으)로 끝나는 경로를 /로 구분해 쓰세요.");
        if(EngineFonts){Example+=T($"エンジンに付いてくる字体は {FontsFolder} から書く。",$" Write engine fonts starting from {FontsFolder}.",$" Las fuentes del motor se escriben a partir de {FontsFolder}.",$"引擎自带的字体从 {FontsFolder} 开始写。",$" 엔진에 포함된 글꼴은 {FontsFolder}부터 씁니다.");}
        Wrong(Json,T("ファイルの道の書き方が違う","The file path is written incorrectly","La ruta del archivo está mal escrita","文件路径的写法不对","파일 경로 작성 방식이 다릅니다"),Example,Problems);
        return false;
    }
    internal static bool IsFlag(UiJsonNode Json)=>Json.Kind is JsonValueKind.True or JsonValueKind.False;
    /// <summary>数として読め、とても大きい数でもない。</summary>
    internal static bool IsNumber(UiJsonNode Json)=>float.IsFinite(Json.Number);
    internal static void Wrong(UiJsonNode Json,string What,string Fix,UiProblems Problems)=>Problems.Error(UiProblemKind.WrongValue,Json.Location,T($"{What}：{Shorten(Json)}。",$"{What}: {Shorten(Json)}.",$"{What}: {Shorten(Json)}.",$"{What}：{Shorten(Json)}。",$"{What}: {Shorten(Json)}."),Fix);
    /// <summary>長い値は、間違いの文に入れると読めないので切る。</summary>
    internal static string Shorten(UiJsonNode Json){
        var Text=Json.ToJson();
        if(Text.Length>40){return Text[..40]+"…";}
        return Text;
    }
}
