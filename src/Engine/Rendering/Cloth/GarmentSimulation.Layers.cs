using System.Numerics;
namespace AIGameEngine.Rendering;
public sealed partial class GarmentSimulation{
    /// <summary>内側の布の面から、辺の長さの平均の何倍まで入り込んだ点を、外へ戻すか。体の反対側の面へ引き寄せないための上限。</summary>
    private const float LayerDepth=3f;
    /// <summary>布を体に付いた形へ置いたとき、重なりを直す回数。</summary>
    private const int LayerStartPasses=8;
    private readonly List<Under>Unders=[];
    /// <summary>この <see cref="Advance"/> を始めたときの場所。外側の布は、ここから今の場所までを刻みに分けて当たる。</summary>
    private readonly Vector3[]Earlier;
    /// <summary>点ごとに、その点を使う三角形の番号。<see cref="RingStarts"/>[点] から次の点の始まりまで。</summary>
    private readonly int[]RingStarts;
    private readonly int[]Rings;
    private readonly float MeanEdge;
    /// <summary>内側の布 1 枚と、近さの控え。</summary>
    private sealed class Under(GarmentSimulation Cloth,int Count){
        internal readonly GarmentSimulation Cloth=Cloth;
        internal readonly Vector3[]Place=new Vector3[Cloth.Place.Length];
        /// <summary>外側の点に近い内側の点と、内側の点に近い外側の点。無ければ -1。</summary>
        internal readonly int[]Below=new int[Count];
        internal readonly int[]Above=new int[Cloth.Place.Length];
        internal readonly PointGrid Inner=new(Cloth.Place.Length);
        internal readonly PointGrid Outer=new(Count);
    }
    private static (int[]Starts,int[]Rings) RingsOf(int[]Triangles,int Count){
        var Starts=new int[Count+1];
        foreach(var Point in Triangles){Starts[Point+1]++;}
        for(var Index=0;Index<Count;Index++){Starts[Index+1]+=Starts[Index];}
        var Filled=Starts[..Count];
        var Rings=new int[Triangles.Length];
        for(var Corner=0;Corner<Triangles.Length;Corner++){Rings[Filled[Triangles[Corner]]++]=Corner/3;}
        return (Starts,Rings);
    }
    private ReadOnlySpan<int>RingOf(int Point)=>this.Rings.AsSpan(this.RingStarts[Point]..this.RingStarts[Point+1]);
    /// <summary>このフレームは動かない。外側の布に、前のフレームの動きを渡さない。</summary>
    internal void Rest()=>this.Place.CopyTo(this.Earlier,0);
    private void Wear(ReadOnlySpan<GarmentSimulation>Inside){
        var Same=this.Unders.Count==Inside.Length;
        for(var Index=0;Same&&Index<Inside.Length;Index++){Same=ReferenceEquals(this.Unders[Index].Cloth,Inside[Index]);}
        if(Same){return;}
        this.Unders.Clear();
        foreach(var Cloth in Inside){this.Unders.Add(new(Cloth,this.Place.Length));}
    }
    /// <summary>内側の布のこの刻みの場所を求め、近い点の組を選ぶ。</summary>
    private void FindUnder(float Along){
        foreach(var Under in this.Unders){
            var Cloth=Under.Cloth;
            for(var Index=0;Index<Under.Place.Length;Index++){Under.Place[Index]=Vector3.Lerp(Cloth.Earlier[Index],Cloth.Place[Index],Along);}
            var Gap=this.Asset.Settings.Thickness;
            var Reach=Cloth.MeanEdge*LayerDepth+Gap;
            Under.Inner.Fill(Under.Place,Reach);
            for(var Index=0;Index<Under.Below.Length;Index++){Under.Below[Index]=Under.Inner.Nearest(Under.Place,this.Next[Index]);}
            Under.Outer.Fill(this.Next,MathF.Max(this.MeanEdge*1.5f,Gap));
            for(var Index=0;Index<Under.Above.Length;Index++){Under.Above[Index]=Under.Outer.Nearest(this.Next,Under.Place[Index]);}
        }
    }
    /// <summary>内側の布の表から、決めた隙間だけ外へ出す。内側の布は動かさない。</summary>
    private void Cover(){
        var Gap=this.Asset.Settings.Thickness;
        foreach(var Under in this.Unders){
            for(var Index=0;Index<Under.Below.Length;Index++){
                if(Under.Below[Index]>=0&&this.Loose[Index]!=0f){this.Next[Index]=Outside(Under,Under.Below[Index],this.Next[Index],Gap);}
            }
            // 点どうしが外へ出ていても、内側の布の角が、外側の布の面の真ん中から出ることがある。
            for(var Index=0;Index<Under.Above.Length;Index++){
                if(Under.Above[Index]>=0){this.Lift(Under.Above[Index],Under.Place[Index],Under.Cloth.Normal[Index],Gap,Under.Cloth.MeanEdge*LayerDepth);}
            }
        }
    }
    private static Vector3 Outside(Under Under,int Near,Vector3 Point,float Gap){
        var (Cloth,Place)=(Under.Cloth,Under.Place);
        var Triangles=Cloth.Asset.Triangles;
        var Least=float.MaxValue;
        var (Foot,Normal)=(Vector3.Zero,Vector3.Zero);
        foreach(var Triangle in Cloth.RingOf(Near)){
            var (A,B,C)=(Triangles[Triangle*3],Triangles[Triangle*3+1],Triangles[Triangle*3+2]);
            var Share=Closest(Point,Place[A],Place[B],Place[C]);
            var At=Place[A]*Share.X+Place[B]*Share.Y+Place[C]*Share.Z;
            var Far=Vector3.DistanceSquared(At,Point);
            if(Far>=Least){continue;}
            (Least,Foot,Normal)=(Far,At,Cloth.Normal[A]*Share.X+Cloth.Normal[B]*Share.Y+Cloth.Normal[C]*Share.Z);
        }
        if(!(Normal.LengthSquared()>1e-12f)){return Point;}
        Normal=Vector3.Normalize(Normal);
        var Away=Point-Foot;
        var Height=Vector3.Dot(Away,Normal);
        // 布の端の先にある点は、表にも裏にも無い。
        if(Height>=Gap||Height<-Cloth.MeanEdge*LayerDepth||(Away-Normal*Height).Length()>Gap+MathF.Abs(Height)*0.5f){return Point;}
        return Point+Normal*(Gap-Height);
    }
    /// <summary>内側の点の真上または真下にある、この布の面を、点の外へ持ち上げる。</summary>
    private void Lift(int Near,Vector3 Point,Vector3 Normal,float Gap,float Depth){
        var Triangles=this.Asset.Triangles;
        var (Best,Height,Share)=(-1,float.MaxValue,Vector3.Zero);
        foreach(var Triangle in this.RingOf(Near)){
            var (A,B,C)=(this.Next[Triangles[Triangle*3]],this.Next[Triangles[Triangle*3+1]],this.Next[Triangles[Triangle*3+2]]);
            var Face=Vector3.Cross(B-A,C-A);
            var Twice=Face.LengthSquared();
            var Facing=Vector3.Dot(Normal,Face);
            // 面がほとんど立っていると、真上が決まらない。
            if(Twice<1e-20f||Facing*Facing<Twice*0.04f){continue;}
            var Up=Vector3.Dot(A-Point,Face)/Facing;
            if(MathF.Abs(Up)>=MathF.Abs(Height)){continue;}
            var At=Point+Normal*Up;
            var (ShareA,ShareB)=(Vector3.Dot(Vector3.Cross(C-B,At-B),Face)/Twice,Vector3.Dot(Vector3.Cross(A-C,At-C),Face)/Twice);
            if(ShareA<0f||ShareB<0f||ShareA+ShareB>1f){continue;}
            (Best,Height,Share)=(Triangle,Up,new(ShareA,ShareB,1f-ShareA-ShareB));
        }
        if(Best<0||Height>=Gap||Height<-Depth){return;}
        var (First,Second,Third)=(Triangles[Best*3],Triangles[Best*3+1],Triangles[Best*3+2]);
        var Sum=this.Loose[First]*Share.X*Share.X+this.Loose[Second]*Share.Y*Share.Y+this.Loose[Third]*Share.Z*Share.Z;
        if(Sum==0f){return;}
        var Correction=Normal*((Gap-Height)/Sum);
        this.Next[First]+=Correction*(this.Loose[First]*Share.X);
        this.Next[Second]+=Correction*(this.Loose[Second]*Share.Y);
        this.Next[Third]+=Correction*(this.Loose[Third]*Share.Z);
    }
    /// <summary>体に付いた形へ置いた直後に、速さを付けずに重なりを直す。</summary>
    private void StartOutside(){
        if(this.Unders.Count==0){return;}
        this.Place.CopyTo(this.Next,0);
        for(var Pass=0;Pass<LayerStartPasses;Pass++){
            this.FindUnder(1f);
            this.Cover();
        }
        this.Next.CopyTo(this.Place,0);
    }
    /// <summary>三角形の上の、いちばん近い場所。3 つの角の重みで返す。</summary>
    private static Vector3 Closest(Vector3 Point,Vector3 A,Vector3 B,Vector3 C){
        var (ToB,ToC,FromA,FromB,FromC)=(B-A,C-A,Point-A,Point-B,Point-C);
        var (AlongB,AlongC)=(Vector3.Dot(ToB,FromA),Vector3.Dot(ToC,FromA));
        if(AlongB<=0f&&AlongC<=0f){return Vector3.UnitX;}
        var (BesideB,BesideC)=(Vector3.Dot(ToB,FromB),Vector3.Dot(ToC,FromB));
        if(BesideB>=0f&&BesideC<=BesideB){return Vector3.UnitY;}
        var ShareC=AlongB*BesideC-BesideB*AlongC;
        if(ShareC<=0f&&AlongB>=0f&&BesideB<=0f){
            var Way=AlongB/(AlongB-BesideB);
            return new(1f-Way,Way,0f);
        }
        var (PastB,PastC)=(Vector3.Dot(ToB,FromC),Vector3.Dot(ToC,FromC));
        if(PastC>=0f&&PastB<=PastC){return Vector3.UnitZ;}
        var ShareB=PastB*AlongC-AlongB*PastC;
        if(ShareB<=0f&&AlongC>=0f&&PastC<=0f){
            var Way=AlongC/(AlongC-PastC);
            return new(1f-Way,0f,Way);
        }
        var ShareA=BesideB*PastC-PastB*BesideC;
        if(ShareA<=0f&&BesideC-BesideB>=0f&&PastB-PastC>=0f){
            var Way=(BesideC-BesideB)/(BesideC-BesideB+PastB-PastC);
            return new(0f,1f-Way,Way);
        }
        return new Vector3(ShareA,ShareB,ShareC)/(ShareA+ShareB+ShareC);
    }
}
/// <summary>近い点を探すための、ます目の引き出し。違うますが同じ引き出しに入ることがあるので、読むときにますを比べる。</summary>
internal sealed class PointGrid(int Count){
    private readonly int[]Heads=new int[BitOperations.RoundUpToPowerOf2((uint)Math.Max(Count,1))*2];
    private readonly int[]Chain=new int[Count];
    private readonly (int X,int Y,int Z)[]Homes=new(int,int,int)[Count];
    private float Size=1f;
    private (int X,int Y,int Z)Cell(Vector3 Point)=>((int)MathF.Floor(Point.X/this.Size),(int)MathF.Floor(Point.Y/this.Size),(int)MathF.Floor(Point.Z/this.Size));
    private ref int Drawer(int X,int Y,int Z)=>ref this.Heads[(X*73856093^Y*19349663^Z*83492791)&(this.Heads.Length-1)];
    /// <param name="Reach"><see cref="Nearest"/> が探す距離。</param>
    internal void Fill(ReadOnlySpan<Vector3>Points,float Reach){
        this.Size=MathF.Max(Reach,1e-6f);
        Array.Fill(this.Heads,-1);
        for(var Index=0;Index<Points.Length;Index++){
            this.Homes[Index]=this.Cell(Points[Index]);
            ref var Head=ref this.Drawer(this.Homes[Index].X,this.Homes[Index].Y,this.Homes[Index].Z);
            this.Chain[Index]=Head;
            Head=Index;
        }
    }
    /// <summary>届く距離の中で、いちばん近い点の番号。無ければ -1。</summary>
    internal int Nearest(ReadOnlySpan<Vector3>Points,Vector3 From){
        var (Best,Least)=(-1,this.Size*this.Size);
        var Home=this.Cell(From);
        for(var X=Home.X-1;X<=Home.X+1;X++){
            for(var Y=Home.Y-1;Y<=Home.Y+1;Y++){
                for(var Z=Home.Z-1;Z<=Home.Z+1;Z++){
                    for(var Point=this.Drawer(X,Y,Z);Point>=0;Point=this.Chain[Point]){
                        if(this.Homes[Point]!=(X,Y,Z)){continue;}
                        var Far=Vector3.DistanceSquared(Points[Point],From);
                        if(Far<Least){(Best,Least)=(Point,Far);}
                    }
                }
            }
        }
        return Best;
    }
}
