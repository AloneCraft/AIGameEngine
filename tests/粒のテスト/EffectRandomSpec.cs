using System.Numerics;

namespace CSharpGameEngine.Effects.Tests;

public sealed class EffectRandomSpec {
    [Fact]public void Unit(){
        {
            //0 以上 1 未満で、かたよらない
            var Random=new EffectRandom(1u,2u);
            var Boxes=new int[16];
            for(var Index=0;Index<160_000;Index++){
                var Value=Random.Unit();
                Assert.InRange(Value,0f,0.99999997f);
                Boxes[(int)(Value*16f)]++;
            }
            foreach(var Count in Boxes){ Assert.InRange(Count,9_600,10_400); }
        }
        {
            //種、粒、回数のどれが 1 つ違っても、別の値になる
            var Seen=new HashSet<float>();
            for(var Seed=0u;Seed<16u;Seed++){
                for(var Serial=0u;Serial<16u;Serial++){
                    for(var Turn=0u;Turn<16u;Turn++){ Seen.Add(new EffectRandom(Seed,Serial,Turn).Unit()); }
                }
            }
            Assert.InRange(Seen.Count,4090,4096);
        }
        {
            //隣り合う粒の値に、つながりがない
            var Sum=0d;
            for(var Serial=0u;Serial<20_000u;Serial++){ Sum+=(new EffectRandom(9u,Serial).Unit()-0.5)*(new EffectRandom(9u,Serial+1u).Unit()-0.5); }
            Assert.InRange(Sum/20_000*12,-0.03,0.03);
        }
    }
    [Fact]public void OnSphere(){
        var Random=new EffectRandom(3u,4u);
        var Sum=Vector3.Zero;
        for(var Index=0;Index<20_000;Index++){
            var Value=Random.OnSphere();
            Assert.InRange(Value.Length(),0.999f,1.001f);
            Sum+=Value;
        }
        Assert.InRange((Sum/20_000f).Length(),0f,0.02f);
    }
    [Fact]public void InSphere(){
        //中ほどに固まらない。半径の半分より内側は、体積の 8 分の 1
        var Random=new EffectRandom(5u,6u);
        var Inside=0;
        for(var Index=0;Index<20_000;Index++){
            var Radius=Random.InSphere().Length();
            Assert.InRange(Radius,0f,1.0001f);
            if(Radius<0.5f){ Inside++; }
        }
        Assert.InRange(Inside,2_300,2_700);
    }
}
