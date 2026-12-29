using System.Text;
using Microsoft.CodeAnalysis;

namespace AIGameEngine.CodeAnalysis;

/// <summary>共通ヘッダーのスカラー式を CPU でも使う。ベクトルの構築は各言語側に残す。</summary>
[Generator]
public sealed class LogEncodingGenerator:IIncrementalGenerator {
    public void Initialize(IncrementalGeneratorInitializationContext Context){
        var Headers=Context.AdditionalTextsProvider
            .Where(static File=>Path.GetFileName(File.Path)=="LogEncoding.hlsli")
            .Select(static (File,Token)=>File.GetText(Token)!.ToString());
        Context.RegisterSourceOutput(Headers,static (Output,Header)=>{
            var Code=new StringBuilder("namespace AIGameEngine.Rendering;\npublic static partial class LogEncoding {\n");
            foreach(var Raw in Header.Split('\n')){
                var Line=Raw.Trim();
                if(Line.StartsWith("static const float AIGE_",StringComparison.Ordinal)){
                    Code.AppendLine(Line.Replace("static const","    public const"));
                }else if(Line.StartsWith("float ",StringComparison.Ordinal)&&Line.Contains("(float x) { return ")){
                    Code.Append("    public static ").AppendLine(Line.Replace("log2(","global::System.MathF.Log2(")
                        .Replace("max(","global::System.MathF.Max(").Replace("exp2(","global::System.MathF.Pow(2f,")
                        .Replace("saturate(x)","global::System.Math.Clamp(x,0f,1f)"));
                }
            }
            Output.AddSource("LogEncoding.g.cs",Code.AppendLine("}").ToString());
        });
    }
}
