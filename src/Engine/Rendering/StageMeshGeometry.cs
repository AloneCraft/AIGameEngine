using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>メッシュ送信経路間で共有する、移植可能なジオメトリ準備処理。</summary>
public static class StageMeshGeometry {
    /// <summary>法線マップの UV 配置に沿った接線がないメッシュで使う、法線と垂直な任意の単位接線。</summary>
    public static Vector4 ArbitraryTangentFor(Vector3 Normal){
        var Reference=MathF.Abs(Normal.Y)<0.99f?Vector3.UnitY:Vector3.UnitX;
        var Tangent=Vector3.Normalize(Vector3.Cross(Reference,Normal));
        return new Vector4(Tangent,1f);
    }
    /// <summary>
    /// 絵を貼る座標から求めた接線。法線の画像の赤は U の増える向き、緑は V の減る向き（絵の上）になる。
    /// 座標が変わらない所では、法線と垂直な任意の接線を使う。
    /// </summary>
    public static Vector4[]TangentsFor(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<Vector2>Uvs,IReadOnlyList<uint>Indices){
        var AlongU=new Vector3[Positions.Count];
        var AlongV=new Vector3[Positions.Count];
        for(var Index=0;Index+2<Indices.Count;Index+=3){
            var (A,B,C)=((int)Indices[Index],(int)Indices[Index+1],(int)Indices[Index+2]);
            var (First,Second)=(Positions[B]-Positions[A],Positions[C]-Positions[A]);
            var (FirstUv,SecondUv)=(Uvs[B]-Uvs[A],Uvs[C]-Uvs[A]);
            var Area=FirstUv.X*SecondUv.Y-FirstUv.Y*SecondUv.X;
            if(MathF.Abs(Area)<1e-12f){ continue; }
            var U=(First*SecondUv.Y-Second*FirstUv.Y)/Area;
            var V=(Second*FirstUv.X-First*SecondUv.X)/Area;
            foreach(var Vertex in (ReadOnlySpan<int>)[A,B,C]){
                AlongU[Vertex]+=U;
                AlongV[Vertex]+=V;
            }
        }
        var Tangents=new Vector4[Positions.Count];
        for(var Index=0;Index<Tangents.Length;Index++){
            var Normal=Normals[Index];
            var Tangent=AlongU[Index]-Normal*Vector3.Dot(Normal,AlongU[Index]);
            if(Tangent.LengthSquared()<1e-12f){
                Tangents[Index]=ArbitraryTangentFor(Normal);
                continue;
            }
            Tangent=Vector3.Normalize(Tangent);
            var Side=1f;
            if(Vector3.Dot(Vector3.Cross(Normal,Tangent),AlongV[Index])>0f){ Side=-1f; }
            Tangents[Index]=new Vector4(Tangent,Side);
        }
        return Tangents;
    }
}
