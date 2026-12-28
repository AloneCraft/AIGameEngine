using System.Numerics;
using CSharpGameEngine.Rendering;

public sealed class EmissivePatchBuilder{
    private static IReadOnlyList<EmissivePatch>Light(IReadOnlyList<Vector3>Positions,IReadOnlyList<uint>Indices,Matrix4x4? World=null)=>
        CSharpGameEngine.Rendering.Pipeline.EmissivePatchBuilder.Build(new(){ Positions=Positions,Indices=Indices,ObjectWorld=World??Matrix4x4.Identity,EmissiveNits=new(100f,50f,25f) });
    private static float Area(IEnumerable<EmissivePatch>Patches)=>Patches.Sum(static Patch=>Patch.WidthMeters*Patch.HeightMeters);
    private static float Surface(IReadOnlyList<Vector3>Positions,IReadOnlyList<uint>Indices)=>
        Enumerable.Range(0,Indices.Count/3).Sum(At=>{
            var A=Positions[(int)Indices[At*3]];
            return Vector3.Cross(Positions[(int)Indices[At*3+1]]-A,Positions[(int)Indices[At*3+2]]-A).Length()*.5f;
        });
    private static void Near(Vector3 Expected,Vector3 Actual)=>Assert.True((Expected-Actual).Length()<1e-3f,$"{Expected} {Actual}");
    /// <summary>1 辺 1 の箱。面ごとに頂点を 4 つ持つ。</summary>
    private static (List<Vector3>Positions,List<uint>Indices)Box(){
        List<Vector3>Positions=[];
        List<uint>Indices=[];
        foreach(var Axis in new[]{ Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,-Vector3.UnitX,-Vector3.UnitY,-Vector3.UnitZ }){
            var Side=new Vector3(Axis.Y,Axis.Z,Axis.X);
            var Up=Vector3.Cross(Axis,Side);
            var First=(uint)Positions.Count;
            Positions.AddRange([(Axis-Side-Up)*.5f,(Axis+Side-Up)*.5f,(Axis+Side+Up)*.5f,(Axis-Side+Up)*.5f]);
            Indices.AddRange([First,First+1,First+2,First,First+2,First+3]);
        }
        return (Positions,Indices);
    }
    /// <summary>緯度と経度で分けた、半径 1 の球。</summary>
    private static (List<Vector3>Positions,List<uint>Indices)Ball(int Rings,int Sides){
        List<Vector3>Positions=[];
        List<uint>Indices=[];
        for(var Ring=0;Ring<=Rings;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var (Down,Around)=(MathF.PI*Ring/Rings,MathF.Tau*Side/Sides);
                Positions.Add(new(MathF.Sin(Down)*MathF.Cos(Around),MathF.Cos(Down),MathF.Sin(Down)*MathF.Sin(Around)));
            }
        }
        for(var Ring=0;Ring<Rings;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var (A,B)=((uint)(Ring*Sides+Side),(uint)(Ring*Sides+(Side+1)%Sides));
                var (C,D)=(A+(uint)Sides,B+(uint)Sides);
                Indices.AddRange([A,B,D,A,D,C]);
            }
        }
        return (Positions,Indices);
    }
    [Fact,Trait("Category","Unit")]public void Build(){
        {
            //箱は、1 面につき 1 つの明かりになる。面積、場所、向きが面と同じ
            var (Positions,Indices)=Box();
            var Patches=Light(Positions,Indices,Matrix4x4.CreateScale(1f,2f,3f)*Matrix4x4.CreateTranslation(10f,0f,0f));
            Assert.Equal(6,Patches.Count);
            Assert.Equal(22f,Area(Patches),1e-3f);
            foreach(var Patch in Patches){
                Assert.Equal(2,Patch.SourceTriangleCount);
                Near(new Vector3(10f,0f,0f)+Patch.Forward*new Vector3(.5f,1f,1.5f),Patch.Center);
            }
        }
        {
            //面の中で傾いた長方形も、囲む長方形ではなく、面そのものの大きさになる
            Vector3[] Positions=[new(-1f,-.5f,0f),new(1f,-.5f,0f),new(1f,.5f,0f),new(-1f,.5f,0f)];
            var Patch=Assert.Single(Light(Positions,[0,1,2,0,2,3],Matrix4x4.CreateRotationZ(.6f)));
            Assert.Equal(1f,MathF.Min(Patch.WidthMeters,Patch.HeightMeters),1e-3f);
            Assert.Equal(2f,MathF.Max(Patch.WidthMeters,Patch.HeightMeters),1e-3f);
            Near(Vector3.Zero,Patch.Center);
            Near(Vector3.UnitZ,Patch.Forward);
            Near(Patch.Forward,Vector3.Cross(Patch.Right,Patch.Up));
        }
        {
            //頂点を分け合わない三角形でも、同じ辺を持てばつながっているとみなす
            Vector3[] Positions=[new(0f,0f,0f),new(1f,0f,0f),new(1f,1f,0f),new(0f,0f,0f),new(1f,1f,0f),new(0f,1f,0f)];
            Assert.Equal(1f,Area([Assert.Single(Light(Positions,[0,1,2,3,4,5]))]),1e-4f);
        }
        {
            //1 枚の三角形は、三角形の面積になる
            Vector3[] Positions=[new(0f,0f,0f),new(3f,0f,0f),new(0f,2f,0f)];
            Assert.Equal(3f,Area(Light(Positions,[0,1,2])),1e-3f);
        }
        {
            //離れた面と、裏表の面はまとめない
            Vector3[] Positions=[new(0f,0f,0f),new(1f,0f,0f),new(1f,1f,0f),new(0f,1f,0f),new(5f,0f,0f),new(6f,0f,0f),new(6f,1f,0f),new(5f,1f,0f)];
            Assert.Equal([.5f,5.5f],Light(Positions,[0,1,2,0,2,3,4,5,6,4,6,7]).Select(static Patch=>Patch.Center.X).Order());
            Assert.Equal([-1f,1f],Light(Positions,[0,1,2,0,2,3,0,2,1,0,3,2]).Select(static Patch=>Patch.Forward.Z).Order());
        }
        {
            //四角い枠は、穴の真ん中ではなく、枠の上から光る
            Vector3[] Positions=[new(-2f,-2f,0f),new(2f,-2f,0f),new(2f,2f,0f),new(-2f,2f,0f),new(-1.8f,-1.8f,0f),new(1.8f,-1.8f,0f),new(1.8f,1.8f,0f),new(-1.8f,1.8f,0f)];
            uint[] Indices=[0,1,5,0,5,4,1,2,6,1,6,5,2,3,7,2,7,6,3,0,4,3,4,7];
            var Patches=Light(Positions,Indices);
            Assert.Equal(Surface(Positions,Indices),Area(Patches),1e-3f);
            Assert.All(Patches,static Patch=>Assert.InRange(MathF.Max(MathF.Abs(Patch.Center.X),MathF.Abs(Patch.Center.Y)),1.6f,2f));
        }
        {
            //丸い形は 16 個までにまとめ、面積の合計を保つ
            var (Positions,Indices)=Ball(12,24);
            var Patches=Light(Positions,Indices);
            Assert.Equal(16,Patches.Count);
            Assert.Equal(Surface(Positions,Indices),Area(Patches),1e-2f);
        }
        {
            //向きが打ち消し合う閉じた形を 1 個にまとめても、面積と向きが決まる
            var (Positions,Indices)=Box();
            var Patch=Assert.Single(CSharpGameEngine.Rendering.Pipeline.EmissivePatchBuilder.Build(new(){ Positions=Positions,Indices=Indices,ObjectWorld=Matrix4x4.Identity,EmissiveNits=Vector3.One,MaxPatches=1 }));
            Assert.Equal(6f,Area([Patch]),1e-3f);
            Assert.Equal(1f,Patch.Forward.Length(),1e-3f);
            Assert.Equal(12,Patch.SourceTriangleCount);
        }
        {
            //同じ入力からは同じ結果。光らない材質は明かりを作らない
            var (Positions,Indices)=Ball(12,24);
            Assert.Equal(Light(Positions,Indices),Light(Positions,Indices));
            Assert.Empty(CSharpGameEngine.Rendering.Pipeline.EmissivePatchBuilder.Build(new(){ Positions=Positions,Indices=Indices,ObjectWorld=Matrix4x4.Identity,EmissiveNits=Vector3.Zero }));
        }
    }
}
