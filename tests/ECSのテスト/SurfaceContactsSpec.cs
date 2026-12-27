using System.Numerics;
using CSharpGameEngine.Runtime.Deformable;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 布の当たり判定の試験。布を動かす計算も、貫いているかの判定も、実装とは別にこの中で書く。
/// 貫いている組は、全部の辺と全部の三角形を総当たりで調べて数える。
/// </summary>
public class SurfaceContactsSpec {
    [Fact]public void SheetDroppedOnAnotherStaysAbove(){
        var Scene=new Scene();
        var Lower=Scene.Sheet(13,13,1f,new(0f,0f,0f),static(Column,Row)=>(Column==0||Column==12)&&(Row==0||Row==12));
        var Upper=Scene.Sheet(11,11,0.6f,new(0.013f,0.3f,0.017f),static(_,_)=>false);
        Assert.True(Scene.Run(1.5f,Contacts:false).Crossings>0,"当たりを切ると貫くはずの場面になっていない。");
        var Result=Scene.Run(1.5f,Contacts:true);
        Assert.Equal(0,Result.Crossings);
        // 下の布は器の形にたわむので、高さは真ん中の点どうしで比べる。
        Assert.True(Scene.Centre(Result.Places,Upper).Y>Scene.Centre(Result.Places,Lower).Y,"上の布が下へ抜けた。");
    }
    [Fact]public void FastSheetDoesNotTunnel(){
        var Scene=new Scene();
        var Lower=Scene.Sheet(13,13,1f,new(0f,0f,0f),static(Column,Row)=>Column==0||Column==12||Row==0||Row==12);
        var Upper=Scene.Sheet(9,9,0.4f,new(0.011f,0.2f,0.007f),static(_,_)=>false,new(0f,-12f,0f));
        var Passed=Scene.Run(0.5f,Contacts:false).Places;
        Assert.True(Scene.Mean(Passed,Upper).Y<Scene.Mean(Passed,Lower).Y,"当たりを切ると下へ抜けるはずの場面になっていない。");
        var Result=Scene.Run(0.5f,Contacts:true);
        Assert.Equal(0,Result.Crossings);
        Assert.True(Scene.Mean(Result.Places,Upper).Y>Scene.Mean(Result.Places,Lower).Y,"速い布が抜けた。");
    }
    [Fact]public void TwistedSheetDoesNotPassThroughItself(){
        var Scene=new Scene();
        // 上の辺を止め、下の辺を縦の軸の周りに 1 回転させる。
        Scene.Sheet(13,25,0.4f,new(0f,0f,0f),static(_,Row)=>Row==0||Row==24,Upright:true,Height:0.8f,
            Drive:static(Column,Row,Rest,Time)=>{
                if(Row==0){ return Rest; }
                var Angle=MathF.Min(Time/2f,1f)*MathF.Tau;
                var Lift=MathF.Min(Time/2f,1f)*0.15f;
                return new(Rest.X*MathF.Cos(Angle),Rest.Y+Lift,Rest.X*MathF.Sin(Angle));
            });
        Assert.True(Scene.Run(2.5f,Contacts:false).Crossings>0,"当たりを切ると貫くはずの場面になっていない。");
        Assert.Equal(0,Scene.Run(2.5f,Contacts:true).Crossings);
    }
    [Fact]public void ThreeSheetsPileUpInOrder(){
        var Scene=new Scene();
        var Floor=Scene.Sheet(13,13,1f,new(0f,0f,0f),static(Column,Row)=>Column==0||Column==12||Row==0||Row==12);
        var Middle=Scene.Sheet(9,9,0.5f,new(0.009f,0.08f,0.013f),static(_,_)=>false);
        var Top=Scene.Sheet(9,9,0.5f,new(-0.021f,0.16f,-0.008f),static(_,_)=>false);
        var Result=Scene.Run(1.5f,Contacts:true);
        Assert.Equal(0,Result.Crossings);
        Assert.True(Scene.Centre(Result.Places,Top).Y>Scene.Centre(Result.Places,Middle).Y);
        Assert.True(Scene.Centre(Result.Places,Middle).Y>Scene.Centre(Result.Places,Floor).Y);
    }
    [Fact]public void LayersThatAlreadyTouchStayCalm(){
        // 髪の房のように、最初から厚みより近く重ねて作った形は、弾けない。
        var Scene=new Scene(){ Gravity=Vector3.Zero };
        Scene.Sheet(9,9,0.4f,new(0f,0f,0f),static(_,_)=>false);
        Scene.Sheet(9,9,0.4f,new(0f,0.002f,0f),static(_,_)=>false);
        var Start=Scene.Rest();
        var Result=Scene.Run(0.5f,Contacts:true);
        for(var Index=0;Index<Start.Length;Index++){
            Assert.True(Vector3.Distance(Start[Index],Result.Places[Index])<0.003f,$"点 {Index} が {Vector3.Distance(Start[Index],Result.Places[Index])} m 動いた。");
        }
    }
    [Fact]public void DistantPointsAreNotMoved(){
        Vector3[]Rest=[new(0,0,0),new(1,0,0),new(0,0,1),new(0,1,0),new(1,1,0),new(0,1,1)];
        int[]Triangles=[0,1,2,3,4,5];
        int[]Edges=[0,1,1,2,2,0,3,4,4,5,5,3];
        var Contacts=new SurfaceContacts(Rest,Triangles,Edges,[true,true,true,true,true,true],[0.01f,0.01f,0.01f,0.01f,0.01f,0.01f],new int[6],[true]);
        Vector3[]Start=[..Rest];
        Vector3[]Place=[..Rest.Select(static Value=>Value+new Vector3(0.001f,0f,0f))];
        Vector3[]Wanted=[..Place];
        Contacts.Resolve(Start,Place);
        Assert.Equal(Wanted,Place);
        // 上の三角形が下の三角形を突き抜ける動きは、止める。
        for(var Index=3;Index<6;Index++){ Place[Index]=Start[Index]-new Vector3(0f,1.5f,0f); }
        Contacts.Resolve(Start,Place);
        for(var Index=3;Index<6;Index++){ Assert.True(Place[Index].Y>Place[0].Y,$"点 {Index} が抜けた。"); }
    }
    private delegate Vector3 Driver(int Column,int Row,Vector3 Rest,float Time);
    /// <summary>試験の中だけで使う布の動き。隣との距離を保つ、素朴な計算。</summary>
    private sealed class Scene {
        private const float Step=1f/240f;
        internal Vector3 Gravity=new(0f,-9f,0f);
        private readonly List<Vector3>Points=[];
        private readonly List<Vector3>Velocity=[];
        private readonly List<int>Triangles=[];
        private readonly List<int>Edges=[];
        private readonly List<(int A,int B,float Length,float Strength)>Links=[];
        private readonly List<bool>Movable=[];
        private readonly List<int>Group=[];
        private readonly List<(int Index,int Column,int Row,Driver Drive)>Driven=[];
        private int Groups;
        internal Vector3[]Rest()=>[..this.Points];
        internal static Vector3 Mean(Vector3[]Places,Range Range){
            var Part=Places[Range];
            return Part.Aggregate(Vector3.Zero,static(Sum,Value)=>Sum+Value)/Part.Length;
        }
        /// <summary>点の数が縦も横も奇数の布の、真ん中の点。</summary>
        internal static Vector3 Centre(Vector3[]Places,Range Range){
            var Part=Places[Range];
            return Part[Part.Length/2];
        }
        internal Range Sheet(int Columns,int Rows,float Width,Vector3 Centre,Func<int,int,bool>Pinned,Vector3 Speed=default,bool Upright=false,float Height=0f,Driver?Drive=null){
            var First=this.Points.Count;
            var Deep=Height>0f?Height:Width;
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){
                    var Across=(Column/(float)(Columns-1)-0.5f)*Width;
                    var Along=(Row/(float)(Rows-1)-0.5f)*Deep;
                    this.Points.Add(Centre+(Upright?new Vector3(Across,-Along,0f):new Vector3(Across,0f,Along)));
                    this.Velocity.Add(Speed);
                    var Held=Pinned(Column,Row);
                    this.Movable.Add(!Held);
                    this.Group.Add(this.Groups);
                    if(Held&&Drive is not null){ this.Driven.Add((First+Row*Columns+Column,Column,Row,Drive)); }
                }
            }
            HashSet<(int,int)>Seen=[];
            void Edge(int A,int B){ if(Seen.Add((Math.Min(A,B),Math.Max(A,B)))){ this.Edges.Add(A);this.Edges.Add(B); } }
            void Link(int A,int B,float Strength)=>this.Links.Add((A,B,Vector3.Distance(this.Points[A],this.Points[B]),Strength));
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){
                    var A=First+Row*Columns+Column;
                    if(Column+1<Columns){ Link(A,A+1,1f); }
                    if(Row+1<Rows){ Link(A,A+Columns,1f); }
                    if(Column+2<Columns){ Link(A,A+2,0.05f); }
                    if(Row+2<Rows){ Link(A,A+2*Columns,0.05f); }
                    if(Column+1<Columns&&Row+1<Rows){
                        Link(A,A+Columns+1,0.5f);Link(A+1,A+Columns,0.5f);
                        foreach(var (X,Y,Z) in (ReadOnlySpan<(int,int,int)>)[(A,A+1,A+Columns),(A+1,A+Columns+1,A+Columns)]){
                            this.Triangles.Add(X);this.Triangles.Add(Y);this.Triangles.Add(Z);
                            Edge(X,Y);Edge(Y,Z);Edge(Z,X);
                        }
                    }
                }
            }
            this.Groups++;
            return First..this.Points.Count;
        }
        /// <summary>動かして、刻みごとに貫いている組を数える。返す数は、全部の刻みの中で最も多い数。</summary>
        internal (int Crossings,Vector3[]Places) Run(float Seconds,bool Contacts){
            Vector3[]Rest=[..this.Points];
            Vector3[]Place=[..this.Points];
            Vector3[]Speed=[..this.Velocity];
            Vector3[]Start=new Vector3[Place.Length];
            int[]Triangles=[..this.Triangles];
            int[]Edges=[..this.Edges];
            var Solver=new SurfaceContacts(Rest,Triangles,Edges,[..this.Movable],[..Enumerable.Repeat(0.01f,Place.Length)],[..this.Group],[..Enumerable.Repeat(true,this.Groups)]);
            var Worst=0;
            var Steps=(int)MathF.Round(Seconds/Step);
            for(var Tick=0;Tick<Steps;Tick++){
                Place.CopyTo(Start,0);
                for(var Index=0;Index<Place.Length;Index++){
                    if(!this.Movable[Index]){ continue; }
                    Place[Index]+=(Speed[Index]*0.995f+this.Gravity*Step)*Step;
                }
                foreach(var (Index,Column,Row,Drive) in this.Driven){ Place[Index]=Drive(Column,Row,Rest[Index],(Tick+1)*Step); }
                for(var Pass=0;Pass<4;Pass++){
                    foreach(var (A,B,Length,Strength) in this.Links){
                        var Along=Place[B]-Place[A];
                        var Now=Along.Length();
                        var Weight=(this.Movable[A]?1f:0f)+(this.Movable[B]?1f:0f);
                        if(Now<1e-7f||Weight==0f){ continue; }
                        var Fix=Along*((Now-Length)/Now*Strength/Weight);
                        if(this.Movable[A]){ Place[A]+=Fix; }
                        if(this.Movable[B]){ Place[B]-=Fix; }
                    }
                }
                if(Contacts){ Solver.Resolve(Start,Place); }
                for(var Index=0;Index<Place.Length;Index++){ Speed[Index]=(Place[Index]-Start[Index])/Step; }
                if(Tick%8==7||Tick==Steps-1){ Worst=Math.Max(Worst,Crossing.Count(Place,Triangles,Edges)); }
            }
            foreach(var Value in Place){ Assert.True(float.IsFinite(Value.LengthSquared()),"点の場所が数でなくなった。"); }
            return (Worst,Place);
        }
    }
}
/// <summary>辺が三角形を貫いている組を、総当たりで数える。</summary>
internal static class Crossing {
    internal static int Count(IReadOnlyList<Vector3>Places,IReadOnlyList<int>Triangles,IReadOnlyList<int>Edges){
        var Total=0;
        for(var Edge=0;Edge<Edges.Count;Edge+=2){
            var P=Edges[Edge];var Q=Edges[Edge+1];
            var From=Places[P];var To=Places[Q];
            var Low=Vector3.Min(From,To);var High=Vector3.Max(From,To);
            for(var Triangle=0;Triangle<Triangles.Count;Triangle+=3){
                var A=Triangles[Triangle];var B=Triangles[Triangle+1];var C=Triangles[Triangle+2];
                if(A==P||A==Q||B==P||B==Q||C==P||C==Q){ continue; }
                var Va=Places[A];var Vb=Places[B];var Vc=Places[C];
                var Min=Vector3.Min(Va,Vector3.Min(Vb,Vc));var Max=Vector3.Max(Va,Vector3.Max(Vb,Vc));
                if(Low.X>Max.X||High.X<Min.X||Low.Y>Max.Y||High.Y<Min.Y||Low.Z>Max.Z||High.Z<Min.Z){ continue; }
                if(Pierces(From,To,Va,Vb,Vc)){ Total++; }
            }
        }
        return Total;
    }
    private static bool Pierces(Vector3 From,Vector3 To,Vector3 A,Vector3 B,Vector3 C){
        var Direction=To-From;
        var E1=B-A;var E2=C-A;
        var H=Vector3.Cross(Direction,E2);
        var Determinant=(double)Vector3.Dot(E1,H);
        if(Math.Abs(Determinant)<1e-12){ return false; }
        var S=From-A;
        var U=Vector3.Dot(S,H)/Determinant;
        if(U<=1e-4||U>=1-1e-4){ return false; }
        var Q=Vector3.Cross(S,E1);
        var V=Vector3.Dot(Direction,Q)/Determinant;
        if(V<=1e-4||U+V>=1-1e-4){ return false; }
        var T=Vector3.Dot(E2,Q)/Determinant;
        return T>1e-4&&T<1-1e-4;
    }
}
