using AIGameEngine.Numerics;
using AIGameEngine.Vehicles;
using Xunit;

namespace AIGameEngine.ECSのテスト;

public sealed class VehicleRpmSpec {
    [Fact]
    public void MeanIgnoresFreeWheelsAndDirection(){
        var Slow=new VehicleWheelState{ Omega=LogicalScalar.FromInt64(2) };
        var Fast=new VehicleWheelState{ Omega=LogicalScalar.FromInt64(-6) };
        var Free=new VehicleWheelState{ Omega=LogicalScalar.FromInt64(70) };
        var Mean=LogicalScalar.FromInt64(4)*VehicleChaos.RpmPerRadianPerSecond;
        Assert.Equal(Mean,VehicleMotor.DrivenRpm([Slow,Free,Fast],[true,false,true]));
        Assert.Equal(Mean,VehicleMotor.DrivenRpm([Fast,Slow,Free],[true,true,false]));
        Assert.Equal(LogicalScalar.Zero,VehicleMotor.DrivenRpm([Free],[false]));
        var State=new VehicleState();
        State.SetWheelAt(VehicleState.MaximumWheels-1,Fast);
        Assert.Equal(Fast.Omega,State.WheelAt(VehicleState.MaximumWheels-1).Omega);
    }
}
