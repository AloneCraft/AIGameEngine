using System.Text;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Studio;
namespace AIGameEngine.Drawing.Tests;
/// <summary>材質の素材の親子と、混ぜる物を描く順番。</summary>
public sealed class SurfaceMaterialParentSpec{
    private static Func<string,byte[]?>Files(params (string Path,string Json)[]All){
        var Map=All.ToDictionary(static File=>File.Path,static File=>Encoding.UTF8.GetBytes(File.Json),StringComparer.Ordinal);
        return Path=>Map.GetValueOrDefault(Path);
    }

    [Fact,Trait("Category","Unit")]public void Read(){
        var Read=Files(
            ("Assets/a.material.json","""{"ColorR":0.1,"ColorG":0.2,"Roughness":0.9,"Program":"Assets/p.cgesurface","ProgramValues":"A=1;B=2"}"""),
            ("Assets/b.material.json","""{"Parent":"Assets/a.material.json","ColorG":0.7,"ProgramValues":"B=3"}"""),
            ("Assets/c.material.json","""{"Parent":"Assets/b.material.json","Metallic":1}"""),
            ("Assets/lost.material.json","""{"Parent":"Assets/none.material.json"}"""),
            ("Assets/x.material.json","""{"Parent":"Assets/y.material.json"}"""),
            ("Assets/y.material.json","""{"Parent":"Assets/x.material.json"}"""),
            ("Assets/bad.material.json","""{"Parent":3}"""));
        {
            //親が無いとき。書いた値と、部品の既定値になる
            var Value=MeshMaterials.Read("Assets/a.material.json",Read);
            Assert.Equal(0.1f,Value.ColorR);
            Assert.Equal(0.6f,Value.ColorB);
            Assert.Equal("A=1;B=2",Value.ProgramValues);
        }
        {
            //子は、書いた値だけを変える。計算へ渡す値は、親の後ろに足すので子が勝つ
            var Value=MeshMaterials.Read("Assets/b.material.json",Read);
            Assert.Equal(0.1f,Value.ColorR);
            Assert.Equal(0.7f,Value.ColorG);
            Assert.Equal(0.9f,Value.Roughness);
            Assert.Equal("Assets/p.cgesurface",Value.Program);
            Assert.Equal("A=1;B=2;B=3",Value.ProgramValues);
        }
        {
            //孫は、親と親の親の値を受け継ぐ
            var Value=MeshMaterials.Read("Assets/c.material.json",Read);
            Assert.Equal(1f,Value.Metallic);
            Assert.Equal(0.7f,Value.ColorG);
            Assert.Equal(0.1f,Value.ColorR);
        }
        {
            //親が無いファイル、親の輪、道でない親は、読めない
            Assert.Throws<InvalidDataException>(()=>MeshMaterials.Read("Assets/lost.material.json",Read));
            Assert.Throws<InvalidDataException>(()=>MeshMaterials.Read("Assets/x.material.json",Read));
            Assert.Throws<InvalidDataException>(()=>MeshMaterials.Read("Assets/bad.material.json",Read));
        }
    }

    [Fact,Trait("Category","Unit")]public void Preview(){
        var Read=Files(
            ("Assets/red.material.json","""{"ColorR":1,"ColorG":0,"ColorB":0}"""),
            ("Assets/child.material.json","""{"Parent":"Assets/red.material.json","Roughness":0.2}"""));
        const string Scene="""
            {"root":{"id":"r","name":"r","components":[],"children":[{"id":"a","name":"a","children":[],"components":[
              {"type":"AIGameEngine.Entities.Transform","members":{}},
              {"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}},
              {"type":"AIGameEngine.Runtime.Windows.MeshMaterials","members":{"Paths":"Assets/child.material.json"}}]}]}}
            """;
        {
            //編集画面の軽い表示も、親の色を使う
            var Geometry=ScenePreviewGeometry.Read(Scene,static _=>null,CancellationToken.None,Read);
            var Color=Assert.Single(Geometry.Instances).Color;
            Assert.True(Color.X>0.5f&&Color.Y<0.2f&&Color.Z<0.2f,$"色が {Color}");
        }
    }

    [Fact,Trait("Category","Unit")]public void Compare(){
        List<StageBlendEntry>List=[
            new(1,false,0,2f),new(2,true,3,float.PositiveInfinity),new(3,false,0,9f),
            new(4,true,1,float.PositiveInfinity),new(5,false,-1,1f),new(6,true,1,float.PositiveInfinity),new(-1,false,0,5f),
        ];
        {
            //デカールを先に順番の小さい順、次に表面を順番の小さい順で、同じ順番なら遠い順
            List.Sort(StageBlendEntry.Compare);
            Assert.Equal([4,6,2,5,3,-1,1],List.Select(static Entry=>Entry.Object));
        }
    }
}
