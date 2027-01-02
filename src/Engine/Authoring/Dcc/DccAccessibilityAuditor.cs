using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccColorBlindMode{
    Normal,
    Protanopia,   // P型 (赤覚異常)
    Deuteranopia, // D型 (緑覚異常)
    Tritanopia    // T型 (青覚異常)
}

/// <summary>調べた結果。測れない物は「合格」にせず、<see cref="Unmeasured"/> にする。</summary>
public enum DccAccessibilityState{Passed,Failed,Unmeasured}

/// <summary>調べた事 1 つ。</summary>
/// <param name="File">ゲームの中の、関わるファイル。</param>
/// <param name="Part">画面の部品の名前。</param>
public sealed record DccAccessibilityFinding(string Check,DccAccessibilityState State,string Message,string File="",string Part=""){
    /// <summary>自動で直すときに使う、測った値。</summary>
    internal DccAccessibilityIssue? Issue{get;init;}
}
internal enum DccAccessibilityIssueKind{Contrast,TextSize,PressSize,LowGauge}
/// <param name="Color">字の色。</param>
/// <param name="Behind">字の後ろの色。後ろが透けるときは、ゲームの絵が真っ黒の場合と真っ白の場合。</param>
internal sealed record DccAccessibilityIssue(DccAccessibilityIssueKind Kind,Vector3 Color=default,Vector3[]? Behind=null,float Needed=0f);

/// <param name="LowestContrast">測れた字のうち、一番読みにくい所の明るさの比。字が無ければ <see langword="null"/>。</param>
public sealed record DccAccessibilityReport(IReadOnlyList<DccAccessibilityFinding> Findings,float? LowestContrast){
    public int Count(DccAccessibilityState State)=>this.Findings.Count(Finding=>Finding.State==State);
    public string Summary=>T($"合格 {this.Count(DccAccessibilityState.Passed)} 件 · 要改善 {this.Count(DccAccessibilityState.Failed)} 件 · 未測定 {this.Count(DccAccessibilityState.Unmeasured)} 件",$"Passed {this.Count(DccAccessibilityState.Passed)} · Needs work {this.Count(DccAccessibilityState.Failed)} · Unmeasured {this.Count(DccAccessibilityState.Unmeasured)}",$"Correcto {this.Count(DccAccessibilityState.Passed)} · A mejorar {this.Count(DccAccessibilityState.Failed)} · Sin medir {this.Count(DccAccessibilityState.Unmeasured)}",$"合格 {this.Count(DccAccessibilityState.Passed)} 项 · 需改进 {this.Count(DccAccessibilityState.Failed)} 项 · 未测量 {this.Count(DccAccessibilityState.Unmeasured)} 项",$"합격 {this.Count(DccAccessibilityState.Passed)}건 · 개선 필요 {this.Count(DccAccessibilityState.Failed)}건 · 미측정 {this.Count(DccAccessibilityState.Unmeasured)}건");
}

/// <summary>ゲームの画面、見た目、操作の割り当てを読み、見やすさと操作のしやすさを調べる。</summary>
public static partial class DccAccessibilityAuditor{
    public static Vector3 SimulateColorBlind(Vector3 Srgb01,DccColorBlindMode Mode){
        var R=Math.Clamp(Srgb01.X,0f,1f);
        var G=Math.Clamp(Srgb01.Y,0f,1f);
        var B=Math.Clamp(Srgb01.Z,0f,1f);
        return Mode switch{
            DccColorBlindMode.Protanopia=>new Vector3(0.567f*R+0.433f*G,0.558f*R+0.442f*G,0.242f*G+0.758f*B),
            DccColorBlindMode.Deuteranopia=>new Vector3(0.625f*R+0.375f*G,0.700f*R+0.300f*G,0.300f*G+0.700f*B),
            DccColorBlindMode.Tritanopia=>new Vector3(0.950f*R+0.050f*G,0.433f*G+0.567f*B,0.475f*G+0.525f*B),
            _=>new Vector3(R,G,B)
        };
    }

    public static float ComputeContrastRatio(string HexA,string HexB){
        return ComputeContrastRatio(HexToVec(HexA),HexToVec(HexB));
    }
    internal static float ComputeContrastRatio(Vector3 A,Vector3 B){
        var La=RelativeLuminance(A);
        var Lb=RelativeLuminance(B);
        var Light=Math.Max(La,Lb);
        var Dark=Math.Min(La,Lb);
        return (Light+0.05f)/(Dark+0.05f);
    }

    private static Vector3 HexToVec(string Hex){
        var (R,G,B)=DccAiCommandService.ParseHexColor(Hex);
        return new Vector3(R/255f,G/255f,B/255f);
    }

    private static float RelativeLuminance(Vector3 V){
        static float Lin(float C)=>C<=0.03928f?C/12.92f:MathF.Pow((C+0.055f)/1.055f,2.4f);
        return 0.2126f*Lin(V.X)+0.7152f*Lin(V.Y)+0.0722f*Lin(V.Z);
    }
}
