using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Rendering.Streaming;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 世界の中に立つ、厚みのある文字。+F へ向かって見ると正しく読める。照明と影を受け、ほかの物に隠れる。色と質感は同じ Entity の <see cref="PrimitiveMaterial"/> で決める。
/// 文字列を変えると形を作り直す。毎フレーム変わる長い文には <see cref="ScreenText"/> のほうが軽い。光る材質にすると、文字の表面だけが光る。
/// </summary>
/// <name ja="3D テキスト" en="3D text" es="Texto 3D" zh="3D 文本" ko="3D 텍스트"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,6)]
public struct WorldText(){
    /// <name ja="テキスト" en="Text" es="Texto" zh="文本" ko="텍스트"/>
    public string Text="";
    /// <summary>焼き付け済みの字体。<see cref="ScreenText.Font"/> と同じ道を書く。</summary>
    /// <summary xml:lang="en">Baked font. Write the same path as <see cref="ScreenText.Font"/>.</summary>
    /// <summary xml:lang="es">Fuente precocinada. Se escribe la misma ruta que en <see cref="ScreenText.Font"/>.</summary>
    /// <summary xml:lang="zh">已烘焙的字体。填写与 <see cref="ScreenText.Font"/> 相同的路径。</summary>
    /// <summary xml:lang="ko">구워 둔 글꼴. <see cref="ScreenText.Font"/>와 같은 경로를 쓴다.</summary>
    /// <name ja="フォント" en="Font" es="Fuente" zh="字体" ko="폰트"/>
    public string Font=ScreenUi.RobotoRegular;
    /// <summary>1 em の高さ（m）。</summary>
    /// <summary xml:lang="en">Height of 1 em (m).</summary>
    /// <summary xml:lang="es">Altura de 1 em (m).</summary>
    /// <summary xml:lang="zh">1 em 的高度（米）。</summary>
    /// <summary xml:lang="ko">1 em의 높이(m).</summary>
    /// <name ja="文字の高さ（m）" en="Text size (m)" es="Tamaño de texto (m)" zh="文字大小（米）" ko="글자 크기(m)"/>
    public float Size=0.5f;
    /// <summary>厚み（m）。</summary>
    /// <summary xml:lang="en">Thickness (m).</summary>
    /// <summary xml:lang="es">Grosor (m).</summary>
    /// <summary xml:lang="zh">厚度（米）。</summary>
    /// <summary xml:lang="ko">두께(m).</summary>
    /// <name ja="厚み（m）" en="Depth (m)" es="Profundidad (m)" zh="厚度（米）" ko="두께(m)"/>
    public float Depth=0.05f;
    /// <summary>空の行の高さ（m）。段落の間を変える。0 なら、ほかの行と同じ。</summary>
    /// <summary xml:lang="en">Height of an empty line (m). Changes the space between paragraphs. 0 means the same as other lines.</summary>
    /// <summary xml:lang="es">Altura de una línea vacía (m). Cambia el espacio entre párrafos. Con 0 es igual que las demás.</summary>
    /// <summary xml:lang="zh">空行的高度（米）。用于改变段落间距。为 0 时与其他行相同。</summary>
    /// <summary xml:lang="ko">빈 줄의 높이(m). 문단 사이를 바꾼다. 0이면 다른 줄과 같다.</summary>
    /// <name ja="空行の高さ（m）" en="Empty line height (m)" es="Altura de línea vacía (m)" zh="空行高度（米）" ko="빈 줄 높이(m)"/>
    public float EmptyLineHeight=0f;
    /// <name ja="揃え" en="Alignment" es="Alineación" zh="对齐方式" ko="정렬"/>
    public TextAlignment Alignment=TextAlignment.Center;
}
public struct WorldTextRuntime:IRuntimeComponent<WorldText>{
    public bool Built;
    public WorldText Shown;
}
/// <summary>字体と、文字ごとの形の控え。</summary>
[EngineService]
public sealed class WorldTextShapes{
    private readonly Dictionary<string,FontAtlas?>Fonts=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Font,int CodePoint),StageMeshCreateInfo?>Glyphs=[];
    private readonly List<string>DiagnosticList=[];
    /// <summary>字体を読めなかった理由。1 つの字体につき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;

    /// <summary>文字列の形。描く文字が無ければ null。</summary>
    internal StageMeshCreateInfo?Build(in WorldText Text){
        if(this.Load(Text.Font??string.Empty) is not {} Font){return null;}
        List<Vector3>Positions=[];
        List<Vector3>Normals=[];
        List<Vector4>Tangents=[];
        List<uint>Indices=[];
        var Scale=new Vector3(Text.Size,Text.Size,Text.Depth);
        foreach(var Place in GlyphSolid.Layout(Font,Text.Text??string.Empty,Text.Alignment,Text.EmptyLineHeight/Text.Size)){
            if(this.Glyph(Text.Font!,Font,Place.CodePoint) is not {} Shape){continue;}
            var Start=(uint)Positions.Count;
            var Offset=new Vector3(Place.X*Text.Size,Place.Y*Text.Size,-Text.Depth/2f);
            foreach(var Position in Shape.Positions){Positions.Add(Position*Scale+Offset);}
            Normals.AddRange(Shape.Normals);
            Tangents.AddRange(Shape.Tangents);
            foreach(var Index in Shape.Indices){Indices.Add(Start+Index);}
        }
        if(Indices.Count==0){return null;}
        return new StageMeshCreateInfo{Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=new Vector2[Positions.Count],Indices=Indices};
    }
    private StageMeshCreateInfo?Glyph(string Name,FontAtlas Font,int CodePoint){
        if(this.Glyphs.TryGetValue((Name,CodePoint),out var Known)){return Known;}
        StageMeshCreateInfo?Shape=null;
        if(Font.TryGetGlyph(CodePoint,out var Glyph)){Shape=GlyphSolid.Build(Font,Glyph);}
        this.Glyphs.Add((Name,CodePoint),Shape);
        return Shape;
    }
    private FontAtlas?Load(string Name){
        if(this.Fonts.TryGetValue(Name,out var Known)){return Known;}
        FontAtlas?Font=null;
        try{
            if(GameFiles.Read(Name) is {} Bytes){Font=FontAtlas.Parse(Bytes);}
            else{this.DiagnosticList.Add($"The font '{Name}' was not found.");}
        }catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The font '{Name}' could not be read: {Error.Message}");
        }
        this.Fonts.Add(Name,Font);
        return Font;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct WorldTextBuild:ISystem{
    /// <summary>文字が無いときに、描画物を残したまま何も描かないための、つぶれた三角形。</summary>
    internal static readonly StageMeshCreateInfo Nothing=new(){
        Positions=new Vector3[3],Normals=[Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],Tangents=[new(1f,0f,0f,1f),new(1f,0f,0f,1f),new(1f,0f,0f,1f)],Uvs=new Vector2[3],Indices=[0u,1u,2u],
    };
    public void Update(Entity Entity,in Transform Transform,in WorldText Text,ref WorldTextRuntime Runtime,WorldTextShapes Shapes,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Runtime.Built&&Same(in Runtime.Shown,in Text)){return;}
        if(!Roster.SetGeneratedMesh(Entity,in Transform,Shapes.Build(in Text)??Nothing,Host,ref State)){return;}
        Runtime.Built=true;
        Runtime.Shown=Text;
    }
    private static bool Same(in WorldText Left,in WorldText Right)=>Left.Size==Right.Size&&Left.Depth==Right.Depth&&Left.EmptyLineHeight==Right.EmptyLineHeight&&Left.Alignment==Right.Alignment
        &&string.Equals(Left.Text,Right.Text,StringComparison.Ordinal)&&string.Equals(Left.Font,Right.Font,StringComparison.Ordinal);
}
