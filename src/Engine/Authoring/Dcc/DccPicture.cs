using System.Numerics;
using StbImageSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>絵の鮮やかさと明るさの平均。どちらも、画面に出る色で 0～1。</summary>
public readonly record struct DccPictureTone(double Saturation,double Luminance);

/// <summary>ファイルから読んだ絵（1 画素 4 バイト）。</summary>
public sealed record DccPicture(byte[] Rgba8,int Width,int Height){
    /// <summary>読める絵の種類。</summary>
    public static readonly string[] Extensions=[".png",".jpg",".jpeg",".bmp",".tga"];
    /// <summary>これより薄い画素は、見えないものとして数えない。</summary>
    internal const byte VisibleAlpha=16;
    private const int SampleSide=256;

    public static DccPicture Load(string FullPath)=>Parse(File.ReadAllBytes(FullPath),Path.GetFileName(FullPath));

    internal static DccPicture Parse(byte[] Bytes,string Name){
        try{
            var Image=ImageResult.FromMemory(Bytes,ColorComponents.RedGreenBlueAlpha);
            return new(Image.Data,Image.Width,Image.Height);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            throw new InvalidDataException(T($"「{Name}」を絵として読めません。PNG か JPEG を選んでください。",$"Cannot read “{Name}” as a picture. Choose a PNG or JPEG.",$"No se puede leer “{Name}” como imagen. Elige un PNG o JPEG.",$"无法将“{Name}”作为图片读取。请选择 PNG 或 JPEG。",$"'{Name}'을(를) 그림으로 읽을 수 없습니다. PNG나 JPEG를 선택하세요."),Error);
        }
    }

    /// <summary>絵の全体から、縦横に同じ間隔で画素を拾う。見えない画素は返さない。</summary>
    internal IEnumerable<DccRgba8> Samples(){
        var (StepX,StepY)=(Math.Max(1,this.Width/SampleSide),Math.Max(1,this.Height/SampleSide));
        for(var Y=0;Y<this.Height;Y+=StepY){
            for(var X=0;X<this.Width;X+=StepX){
                var At=(Y*this.Width+X)*4;
                if(this.Rgba8[At+3]>=VisibleAlpha){yield return new(this.Rgba8[At],this.Rgba8[At+1],this.Rgba8[At+2],this.Rgba8[At+3]);}
            }
        }
    }

    /// <param name="Tint">絵に掛ける色（リニア）。材質やモデルの色。</param>
    /// <returns>見える画素がなければ null。</returns>
    public DccPictureTone? Tone(Vector3? Tint=null){
        var (Saturation,Luminance,Count)=(0.0,0.0,0);
        foreach(var Pixel in this.Samples()){
            var Shown=Pixel;
            if(Tint is {} Color&&Color!=Vector3.One){Shown=DccColor.FromLinear(DccColor.ToLinear(Pixel)*Color);}
            var Tone=ToneOf(Shown);
            (Saturation,Luminance,Count)=(Saturation+Tone.Saturation,Luminance+Tone.Luminance,Count+1);
        }
        if(Count==0){return null;}
        return new(Saturation/Count,Luminance/Count);
    }

    public static DccPictureTone ToneOf(DccRgba8 Color){
        var Most=Math.Max(Color.R,Math.Max(Color.G,Color.B));
        var Least=Math.Min(Color.R,Math.Min(Color.G,Color.B));
        var Saturation=0.0;
        if(Most>0){Saturation=(Most-Least)/(double)Most;}
        return new(Saturation,(0.2126*Color.R+0.7152*Color.G+0.0722*Color.B)/255.0);
    }
}
