using System.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>壊れる物の割れ方を値にして、同じ割れ方へ戻せること。</summary>
public sealed class FractureStateSpec {
    private static readonly PrefractureAsset Row=Cook();
    /// <summary>横に並んだ 5 つの箱。隣どうしが、番号の順に 4 本の結合でつながる。</summary>
    private static PrefractureAsset Cook(){
        var Pieces=Enumerable.Range(0,5).Select(static Index=>(Vector3[])[.. Enumerable.Range(0,8).Select(Corner=>new Vector3(Index,0,0)+0.5f*new Vector3((Corner&1)*2-1,(Corner>>1&1)*2-1,(Corner>>2&1)*2-1))]).ToArray();
        Assert.True(PrefractureAssembler.TryAssemble(Pieces,"abcdef",new(FragmentCount:1,Seed:0,Density:2500,BondStrengthPerArea:100),out var Asset,out var Error),Error);
        Assert.Equal(4,Asset!.Bonds.Count);
        return Asset;
    }
    private static FractureState Create(LogicalScalar Retention)=>new(Row,new FractureSettings(1,0,false,Retention,1000));
    [Fact]public void Age(){
        {
            // まとめて進めても、1 ティックずつ進めても、同じだけ薄れる。
            var One=Create(LogicalScalar.FromRatio(9,10));
            One.AddStrain(1,900);
            One.Resolve([]);
            var Many=Create(LogicalScalar.FromRatio(9,10));
            Assert.True(Many.TryLoad(One.Save()));
            for(var Tick=0;Tick<20;Tick++){ One.Resolve([]); }
            Many.Age(20);
            Assert.True(One.InternalStrainOf(1)>LogicalScalar.Zero);
            Assert.Equal(One.Save(),Many.Save());
        }
        {
            // 薄れない設定では、どれだけ進めても残る。
            var State=Create(LogicalScalar.One);
            State.AddStrain(1,900);
            State.Resolve([]);
            var Before=State.Save();
            State.Age(long.MaxValue);
            Assert.Equal(Before,State.Save());
            Assert.True(State.HasInternalStrain);
        }
        {
            // 薄れ切ったら、そこで終わる。
            var State=Create(LogicalScalar.FromRatio(1,2));
            State.AddStrain(1,900);
            State.Resolve([]);
            State.Age(long.MaxValue);
            Assert.False(State.HasInternalStrain);
        }
    }
    [Fact]public void Save(){
        {
            // 値の書き方は決まっている。
            var State=Create(LogicalScalar.One);
            Assert.Equal(new FractureMemory("0","","0<-1:0,1,2,3,4",1),State.Save());
            State.AddStrain(1,2000);
            State.AddStrain(3,250);
            State.Resolve([]);
            Assert.Equal(new FractureMemory("2","3:250","1<0:0,1;2<0:2,3,4",3),State.Save());
        }
        {
            // 値が変わった時だけ、番号が増える。
            var State=Create(LogicalScalar.One);
            var Changes=State.Changes;
            State.Resolve([]);
            Assert.Equal(Changes,State.Changes);
            State.AddStrain(1,2000);
            State.Resolve([]);
            Assert.True(State.Changes>Changes);
            Changes=State.Changes;
            Assert.True(State.Remove(1));
            Assert.True(State.Changes>Changes);
            Changes=State.Changes;
            Assert.False(State.Remove(1));
            Assert.Equal(Changes,State.Changes);
        }
    }
    [Fact]public void TryLoad(){
        {
            // 戻した後も、同じように割れ続ける。消えた破片は消えたままで、番号も続きから付く。
            var First=Create(LogicalScalar.FromRatio(9,10));
            First.AddStrain(1,2000);
            First.AddStrain(3,600);
            First.Resolve([]);
            Assert.True(First.Remove(1));
            var Second=Create(LogicalScalar.FromRatio(9,10));
            Assert.True(Second.TryLoad(First.Save()));
            Assert.Equal(First.Save(),Second.Save());
            Assert.Equal(First.BrokenBondCount,Second.BrokenBondCount);
            Assert.False(Second.IsWhole);
            foreach(var State in (FractureState[])[First,Second]){
                State.AddStrain(3,600);
                State.Resolve([]);
            }
            Assert.Equal(First.Save(),Second.Save());
            Assert.Equal([3,4],Second.Pieces.Select(static Piece=>Piece.Id));
            Assert.Equal(First.Pieces.Select(static Piece=>(Piece.Center,Piece.Mass)),Second.Pieces.Select(static Piece=>(Piece.Center,Piece.Mass)));
        }
        {
            // 素材に合わない値は断る。
            var Whole=Create(LogicalScalar.One).Save();
            FractureMemory[]Wrong=[
                default,
                Whole with { Broken="" },Whole with { Broken="00" },Whole with { Broken="g" },
                Whole with { Strain="4:1" },Whole with { Strain="1" },Whole with { Strain="1:x" },Whole with { Strain="1:-1" },Whole with { Broken="2",Strain="1:5" },
                Whole with { Pieces="0" },Whole with { Pieces="0:0" },Whole with { Pieces="1<0:0" },Whole with { Pieces="0<x:0" },Whole with { Pieces="0<-1:" },Whole with { Pieces="0<-1:5" },
                Whole with { Pieces="0<-1:1,0" },Whole with { Pieces="0<-1:0,0" },Whole with { NextPiece=2,Pieces="0<-1:0;0<-1:1" },Whole with { NextPiece=2,Pieces="0<-1:0;1<-1:0" },
            ];
            Assert.All(Wrong,static Memory=>Assert.False(Create(LogicalScalar.One).TryLoad(in Memory),Memory.ToString()));
        }
    }
}
