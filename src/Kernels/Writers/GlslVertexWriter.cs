using System.Text;

namespace CSharpGameEngine.Kernels;

/// <summary>
/// GPU の計算機能がない Android 用（GLSL ES 3.0）。頂点の計算として動かし、描く物を頂点の出力として取り出す。
/// 書ける置き場がないので、状態を持たない粒の、描く計算にだけ使える。<c>Given</c> は、整数の画像から読む。
/// </summary>
internal sealed class GlslVertexWriter:GlslWriter {
    /// <summary><c>Given</c> の画像の幅。1 点に 4 語を入れる。</summary>
    internal const int GivenWidth=1024;
    /// <summary>出力の名前の前半。後ろに 0 からの番号が付く。1 つが 4 語。</summary>
    internal const string OutputName="Made";
    protected override KernelLanguage Language=>KernelLanguage.GlslVertex;
    protected override string Prologue=>"#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp usampler2D;\n";
    protected override void WriteBuffers(int ParameterRows,ISet<string>Buffers,bool AddsCells){
        this.Line($"uniform uvec4 Params[{ParameterRows}];");
        this.Line("uniform usampler2D GivenWords;");
        this.Line("uint GivenAt(uint At){");
        this.Line($"    uint Texel=At/4u;");
        this.Line($"    return texelFetch(GivenWords,ivec2(int(Texel%{GivenWidth}u),int(Texel/{GivenWidth}u)),0)[At%4u];");
        this.Line("}");
        for(var Index=0;Index<3;Index++){ this.Line($"flat out uvec4 {OutputName}{Index};"); }
    }
    protected override string WriteDrawn(int Words,int At,string Value)=>$"{OutputName}{At/4}.{"xyzw"[At%4]}={Value};";
    protected override void OpenMain(){
        this.Line("void main(){");
        for(var Index=0;Index<3;Index++){ this.Line($"    {OutputName}{Index}=uvec4(0u);"); }
        this.Line("    gl_Position=vec4(0.0);");
        this.Line("    uint Index=uint(gl_VertexID);");
    }
    /// <summary><c>Given[…]</c> を、画像を読む関数に置き換える。中のかっこは入れ子になる。</summary>
    protected override string Complete(string Source){
        const string Mark="Given[";
        var Result=new StringBuilder(Source.Length);
        var Closing=new Stack<char>();
        for(var Index=0;Index<Source.Length;Index++){
            if(string.CompareOrdinal(Source,Index,Mark,0,Mark.Length)==0&&(Index==0||!char.IsLetterOrDigit(Source[Index-1]))){
                Result.Append("GivenAt(");
                Closing.Push(')');
                Index+=Mark.Length-1;
            }else if(Source[Index]=='['){
                Closing.Push(']');
                Result.Append('[');
            }else if(Source[Index]==']'){
                Result.Append(Closing.Pop());
            }else{
                Result.Append(Source[Index]);
            }
        }
        return Result.ToString();
    }
}
