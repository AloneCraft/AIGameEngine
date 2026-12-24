using System.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>すでに割ってある形を、そのまま壊れる物の破片にできること。</summary>
public sealed class PrefractureAssemblerSpec {
    private static readonly PrefractureCookSettings Settings=new(FragmentCount:1,Seed:0,Density:2500,BondStrengthPerArea:100);
    private static readonly LogicalScalar Slack=LogicalScalar.FromRatio(1,1000);
    private static Vector3[]Box(Vector3 Center,Vector3 Half)=>[.. Enumerable.Range(0,8).Select(Corner=>Center+Half*new Vector3((Corner&1)*2-1,(Corner>>1&1)*2-1,(Corner>>2&1)*2-1))];
    private static PrefractureAsset Assemble(params Vector3[][]Pieces){
        Assert.True(PrefractureAssembler.TryAssemble(Pieces,"abcdef",Settings,out var Asset,out var Error),Error);
        return Asset!;
    }
    private static void Near(LogicalScalar Expected,LogicalScalar Actual)=>Assert.True(Actual>Expected-Slack&&Actual<Expected+Slack,$"{Expected} != {Actual}");
    [Fact]public void TryAssemble(){
        {
            // 並んだ 2 つの箱は、触れている面でつながる。重さは、体積と密度から決まる。
            var Asset=Assemble(Box(new(0,0,0),new(0.5f)),Box(new(1,0,0),new(0.5f)));
            Assert.Equal(2,Asset.Fragments.Count);
            Assert.Equal(new Logical.Vector3(1,0,0),Asset.Fragments[1].LocalCenter);
            Near(2500,Asset.Fragments[0].Mass);
            var Bond=Assert.Single(Asset.Bonds);
            Near(1,Bond.Area);
            Assert.All(Asset.Meshes,static Mesh=>Assert.True(Mesh.IsClosedManifold()&&Mesh.SignedVolume()>LogicalScalar.Zero));
        }
        {
            // 離れた破片も、割れるまでは 1 つの物なので、近い組でつなぐ。
            var Asset=Assemble(Box(new(0,0,0),new(0.5f)),Box(new(3,0,0),new(0.5f)),Box(new(9,0,0),new(0.5f)));
            Assert.Equal([(0,1),(1,2)],Asset.Bonds.Select(static Bond=>(Bond.FirstFragment,Bond.SecondFragment)));
        }
        {
            // 平らな破片は、薄い箱になる。
            var Asset=Assemble(Box(new(0,0,0),new(0.5f)),[new(0,2,0),new(1,2,0),new(1,2,1),new(0,2,1)]);
            Assert.True(Asset.Fragments[1].Mass>24&&Asset.Fragments[1].Mass<26);
        }
        {
            // 点の多い丸い形も、少ない面の閉じた形になる。
            var Ball=Enumerable.Range(0,4000).Select(static Index=>{
                var Height=1f-(2f*Index+1f)/4000;
                var Ring=MathF.Sqrt(1f-Height*Height);
                return new Vector3(Ring*MathF.Cos(Index*2.4f),Height,Ring*MathF.Sin(Index*2.4f));
            }).ToArray();
            var Asset=Assemble(Ball,Box(new(2,0,0),new(0.5f)));
            Assert.InRange(Asset.Meshes[0].Vertices.Count,40,90);
            Assert.True(Asset.Meshes[0].IsClosedManifold());
            Assert.True(Asset.Fragments[0].Mass>2500*3&&Asset.Fragments[0].Mass<2500*5);
        }
        {
            // 書いて読み直しても、同じ素材になる。
            var Asset=Assemble(Box(new(0,0,0),new(0.5f)),Box(new(1,0,0),new(0.5f)));
            var Bytes=PrefractureArtifact.ToBytes(Asset);
            Assert.True(PrefractureArtifact.TryRead(Bytes,out var Read,out var Error),Error);
            Assert.Equal(Bytes,PrefractureArtifact.ToBytes(Read!));
        }
        {
            // 破片が 1 つ、点の無い破片、数えられない点は断る。
            Assert.False(PrefractureAssembler.TryAssemble([Box(Vector3.Zero,new(1))],"a",Settings,out _,out var Error));
            Assert.Contains("FRACTURE010",Error,StringComparison.Ordinal);
            Assert.False(PrefractureAssembler.TryAssemble([Box(Vector3.Zero,new(1)),[]],"a",Settings,out _,out Error));
            Assert.Contains("FRACTURE011",Error,StringComparison.Ordinal);
            Assert.False(PrefractureAssembler.TryAssemble([Box(Vector3.Zero,new(1)),[new(float.NaN),new(1),new(2)]],"a",Settings,out _,out _));
        }
    }
    [Fact]public void Scale(){
        var Asset=Assemble(Box(new(0,0,0),new(0.5f)),Box(new(1,0,0),new(0.5f)));
        {
            Assert.Same(Asset,PrefractureAssembler.Scale(Asset,Logical.Vector3.One));
        }
        {
            // 縦横の違う拡大と裏返しでも、外向きの閉じた形のまま。
            var Result=PrefractureAssembler.Scale(Asset,new(-2,3,1));
            Assert.Equal(new Logical.Vector3(-2,0,0),Result.Fragments[1].LocalCenter);
            Near(15000,Result.Fragments[0].Mass);
            Assert.All(Result.Meshes,static Mesh=>Assert.True(Mesh.IsClosedManifold()&&Mesh.SignedVolume()>LogicalScalar.Zero));
            Assert.NotEqual(Asset.SourceHash,Result.SourceHash);
        }
        {
            Assert.Throws<ArgumentOutOfRangeException>(()=>PrefractureAssembler.Scale(Asset,new(1,0,1)));
        }
    }
}
