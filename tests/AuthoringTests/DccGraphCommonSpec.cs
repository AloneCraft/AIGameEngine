using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccGraphCommonSpec {
    private const string SampleCSharp="""
// keep header comment untouched
public sealed class DoorRecipe {
    public void Build(GraphContext ctx){
        // keep comment line
        ctx.Box(width: 1.0f, height: 2.0f);
        ctx.Bevel(radius: 0.02f, segments: 3);
    }

    public int Helper()=>42;
}
""";

    [Fact,Trait("Category","Unit")]public void ParseAndApply_PreservesUntouchedLinesByteForByte(){
        var Graph=DccGraphDocument.ParseFromCSharp(SampleCSharp);
        Assert.Equal(2,Graph.Blocks.Count);
        Assert.Equal("Box",Graph.Blocks[0].OperationName);
        Assert.Equal("Bevel",Graph.Blocks[1].OperationName);
        {
            //1つの入力だけ変えて書き戻すと、触っていない行が1文字も変わらない
            var Updated=Graph.WithInputExpression(Graph.Blocks[0].Id,"width","1.4f");
            var Result=Updated.ApplyToCSharp();
            var BeforeLines=SampleCSharp.Replace("\r\n","\n").Split('\n');
            var AfterLines=Result.Replace("\r\n","\n").Split('\n');
            Assert.Equal(BeforeLines.Length,AfterLines.Length);
            for(var Index=0;Index<BeforeLines.Length;Index++){
                if(Index==4){
                    Assert.Contains("width: 1.4f",AfterLines[Index]);
                    Assert.Contains("height: 2.0f",AfterLines[Index]);
                }else{
                    Assert.Equal(BeforeLines[Index],AfterLines[Index]);
                }
            }
        }
    }

    [Fact,Trait("Category","Unit")]public void Roundtrip_ReopenedGraphMatchesEditedValues(){
        var Graph=DccGraphDocument.ParseFromCSharp(SampleCSharp);
        var Edited=Graph
            .WithInputExpression(Graph.Blocks[0].Id,"height","2.35f")
            .WithInputExpression(Graph.Blocks[1].Id,"radius","0.05f");
        var Saved=Edited.ApplyToCSharp();
        var Reopened=DccGraphDocument.ParseFromCSharp(Saved);
        Assert.Equal(2,Reopened.Blocks.Count);
        Assert.Equal("2.35f",Reopened.Blocks[0].Inputs.Single(static Input=>Input.Name=="height").Expression);
        Assert.Equal("0.05f",Reopened.Blocks[1].Inputs.Single(static Input=>Input.Name=="radius").Expression);
    }

    [Fact,Trait("Category","Unit")]public void RequiresRecompile_FalseForLiteralOnlyAndTrueForStructureChange(){
        var Graph=DccGraphDocument.ParseFromCSharp(SampleCSharp);
        {
            //数値リテラルだけの変更は再コンパイル不要
            var ValueOnly=Graph.WithInputExpression(Graph.Blocks[0].Id,"width","1.75f").ApplyToCSharp();
            Assert.False(DccGraphDocument.RequiresRecompile(SampleCSharp,ValueOnly));
        }
        {
            //式構造の変更は再コンパイルが必要
            var ExpressionChanged=Graph.WithInputExpression(Graph.Blocks[0].Id,"width","1.0f+0.5f").ApplyToCSharp();
            Assert.True(DccGraphDocument.RequiresRecompile(SampleCSharp,ExpressionChanged));
        }
        {
            //ブロック追加・削除も再コンパイルが必要
            var Structural=SampleCSharp.Replace("ctx.Bevel(radius: 0.02f, segments: 3);","ctx.Bevel(radius: 0.02f, segments: 3);\n        ctx.Smooth(iterations: 2);");
            Assert.True(DccGraphDocument.RequiresRecompile(SampleCSharp,Structural));
        }
    }
}
