using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ゲームが使う材質の計算（<c>.cgesurface</c>）と、そこへ渡す値。値だけを変えたときは、計算の方は 1 文字も変わらない。</summary>
/// <param name="StructureHash">計算の中身の印。</param>
/// <param name="Code"><c>.cgesurface</c> の中身。</param>
/// <param name="Values"><c>SurfaceMaterial.ProgramValues</c> に書く値。</param>
public sealed record DccSurfaceProgram(string StructureHash,string Code,string Values);

/// <summary>トゥーンの塗り分け。見本の球と、ゲームの材質で同じ境目と色を使う。</summary>
internal static class DccToonBands{
    internal static readonly Vector3 Shadow=new(0.6f,0.55f,0.65f);
    internal static readonly Vector3 Deep=new(0.35f,0.3f,0.4f);
    internal const float DeepEdge=0.05f;

    /// <summary>3 段にするときは、濃い影の場所を空けるために、影の境目を明るい側へ寄せる。</summary>
    internal static float ShadowEdge(int Steps){
        if(Steps>=3){return 0.45f;}
        return 0.25f;
    }
}

/// <summary>計算に渡す値を、順に名前を付けて集める。</summary>
internal sealed class DccSurfaceWriter{
    private readonly StringBuilder Header=new();
    private readonly StringBuilder Body=new();
    private readonly StringBuilder Values=new();

    internal DccSurfaceWriter(string Directives)=>this.Header.Append(Directives);

    /// <summary>計算の中で使う名前を返す。</summary>
    internal string Value(string Id,params ReadOnlySpan<float> Numbers){
        this.Header.Append("//@value ").Append(Id).Append(" = ").AppendJoin(',',Enumerable.Repeat("0",Numbers.Length)).Append('\n');
        this.Values.Append(Id).Append('=');
        for(var Index=0;Index<Numbers.Length;Index++){
            if(Index>0){this.Values.Append(',');}
            this.Values.Append(Numbers[Index].ToString("0.####",CultureInfo.InvariantCulture));
        }
        this.Values.Append(';');
        return Id;
    }

    internal string Color(string Id,Vector3 Color)=>this.Value(Id,Color.X,Color.Y,Color.Z)+".rgb";

    internal void Line(string Code)=>this.Body.Append("    ").Append(Code).Append('\n');

    internal DccSurfaceProgram Build(string Functions){
        var Code=this.Header+"// 値は、同じ名前の .material.json の ProgramValues から受け取る。\n"+Functions+
            "void MaterialSurface(MaterialInputs m,inout MaterialOutputs o){\n"+this.Body+"}\n";
        return new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Code))),Code,this.Values.ToString().TrimEnd(';'));
    }
}
