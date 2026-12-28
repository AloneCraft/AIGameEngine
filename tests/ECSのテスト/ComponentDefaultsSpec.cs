using System.Globalization;
using System.Reflection;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Character;

namespace CSharpGameEngine.Entities.Tests;

public sealed class ComponentDefaultsSpec {
    /// <summary>小数で書き切れない既定値。1/60 秒は比から作る。</summary>
    private static readonly HashSet<string>NotDecimal=["PlayerCameraArm.LagMaxTimeStep"];

    /// <summary>部品の既定値は、同じ小数を場面に書いたときの値と同じになる。省くか書くかで、ゲームの結果を変えない。</summary>
    [Fact]
    public void ADefaultEqualsTheSameDecimalWrittenInAScene(){
        List<string>Different=[];
        var Checked=0;
        Assembly[] Assemblies=[..new[]{ typeof(CharacterMotion).Assembly,typeof(Transform).Assembly,typeof(CSharpGameEngine.Runtime.Physics.RigidBody).Assembly }.Distinct()];
        foreach(var Type in Assemblies.SelectMany(static Assembly=>Assembly.GetExportedTypes())){
            if(!Type.IsValueType||Type.IsGenericTypeDefinition||Type.GetConstructor(Type.EmptyTypes) is null){ continue; }
            var Default=Activator.CreateInstance(Type);
            foreach(var Field in Type.GetFields(BindingFlags.Public|BindingFlags.Instance)){
                if(Field.FieldType!=typeof(LogicalScalar)||NotDecimal.Contains(Type.Name+"."+Field.Name)){ continue; }
                var Value=(LogicalScalar)Field.GetValue(Default)!;
                if(!Value.TryToSingle(out var Single)){ continue; }
                Checked++;
                // 丸めずに読み戻せる、いちばん短い小数。場面にはこの形で書く。
                var Written=decimal.Parse(Single.ToString(CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                if(Value!=LogicalScalar.ParseInvariant(Written)){ Different.Add($"{Type.Name}.{Field.Name}={Written}"); }
            }
        }
        Assert.True(Checked>30,$"調べた欄が少なすぎます: {Checked}");
        Assert.Empty(Different);
    }
}
