using System;
using System.Globalization;
namespace AIGameEngine.SceneModel.Json;
/// <summary>角度メンバーの C# 側の単位（値は <c>AIGameEngine.Contracts.AngleUnit</c>）。</summary>
internal enum SceneAngleUnit:byte{
    Radians,
    Degrees,
}
/// <summary>
/// ADR-0074：<see cref="TurnsSchemaVersion"/> 以降の Scene JSON では角度を回転数（1 = 1回転）で保存する。エディターでは度で表示し、C# メンバー
/// はそれぞれの単位を保つ。float と double はそれぞれの値に戻せる短い十進表記へ変換する。固定小数点は
/// <see cref="SceneJsonFixedValue"/> が選択された精度で扱う。バージョン1のドキュメントは元の単位から更新する。
/// </summary>
internal static class SceneJsonAngles{
    /// <summary>角度を回転数で表す最初のスキーマバージョン。バージョン1ではメンバーごとの単位を使う。</summary>
    internal const int TurnsSchemaVersion=2;
    /// <summary>角度のキーから C# の単位名を省略する最初のスキーマバージョン（<see cref="KeyFor"/>）。</summary>
    internal const int UnitFreeKeysSchemaVersion=3;
    private static readonly string[]UnitWords=["Radians","Degrees"];
    /// <summary>角度メンバーを宣言する属性の完全修飾名。</summary>
    internal const string AttributeFullName="AIGameEngine.Contracts.AngleAttribute";
    private enum Factor:byte{
        One,
        TurnsToRadians,
        TurnsToDegrees,
        DegreesToRadians,
    }
    /// <summary>回転数で書き込まれた数値に対するメンバー値。</summary>
    internal static float FromTurns(string Text,SceneAngleUnit Unit){
        Factor 選んだ値;
        if(Unit==SceneAngleUnit.Radians){
            選んだ値=Factor.TurnsToRadians;
        }else{
            選んだ値=Factor.TurnsToDegrees;
        }
        return Multiply(Text,選んだ値);
    }
    /// <summary>度数で書き込まれた数値に対するメンバー値（エディターで使用する単位）。</summary>
    internal static float FromDegrees(string Text,SceneAngleUnit Unit){
        Factor 選んだ値2;
        if(Unit==SceneAngleUnit.Radians){
            選んだ値2=Factor.DegreesToRadians;
        }else{
            選んだ値2=Factor.One;
        }
        return Multiply(Text,選んだ値2);
    }
    internal static string FormatTurns(float Value,SceneAngleUnit Unit){
        Factor 選んだ値3;
        if(Unit==SceneAngleUnit.Radians){
            選んだ値3=Factor.TurnsToRadians;
        }else{
            選んだ値3=Factor.TurnsToDegrees;
        }
        return Shortest(Value,選んだ値3);
    }
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    internal static string FormatTurns(double Value,SceneAngleUnit Unit){
        if(Unit==SceneAngleUnit.Radians){
            return ShortestDouble(Value,Factor.TurnsToRadians);
        }else{
            return ShortestDouble(Value,Factor.TurnsToDegrees);
        }
    }
    internal static string FormatDegrees(float Value,SceneAngleUnit Unit){
        Factor 選んだ値4;
        if(Unit==SceneAngleUnit.Radians){
            選んだ値4=Factor.DegreesToRadians;
        }else{
            選んだ値4=Factor.One;
        }
        return Shortest(Value,選んだ値4);
    }
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    internal static string FormatDegrees(double Value,SceneAngleUnit Unit){
        if(Unit==SceneAngleUnit.Radians){
            return ShortestDouble(Value,Factor.DegreesToRadians);
        }else{
            return ShortestDouble(Value,Factor.One);
        }
    }
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    internal static double FromTurnsDouble(double Value,SceneAngleUnit Unit){
        double 係数;
        if(Unit==SceneAngleUnit.Radians){
            係数=2d*Math.PI;
        }else{
            係数=360d;
        }
        return Value*係数;
    }
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    internal static double FromDegreesDouble(double Value,SceneAngleUnit Unit){
        double 係数;
        if(Unit==SceneAngleUnit.Radians){
            係数=Math.PI/180d;
        }else{
            係数=1d;
        }
        return Value*係数;
    }
    /// <summary>
    /// <paramref name="Name"/> という名前の角度メンバーまたはコンストラクターパラメーターに対する JSON キー。ドキュメントでは回転数を保持するため、末尾の単位名を除いた名前にする
    /// （<c>FovYRadians</c> は <c>FovY</c> になる。2026-10-01のユーザー判断で C# 側の名前は維持）。単位名を除くと空になる名前や、型内の別メンバー／パラメーターと
    /// キーが重複する名前は、元の名前を維持する。
    /// </summary>
    internal static string KeyFor(string Name,Func<string,bool>IsTaken){
        foreach(var Word in UnitWords){
            if(Name.Length>Word.Length&&Name.EndsWith(Word,StringComparison.Ordinal)){
                var Key=Name.Substring(0,Name.Length-Word.Length);
                if(IsTaken(Key)){
                    return Name;
                }else{
                    return Key;
                }
            }
        }
        return Name;
    }
    /// <summary>テキストが、このクラスで変換可能な有限の JSON 数値かどうか。</summary>
    internal static bool IsNumber(string?Text)=>
        Text is{Length:>0}&&float.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)&&!float.IsInfinity(Value)&&!float.IsNaN(Value);
    /// <summary>属性のコンストラクター引数が示す単位（列挙値の基底値）。</summary>
    internal static SceneAngleUnit?UnitFromArgument(object?Argument){
        if(Argument is null){
            return null;
        }else if(System.Convert.ToInt32(Argument,CultureInfo.InvariantCulture)==1){
            return SceneAngleUnit.Degrees;
        }else{
            return SceneAngleUnit.Radians;
        }
    }
    // 数値ポリシー（NUM001）では制作時の浮動小数点変換を明示的な境界として扱う。
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    private static float Multiply(string Text,Factor Kind){
        var Scale=Kind switch{
            Factor.TurnsToRadians=>2d*Math.PI,
            Factor.TurnsToDegrees=>360d,
            Factor.DegreesToRadians=>Math.PI/180d,
            _=>1d,
        };
        return(float)(double.Parse(Text,NumberStyles.Float,CultureInfo.InvariantCulture)*Scale);
    }
    /// <summary><see cref="Multiply"/> で <paramref name="Value"/> に戻せる最短の十進表記。</summary>
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    private static string Shortest(float Value,Factor Kind){
        if(float.IsNaN(Value)||float.IsInfinity(Value)){throw new ArgumentOutOfRangeException(nameof(Value),"JSON numbers must be finite.");}
        var Scale=Kind switch{
            Factor.TurnsToRadians=>2d*Math.PI,
            Factor.TurnsToDegrees=>360d,
            Factor.DegreesToRadians=>Math.PI/180d,
            _=>1d,
        };
        var Quotient=Value/Scale;
        // "G1" 形式では90が "9E+01" になる。通常の大きさの値は桁位置を保った表記になる。数値と解析結果は正確に
        // 扱う（SceneJsonDecimal）。VSIX とツールで同じテキストを書き込める。値の積は Multiply で求める。
        var Positional=Math.Abs(Quotient)>=1e-4&&Math.Abs(Quotient)<1e15;
        var Text=SceneJsonDecimal.Shortest(Quotient,1,17,Positional,Parsed=>(float)(Parsed*Scale)==Value);
        if(Text is not null){if(Text=="-0"){
            return"0";
        }else{
            return Text;
        }}
        // Quotient の値へ戻せるテキストはない。Quotient 自身の最短表記は、"R" が出力する形式になる。
        return SceneJsonDecimal.Shortest(Quotient,1,17,false,Parsed=>Parsed==Quotient,NotationDigits:15)!;
    }
#if CGE_NUMERIC_ADAPTER
    [AIGameEngine.Contracts.ExternalNumericAdapter]
#endif
    private static string ShortestDouble(double Value,Factor Kind){
        if(double.IsNaN(Value)||double.IsInfinity(Value)){throw new ArgumentOutOfRangeException(nameof(Value),"JSON numbers must be finite.");}
        var Scale=Kind switch{
            Factor.TurnsToRadians=>2d*Math.PI,
            Factor.TurnsToDegrees=>360d,
            Factor.DegreesToRadians=>Math.PI/180d,
            _=>1d,
        };
        var Quotient=Value/Scale;
        var Positional=Math.Abs(Quotient)>=1e-4&&Math.Abs(Quotient)<1e15;
        var Text=SceneJsonDecimal.Shortest(Quotient,1,17,Positional,Parsed=>Parsed*Scale==Value)
            ??SceneJsonDecimal.Shortest(Quotient,1,17,false,Parsed=>Parsed==Quotient,NotationDigits:15)!;
        if(Text=="-0"){
            return"0";
        }else{
            return Text;
        }
    }
}
