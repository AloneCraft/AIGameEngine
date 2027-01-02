using System.Globalization;
using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>画面で選ぶ色（#RRGGBB）と、材質が計算に使うリニアの色を変換する。</summary>
public static class DccColor{
    /// <summary>「#9A6CFF」の形だけを読む。読めない色を、別の色で代わりにしない。</summary>
    public static DccRgba8 Parse(string? Hex){
        var Clean=Hex?.Trim().TrimStart('#')??"";
        if(Clean.Length==6&&int.TryParse(Clean,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var Value)){
            return new((byte)(Value>>16),(byte)(Value>>8),(byte)Value,255);
        }
        throw new InvalidOperationException(T($"色「{Hex}」を読めません。#9A6CFF のように書いてください。",$"Cannot read the color “{Hex}”. Write it like #9A6CFF.",$"No se puede leer el color “{Hex}”. Escríbelo como #9A6CFF.",$"无法读取颜色“{Hex}”。请按 #9A6CFF 的格式填写。",$"색 '{Hex}'을(를) 읽을 수 없습니다. #9A6CFF처럼 적으세요."));
    }

    public static string ToHex(DccRgba8 Color)=>$"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";

    public static Vector3 ToLinear(DccRgba8 Color)=>new(ToLinear(Color.R),ToLinear(Color.G),ToLinear(Color.B));

    /// <summary>1 より明るい成分は 255 にする。</summary>
    public static DccRgba8 FromLinear(Vector3 Color)=>new(FromLinear(Color.X),FromLinear(Color.Y),FromLinear(Color.Z),255);

    private static float ToLinear(byte Code){
        var Shown=Code/255f;
        if(Shown<=0.04045f){return Shown/12.92f;}
        return MathF.Pow((Shown+0.055f)/1.055f,2.4f);
    }

    private static byte FromLinear(float Value){
        var Linear=Math.Clamp(Value,0f,1f);
        var Shown=Linear*12.92f;
        if(Linear>0.0031308f){Shown=1.055f*MathF.Pow(Linear,1f/2.4f)-0.055f;}
        return (byte)MathF.Round(Shown*255f);
    }
}
