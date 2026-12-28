using Xunit;
namespace UnrealImportTests;
public sealed class RigWriter {
    private static string Start(string Type,string Axis,string Value,params float[] Place)=>AIGameEngine.UnrealImport.Code.RigWriter.StartOf(Type,Axis,Value,[.. Place,0,0,0,1,1,1,1]);
    [Fact,Trait("Category","Unit")]public void StartOf(){
        {
            //入り切りは、枠の数が 0 と書かれていても、置き方から読む
            Assert.Equal("1,0,0",Start("Bool","X","(FloatStorage=(Float00=0.000000))",1,0,0));
            Assert.Equal("",Start("Bool","X","(FloatStorage=(Float00=0.000000))",0,0,0));
        }
        {
            //整数は、つまみの向きの軸から読む
            Assert.Equal("3,0,0",Start("Integer","Z","",0,0,3));
        }
        {
            //小数は、枠の数から読む
            Assert.Equal("0.5,0,0",Start("Float","X","(FloatStorage=(Float00=0.500000,Float01=9.000000))",0.5f,0,0));
            Assert.Equal("0.5,0.25,0",Start("Vector2D","X","(FloatStorage=(Float00=0.500000,Float01=0.250000))",0,0,0));
        }
        {
            //置き方のつまみは、数を持たない
            Assert.Equal("",Start("Transform","X","(FloatStorage=(Float00=0.500000))",1,0,0));
        }
    }
}
