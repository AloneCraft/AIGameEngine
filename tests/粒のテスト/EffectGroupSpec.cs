using System.Numerics;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests;

public sealed class EffectGroupSpec {
    private static EffectPose PoseAt(Logical.Vector3 Place)=>new(Place,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ);
    private static EffectGroup New(int Kinds=2)=>new(FountainEffect.Program,Kinds,60);
    private static readonly Entity Thing=new(7);
    private static uint[]RecordOf(EffectTick Tick,int Index)=>Tick.Given[(Tick.BirthsAt+Index*4)..(Tick.BirthsAt+Index*4+4)];

    [Fact]public void Emit(){
        //1 個に満たない分を次へ回すので、長く動かしても数がずれない
        var Group=New();
        var Total=0;
        for(var Tick=0;Tick<600;Tick++){
            var Placed=Group.Place(Thing,PoseAt(default))!;
            Group.Emit(Placed,0,7.3f);
            Group.CommitTick();
            var Work=Group.Submit(0f)!;
            var Only=Assert.Single(Work.Ticks);
            Total+=Only.Born;
            //粒の通し番号は、間があかない
            if(Only.Births>0){ Assert.Equal((uint)(Total-Only.Born),RecordOf(Only,0)[2]); }
        }
        Assert.InRange(Total,72,73);
        //数でない値や、負の値では、何も生まれない
        foreach(var Bad in new[]{ float.NaN,-5f,float.NegativeInfinity }){
            Group.Emit(Group.Place(Thing,PoseAt(default))!,0,Bad);
            Group.CommitTick();
            Assert.InRange(Assert.Single(Group.Submit(0f)!.Ticks).Born,0,1);
        }
    }

    [Fact]public void Burst(){
        //置いた刻みにだけ、まとめて生まれる
        var Group=New();
        foreach(var Wanted in new[]{ 40,0,0 }){
            Group.Burst(Group.Place(Thing,PoseAt(default))!,1,40);
            Group.CommitTick();
            Assert.Equal(Wanted,Assert.Single(Group.Submit(0f)!.Ticks).Born);
        }
    }

    [Fact]public void Hear(){
        //出来事は、次に集める刻みで 1 度だけ使う。置いた物の全部が受ける
        var Group=New(1);
        Group.Hear(0,new Hit{ Power=2f });
        Group.Hear(0,new Hit{ Power=3f });
        Assert.Equal(new[]{ 2f,3f },Group.Heard<Hit>(0).ToArray().Select(static Item=>Item.Power));
        Group.CommitTick();
        Assert.True(Group.Heard<Hit>(0).IsEmpty);
    }

    [Fact]public void CommitTick(){
        {
            //描く側が間に合わなければ、古い刻みを捨てて数える
            var Group=New();
            for(var Tick=0;Tick<EffectGroup.MaximumTicks+3;Tick++){
                Group.Place(Thing,PoseAt(default));
                Group.CommitTick();
            }
            var Work=Group.Submit(0f)!;
            Assert.Equal(EffectGroup.MaximumTicks,Work.Ticks.Length);
            Assert.Equal(3,Group.SkippedTicks);
            Assert.Equal(4ul,Work.Ticks[0].Number);
        }
        {
            //大切な物が先に生まれる。同じ大切さなら、集めた順のまま
            var Group=New();
            var Order=new[]{ (Id:1,Importance:0f),(Id:2,Importance:2f),(Id:3,Importance:2f) };
            foreach(var (Id,Importance) in Order){ Group.Burst(Group.Place(new(Id),PoseAt(default),(uint)Id,Importance)!,1,10*Id); }
            Group.CommitTick();
            var Tick=Assert.Single(Group.Submit(0f)!.Ticks);
            Assert.Equal(new uint[]{ 0u,20u,50u },Enumerable.Range(0,3).Select(Index=>RecordOf(Tick,Index)[0]));
            Assert.Equal(new uint[]{ 1u,2u,0u },Enumerable.Range(0,3).Select(Index=>RecordOf(Tick,Index)[1]));
        }
    }

    [Fact]public void Place(){
        {
            //固定点から遠くへ動いたら、新しい固定点を使う。前の粒は、前の固定点で測ったまま残る
            var Group=New();
            var Placed=Group.Place(Thing,PoseAt(default))!;
            Assert.Equal(1,Placed.AnchorCount);
            Group.CommitTick();
            Assert.Same(Placed,Group.Place(Thing,PoseAt(new(900f,0f,0f))));
            Assert.Equal(1,Placed.AnchorCount);
            Group.CommitTick();
            Group.Place(Thing,PoseAt(new(1500f,0f,0f)));
            Assert.Equal(2,Placed.AnchorCount);
            Group.Row(Placed,0,out var Fresh);
            Group.Row(Placed,1,out var Old);
            Assert.Equal(Vector3.Zero,Fresh.Origin);
            Assert.Equal(new Vector3(1500f,0f,0f),Old.Origin);
            Group.Emit(Placed,0,600f);
            Group.CommitTick();
            var Tick=Group.Submit(0f)!.Ticks[^1];
            Assert.Equal(2,Tick.Rows);
            Assert.Equal(1u,RecordOf(Tick,0)[1]);
            //前の粒が消えるだけの時間がたったら、前の固定点は片付ける
            for(var Count=0;Count<3700;Count++){
                Group.Place(Thing,PoseAt(new(1500f,0f,0f)));
                Group.CommitTick();
            }
            Assert.Equal(1,Placed.AnchorCount);
        }
        {
            //消えた物の行は、しばらく空けてから使い回すので、行が増え続けない
            var Group=New();
            for(var Tick=1;Tick<=500;Tick++){
                Group.Place(new(Tick),PoseAt(default));
                Group.CommitTick();
            }
            Assert.InRange(Group.Submit(0f)!.RowCount,2,40);
        }
    }

    [Fact]public void Submit(){
        //全部なくなった後は、1 度だけ渡して粒を消し、その後は何も渡さない
        var Group=New();
        Assert.Null(Group.Submit(0f));
        Group.Place(Thing,PoseAt(default));
        Group.CommitTick();
        Assert.NotNull(Group.Submit(0f));
        Group.CommitTick();
        Assert.NotNull(Group.Submit(0f));
        Group.CommitTick();
        Assert.Null(Group.Submit(0f));
    }
}
