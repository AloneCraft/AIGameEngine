using System.Numerics;
using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class CameraFlightTests{
    [Fact,Trait("Category","Unit")]public void AcceleratesWhileHeldAndDeceleratesOnRelease(){
        var Flight=new FlightMomentum();
        var First=Flight.Step(FlightKeys.Forward,0,0,0.03f,3.2f);
        Assert.True(First.Z>0);
        var StartSpeed=First.Length()/0.03f;

        Vector3 Later=default;
        for(var Step=0;Step<50;Step++){
            Later=Flight.Step(FlightKeys.Forward,0,0,0.03f,3.2f);
        }
        var CruiseSpeed=Later.Length()/0.03f;
        Assert.True(CruiseSpeed>StartSpeed*3f,$"Expected acceleration: start={StartSpeed:0.00}, cruise={CruiseSpeed:0.00}");

        // キーを離すと短い慣性で滑らかに減速し、やがて停止する
        var AfterRelease=Flight.Step(FlightKeys.None,0,0,0.03f,3.2f).Length()/0.03f;
        Assert.True(AfterRelease>0&&AfterRelease<CruiseSpeed);
        for(var Step=0;Step<60;Step++){
            _=Flight.Step(FlightKeys.None,0,0,0.03f,3.2f);
        }
        Assert.False(Flight.IsMoving);
        Assert.Equal(Vector3.Zero,Flight.Velocity);
    }

    [Fact,Trait("Category","Unit")]public void UpAndDownAndShiftBoostWork(){
        var Up=new FlightMomentum();
        var Down=new FlightMomentum();
        var Fast=new FlightMomentum();
        var MoveUp=Up.Step(FlightKeys.Up,0,0,0.03f,3.2f);
        var MoveDown=Down.Step(FlightKeys.Down,0,0,0.03f,3.2f);
        var MoveFast=Fast.Step(FlightKeys.Up|FlightKeys.Fast,0,0,0.03f,3.2f);
        Assert.True(MoveUp.Y>0);
        Assert.True(MoveDown.Y<0);
        Assert.True(MoveFast.Y>MoveUp.Y*2.5f);
    }
}
