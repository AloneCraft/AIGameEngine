using System;
using System.Globalization;
namespace CSharpGameEngine.SceneAnalysis.Json;
/// <summary>
/// Scene の値に使う数値テキスト。float は同じ float に戻る最短形式（有効桁数6～9を試す）、double も同様（15～17桁）で書き込む。結果は .NET Framework と .
/// NET で同一なので、VSIX とツールは同じ値に同じテキストを出力する。
/// </summary>
internal static class SceneJsonNumbers {
    // 数値ポリシー（NUM001）における double の境界はこの2つのメソッドと、丸めと
    // 両ランタイムで正確な解析を行う SceneJsonDecimal。.NET Framework と .NET の書式化／解析は異なる。
#if CGE_NUMERIC_ADAPTER
    [CSharpGameEngine.Contracts.ExternalNumericAdapter]
#endif
    internal static string FormatSingle(float Value){
        if(float.IsNaN(Value)||float.IsInfinity(Value)){ throw new ArgumentOutOfRangeException(nameof(Value),"JSON numbers must be finite."); }
        return Normalize(SceneJsonDecimal.Shortest(Value,6,9,false,Parsed=>(float)Parsed==Value)??SceneJsonDecimal.Format(Value,9));
    }
    /// <summary>double の場合は15～17桁の最短テキストで元の値へ戻す。decimal の場合は小数桁を保った正確なテキスト（1.50 は1.50のまま）。.NET Framework には decimal 用の "R" 形式がない。</summary>
#if CGE_NUMERIC_ADAPTER
    [CSharpGameEngine.Contracts.ExternalNumericAdapter]
#endif
    internal static string FormatOther(IFormattable Value){
        if(Value is double Double&&!double.IsNaN(Double)&&!double.IsInfinity(Double)){
            return Normalize(SceneJsonDecimal.Shortest(Double,15,17,false,Parsed=>Parsed==Double)??SceneJsonDecimal.Format(Double,17));
        }
        return Value.ToString(null,CultureInfo.InvariantCulture);
    }
    /// <summary>"G" は "1E-05" を出力する場合があるが、JSON では有効。"-0" は "0" にして、値ごとに表記を1つへ統一する。</summary>
    private static string Normalize(string Text)=>Text=="-0"?"0":Text;
}
