using System.Buffers.Binary;
using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 1 つの形を、置き方のファイルのとおりに並べて描く。草木、石、同じ形の建物など、手で置いた物や道具が並べた物に使う。
/// 小さな形はまとめて 1 度に描き、大きな形は 1 つずつの物体にして形を共有する（間接光と影に正しく加わるように）。材質は <see cref="MeshMaterials"/> で替えられる。当たり判定は付かない。
/// </summary>
/// <name ja="配置メッシュ" en="Placed meshes" es="Mallas colocadas" zh="放置的网格体" ko="배치 메시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,11)]
public struct PlacedMeshes{
    /// <summary>形の素材。アプリケーションのベースディレクトリからの相対パス。</summary>
    /// <summary xml:lang="en">Asset of the shape. Path relative to the application's base directory.</summary>
    /// <summary xml:lang="es">Recurso de la forma. Ruta relativa al directorio base de la aplicación.</summary>
    /// <summary xml:lang="zh">形状资产。相对于应用程序基目录的路径。</summary>
    /// <summary xml:lang="ko">형태 애셋. 애플리케이션 기본 디렉터리 기준 상대 경로.</summary>
    /// <name ja="モデルのパス" en="Mesh path" es="Ruta de malla" zh="网格体路径" ko="메시 경로"/>
    public string AssetPath;
    /// <summary>
    /// 置き方のファイル。1 つにつき 32 ビット浮動小数点数（リトルエンディアン）を 10 個並べる。
    /// この Entity から見た位置 R・U・F（m）、向きのクォータニオン R・U・F・W、大きさ R・U・F の順。
    /// </summary>
    /// <summary xml:lang="en">Placement file. Each entry is 10 32-bit floating point numbers (little endian): position R, U, F (m) seen from this entity, rotation quaternion R, U, F, W, and scale R, U, F, in that order.</summary>
    /// <summary xml:lang="es">Archivo de colocación. Cada entrada son 10 números de coma flotante de 32 bits (little endian): posición R, U, F (m) vista desde esta entidad, cuaternión de orientación R, U, F, W y tamaño R, U, F, en ese orden.</summary>
    /// <summary xml:lang="zh">放置数据文件。每项为 10 个 32 位浮点数（小端序），依次为：以此 Entity 为基准的位置 R、U、F（m），朝向四元数 R、U、F、W，大小 R、U、F。</summary>
    /// <summary xml:lang="ko">배치 파일. 항목마다 32비트 부동소수점 수(리틀 엔디언) 10개를 늘어놓습니다. 이 Entity 기준 위치 R·U·F(m), 방향 쿼터니언 R·U·F·W, 크기 R·U·F 순서.</summary>
    /// <name ja="配置のファイル" en="Placements file" es="Archivo de colocación" zh="放置数据文件" ko="배치 파일"/>
    public string PlacementsPath;
    /// <summary>
    /// 置いた物ごとに材質を変えるときの、値のファイル（JSON の文字の並び）。置き方と同じ順で、1 つ分ずつ <c>"名前=値;名前=値"</c> を書く。空の文字は変えない。
    /// <see cref="MeshMaterials"/> の材質に <see cref="SurfaceMaterial.ProgramValues"/> として書き足す。同じ文字の物はまとめて描く。
    /// </summary>
    /// <summary xml:lang="en">File of values (a JSON array of strings) used to vary the material per placed object. In the same order as the placements, write <c>"name=value;name=value"</c> for each. An empty string changes nothing. They are appended to the <see cref="MeshMaterials"/> material as <see cref="SurfaceMaterial.ProgramValues"/>. Objects with the same string are drawn together.</summary>
    /// <summary xml:lang="es">Archivo de valores (lista JSON de textos) para variar el material por objeto colocado. En el mismo orden que la colocación, escriba <c>"nombre=valor;nombre=valor"</c> por cada uno. Un texto vacío no cambia nada. Se añaden al material de <see cref="MeshMaterials"/> como <see cref="SurfaceMaterial.ProgramValues"/>. Los objetos con el mismo texto se dibujan juntos.</summary>
    /// <summary xml:lang="zh">为每个放置物体改变材质时使用的数值文件（JSON 字符串数组）。顺序与放置数据相同，每项写 <c>"名称=值;名称=值"</c>。空字符串不做改变。它们作为 <see cref="SurfaceMaterial.ProgramValues"/> 追加到 <see cref="MeshMaterials"/> 的材质上。字符串相同的物体会一起绘制。</summary>
    /// <summary xml:lang="ko">배치한 물체마다 머티리얼을 바꿀 때 쓰는 값 파일(JSON 문자열 배열). 배치와 같은 순서로 하나씩 <c>"이름=값;이름=값"</c>을 씁니다. 빈 문자열은 바꾸지 않습니다. <see cref="MeshMaterials"/>의 머티리얼에 <see cref="SurfaceMaterial.ProgramValues"/>로 덧붙입니다. 문자열이 같은 것끼리 묶어 그립니다.</summary>
    /// <name ja="値のファイル" en="Values file" es="Archivo de valores" zh="数值文件" ko="값 파일"/>
    public string?ValuesPath;
    internal const int FloatsPerPlace=10;
    internal static string[]ReadValues(ReadOnlySpan<byte>Bytes,int Count){
        string?[]?Values;
        try{Values=System.Text.Json.JsonSerializer.Deserialize(Bytes,SurfaceMaterialJson.Default.StringArray);}
        catch(System.Text.Json.JsonException Error){throw new InvalidDataException($"The value file is not a JSON array of strings: {Error.Message}",Error);}
        if(Values?.Length!=Count){throw new InvalidDataException($"The value file has {Values?.Length??0} items for {Count} places.");}
        return [.. Values.Select(static Value=>Value??"")];
    }
    internal static StageMeshInstance[]Read(ReadOnlySpan<byte>Bytes){
        const int Stride=FloatsPerPlace*sizeof(float);
        if(Bytes.Length%Stride!=0){throw new InvalidDataException($"The file has {Bytes.Length} bytes, which is not a multiple of {Stride}.");}
        var Places=new StageMeshInstance[Bytes.Length/Stride];
        Span<float>Values=stackalloc float[FloatsPerPlace];
        for(var Index=0;Index<Places.Length;Index++){
            for(var Slot=0;Slot<FloatsPerPlace;Slot++){
                Values[Slot]=BinaryPrimitives.ReadSingleLittleEndian(Bytes[(Index*Stride+Slot*sizeof(float))..]);
                if(!float.IsFinite(Values[Slot])){throw new InvalidDataException($"The place {Index} has a value that is not a finite number.");}
            }
            var Rotation=new Quaternion(Values[3],Values[4],Values[5],Values[6]);
            if(!(Rotation.LengthSquared()>1e-12f)){throw new InvalidDataException($"The place {Index} has no rotation.");}
            Places[Index]=new(new(Values[0],Values[1],Values[2])){Rotation=Quaternion.Normalize(Rotation),Scale=new(Values[7],Values[8],Values[9])};
        }
        return Places;
    }
}
