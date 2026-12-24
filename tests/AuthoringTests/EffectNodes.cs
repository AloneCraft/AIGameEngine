using AIGameEngine.Authoring;

public sealed class EffectNodesTest {
    [Theory]
    [InlineData("1f")]
    [InlineData("-1f")]
    [InlineData("a-(b-c)")]
    [InlineData("a-b-c")]
    [InlineData("(a+b)*c")]
    [InlineData("a/(b*c)")]
    [InlineData("-(a+b)")]
    [InlineData("Spark.Velocity*(Frame.Step*Part)")]
    [InlineData("new Vector3(1f,Fx.Rate*0.5f,MathF.Sin(Spark.Age))")]
    [InlineData("(a+b).Length()")]
    [InlineData("(float)(a+b)")]
    [InlineData("a<b&&!c")]
    [InlineData("(a+b).X*2f")]
    [InlineData("Fx.Size.At(Spark.Age/Spark.Life)")]
    [InlineData("new(1f,2f)")]
    public void Write(string Text){
        //書いた式を読み直すと、同じ図と同じ文字になる
        var Graph=EffectGraph.Read(Text);
        Assert.Equal(Text,Graph.Write());
        Assert.True(Graph.Root.IsSame(EffectGraph.Read(Graph.Write()).Root));
    }
    [Fact]public void Read(){
        {
            //答えが右端、入力が左。入力の行は重ならない
            var Graph=EffectGraph.Read("a*b+MathF.Max(c,1f)");
            Assert.Equal(["+","*","a","b","MathF.Max","c","1f"],Graph.Nodes.Select(static Item=>Item.Text));
            Assert.Equal([2,1,0,0,1,0,0],Graph.Nodes.Select(static Item=>Item.Column));
            Assert.Equal(4,Graph.Nodes.Where(static Item=>Item.Inputs.Count==0).Select(static Item=>Item.Row).Distinct().Count());
        }
        {
            //意味のないかっこは図に出ない。式としては同じ
            Assert.Equal("a+b",EffectGraph.Read("((a)+(b))").Write());
        }
        {
            //ノードにできない式は、文字のまま持つ
            var Graph=EffectGraph.Read("(a?b:c)*2f");
            Assert.Equal(EffectNodeKind.Code,Graph.Root.Inputs[0].Kind);
            Assert.Equal("(a?b:c)*2f",Graph.Write());
        }
        {
            //読めない式
            Assert.Throws<FormatException>(()=>EffectGraph.Read("a+"));
        }
    }
    [Fact]public void Replace(){
        {
            //線の途中に、ノードをはさむ
            var Graph=EffectGraph.Read("a+b");
            var Times=EffectGraph.Create(EffectGraph.Functions.Single(static Item=>Item.Label=="掛ける"));
            Graph.Replace(Graph.Root.Inputs[1],Times,true);
            Assert.Equal("a+b*1f",Graph.Write());
            Graph.Replace(Times.Inputs[1],new(EffectNodeKind.Value,"Fx.Rate"));
            Assert.Equal("a+b*Fx.Rate",Graph.Write());
        }
        {
            //答えの後ろに足すと、弱い演算はかっこで囲まれる
            var Graph=EffectGraph.Read("a+b");
            Graph.Replace(Graph.Root,EffectGraph.Create(EffectGraph.Functions.Single(static Item=>Item.Label=="掛ける")),true);
            Assert.Equal("(a+b)*1f",Graph.Write());
        }
        {
            //輪にはつなげない
            var Graph=EffectGraph.Read("a+b*c");
            Assert.Throws<InvalidOperationException>(()=>Graph.Replace(Graph.Root.Inputs[1].Inputs[0],Graph.Root));
            Assert.Equal("a+b*c",Graph.Write());
        }
    }
    [Fact]public void Remove(){
        var Graph=EffectGraph.Read("MathF.Abs(a)*b");
        Graph.Remove(Graph.Root.Inputs[0]);
        Assert.Equal("a*b",Graph.Write());
        Graph.Remove(Graph.Root.Inputs[1]);
        Assert.Equal("a*0f",Graph.Write());
    }
    [Fact]public void Functions(){
        //足せるノードはどれも、式にして読み直せて、入力に名前がある
        foreach(var Function in EffectGraph.Functions){
            var Node=EffectGraph.Create(Function);
            var Graph=EffectGraph.Read("a");
            Graph.Replace(Graph.Root,Node);
            Assert.True(Node.IsSame(EffectGraph.Read(Graph.Write()).Root),Function.Label);
            Assert.Equal(Function.Inputs,Enumerable.Range(0,Node.Inputs.Count).Select(Node.InputName));
        }
    }
}
