using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace AIGameEngine.ShaderArtifacts;
/// <summary>
/// GPU の計算（<c>名前.cgecompute</c>）。中身は HLSL で、入口を <c>//@kernel</c> で始まる行に書く。
/// <code>
/// //@kernel Move
/// [numthreads(64,1,1)] void Move(uint3 Id:SV_DispatchThreadID){ Storage[Id.x]=asint(asfloat(Storage[Id.x])+asfloat(Constants[0].x)); }
/// </code>
/// どの入口からも、次の 3 つが見える。
/// <list type="bullet">
/// <item><c>Storage</c>：読み書きできる、32 ビットの数の長い並び。中身は次のフレームへ残る。</item>
/// <item><c>Constants</c>：1 回の計算ごとに渡す値（uint4 の並び）。</item>
/// <item><c>Given</c>：CPU から渡す、長い読み取り専用の並び。</item>
/// </list>
/// 翻訳する入口の名前は <c>KERNEL_名前</c> として決まっている（<c>#if</c> で分けられる）。ほかのファイルは <c>#include "Assets/…"</c> で読み込める。
/// </summary>
public sealed class ComputeProgramDocument{
    /// <summary>1 回の計算へ渡せる値の数（32 ビットが 1 つ）。D3D12 の定数の上限。</summary>
    public const int ConstantLimit=16384;
    private const string Prologue="cbuffer ComputeConstants:register(b0){ uint4 Constants[4096]; };\nRWStructuredBuffer<int>Storage:register(u0);\nStructuredBuffer<int>Given:register(t0);\n";
    private static readonly Regex Kernel=new("^\\s*//@kernel[ \\t]+(\\w+)\\s*$",RegexOptions.Compiled|RegexOptions.Multiline);
    private ComputeProgramDocument(string[]Kernels)=>this.Kernels=Kernels;
    /// <summary>入口の名前。書いた順。</summary>
    public IReadOnlyList<string>Kernels{get;}
    internal static bool HasKernels(string Text)=>Kernel.IsMatch(Text);
    public static ComputeProgramDocument Parse(string Text){
        string[]Names=[..Kernel.Matches(Text).Cast<Match>().Select(static Match=>Match.Groups[1].Value)];
        if(Names.Length==0){throw new InvalidDataException("A compute program needs at least one '//@kernel Name' line.");}
        if(Names.Distinct(StringComparer.Ordinal).Count()!=Names.Length){throw new InvalidDataException("A compute program names the same kernel twice.");}
        return new(Names);
    }
    /// <summary>共通の宣言の後ろに、読み込むファイルを展開した計算をつないだ HLSL。</summary>
    public static string Compose(string ExpandedText)=>new StringBuilder(Prologue).Append("#line 1 \"compute\"\n").Append(ExpandedText).Append('\n').ToString();
    public IReadOnlyList<ShaderArtifactEntryContract>Entries()=>[..this.Kernels.Select(static Name=>new ShaderArtifactEntryContract(Name,"cs_6_0",ShaderArtifactEntryStage.Compute))];
    /// <summary>翻訳した成果物の決まりの版。</summary>
    internal static string Abi=>"compute-program-v1:"+Prologue;
}
