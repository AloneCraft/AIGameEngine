public sealed class StageDirectEmission{
    [Fact,Trait("Category","Unit")]public void IndirectShare(){
        {
            //近くでは、直接光で数えた分をすべて除く
            Assert.Equal(0f,new CSharpGameEngine.Rendering.Pipeline.StageDirectEmission(1f,20f).IndirectShare(0f));
            Assert.Equal(.25f,new CSharpGameEngine.Rendering.Pipeline.StageDirectEmission(.75f,20f).IndirectShare(0f));
        }
        {
            //直接光が届かない距離では、すべて間接光で数える
            Assert.Equal(1f,new CSharpGameEngine.Rendering.Pipeline.StageDirectEmission(1f,20f).IndirectShare(20f));
            Assert.Equal(1f,new CSharpGameEngine.Rendering.Pipeline.StageDirectEmission(1f,20f).IndirectShare(1000f));
        }
        {
            //範囲の端では、直接光が弱まる分だけ増える
            var Middle=new CSharpGameEngine.Rendering.Pipeline.StageDirectEmission(1f,20f).IndirectShare(17f);
            Assert.InRange(Middle,.5f,.9f);
        }
    }
}
