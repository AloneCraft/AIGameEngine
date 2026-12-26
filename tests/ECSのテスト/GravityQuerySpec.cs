using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>重力の入口の答えが、どの使う側でも、標準重力加速度の一つの値にそろっていること。</summary>
public sealed class GravityQuerySpec{
    /// <summary>標準重力加速度。小数の定数を使わず、整数の比で作る。</summary>
    private static readonly LogicalScalar Standard=LogicalScalar.FromRatio(980665,100000);

    [Fact,Trait("Category","Unit")]public void At(){
        //どの場所でも、同じ強さで真下を向く
        foreach(var Position in new[]{default,new Logical.Vector3(3,-20,7),new Logical.Vector3(0,1000,0),new Logical.Vector3(0,0,-1000),
            new Logical.Vector3(LogicalScalar.MaxValue,LogicalScalar.MinValue,0),new Logical.Vector3(LogicalScalar.MinValue,LogicalScalar.MaxValue,0)}){
            Assert.Equal(new Logical.Vector3(0,-Standard,0),GravityQuery.At(Position));
        }
        //単精度を経た値（9.80665 に一番近い単精度の数を、十進数で正確に書いたもの）ではない
        Assert.NotEqual(LogicalScalar.ParseInvariant("-9.8066501617431640625"),GravityQuery.At(default).U);
    }
    [Fact,Trait("Category","Unit")]public void Toward(){
        //強さは作者の値のまま、向きだけが下になる。負なら上を向く
        Assert.Equal(new Logical.Vector3(0,-4,0),GravityQuery.Toward(new(1,2,3),4));
        Assert.Equal(new Logical.Vector3(0,LogicalScalar.FromRatio(1,3),0),GravityQuery.Toward(default,-LogicalScalar.FromRatio(1,3)));
        Assert.Equal(Logical.Vector3.Zero,GravityQuery.Toward(default,0));
    }
    [Fact,Trait("Category","Unit")]public void RestingStrength(){
        //乗り物の静止の荷重も、剛体が受ける重力と最後の桁まで同じ強さで決める
        Assert.Equal(Standard,GravityQuery.RestingStrength);
        Assert.Equal(-GravityQuery.At(default).U,GravityQuery.RestingStrength);
    }
    [Fact,Trait("Category","Unit")]public void Visual(){
        //布と髪は、同じ値に一番近い単精度の数を使う
        Assert.Equal(new System.Numerics.Vector3(0f,-9.80665f,0f),GravityQuery.Visual);
    }
    [Fact,Trait("Category","Unit")]public void VisualToward(){
        foreach(var Strength in new[]{0f,1f,-2.5f,9.8f,float.MaxValue}){
            Assert.Equal(new System.Numerics.Vector3(0f,-Strength,0f),GravityQuery.VisualToward(Strength));
        }
    }
    [Fact,Trait("Category","Unit")]public void KeepsDirection(){
        {
            //上の軸のまわりの回転では変わらない
            Assert.True(GravityQuery.KeepsDirection(LogicalQuaternion.Identity));
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,1,out var Turned));
            Assert.True(GravityQuery.KeepsDirection(Turned));
        }
        {
            //少しでも傾けば変わる
            foreach(var Axis in new[]{Logical.Vector3.UnitR,Logical.Vector3.UnitF}){
                Assert.True(LogicalQuaternion.TryCreateAxisAngle(Axis,LogicalScalar.FromRatio(1,1000),out var Tilted));
                Assert.False(GravityQuery.KeepsDirection(Tilted));
            }
        }
    }
}
