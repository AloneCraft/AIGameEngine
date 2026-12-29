using System.Numerics;
using System.Text.RegularExpressions;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 画面の計算が、どの環境でも同じ答えになるか。掛け算と足し算を 1 度に丸める命令は、ある環境と無い環境がある。
/// 三角関数の最後の桁も、環境の部品ごとに違う。どちらも使わず、足し算、掛け算、割り算だけで作る。
/// </summary>
public class UiMathSpec{
    private static readonly Random Dice=new(8);
    private static float Any()=>(float)(Dice.NextDouble()*4000d-2000d);
    /// <summary>掛け算と足し算を、必ず別々に丸める。</summary>
    private static float Sum(float A,float B,float C,float D){
        float First=(float)(A*B),Second=(float)(C*D);
        return (float)(First+Second);
    }
    private static int Bits(float Value)=>BitConverter.SingleToInt32Bits(Value);

    [Fact,Trait("Category","Unit")]
    public void 混ぜる計算は別々に丸めた答えと1桁も違わない(){
        for(var Turn=0;Turn<20_000;Turn++){
            var (From,To,Share)=(new Vector4(Any(),Any(),Any(),Any()),new Vector4(Any(),Any(),Any(),Any()),(float)Dice.NextDouble());
            var Four=UiMath.Lerp(From,To,Share);
            var Two=UiMath.Lerp(new Vector2(From.X,From.Y),new Vector2(To.X,To.Y),Share);
            for(var Index=0;Index<4;Index++){ Assert.Equal(Bits(Sum(From[Index],1f-Share,To[Index],Share)),Bits(Four[Index])); }
            Assert.Equal((Bits(Four.X),Bits(Four.Y)),(Bits(Two.X),Bits(Two.Y)));
        }
        Assert.Equal(new Vector2(3f,5f),UiMath.Lerp(new Vector2(3f,5f),new Vector2(9f,9f),0f));
        Assert.Equal(new Vector2(9f,9f),UiMath.Lerp(new Vector2(3f,5f),new Vector2(9f,9f),1f));
    }

    [Fact,Trait("Category","Unit")]
    public void 場所を移す計算と重ねる計算は別々に丸めた答えと1桁も違わない(){
        for(var Turn=0;Turn<20_000;Turn++){
            var (First,Second)=(new Matrix3x2(Any(),Any(),Any(),Any(),Any(),Any()),new Matrix3x2(Any(),Any(),Any(),Any(),Any(),Any()));
            var Point=new Vector2(Any(),Any());
            var Moved=UiMath.Transform(Point,in First);
            Assert.Equal(Bits((float)(Sum(Point.X,First.M11,Point.Y,First.M21)+First.M31)),Bits(Moved.X));
            Assert.Equal(Bits((float)(Sum(Point.X,First.M12,Point.Y,First.M22)+First.M32)),Bits(Moved.Y));
            var Both=UiMath.Multiply(in First,in Second);
            Assert.Equal(Bits(Sum(First.M11,Second.M11,First.M12,Second.M21)),Bits(Both.M11));
            Assert.Equal(Bits(Sum(First.M11,Second.M12,First.M12,Second.M22)),Bits(Both.M12));
            Assert.Equal(Bits(Sum(First.M21,Second.M11,First.M22,Second.M21)),Bits(Both.M21));
            Assert.Equal(Bits(Sum(First.M21,Second.M12,First.M22,Second.M22)),Bits(Both.M22));
            Assert.Equal(Bits((float)(Sum(First.M31,Second.M11,First.M32,Second.M21)+Second.M31)),Bits(Both.M31));
            Assert.Equal(Bits((float)(Sum(First.M31,Second.M12,First.M32,Second.M22)+Second.M32)),Bits(Both.M32));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 回す計算は本当の角度と合い直角はちょうどになる(){
        for(var Degrees=-1080f;Degrees<=1080f;Degrees+=0.25f){
            var Turn=UiMath.Rotation(Degrees);
            var (Sine,Cosine)=Math.SinCos(Degrees*(Math.PI/180d));
            Assert.InRange(Math.Abs(Turn.M11-Cosine),0d,1e-7);
            Assert.InRange(Math.Abs(Turn.M12-Sine),0d,1e-7);
            Assert.Equal((Turn.M11,-Turn.M12,0f,0f),(Turn.M22,Turn.M21,Turn.M31,Turn.M32));
        }
        Assert.Equal(Matrix3x2.Identity,UiMath.Rotation(0f));
        Assert.Equal(new Matrix3x2(0f,1f,-1f,0f,0f,0f),UiMath.Rotation(90f));
        Assert.Equal(new Matrix3x2(-1f,0f,0f,-1f,0f,0f),UiMath.Rotation(-180f));
    }

    [Fact,Trait("Category","Unit")]
    public void 並べ方と動きと三角形作りは環境で答えが変わる計算を使わない(){
        var Forbidden=new Regex(@"Vector[234]\.(Lerp|Transform|TransformNormal)\(|Matrix3x2\.(CreateRotation|CreateSkew|Lerp)|Matrix3x2\.Create\w+\([^;]*\)\*|MathF?\.(Sin|Cos|SinCos|Tan|Pow|Exp|Log\w*|Cbrt|FusedMultiplyAdd)\(|MultiplyAddEstimate|float\.Lerp|\*Matrix3x2");
        var Count=0;
        foreach(var Folder in new[]{"src/Engine/Core/Ui","src/Engine/Core/UiMenu","src/Engine/Rendering/Ui","src/Runtime.Ui"}){
            foreach(var File in Directory.EnumerateFiles(Path.Combine(Root(),Folder),"*.cs")){
                if(Path.GetFileName(File)=="UiMath.cs"){ continue; }
                Count++;
                foreach(var Line in System.IO.File.ReadLines(File)){ Assert.False(Forbidden.IsMatch(Line),$"{File}: {Line}"); }
            }
        }
        Assert.InRange(Count,25,1000);
    }
    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){ return Folder.FullName; }
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
