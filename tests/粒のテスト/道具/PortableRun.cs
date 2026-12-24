using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Kernels;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>持ち運び版の環境。</summary>
public enum PortableDevice {
    Browser,
    /// <summary>計算機能のある Android（ES 3.1）。</summary>
    Android,
    /// <summary>計算機能のない Android（ES 3.0）。状態を持たない粒だけを、頂点の計算で出す。</summary>
    OldAndroid
}

/// <summary>粒を重ねる前の場面。どの画素も同じ色で、奥行きは左の半分と右の半分で決める。</summary>
/// <param name="Color">線形の色。</param>
/// <param name="Left">左の半分の面までの距離。</param>
internal sealed record PortableScene(int Side,Vector3 Color,float Left=float.PositiveInfinity,float Right=float.PositiveInfinity) {
    internal const float Far=1000f;
    /// <summary>環境が書くのと同じ、対数の深度。</summary>
    internal float DepthAt(int X){
        var Distance=this.Right;
        if(X<this.Side/2){ Distance=this.Left; }
        return MathF.Min(MathF.Log2(1f+Distance)/MathF.Log2(1f+Far),1f);
    }
    /// <summary>+Z を向いた、横と縦が 90 度のカメラ。</summary>
    internal static EffectView Look(float Exposure=1f)=>new(Matrix4x4.Identity,new(1f,1f,0.01f,Far),false,Vector3.UnitY,new(1f,0.5f,0.25f),new(0.1f,0.2f,0.3f),Exposure);
}

/// <summary>最後のフレームの、描いた物 1 つの置き場。</summary>
internal sealed record PortableShown(uint[]Data,uint[]Args,uint[]Drawn) {
    /// <summary>描いた板。まとめて描くときの、間接の引数の数だけある。</summary>
    internal EffectSprite[]Sprites(int?Count=null)=>[..MemoryMarshal.Cast<uint,EffectSprite>(this.Drawn)[..(Count??(int)this.Args[EffectSizes.QuadArgs+1])]];
}
/// <param name="Image">粒を合わせた後の、線形の色。左上から。</param>
internal sealed record PortableAnswer(PortableShown[]Shown,Vector4[]Image);

internal static class PortableRun {
    /// <summary>製品の実行役を、フレームの順に動かす。最後のフレームの答えを返す。</summary>
    internal static PortableAnswer Run(PortableDevice Device,PortableScene Scene,params (EffectBatch?Batch,EffectView View)[]Frames){
        if(Device==PortableDevice.Browser){ return BrowserScreen.Run(Scene,Frames); }
        return AndroidScreen.Run(Scene,Frames,Device==PortableDevice.OldAndroid);
    }
    /// <summary>試験のアセンブリーの効果には、GPU へ渡す文字列がない。環境に合う文字列を入れた、同じ効果にする。</summary>
    internal static EffectWork For(PortableDevice Device,EffectWork Work){
        var Language=KernelLanguage.Glsl;
        if(Device==PortableDevice.Browser){ Language=KernelLanguage.Wgsl; }
        return new(){
            Program=Programs.GetOrAdd((Work.Program,Language),static Key=>Fill(Key.Program,Key.Language)),
            Ticks=Work.Ticks,Rows=Work.Rows,RowCount=Work.RowCount,Alpha=Work.Alpha,Centers=Work.Centers,BirthsAt=Work.BirthsAt,Births=Work.Births,Born=Work.Born,Shapes=Work.Shapes,Fogs=Work.Fogs
        };
    }

    private static readonly ConcurrentDictionary<(EffectProgram Program,KernelLanguage Language),EffectProgram>Programs=[];
    private static readonly Lazy<Dictionary<(string Key,KernelLanguage Language),string>>Texts=new(Translate);
    private static EffectProgram Fill(EffectProgram Program,KernelLanguage Language){
        string TextOf(string Key,KernelLanguage Language)=>Texts.Value[(Key,Language)];
        EffectKernel Of(EffectKernel Kernel)=>new(Kernel.Name,Kernel.Key,TextOf(Kernel.Key,Language));
        EffectDrawing Drawing(EffectDrawing Item){
            var Vertex="";
            if(Program.IsStill&&Language==KernelLanguage.Glsl){ Vertex=TextOf(Item.Draw.Key,KernelLanguage.GlslVertex); }
            var Sort=Item.SortKey;
            if(Sort is not null){ Sort=Of(Sort); }
            return new(Item.Look,Of(Item.Draw),Sort,Vertex){ Mesh=Item.Mesh };
        }
        var S=Program.Shared;
        return new(){
            Name=Program.Name,Capacity=Program.Capacity,Stride=Program.Stride,AgeWord=Program.AgeWord,LifeWord=Program.LifeWord,OwnerWord=Program.OwnerWord,
            RowWords=Program.RowWords,CellWords=Program.CellWords,IsStill=Program.IsStill,Turns=Program.Turns,Boxes=Program.Boxes,Updates=[..Program.Updates.Select(Of)],Drawings=[..Program.Drawings.Select(Drawing)],
            Shared=new(Of(S.Begin),Of(S.ClearCells),Of(S.CountAlive),Of(S.ListAlive),Of(S.GroupSums),Of(S.SpreadSums),Of(S.Measure),Of(S.CountDigits),Of(S.MoveDigits),Of(S.FindRows),Of(S.MeasureMesh),Of(S.JoinRibbons),Of(S.ClearBox))
        };
    }
    private static Dictionary<(string Key,KernelLanguage Language),string>Translate(){
        var Options=new CSharpParseOptions(LanguageVersion.Preview);
        var Assembly=typeof(PortableRun).Assembly;
        string Read(string Name){
            using var Reader=new StreamReader(Assembly.GetManifestResourceStream(Name)!);
            return Reader.ReadToEnd();
        }
        var Trees=Assembly.GetManifestResourceNames().Where(static Name=>Name.EndsWith(".cs",StringComparison.Ordinal)&&!Name.StartsWith("EffectGroup",StringComparison.Ordinal)&&!Name.StartsWith("EffectServer",StringComparison.Ordinal))
            .Select(Read).Append("global using System;global using Logical=Logical128;").Select(Text=>CSharpSyntaxTree.ParseText(Text,Options)).ToArray();
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(Assembly.Location).Distinct().Select(static File=>(MetadataReference)MetadataReference.CreateFromFile(File)).ToArray();
        var Compilation=CSharpCompilation.Create("PortableEffects",Trees,References,new(OutputKind.DynamicallyLinkedLibrary));
        var Result=new Dictionary<(string Key,KernelLanguage Language),string>();
        foreach(var Type in Assembly.GetTypes().Where(static Type=>Type.IsDefined(typeof(EffectAttribute),false))){
            var Program=KernelTranslator.Translate(Compilation,Compilation.Assembly.GetTypeByMetadataName(Type.FullName!)!).Program!;
            foreach(var Pass in Program.Passes){
                var Key=KernelKey.Of(Program.Write(Pass,KernelLanguage.Hlsl));
                Result[(Key,KernelLanguage.Wgsl)]=Program.Write(Pass,KernelLanguage.Wgsl);
                Result[(Key,KernelLanguage.Glsl)]=Program.Write(Pass,KernelLanguage.Glsl);
                if(Program.Particles is { Loop:not null }&&Pass.Kind==KernelPassKind.Draw){ Result[(Key,KernelLanguage.GlslVertex)]=Program.Write(Pass,KernelLanguage.GlslVertex); }
            }
        }
        foreach(var Kernel in SharedKernels.Translate(References)){
            var Key=KernelKey.Of(Kernel.Hlsl);
            Result[(Key,KernelLanguage.Wgsl)]=Kernel.Wgsl;
            Result[(Key,KernelLanguage.Glsl)]=Kernel.Glsl;
        }
        return Result;
    }

    /// <summary>粒の置き場から、生きている粒を読む。置き場の並びは、同じ刻みを何も呼ばずに進めた予定表から知る。</summary>
    internal static Particle[]Particles(EffectProgram Program,IEnumerable<EffectWork>Works,uint[]Data){
        var Schedule=new EffectSchedule(Program,IsMerged:true);
        foreach(var Tick in Works.SelectMany(static Work=>Work.Ticks)){ Schedule.Advance(new NoCommands(),Tick); }
        var Plan=Schedule.Latest;
        var Capacity=new EffectSizes(Program,0).Capacity;
        return [..Enumerable.Range(0,(int)Data[Plan.ToAliveAt]).Select(Index=>{
            var Row=Data[Plan.ToListAt+Index];
            var Values=Enumerable.Range(0,Program.Stride).Select(Word=>Data[Plan.ToAt+Word*Capacity+Row]).ToArray();
            return new Particle((int)Values[Program.OwnerWord],Values[Program.OwnerWord+1],Values);
        }).OrderBy(static Item=>(Item.Owner,Item.Serial))];
    }
    private sealed class NoCommands:IEffectCommands {
        public void UseGiven(ReadOnlySpan<uint>Words){ }
        public void UseDrawn(int Drawing){ }
        public void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups){ }
        public void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord){ }
    }
}
