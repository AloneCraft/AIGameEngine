using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace WaterBodyProbe;
/// <summary>
/// 平らな水面（<see cref="WaterSurface"/>）だけの場面で、物の動きを書き出す。作り替えの前と後のエンジンで動かし、作者が差を見る。合否には使わない。
/// 新しい入口を使わないので、前のエンジンでも組み立てられる。
/// </summary>
internal static class SurfaceRecord {
    internal static void Run(SortedDictionary<string,object>Measures){
        var Half=LogicalScalar.FromRatio(1,2);
        var Sphere=new Collider { Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(3,10) };
        var Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=LogicalScalar.FromRatio(1,5),HalfHeight=LogicalScalar.FromRatio(2,5) };
        var Crate=Session.Box(LogicalScalar.FromRatio(3,10),LogicalScalar.FromRatio(1,5),Half);
        var Plank=Session.Box(1,LogicalScalar.FromRatio(1,10),LogicalScalar.FromRatio(1,4));
        // 名前、形、重さ（kg）、始めの向き、水面からの高さ。
        (string Name,Collider Shape,int Mass,LogicalQuaternion Turn,LogicalScalar Height)[]Bodies=[
            ("木箱 120 kg",Crate,120,LogicalQuaternion.Identity,1),
            ("重い木箱 216 kg",Crate,216,LogicalQuaternion.Identity,1),
            ("沈む箱 300 kg",Crate,300,LogicalQuaternion.Identity,1),
            ("球 40 kg",Sphere,40,LogicalQuaternion.Identity,1),
            ("立てた樽 60 kg",Capsule,60,LogicalQuaternion.Identity,1),
            ("傾けた板 40 kg",Plank,40,Session.Turn(Logical.Vector3.UnitF,0.6f),Half),
        ];
        foreach(var (Name,Shape,Mass,Turn,Height) in Bodies){
            using Session Session=new();
            Session.Surface(new(),new(){ Width=8,Length=8,Depth=4 });
            var Body=Session.Body(new Transform { Position=new(0,Height,0),Rotation=Turn },Shape,Mass);
            List<float[]>Rows=[];
            Session.Step(60*8,()=>{
                if(Session.Tick%6!=0){ return; }
                var State=Session.Read(Body);
                State.Rotation.TryRotate(Logical.Vector3.UnitU,out var Up);
                Rows.Add([Session.Tick/60.0f,MathF.Round(WaterBodyProbe.Session.Number(State.Position.U),4),MathF.Round(MathF.Acos(Math.Clamp(WaterBodyProbe.Session.Number(Up.U),-1,1))*180/MathF.PI,2)]);
            });
            Measures[Name]=Rows;
        }
    }
}
