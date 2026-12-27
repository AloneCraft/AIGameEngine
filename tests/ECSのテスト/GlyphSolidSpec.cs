using System.Numerics;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>字体の距離の絵から作る、厚みのある文字。</summary>
public sealed class GlyphSolidSpec {
    /// <summary>中心からの距離で決まる絵。輪は「O」、入れ子の輪は「回」のような形になる。</summary>
    private static FontAtlas Font(Func<float,float,float>Distance){
        const int Size=64;
        var Pixels=new byte[Size*Size];
        for(var Y=0;Y<Size;Y++){
            for(var X=0;X<Size;X++){
                var Value=Distance((X+0.5f)/Size-0.5f,0.5f-(Y+0.5f)/Size);
                Pixels[Y*Size+X]=(byte)Math.Clamp(MathF.Round((0.5f+Value*4f)*255f),0f,255f);
            }
        }
        return new FontAtlas(Size,Size,0.8f,0.2f,0f,0.125f,[new FontGlyph('O',1f,0f,0f,1f,1f,0f,0f,1f,1f),new FontGlyph(' ',0.5f,0f,0f,0f,0f,0f,0f,0f,0f)],Pixels);
    }
    private static float Ring(float X,float Y,float Outer,float Inner){
        var Radius=MathF.Sqrt(X*X+Y*Y);
        return MathF.Min(Outer-Radius,Radius-Inner);
    }
    /// <summary>表の面の広さと、閉じた形として求めた体積。</summary>
    private static (float Front,float Volume)Measure(StageMeshCreateInfo Mesh){
        var Front=0f;
        var Volume=0f;
        for(var Index=0;Index<Mesh.Indices.Count;Index+=3){
            var A=Mesh.Positions[(int)Mesh.Indices[Index]];
            var B=Mesh.Positions[(int)Mesh.Indices[Index+1]];
            var C=Mesh.Positions[(int)Mesh.Indices[Index+2]];
            var Face=Vector3.Cross(B-A,C-A);
            // エンジンの面の表は、外積の反対側。
            Assert.True(Vector3.Dot(Face,Mesh.Normals[(int)Mesh.Indices[Index]])<=0f);
            if(Mesh.Normals[(int)Mesh.Indices[Index]].Z<-0.9f){ Front+=Face.Length()/2f; }
            Volume-=Vector3.Dot(A,Vector3.Cross(B,C))/6f;
        }
        return (Front,Volume);
    }

    [Fact]public void ARingKeepsItsHoleAndIsClosed(){
        var Atlas=Font(static(X,Y)=>Ring(X,Y,0.4f,0.25f));
        Assert.True(Atlas.TryGetGlyph('O',out var Glyph));
        var Mesh=GlyphSolid.Build(Atlas,Glyph)!.Value;
        var (Front,Volume)=Measure(Mesh);
        var Expected=MathF.PI*(0.16f-0.0625f);
        Assert.InRange(Front,Expected*0.98f,Expected*1.02f);
        Assert.InRange(Volume,Front*0.999f,Front*1.001f);
        Assert.InRange(Mesh.Indices.Count/3,60,600);
    }

    [Fact]public void AShapeInsideAHoleIsKept(){
        var Atlas=Font(static(X,Y)=>MathF.Max(Ring(X,Y,0.45f,0.35f),Ring(X,Y,0.25f,0.12f)));
        Assert.True(Atlas.TryGetGlyph('O',out var Glyph));
        var (Front,Volume)=Measure(GlyphSolid.Build(Atlas,Glyph)!.Value);
        var Expected=MathF.PI*(0.45f*0.45f-0.35f*0.35f+0.25f*0.25f-0.12f*0.12f);
        Assert.InRange(Front,Expected*0.97f,Expected*1.03f);
        Assert.InRange(Volume,Front*0.999f,Front*1.001f);
    }

    [Fact]public void LinesAreAlignedAroundTheMiddle(){
        var Atlas=Font(static(X,Y)=>Ring(X,Y,0.4f,0.25f));
        var Places=GlyphSolid.Layout(Atlas,"OO O\nO",TextAlignment.Center);
        Assert.Equal(4,Places.Count);
        Assert.Equal(-1.75f,Places[0].X,3);
        Assert.Equal(0.75f,Places[2].X,3);
        Assert.Equal(-0.5f,Places[3].X,3);
        Assert.Equal(1f,Places[0].Y-Places[3].Y,3);
        //空の行だけ高さを変えても、全体の中央は動かない
        var Apart=GlyphSolid.Layout(Atlas,"O\n\nO",TextAlignment.Center,2f);
        Assert.Equal(3f,Apart[0].Y-Apart[1].Y,3);
        Assert.Equal(Places[0].Y+Places[3].Y,Apart[0].Y+Apart[1].Y,3);
        Assert.Equal(2f,GlyphSolid.Layout(Atlas,"O\n\nO",TextAlignment.Center)[0].Y-GlyphSolid.Layout(Atlas,"O\n\nO",TextAlignment.Center)[1].Y,3);
        Assert.Null(Atlas.TryGetGlyph(' ',out var Space)?GlyphSolid.Build(Atlas,Space):null);
    }

    [Fact]public void EveryGlyphOfTheEngineFontIsClosed(){
        var Folder=AppContext.BaseDirectory;
        while(!Directory.Exists(Path.Combine(Folder,"assets","Fonts"))){ Folder=Path.GetDirectoryName(Folder)!; }
        var Atlas=FontAtlas.Parse(File.ReadAllBytes(Path.Combine(Folder,"assets","Fonts","Roboto-Regular.cgefont")));
        var Built=0;
        foreach(var Glyph in Atlas.Glyphs){
            if(GlyphSolid.Build(Atlas,Glyph) is not { } Mesh){ continue; }
            Built++;
            var (Front,Volume)=Measure(Mesh);
            Assert.True(MathF.Abs(Volume-Front)<=0.02f*Front+0.0005f,$"{(char)Glyph.CodePoint} {Front} {Volume}");
        }
        Assert.True(Built>80);
    }
}
