using System.Buffers.Binary;
using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 1 つの形を、置き方のファイルのとおりに並べて描く。草木、石、同じ形の建物など、手で置いた物や道具が並べた物に使う。
/// 小さな形はまとめて 1 度に描き、大きな形は 1 つずつの物体にして形を共有する（間接光と影に正しく加わるように）。材質は <see cref="MeshMaterials"/> で替えられる。当たり判定は付かない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,11)]
public struct PlacedMeshes {
    /// <summary>形の素材。アプリケーションのベースディレクトリからの相対パス。</summary>
    public string AssetPath;
    /// <summary>
    /// 置き方のファイル。1 つにつき 32 ビット浮動小数点数（リトルエンディアン）を 10 個並べる。
    /// この Entity から見た位置 R・U・F（m）、向きのクォータニオン R・U・F・W、大きさ R・U・F の順。
    /// </summary>
    public string PlacementsPath;
    /// <summary>
    /// 置いた物ごとに材質を変えるときの、値のファイル（JSON の文字の並び）。置き方と同じ順で、1 つ分ずつ <c>"名前=値;名前=値"</c> を書く。空の文字は変えない。
    /// <see cref="MeshMaterials"/> の材質に <see cref="SurfaceMaterial.ProgramValues"/> として書き足す。同じ文字の物はまとめて描く。
    /// </summary>
    public string?ValuesPath;
    internal const int FloatsPerPlace=10;
    internal static string[]ReadValues(ReadOnlySpan<byte>Bytes,int Count){
        string?[]?Values;
        try { Values=System.Text.Json.JsonSerializer.Deserialize(Bytes,SurfaceMaterialJson.Default.StringArray); }
        catch(System.Text.Json.JsonException Error){ throw new InvalidDataException($"The value file is not a JSON array of strings: {Error.Message}",Error); }
        if(Values?.Length!=Count){ throw new InvalidDataException($"The value file has {Values?.Length??0} items for {Count} places."); }
        return [.. Values.Select(static Value=>Value??"")];
    }
    internal static StageMeshInstance[]Read(ReadOnlySpan<byte>Bytes){
        const int Stride=FloatsPerPlace*sizeof(float);
        if(Bytes.Length%Stride!=0){ throw new InvalidDataException($"The file has {Bytes.Length} bytes, which is not a multiple of {Stride}."); }
        var Places=new StageMeshInstance[Bytes.Length/Stride];
        Span<float>Values=stackalloc float[FloatsPerPlace];
        for(var Index=0;Index<Places.Length;Index++){
            for(var Slot=0;Slot<FloatsPerPlace;Slot++){
                Values[Slot]=BinaryPrimitives.ReadSingleLittleEndian(Bytes[(Index*Stride+Slot*sizeof(float))..]);
                if(!float.IsFinite(Values[Slot])){ throw new InvalidDataException($"The place {Index} has a value that is not a finite number."); }
            }
            var Rotation=new Quaternion(Values[3],Values[4],Values[5],Values[6]);
            if(!(Rotation.LengthSquared()>1e-12f)){ throw new InvalidDataException($"The place {Index} has no rotation."); }
            Places[Index]=new(new(Values[0],Values[1],Values[2])){ Rotation=Quaternion.Normalize(Rotation),Scale=new(Values[7],Values[8],Values[9]) };
        }
        return Places;
    }
}
