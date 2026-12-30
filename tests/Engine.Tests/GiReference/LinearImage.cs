using Target=AIGameEngine.GiReference.LinearImage;

namespace AIGameEngine.GiReference.Tests;

public sealed class LinearImage{
    private static Target Sample(){
        var Result=new Target(17,9);
        for(var I=0;I<Result.Count;I++){Result[I]=new Vector(I*13%256,I*I%256,255-I%256)/255;}
        return Result;
    }

    private static T WithFile<T>(Func<string,T> Use){
        var Name=Path.GetTempFileName();
        try{
            return Use(Name);
        }finally{
            File.Delete(Name);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ReadPfm(){
        {
            //書いて読むと、1 より明るい値も含めて 1 ビットも変わらない
            var Source=Sample().Map(static Color=>Color*12345.678);
            Assert.Equal(Source.Hash(),WithFile(Name=>{
                Source.WritePfm(Name);
                return Target.ReadPfm(Name).Hash();
            }));
        }
        {
            //途中で切れたファイルは読まない
            Assert.Throws<InvalidDataException>(()=>WithFile(static Name=>{
                Sample().WritePfm(Name);
                File.WriteAllBytes(Name,File.ReadAllBytes(Name)[..^4]);
                return Target.ReadPfm(Name);
            }));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ReadPng(){
        {
            //8 ビットの値は、書いて読んでも変わらない
            var Source=Sample();
            Assert.Equal(Source.Hash(),WithFile(Name=>{
                Source.WritePng(Name);
                return Target.ReadPng(Name).Hash();
            }));
        }
        {
            //エンジンが残した絵も読める
            var Image=Target.ReadPng(Path.Combine(Repository.Root,"features","lighting.baseline","room-point-epic.png"));
            Assert.Equal((960,540),(Image.Width,Image.Height));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Undo(){
        {
            //表示用の変換を戻すと、元の明るさになる
            foreach(var Value in new[]{0,0.001,0.02,0.18,0.5,1,2}){Assert.Equal(Value,DisplayCurve.Undo(DisplayCurve.Apply(Value)),9);}
        }
        {
            //白く飛んだ所は、決めた上限の明るさになり、無限大にはならない
            Assert.Equal(DisplayCurve.Undo(DisplayCurve.Brightest),DisplayCurve.Undo(1));
            Assert.True(double.IsFinite(DisplayCurve.Undo(1)));
        }
        {
            //EV 7、補正なしの露出は 1 ÷（1.2 × 128）
            Assert.Equal(1/153.6,DisplayCurve.Exposure(7,0),12);
        }
    }
}
