using Xunit;
using Target=AIGameEngine.Authoring.NumberInput;

namespace AIGameEngine.Authoring.Tests;

public sealed class NumberInput {
    [Fact,Trait("Category","Unit")]public void TryRead(){
        string? Read(string Text,string? From="2",bool Whole=false)=>Target.TryRead(Text,From,Whole,out var Number)?Number:null;
        {
            // 普通の数は、入力した桁のまま残す。
            Assert.Equal("0.000000000123456789123456789012345",Read("0.000000000123456789123456789012345"));
            Assert.Equal("1.50",Read("1.50"));
            Assert.Equal("1e-7",Read("1e-7"));
        }
        {
            // 計算式。先頭のかけ算と割り算は、始めの値に対して行う。
            Assert.Equal("1.75",Read("1.5+0.25"));
            Assert.Equal("9",Read("(1+2)*3"));
            Assert.Equal("7",Read("1+2*3"));
            Assert.Equal("4",Read("*2"));
            Assert.Equal("-0.5",Read("/4","-2"));
            Assert.Equal("-3",Read("-(1+2)"));
        }
        {
            // 全角と、日本語入力で入りやすい記号。
            Assert.Equal("12.5",Read("１２．５"));
            Assert.Equal("-3",Read("ー３"));
            Assert.Equal("6",Read("２×３"));
        }
        {
            // 省いた書き方。
            Assert.Equal("0.5",Read(".5"));
            Assert.Equal("5",Read("+5"));
        }
        {
            // 整数の欄は四捨五入する。
            Assert.Equal("3",Read("2.5",Whole:true));
            Assert.Equal("-3",Read("-2.5",Whole:true));
            Assert.Equal("18446744073709551615",Read("18446744073709551615",Whole:true));
        }
        {
            // 読めない入力。途中の式も含む。
            foreach(var Text in new[]{"","abc","1+","(1","1/0","*","1 2","99999999999999999999999999999999999*2",new string('(',10000)}){
                Assert.Null(Read(Text));
            }
        }
    }

    [Fact,Trait("Category","Unit")]public void MayContinue(){
        Assert.True(Target.MayContinue("1+"));
        Assert.True(Target.MayContinue("（１"));
        Assert.False(Target.MayContinue("abc"));
    }

    [Fact,Trait("Category","Unit")]public void Shorten(){
        Assert.Equal("1.235",Target.Shorten("1.23456",3));
        Assert.Equal("1.5",Target.Shorten("1.500",3));
        Assert.Equal("100",Target.Shorten("100",0));
        Assert.Equal("0",Target.Shorten("-0.0001",3));
        // decimal に入らない値は、そのまま見せる。
        Assert.Equal("1e40",Target.Shorten("1e40",3));
    }

    [Fact,Trait("Category","Unit")]public void Add(){
        Assert.Equal("0.3",Target.Add("0.2",0.1m,false));
        Assert.Equal("0",Target.Add("0.1",-0.1m,false));
        Assert.Equal("4",Target.Add("3",1m,true));
        Assert.Equal("1e40",Target.Add("1e40",1m,false));
    }
}
