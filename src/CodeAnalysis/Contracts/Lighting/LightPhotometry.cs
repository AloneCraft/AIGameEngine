using System;
namespace AIGameEngine.Lighting;
/// <summary>エンジンの二乗型スムーススポット減衰に使う、明示的な測光変換。</summary>
public static class LightPhotometry{
    public const float Pi=3.14159265358979323846f;
    // netstandard2.0にはMathFがないため、BCLのdouble境界をこのアダプターに限定する。
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    private static float Cos(float Radians)=>(float)Math.Cos(Radians);
}
