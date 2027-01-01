using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ドット絵の編集データ。色は表の番号で持ち、0 番は透明。コマはすべて同じ大きさ。</summary>
public sealed class DccPixelRecipe{
    public const string Folder="Assets/Sprites";
    public const string Suffix=".pixel.json";
    public const int MaxSize=256;
    public const int MaxFrames=64;

    public required string Name{get;set;}
    public int Width{get;set;}=16;
    public int Height{get;set;}=16;
    public List<DccRgba8> Palette{get;set;}=[new(0,0,0,0)];
    /// <summary>コマごとの、点の色の番号。左上から右へ、次の段へ並べる。</summary>
    public List<byte[]> Frames{get;set;}=[];
    public float FramesPerSecond{get;set;}=6f;
    public bool Loop{get;set;}=true;
    /// <summary>PNG に書くとき、1 つの点を何画素の四角にするか。ゲームは絵をなめらかに拡大するので、1 にすると点の角がぼやける。</summary>
    public int ExportScale{get;set;}=8;

    /// <summary>1 つの点の、シーンでの大きさ（m）。16 点で 1 m になる。</summary>
    [JsonIgnore]public static float MetersPerDot=>1f/16f;

    public static DccPixelRecipe Create(string Name,int Width,int Height,IReadOnlyList<DccRgba8> Palette){
        RequireSize(Width,Height);
        return new(){Name=Name,Width=Width,Height=Height,Palette=[..Palette],Frames=[new byte[Width*Height]]};
    }

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccPixelRecipe);

    public static DccPixelRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccPixelRecipe)
            ??throw new InvalidDataException("ドット絵の編集データではありません。");
        if(Recipe.Width is <1 or >MaxSize||Recipe.Height is <1 or >MaxSize||Recipe.Frames.Count is 0 or >MaxFrames||Recipe.Palette.Count is 0 or >256||
            Recipe.ExportScale is <1 or >32||!(Recipe.FramesPerSecond>=0f)||
            Recipe.Frames.Any(Frame=>Frame.Length!=Recipe.Width*Recipe.Height||Frame.Any(Color=>Color>=Recipe.Palette.Count))){
            throw new InvalidDataException("絵の大きさ、コマ、色のどれかが合っていません。");
        }
        return Recipe;
    }

    /// <summary>1 コマの色（RGBA の順）。</summary>
    public byte[] FrameRgba(int Frame){
        var Dots=this.Frames[Frame];
        var Rgba=new byte[Dots.Length*4];
        for(var Dot=0;Dot<Dots.Length;Dot++){
            var Color=this.Palette[Dots[Dot]];
            Rgba[Dot*4]=Color.R;
            Rgba[Dot*4+1]=Color.G;
            Rgba[Dot*4+2]=Color.B;
            Rgba[Dot*4+3]=Color.A;
        }
        return Rgba;
    }

    /// <summary>ゲームが読む 1 枚の絵。コマを左から順に横へ並べる。</summary>
    public (int Width,int Height,byte[] Rgba) Sheet(){
        var Across=this.Width*this.Frames.Count*this.ExportScale;
        var Down=this.Height*this.ExportScale;
        var Rgba=new byte[Across*Down*4];
        for(var Frame=0;Frame<this.Frames.Count;Frame++){
            var Source=this.FrameRgba(Frame);
            for(var Y=0;Y<Down;Y++){
                for(var X=0;X<this.Width*this.ExportScale;X++){
                    var From=(Y/this.ExportScale*this.Width+X/this.ExportScale)*4;
                    Source.AsSpan(From,4).CopyTo(Rgba.AsSpan((Y*Across+Frame*this.Width*this.ExportScale+X)*4,4));
                }
            }
        }
        return (Across,Down,Rgba);
    }

    internal static void RequireSize(int Width,int Height){
        if(Width is <1 or >MaxSize||Height is <1 or >MaxSize){throw new InvalidOperationException($"絵の大きさは、縦も横も 1 から {MaxSize} までです。");}
    }
}
