using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>骨に付いた丸い棒の形。<see cref="Joint"/> が −1 なら骨に付かず、座標をそのまま使う。</summary>
internal readonly record struct Capsule(Vector3 Start,Vector3 End,float Radius,int Joint);
/// <summary>体の頂点から、骨ごとの太さを測って丸い棒の形を作る。骨の名前には頼らない。</summary>
internal static class BodyCapsules {
    /// <summary>これより少ない頂点しか動かさない骨は、形を作らない。</summary>
    private const int FewestVertices=12;
    private const float Thinnest=0.008f;
    /// <param name="Joints">頂点ごとに 8 個の骨の番号。</param>
    /// <param name="JointPlaces">骨を結び付けた時の、骨の場所。</param>
    internal static Capsule[]Fit(IReadOnlyList<Vector3>Positions,IReadOnlyList<ushort>Joints,IReadOnlyList<float>Weights,IReadOnlyList<int>Parents,IReadOnlyList<Vector3>JointPlaces){
        var Owned=new List<Vector3>?[JointPlaces.Count];
        for(var Vertex=0;Vertex<Positions.Count;Vertex++){
            var Best=-1;
            var Most=0.5f;
            for(var Slot=0;Slot<CharacterCloth.Influences;Slot++){
                var At=Vertex*CharacterCloth.Influences+Slot;
                if(Weights[At]>=Most){ Most=Weights[At];Best=Joints[At]; }
            }
            if(Best>=0&&Best<Owned.Length){ (Owned[Best]??=[]).Add(Positions[Vertex]); }
        }
        List<Capsule>Result=[];
        List<float>Distances=[];
        for(var Joint=0;Joint<JointPlaces.Count;Joint++){
            if(Owned[Joint] is not { Count:>=FewestVertices } Mine){ continue; }
            var Start=JointPlaces[Joint];
            var End=Far(Joint,Start,Mine,Parents,JointPlaces,Owned);
            var Along=End-Start;
            var Length=Along.LengthSquared();
            Distances.Clear();
            // 端の丸みの外の頂点は太さに数えない。少なければ全部を使う。
            foreach(var Keep in (ReadOnlySpan<bool>)[true,false]){
                foreach(var Point in Mine){
                    var T=Length>1e-8f?Vector3.Dot(Point-Start,Along)/Length:0f;
                    if(Keep&&Length>1e-8f&&(T<0.05f||T>0.95f)){ continue; }
                    Distances.Add(Vector3.Distance(Point,Start+Along*Math.Clamp(T,0f,1f)));
                }
                if(Distances.Count>=6){ break; }
                Distances.Clear();
            }
            Distances.Sort();
            var Radius=Distances[(int)((Distances.Count-1)*0.7f)];
            if(Radius>=Thinnest){ Result.Add(new(Start,End,Radius,Joint)); }
        }
        return [.. Result];
    }
    /// <summary>棒のもう一方の端。子の骨の場所にする。子が無ければ、頂点の真ん中の 2 倍の所にする。</summary>
    private static Vector3 Far(int Joint,Vector3 Start,List<Vector3>Mine,IReadOnlyList<int>Parents,IReadOnlyList<Vector3>JointPlaces,List<Vector3>?[]Owned){
        var Chosen=-1;
        var Most=-1f;
        for(var Child=0;Child<JointPlaces.Count;Child++){
            if(Parents[Child]!=Joint){ continue; }
            var Length=Vector3.Distance(Start,JointPlaces[Child]);
            if(Length<0.01f){ continue; }
            // 頂点の多い子を選ぶ。どの子にも頂点が無ければ、遠い子を選ぶ。
            var Score=(Owned[Child]?.Count??0)*1000f+Length;
            if(Score>Most){ Most=Score;Chosen=Child; }
        }
        if(Chosen>=0){ return JointPlaces[Chosen]; }
        var Mean=Mine.Aggregate(Vector3.Zero,static(Sum,Value)=>Sum+Value)/Mine.Count;
        return Start+(Mean-Start)*2f;
    }
}
