using CSharpGameEngine.Maps;
namespace 灯守の旅;
public enum 場所 { 村,野,洞 }
/// <summary>
/// 地図は Assets/地図 の .cgemap を、Studio の地図エディタで作る。ゲームの決まりは、イベントの種類と印だけを見る。
/// 印: <c>道具屋</c> <c>武具屋</c> <c>宿</c> <c>長老</c> <c>主</c>、箱は <c>金:150</c> か <c>道具:番号:数</c>。
/// </summary>
public sealed class 地図帳(TileSetDocument タイル,IReadOnlyDictionary<場所,TileMapDocument>地図) {
    public readonly TileSetDocument タイル=タイル;
    public TileMapDocument this[場所 どこ]=>地図[どこ];
    public static 地図帳 読む(string 根){
        var タイル=TileSetDocument.Parse(File.ReadAllBytes(Path.Combine(根,"Assets","地図","地形.cgetileset")));
        var 地図=Enum.GetValues<場所>().ToDictionary(static 一=>一,一=>TileMapDocument.Parse(File.ReadAllBytes(Path.Combine(根,道(一)))));
        return new(タイル,地図);
    }
    public static string 道(場所 どこ)=>$"Assets/地図/{どこ}.cgemap";
}
