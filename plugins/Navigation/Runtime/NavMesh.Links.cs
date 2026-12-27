using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Navigation;
/// <summary>離れた床どうしをつなぐ近道 1 つ。座標は世界で、足の位置。</summary>
/// <param name="BothWays">false なら、<paramref name="From"/> から <paramref name="To"/> へだけ通れる（高い所から飛び降りる、など）。</param>
public readonly record struct NavPassage(Logical.Vector3 From,Logical.Vector3 To,bool BothWays);
public sealed partial class NavMesh {
    /// <summary>多角形の番号と、サブ単位の座標に直した近道。1 つの向きだけを表す。</summary>
    private readonly record struct Passage(int To,long FromX,long FromZ,long ToX,long ToZ);
    private readonly List<Passage>PassageArray=[];
    private readonly Dictionary<int,List<int>>PassagesFrom=[];
    /// <summary>
    /// 近道を入れ替える。両端のどちらかが多角形の近く（<see cref="ProjectionRadius"/>）に無い近道は使わない。
    /// </summary>
    /// <returns>使える近道の数。</returns>
    public int SetPassages(ReadOnlySpan<NavPassage>Items){
        this.PassageArray.Clear();
        this.PassagesFrom.Clear();
        var Usable=0;
        foreach(ref readonly var Item in Items){
            if(!this.Foot(Item.From,out var From)||!this.Foot(Item.To,out var To)||From.Polygon==To.Polygon){ continue; }
            Usable++;
            this.Add(From,To);
            if(Item.BothWays){ this.Add(To,From); }
        }
        return Usable;
    }
    private bool Foot(Logical.Vector3 Point,out (int Polygon,long X,long Z)Result){
        Result=default;
        var X=this.ToSubUnits(Point.R,this.Origin.R);
        var Z=this.ToSubUnits(Point.F,this.Origin.F);
        if(!this.Nearest(X,Z,this.ToSteps(Point.U),this.ProjectionRadiusSubUnits,out var Polygon)){ return false; }
        var Place=this.Clamp(Polygon,X,Z);
        Result=(Polygon,Place.X,Place.Z);
        return true;
    }
    private void Add((int Polygon,long X,long Z)From,(int Polygon,long X,long Z)To){
        if(!this.PassagesFrom.TryGetValue(From.Polygon,out var List)){
            List=[];
            this.PassagesFrom.Add(From.Polygon,List);
        }
        List.Add(this.PassageArray.Count);
        this.PassageArray.Add(new(To.Polygon,From.X,From.Z,To.X,To.Z));
    }
}
