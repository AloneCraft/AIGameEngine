using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace AIGameEngine.ShaderArtifacts;
/// <summary>材質の計算を、奥の絵とどう重ねるか。値はシェーダーの <c>PROGRAM_BLEND</c> と同じ。</summary>
public enum MaterialProgramBlend{
    Opaque=0,
    Masked=1,
    Translucent=2,
    Decal=3,
    /// <summary>奥の絵に足す。</summary>
    Additive=4,
    /// <summary>奥の絵に掛ける。</summary>
    Modulate=5,
    /// <summary>濃さを掛け終えた色として重ねる。</summary>
    Premultiplied=6,
    /// <summary>形の外接箱の中を、煙や霧のような体積で満たす。<c>o.Extinction</c> は 1 m あたりに光を失う量、<c>o.BaseColor</c> は散らす割合、<c>o.Emissive</c> は 1 m あたりの光。</summary>
    Volume=7,
    /// <summary>物体には塗らず、画面全体を置き換える。前の絵は、奥の絵として読む。<c>PostProcessVolume.Materials</c> で使う。</summary>
    Screen=8,
}
/// <summary>画面全体を置き換える材質を、いつ掛けるか。</summary>
public enum MaterialProgramScreenPlace{
    /// <summary>焦点のぼけの後。動きのぼけと、にじみの前。</summary>
    AfterFocus,
    /// <summary>焦点のぼけの前。</summary>
    BeforeFocus,
}
/// <summary>光の当て方。値はシェーダーの <c>PROGRAM_LIGHTING</c> と同じ。</summary>
public enum MaterialProgramLighting{
    Lit=0,
    /// <summary>光を当てず、光る色だけを出す。</summary>
    Unlit=1,
    /// <summary>光が中へ入って回り込む。</summary>
    Subsurface=2,
}
/// <summary>材質の計算が受け取る数（成分は 1〜4 個）。</summary>
public sealed class MaterialProgramValue(string Id,string Name,float[]Default){
    public string Id{get;}=Id;
    public string Name{get;}=Name;
    public float[]Default{get;}=Default;
}
/// <summary>材質の計算が受け取る画像。</summary>
public sealed class MaterialProgramTexture(string Id,string Name,string Path,bool Srgb){
    public string Id{get;}=Id;
    public string Name{get;}=Name;
    public string Path{get;}=Path;
    public bool Srgb{get;}=Srgb;
}
/// <summary>
/// 材質の計算（<c>名前.cgesurface</c>）。中身は HLSL で、性質と受け取る値を <c>//@</c> で始まる行に書く。
/// <code>
/// //@blend Masked            重ね方（Opaque、Masked、Translucent、Decal、Additive、Modulate、Premultiplied、Volume、Screen）
/// //@lighting Unlit          光の当て方（Lit、Unlit、Subsurface）
/// //@twosided                裏からも見える
/// //@nodepth                 手前の物に隠れない（重ねる材質だけ。Decal と Volume は除く）
/// //@offset                  頂点を動かす（MaterialOffset を書く）
/// //@normal                  面の向きを変える（MaterialNormal を書く）
/// //@interpolate 2           頂点で決めて、面の中はなめらかにつなぐ値の数（1～4。MaterialInterpolate に float4 で書き、m.Interpolated で読む）
/// //@pieces 4                1 個ごとの値（float4）を読む数（1～4。書かなければ 1。2 組目からは m.PieceMore で読む）
/// //@readsscene              奥の絵を、ずらして読む
/// //@screen BeforeFocus      画面全体を置き換える材質を、いつ掛けるか（AfterFocus、BeforeFocus。書かなければ AfterFocus。Screen だけ）
/// //@canvas                  光る色を、画像へも描ける（//@canvas signed と書くと、0 より小さい値も残す）
/// //@value Speed "速さ" = 1   受け取る数。後の " " の中は、外から値を渡すときの名前（省くと識別子と同じ）
/// //@texture Base "絵" = Assets/Textures/A.png srgb
/// void MaterialSurface(MaterialInputs m,inout MaterialOutputs o){ o.BaseColor=Base.Sample(LinearSampler,m.Uv0*Speed.x).rgb; }
/// </code>
/// 近くの面までの距離は、<c>Texture3D&lt;float&gt; 名前[4] : register(t0, space2)</c> と、<see cref="DistanceRow"/> からの行で読める。
/// ほかのファイルは <c>#include "Assets/…"</c> で読み込める。受け取る値の識別子は、<c>m</c> と <c>o</c> の項目と同じ名前にしない。
/// </summary>
public sealed class MaterialProgramDocument{
    /// <summary>
    /// GPU へ渡す行（float4）のうち、全部の材質で共通の物の数。時刻と画面の大きさ、描画の原点、カメラの場所、カメラの前向き、
    /// 続いて距離の場（<see cref="DistanceRow"/>）。
    /// </summary>
    public const int SharedRows=DistanceRow+1+DistanceLevels*3;
    /// <summary>距離の場の行の始まり。段の数（x。0 なら距離の場は無い）、段ごとの大きさ、段ごとの置き場所、段ごとの読み始め。</summary>
    public const int DistanceRow=4;
    /// <summary>材質へ見せる距離の場の段の数。画像は t0～t3（space2）。</summary>
    public const int DistanceLevels=4;
    /// <summary>画像へ描くときに、材質の行の手前に置く行の数。左上と 1 画素の大きさ、横と縦の伸び、貼り位置の範囲。</summary>
    public const int CanvasRows=3;
    /// <summary>頂点で決めて、面の中をなめらかにつなぐ値（float4）の数の上限。</summary>
    public const int InterpolantLimit=4;
    /// <summary>1 個ごとの値（float4）の数の上限。</summary>
    public const int PieceValueLimit=4;
    /// <summary>翻訳した成果物のファイル名は、計算のファイル名の後ろにこれを付けた物。</summary>
    public const string ArtifactSuffix=".cgeshaderartifact";
    private static readonly Regex Directive=new("^\\s*//@(\\w+)[ \\t]*(.*?)\\s*$",RegexOptions.Compiled|RegexOptions.Multiline);
    private static readonly Regex Parameter=new("^(\\w+)\\s*(?:\"([^\"]*)\")?\\s*=\\s*(.*)$",RegexOptions.Compiled);
    private static readonly Regex Include=new("^[ \\t]*#include[ \\t]+\"([^\"]+)\"[ \\t]*\\r?$",RegexOptions.Compiled|RegexOptions.Multiline);
    private readonly List<MaterialProgramValue>ValueList=[];
    private readonly List<MaterialProgramTexture>TextureList=[];
    private MaterialProgramDocument(string Text)=>this.Text=Text;
    public string Text{get;}
    public MaterialProgramBlend Blend{get;private set;}
    public MaterialProgramLighting Lighting{get;private set;}
    public bool TwoSided{get;private set;}
    /// <summary>奥行きを比べず、手前に物があっても描くか。</summary>
    public bool IgnoresDepth{get;private set;}
    public bool HasOffset{get;private set;}
    public bool HasNormal{get;private set;}
    public bool ReadsScene{get;private set;}
    /// <summary>画面全体を置き換える材質を、いつ掛けるか。</summary>
    public MaterialProgramScreenPlace ScreenPlace{get;private set;}
    /// <summary>頂点で決めて、面の中をなめらかにつなぐ値（float4）の数。</summary>
    public int Interpolants{get;private set;}
    /// <summary>1 個ごとの値（float4）を読む数。</summary>
    public int PieceValues{get;private set;}=1;
    /// <summary>画像へ描く入口を持つか。</summary>
    public bool DrawsToCanvas{get;private set;}
    /// <summary>画像へ描くとき、0 より小さい光る色を残すか。</summary>
    public bool SignedCanvas{get;private set;}
    public IReadOnlyList<MaterialProgramValue>Values=>this.ValueList;
    public IReadOnlyList<MaterialProgramTexture>Textures=>this.TextureList;
    /// <summary>この材質 1 つ分の行の数。数は 1 つが 1 行、画像の番号は 4 つで 1 行。</summary>
    public int RowCount=>this.ValueList.Count+(this.TextureList.Count+3)/4;
    public static MaterialProgramDocument Parse(string Text){
        MaterialProgramDocument Document=new(Text);
        HashSet<string>Ids=new(StringComparer.Ordinal);
        var PlacesScreen=false;
        foreach(Match Match in Directive.Matches(Text)){
            var Rest=Match.Groups[2].Value;
            switch(Match.Groups[1].Value){
                case "blend":Document.Blend=ReadName<MaterialProgramBlend>(Rest);break;
                case "lighting":Document.Lighting=ReadName<MaterialProgramLighting>(Rest);break;
                case "twosided":Document.TwoSided=true;break;
                case "nodepth":Document.IgnoresDepth=true;break;
                case "offset":Document.HasOffset=true;break;
                case "normal":Document.HasNormal=true;break;
                case "readsscene":Document.ReadsScene=true;break;
                case "screen":
                    Document.ScreenPlace=ReadName<MaterialProgramScreenPlace>(Rest);
                    PlacesScreen=true;
                    break;
                case "interpolate":
                    Document.Interpolants=ReadCount("interpolate",Rest,InterpolantLimit);
                    break;
                case "pieces":
                    Document.PieceValues=ReadCount("pieces",Rest,PieceValueLimit);
                    break;
                case "canvas":
                    if(Rest is not("" or "signed")){throw new InvalidDataException($"'//@canvas' takes nothing or 'signed', but got '{Rest}'.");}
                    (Document.DrawsToCanvas,Document.SignedCanvas)=(true,Rest.Length>0);
                    break;
                case "value":{
                    var (Id,Name,Value)=ReadParameter(Rest,Ids);
                    Document.ValueList.Add(new(Id,Name,ReadNumbers(Value)));
                    break;
                }
                case "texture":{
                    var (Id,Name,Value)=ReadParameter(Rest,Ids);
                    var Srgb=Value.EndsWith(" srgb",StringComparison.Ordinal);
                    if(Srgb){Value=Value.Substring(0,Value.Length-5).TrimEnd();}
                    Document.TextureList.Add(new(Id,Name,Value,Srgb));
                    break;
                }
                default:throw new InvalidDataException($"The material program directive '//@{Match.Groups[1].Value}' is unknown.");
            }
        }
        if(Document.IgnoresDepth&&Document.Blend is not(MaterialProgramBlend.Translucent or MaterialProgramBlend.Additive or MaterialProgramBlend.Modulate or MaterialProgramBlend.Premultiplied)){
            throw new InvalidDataException($"'//@nodepth' needs a blended surface, but the blend is {Document.Blend}.");
        }
        if(PlacesScreen&&Document.Blend!=MaterialProgramBlend.Screen){throw new InvalidDataException($"'//@screen' needs the blend 'Screen', but the blend is {Document.Blend}.");}
        if(Document.Blend==MaterialProgramBlend.Screen){
            if(Document.HasOffset||Document.HasNormal){throw new InvalidDataException("A screen material has no vertices and no surface, so it cannot use '//@offset' or '//@normal'.");}
            // 前の絵を置き換えるので、いつも読めるようにする。
            Document.ReadsScene=true;
        }
        return Document;
    }
    /// <summary><c>1</c> や <c>1, 0.5, 0, 1</c> を読む。</summary>
    public static float[]ReadNumbers(string Value){
        var Parts=Value.Split(',');
        if(Parts.Length>4){throw new InvalidDataException($"A material value has at most 4 numbers: '{Value}'.");}
        return[..Parts.Select(Part=>float.TryParse(Part.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)?Number:throw new InvalidDataException($"'{Part.Trim()}' is not a number."))];
    }
    private static int ReadCount(string Name,string Text,int Limit){
        if(int.TryParse(Text,NumberStyles.None,CultureInfo.InvariantCulture,out var Count)&&Count>=1&&Count<=Limit){return Count;}
        throw new InvalidDataException($"'//@{Name}' takes a number from 1 to {Limit}, but got '{Text}'.");
    }
    private static T ReadName<T>(string Text) where T:struct,Enum{
        if(Enum.TryParse<T>(Text,out var Value)&&Enum.IsDefined(typeof(T),Value)){return Value;}
        throw new InvalidDataException($"'{Text}' is not one of {string.Join(", ",Enum.GetNames(typeof(T)))}.");
    }
    private static (string Id,string Name,string Value)ReadParameter(string Text,HashSet<string>Ids){
        var Match=Parameter.Match(Text);
        if(!Match.Success){throw new InvalidDataException($"A material parameter needs the form: name \"label\" = value, but it is '{Text}'.");}
        var Id=Match.Groups[1].Value;
        if(!Ids.Add(Id)){throw new InvalidDataException($"The material parameter '{Id}' is written twice.");}
        return (Id,Match.Groups[2].Success?Match.Groups[2].Value:Id,Match.Groups[3].Value.Trim());
    }
    /// <summary>読み込むファイルを中へ展開する。同じファイルは最初の 1 回だけ入れる。</summary>
    public static string Expand(string Text,Func<string,string>Read)=>Expand(Text,Read,new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    private static string Expand(string Text,Func<string,string>Read,HashSet<string>Known)=>Include.Replace(Text,Match=>{
        var Path=Match.Groups[1].Value;
        if(!Known.Add(Path)){return string.Empty;}
        return Expand(Read(Path),Read,Known);
    });
    /// <summary>基本のシェーダーの後ろに、この材質の計算と入口をつないだ HLSL。</summary>
    public string Compose(string StageSource,string ExpandedText){
        StringBuilder Source=new(StageSource);
        Source.Append("\n#define PROGRAM_BLEND ").Append((int)this.Blend).Append("\n#define PROGRAM_LIGHTING ").Append((int)this.Lighting).Append('\n');
        Source.Append("#define PROGRAM_INTERPOLANTS ").Append(this.Interpolants).Append('\n');
        Source.Append("#define PROGRAM_PIECE_MORE ").Append(this.PieceValues-1).Append('\n');
        if(this.HasOffset){Source.Append("#define PROGRAM_OFFSET 1\n");}
        if(this.HasNormal){Source.Append("#define PROGRAM_NORMAL 1\n");}
        if(this.ReadsScene){Source.Append("#define PROGRAM_READS_SCENE 1\n");}
        if(this.SignedCanvas){Source.Append("#define PROGRAM_SIGNED_CANVAS 1\n");}
        Source.Append(MaterialProgramShaderSource.Inputs);
        for(var Index=0;Index<this.ValueList.Count;Index++){
            Source.Append("#define ").Append(this.ValueList[Index].Id).Append(" (ProgramRows[ProgramRowBase+").Append(Index).Append("u])\n");
        }
        for(var Index=0;Index<this.TextureList.Count;Index++){
            Source.Append("#define ").Append(this.TextureList[Index].Id).Append(" (MaterialTextures[NonUniformResourceIndex((uint)ProgramRows[ProgramRowBase+")
                .Append(this.ValueList.Count+Index/4).Append("u][").Append(Index%4).Append("])])\n");
        }
        Source.Append("#line 1 \"material\"\n").Append(ExpandedText).Append('\n');
        // 受け取る値の名前が、後ろの共通の部分を書き換えないようにする。
        foreach(var Id in this.ValueList.Select(static Value=>Value.Id).Concat(this.TextureList.Select(static Texture=>Texture.Id))){Source.Append("#undef ").Append(Id).Append('\n');}
        var Entries=MaterialProgramShaderSource.Entries;
        if(this.IgnoresDepth){Entries=Entries.Replace(MaterialProgramShaderSource.HiddenByScene,string.Empty);}
        return Source.Append("#line 1 \"entries\"\n").Append(Entries).ToString();
    }
    /// <summary>この計算に要る入口。重ね方で決まる。</summary>
    private static readonly ShaderArtifactEntryContract ProgramVSMain=new("ProgramVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex);
    private static readonly ShaderArtifactEntryContract ProgramCanvasVSMain=new("ProgramCanvasVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex);
    private static readonly ShaderArtifactEntryContract ProgramCanvasPSMain=new("ProgramCanvasPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramBlendPSMain=new("ProgramBlendPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramPSMain=new("ProgramPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramNormalPSMain=new("ProgramNormalPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramCardPSMain=new("ProgramCardPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramValuesPSMain=new("ProgramValuesPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramShadowVSMain=new("ProgramShadowVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex);
    private static readonly ShaderArtifactEntryContract ProgramShadowPSMain=new("ProgramShadowPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    private static readonly ShaderArtifactEntryContract ProgramMotionVSMain=new("ProgramMotionVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex);
    private static readonly ShaderArtifactEntryContract ProgramMotionPSMain=new("ProgramMotionPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel);
    internal static readonly IReadOnlyList<ShaderArtifactEntryContract>AllEntries=[ProgramVSMain,ProgramCanvasVSMain,ProgramCanvasPSMain,ProgramBlendPSMain,ProgramPSMain,ProgramNormalPSMain,ProgramCardPSMain,ProgramValuesPSMain,ProgramShadowVSMain,ProgramShadowPSMain,ProgramMotionVSMain,ProgramMotionPSMain];
    public IReadOnlyList<ShaderArtifactEntryContract>Entries(){
        List<ShaderArtifactEntryContract>Needed=[ProgramVSMain];
        if(this.DrawsToCanvas){
            Needed.Add(ProgramCanvasVSMain);
            Needed.Add(ProgramCanvasPSMain);
        }
        if(this.Blend>MaterialProgramBlend.Masked){
            Needed.Add(ProgramBlendPSMain);
            if(this.HasOwnShadow){AddShadow(Needed);}
            return Needed;
        }
        Needed.Add(ProgramPSMain);
        Needed.Add(ProgramNormalPSMain);
        Needed.Add(ProgramCardPSMain);
        Needed.Add(ProgramValuesPSMain);
        if(this.HasOwnShadow){AddShadow(Needed);}
        if(this.HasOffset){
            Needed.Add(ProgramMotionVSMain);
            Needed.Add(ProgramMotionPSMain);
        }
        return Needed;
    }
    private static void AddShadow(List<ShaderArtifactEntryContract>Needed){
        Needed.Add(ProgramShadowVSMain);
        Needed.Add(ProgramShadowPSMain);
    }
    /// <summary>影も、この計算で描くか。抜く材質、体積、頂点を動かす不透明な材質。ほかの重ねる材質は影を落とさない。</summary>
    public bool HasOwnShadow=>this.Blend is MaterialProgramBlend.Masked or MaterialProgramBlend.Volume||this.Blend==MaterialProgramBlend.Opaque&&this.HasOffset;
}
