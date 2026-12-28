using AIGameEngine.UnrealImport;
using Xunit;
namespace UnrealImportTests;
public sealed class Part {
    private static AIGameEngine.UnrealImport.Part Piece(string Name,string? Parent)=>new(){ Name=Name,Class="SceneComponent",ClassPath="/Script/Engine.SceneComponent",HasPlace=true,Parent=Parent };
    private static UnrealObject Actor(string? Root){
        var Result=new UnrealObject{ Kind="Actor",Name="台" };
        if(Root is not null){ Result.Properties.Add(new("RootComponent","\""+Root+"\"")); }
        return Result;
    }
    [Fact,Trait("Category","Unit")]public void RootOf(){
        {
            //くっ付けた先の部品が、自分の部品と同じ名前でも、書き出しの通りの根を選ぶ
            List<AIGameEngine.UnrealImport.Part> Parts=[Piece("見た目","根"),Piece("根","根")];
            Assert.Equal("根",AIGameEngine.UnrealImport.Part.RootOf(Parts,Actor("根"))?.Name);
        }
        {
            //書き出しに根が無い物は、親が自分の中に無い部品を選ぶ
            List<AIGameEngine.UnrealImport.Part> Parts=[Piece("見た目","根"),Piece("根","ほかの物の部品")];
            Assert.Equal("根",AIGameEngine.UnrealImport.Part.RootOf(Parts,Actor(null))?.Name);
            Assert.Equal("根",AIGameEngine.UnrealImport.Part.RootOf(Parts,null)?.Name);
        }
        {
            //書いてある根が部品の中に無ければ、親で見分ける
            Assert.Equal("根",AIGameEngine.UnrealImport.Part.RootOf([Piece("根",null)],Actor("無い物"))?.Name);
        }
        {
            //部品が無ければ、根も無い
            Assert.Null(AIGameEngine.UnrealImport.Part.RootOf([],Actor("根")));
        }
    }
    [Fact,Trait("Category","Unit")]public void Spots(){
        static AIGameEngine.UnrealImport.Part Rows(Place Place,string Matrix){
            var Result=new AIGameEngine.UnrealImport.Part{ Name="並び",Class="InstancedStaticMeshComponent",ClassPath="/Script/Engine.InstancedStaticMeshComponent",HasPlace=true,Instances=[Place] };
            var Written=new UnrealObject{ Kind="Object",Name="並び" };
            Written.Properties.Add(new("PerInstanceSMData(0)",Matrix));
            Result.Take(Written);
            return Result;
        }
        {
            //幅が 0 の板は、向きの失われた書き出しではなく、元の行列の向きに置く
            var Spot=Assert.Single(Rows(new(250,0,0,0,0,0,1,1,0,0.75),"(Transform=(XPlane=(W=0.0,X=0.0,Y=0.0,Z=1.0),YPlane=(W=0.0,X=0.0,Y=0.0,Z=0.0),ZPlane=(W=0.0,X=-0.75,Y=0.0,Z=0.0),WPlane=(W=1.0,X=250.0,Y=0.0,Z=0.0)))").Spots());
            Assert.Equal((250,1,0,0.75),(Spot.X,Spot.Sx,Spot.Sy,Spot.Sz));
            var (X,Y,Z)=Spot.Rotate(1,0,0);
            Assert.Equal((0,0,1),(Math.Round(X,9)+0,Math.Round(Y,9)+0,Math.Round(Z,9)+0));
            (X,Y,Z)=Spot.Rotate(0,0,1);
            Assert.Equal((-1,0,0),(Math.Round(X,9)+0,Math.Round(Y,9)+0,Math.Round(Z,9)+0));
        }
        {
            //2 つの軸が 0 でも、残った軸の向きは合う
            var Spot=Assert.Single(Rows(new(0,0,0,0,0,0,1,0,0,2),"(Transform=(XPlane=(X=0.0,Y=0.0,Z=0.0),YPlane=(X=0.0,Y=0.0,Z=0.0),ZPlane=(X=0.0,Y=2.0,Z=0.0),WPlane=(X=0.0,Y=0.0,Z=0.0)))").Spots());
            var (X,Y,Z)=Spot.Rotate(0,0,1);
            Assert.Equal((0,1,0),(Math.Round(X,9)+0,Math.Round(Y,9)+0,Math.Round(Z,9)+0));
        }
        {
            //大きさのある物は、書き出しの置き方を使う
            var Place=new Place(1,2,3,0,0,0,1,1,2,3);
            Assert.Equal(Place,Assert.Single(Rows(Place,"(Transform=(WPlane=(X=9.0)))").Spots()));
        }
        {
            //並べた形でなければ、何も返さない
            Assert.Empty(Piece("根",null).Spots());
        }
    }
}
