using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace CSharpGameEngine.ShaderArtifacts;
/// <summary>材質の計算を、奥の絵とどう重ねるか。値はシェーダーの <c>PROGRAM_BLEND</c> と同じ。</summary>
public enum MaterialProgramBlend {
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
}
/// <summary>光の当て方。値はシェーダーの <c>PROGRAM_LIGHTING</c> と同じ。</summary>
public enum MaterialProgramLighting {
    Lit=0,
    /// <summary>光を当てず、光る色だけを出す。</summary>
    Unlit=1,
    /// <summary>光が中へ入って回り込む。</summary>
    Subsurface=2,
}
/// <summary>材質の計算が受け取る数（成分は 1〜4 個）。</summary>
public sealed class MaterialProgramValue(string Id,string Name,float[]Default) {
    public string Id { get; }=Id;
    public string Name { get; }=Name;
    public float[]Default { get; }=Default;
}
/// <summary>材質の計算が受け取る画像。</summary>
public sealed class MaterialProgramTexture(string Id,string Name,string Path,bool Srgb) {
    public string Id { get; }=Id;
    public string Name { get; }=Name;
    public string Path { get; }=Path;
    public bool Srgb { get; }=Srgb;
}
/// <summary>
/// 材質の計算（<c>名前.cgesurface</c>）。中身は HLSL で、性質と受け取る値を <c>//@</c> で始まる行に書く。
/// <code>
/// //@blend Masked            重ね方（Opaque、Masked、Translucent、Decal、Additive、Modulate、Premultiplied）
/// //@lighting Unlit          光の当て方（Lit、Unlit、Subsurface）
/// //@twosided                裏からも見える
/// //@offset                  頂点を動かす（MaterialOffset を書く）
/// //@normal                  面の向きを変える（MaterialNormal を書く）
/// //@readsscene              奥の絵を、ずらして読む
/// //@canvas                  光る色を、画像へも描ける（//@canvas signed と書くと、0 より小さい値も残す）
/// //@value Speed "速さ" = 1   受け取る数。後の " " の中は、外から値を渡すときの名前（省くと識別子と同じ）
/// //@texture Base "絵" = Assets/Textures/A.png srgb
/// void MaterialSurface(MaterialInputs m,inout MaterialOutputs o){ o.BaseColor=Base.Sample(LinearSampler,m.Uv0*Speed.x).rgb; }
/// </code>
/// ほかのファイルは <c>#include "Assets/…"</c> で読み込める。受け取る値の識別子は、<c>m</c> と <c>o</c> の項目と同じ名前にしない。
/// </summary>
public sealed class MaterialProgramDocument {
    /// <summary>GPU へ渡す行（float4）のうち、全部の材質で共通の物の数。</summary>
    public const int SharedRows=4;
    /// <summary>画像へ描くときに、材質の行の手前に置く行の数。左上と 1 画素の大きさ、横と縦の伸び、貼り位置の範囲。</summary>
    public const int CanvasRows=3;
    /// <summary>翻訳した成果物のファイル名は、計算のファイル名の後ろにこれを付けた物。</summary>
    public const string ArtifactSuffix=".cgeshaderartifact";
    private static readonly Regex Directive=new("^\\s*//@(\\w+)[ \\t]*(.*?)\\s*$",RegexOptions.Compiled|RegexOptions.Multiline);
    private static readonly Regex Parameter=new("^(\\w+)\\s*(?:\"([^\"]*)\")?\\s*=\\s*(.*)$",RegexOptions.Compiled);
    private static readonly Regex Include=new("^[ \\t]*#include[ \\t]+\"([^\"]+)\"[ \\t]*\\r?$",RegexOptions.Compiled|RegexOptions.Multiline);
    private readonly List<MaterialProgramValue>ValueList=[];
    private readonly List<MaterialProgramTexture>TextureList=[];
    private MaterialProgramDocument(string Text)=>this.Text=Text;
    public string Text { get; }
    public MaterialProgramBlend Blend { get;private set; }
    public MaterialProgramLighting Lighting { get;private set; }
    public bool TwoSided { get;private set; }
    public bool HasOffset { get;private set; }
    public bool HasNormal { get;private set; }
    public bool ReadsScene { get;private set; }
    /// <summary>画像へ描く入口を持つか。</summary>
    public bool DrawsToCanvas { get;private set; }
    /// <summary>画像へ描くとき、0 より小さい光る色を残すか。</summary>
    public bool SignedCanvas { get;private set; }
    public IReadOnlyList<MaterialProgramValue>Values=>this.ValueList;
    public IReadOnlyList<MaterialProgramTexture>Textures=>this.TextureList;
    /// <summary>この材質 1 つ分の行の数。数は 1 つが 1 行、画像の番号は 4 つで 1 行。</summary>
    public int RowCount=>this.ValueList.Count+(this.TextureList.Count+3)/4;
    public static MaterialProgramDocument Parse(string Text){
        MaterialProgramDocument Document=new(Text);
        HashSet<string>Ids=new(StringComparer.Ordinal);
        foreach(Match Match in Directive.Matches(Text)){
            var Rest=Match.Groups[2].Value;
            switch(Match.Groups[1].Value){
                case "blend":Document.Blend=ReadName<MaterialProgramBlend>(Rest);break;
                case "lighting":Document.Lighting=ReadName<MaterialProgramLighting>(Rest);break;
                case "twosided":Document.TwoSided=true;break;
                case "offset":Document.HasOffset=true;break;
                case "normal":Document.HasNormal=true;break;
                case "readsscene":Document.ReadsScene=true;break;
                case "canvas":
                    if(Rest is not("" or "signed")){ throw new InvalidDataException($"'//@canvas' takes nothing or 'signed', but got '{Rest}'."); }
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
                    if(Srgb){ Value=Value.Substring(0,Value.Length-5).TrimEnd(); }
                    Document.TextureList.Add(new(Id,Name,Value,Srgb));
                    break;
                }
                default:throw new InvalidDataException($"The material program directive '//@{Match.Groups[1].Value}' is unknown.");
            }
        }
        return Document;
    }
    /// <summary><c>1</c> や <c>1, 0.5, 0, 1</c> を読む。</summary>
    public static float[]ReadNumbers(string Value){
        var Parts=Value.Split(',');
        if(Parts.Length>4){ throw new InvalidDataException($"A material value has at most 4 numbers: '{Value}'."); }
        return[..Parts.Select(Part=>float.TryParse(Part.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)?Number:throw new InvalidDataException($"'{Part.Trim()}' is not a number."))];
    }
    private static T ReadName<T>(string Text) where T:struct,Enum{
        if(Enum.TryParse<T>(Text,out var Value)&&Enum.IsDefined(typeof(T),Value)){ return Value; }
        throw new InvalidDataException($"'{Text}' is not one of {string.Join(", ",Enum.GetNames(typeof(T)))}.");
    }
    private static (string Id,string Name,string Value)ReadParameter(string Text,HashSet<string>Ids){
        var Match=Parameter.Match(Text);
        if(!Match.Success){ throw new InvalidDataException($"A material parameter needs the form: name \"label\" = value, but it is '{Text}'."); }
        var Id=Match.Groups[1].Value;
        if(!Ids.Add(Id)){ throw new InvalidDataException($"The material parameter '{Id}' is written twice."); }
        return (Id,Match.Groups[2].Success?Match.Groups[2].Value:Id,Match.Groups[3].Value.Trim());
    }
    /// <summary>読み込むファイルを中へ展開する。同じファイルは最初の 1 回だけ入れる。</summary>
    public static string Expand(string Text,Func<string,string>Read)=>Expand(Text,Read,new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    private static string Expand(string Text,Func<string,string>Read,HashSet<string>Known)=>Include.Replace(Text,Match=>{
        var Path=Match.Groups[1].Value;
        if(!Known.Add(Path)){ return string.Empty; }
        return Expand(Read(Path),Read,Known);
    });
    /// <summary>基本のシェーダーの後ろに、この材質の計算と入口をつないだ HLSL。</summary>
    public string Compose(string StageSource,string ExpandedText){
        StringBuilder Source=new(StageSource);
        Source.Append("\n#define PROGRAM_BLEND ").Append((int)this.Blend).Append("\n#define PROGRAM_LIGHTING ").Append((int)this.Lighting).Append('\n');
        if(this.HasOffset){ Source.Append("#define PROGRAM_OFFSET 1\n"); }
        if(this.HasNormal){ Source.Append("#define PROGRAM_NORMAL 1\n"); }
        if(this.ReadsScene){ Source.Append("#define PROGRAM_READS_SCENE 1\n"); }
        if(this.SignedCanvas){ Source.Append("#define PROGRAM_SIGNED_CANVAS 1\n"); }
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
        foreach(var Id in this.ValueList.Select(static Value=>Value.Id).Concat(this.TextureList.Select(static Texture=>Texture.Id))){ Source.Append("#undef ").Append(Id).Append('\n'); }
        return Source.Append("#line 1 \"entries\"\n").Append(MaterialProgramShaderSource.Entries).ToString();
    }
    /// <summary>この計算に要る入口。重ね方で決まる。</summary>
    public IReadOnlyList<ShaderArtifactEntryContract>Entries(){
        List<ShaderArtifactEntryContract>Needed=[new("ProgramVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex)];
        if(this.DrawsToCanvas){
            Needed.Add(new("ProgramCanvasVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex));
            Needed.Add(new("ProgramCanvasPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel));
        }
        if(this.Blend>MaterialProgramBlend.Masked){
            Needed.Add(new("ProgramBlendPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel));
            return Needed;
        }
        Needed.Add(new("ProgramPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel));
        Needed.Add(new("ProgramNormalPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel));
        Needed.Add(new("ProgramCardPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel));
        if(this.HasOwnShadow){
            Needed.Add(new("ProgramShadowVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex));
            Needed.Add(new("ProgramShadowPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel));
        }
        return Needed;
    }
    /// <summary>影も、この計算で描くか。抜く材質と、頂点を動かす材質。</summary>
    public bool HasOwnShadow=>this.Blend==MaterialProgramBlend.Masked||this.HasOffset;
}
