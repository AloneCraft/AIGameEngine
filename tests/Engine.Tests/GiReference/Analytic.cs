using Target=AIGameEngine.GiReference.Analytic;

namespace AIGameEngine.GiReference.Tests;

public sealed class Analytic{
    public static TheoryData<string> AllNames=>[..Target.Names];

    /// <summary>機能票の合格条件。式の答えとの差が、どの場面でも 1 % 以下。</summary>
    [Theory,MemberData(nameof(AllNames)),Trait("Category","Unit")]
    public void Run(string Name){
        var Results=Target.Run(Name,1);
        Assert.NotEmpty(Results);
        foreach(var Item in Results){
            Assert.True(Item.Percent<=1,$"{Item.Name}: 答え {Item.Expected}、測った値 {Item.Measured}、差 {Item.Percent} %");
            // 差が雑音に隠れていないこと。
            Assert.True(Item.ErrorPercent<=0.25,$"{Item.Name}: 標準誤差 {Item.ErrorPercent} %");
        }
    }

    /// <summary>太陽の距離の点の光は、平行光と同じ明るさになる。条件は機能票 lighting.baseline と同じ 1/512。</summary>
    [Fact,Trait("Category","Unit")]
    public void RunFarPoint()=>Assert.All(Target.Run("太陽の距離の点の光と平行光",1),static Item=>Assert.True(Item.Percent<=100d/512,Item.Name));
}
