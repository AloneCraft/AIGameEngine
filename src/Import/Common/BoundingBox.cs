using System.Numerics;

namespace AIGameEngine.Import;

/// <summary>インポート済みメッシュの軸平行境界ボックス（glTF / FBX 共通）。</summary>
public readonly record struct BoundingBox(Vector3 Min,Vector3 Max) {
    public Vector3 Center=>(this.Min+this.Max)*0.5f;

    public Vector3 Size=>this.Max-this.Min;

    public static BoundingBox FromPoints(IReadOnlyList<Vector3>Points){
        if(Points.Count==0){
            throw new ArgumentException("BoundingBox requires at least one point.",nameof(Points));
        }

        Vector3 Min=Points[0];
        Vector3 Max=Points[0];
        for(var I=1;I<Points.Count;I++){
            Min=Vector3.Min(Min,Points[I]);
            Max=Vector3.Max(Max,Points[I]);
        }

        return new BoundingBox(Min,Max);
    }
}
