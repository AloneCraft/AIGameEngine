using System.Text.Json;
using System.Text.Json.Serialization;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Compiler;

/// <summary>束の中の 1 つのファイル。</summary>
/// <param name="At"><c>kit.bin</c> の中の始まり。</param>
/// <param name="Size"><c>kit.bin</c> の中の長さ。</param>
/// <param name="Packed">gzip で縮めてある。</param>
public sealed record KitEntry(string Name,long At,int Size,bool Packed);
/// <summary>束を作ったときの、ゲームのフォルダーのファイル。後で変わったかを、中身の印で調べる。</summary>
public sealed record KitFile(string Path,long Length,string Hash);
/// <summary>生成器の型。ブラウザーの .NET は、持っていない dll を使う型が 1 つでもあると、dll の型の一覧を返せないので、名前で書いておく。</summary>
public sealed record KitGenerator(string Assembly,string Type);
/// <summary>
/// ブラウザーの中だけでゲームを動かし、C# とシーンの変更を作り直すための束の目次。中身は隣の <c>kit.bin</c> に続けて並べる。
/// ファイルの場所は、この PC のフォルダーを含まない、決まった名前（<c>/game/…</c>、<c>/engine/…</c>）に置き換える。
/// ブラウザーでも Windows でも同じ名前で作ると、同じ入力から同じ dll ができ、違いだけを作れる。
/// </summary>
/// <param name="Game">ゲームの dll の名前。拡張子は付けない。</param>
/// <param name="Pages">ページへ配るファイル。名前は <c>wwwroot</c> からの相対。</param>
/// <param name="Options">コンパイラーの引数。ファイルを指すものは含まない。</param>
/// <param name="Steps">動かす生成器。並びも、作るものに関わる。</param>
/// <param name="Sources">C# のファイル。並びも、作るものに関わる。</param>
/// <param name="Additional">シーンと素材の一覧。中身を持たない物は、名前だけが使われる。</param>
/// <param name="Files">束を作ったときの、ゲームのフォルダーのファイル。</param>
/// <param name="Baked">シーンから別のデータ（経路の地図など）を作った部品。これを含むシーンがあると、データは束を作ったときのまま。</param>
public sealed record KitIndex(int Version,string Game,KitEntry[] Pages,string[] Options,KitEntry[] References,KitEntry[] Generators,KitGenerator[] Steps,KitEntry[] Settings,
    KitEntry[] Sources,KitEntry[] Additional,KitFile[] Files,string[] Baked){
    public const int CurrentVersion=1;
    /// <summary>ゲームのフォルダーを表す名前。</summary>
    public const string GameRoot="/game/";
    public string Write()=>JsonSerializer.Serialize(this,KitJson.Default.KitIndex);
    public static KitIndex Read(string Text)=>JsonSerializer.Deserialize(Text,KitJson.Default.KitIndex) is {Version:CurrentVersion} Found?Found
        :throw new InvalidDataException(T("この束は、版が合わないので使えません。今のエンジンで作り直してください。","This bundle's version does not match. Rebuild it with the current engine.","La versión de este paquete no coincide. Vuelve a crearlo con el motor actual.","此包版本不符，无法使用。请用当前引擎重新生成。","이 묶음은 버전이 맞지 않아 쓸 수 없습니다. 지금 엔진으로 다시 만드세요."));
}
[JsonSerializable(typeof(KitIndex))]
internal sealed partial class KitJson:JsonSerializerContext;
