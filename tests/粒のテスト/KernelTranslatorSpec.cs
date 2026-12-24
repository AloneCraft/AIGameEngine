using CSharpGameEngine.Kernels;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>粒が生まれる段の、書き間違いを見つける。</summary>
public sealed class KernelTranslatorSpec {
    internal static ImmutableArrayView Translate(string Body,int Capacity=256,params string[]Extra){
        var Head="using System;using System.Numerics;using CSharpGameEngine.Effects;using CSharpGameEngine.Entities;\npublic struct Hit:IEvent{ public Logical.Vector3 Place;public float Power;public string Note; }\n[Effect(Capacity="+Capacity+")]\npublic struct Fx{ public float Rate;public int Count;public string Name;public Logical.Vector3 Target;\n";
        var Options=new CSharpParseOptions(LanguageVersion.Preview);
        static string Part(string Name){ using var Reader=new StreamReader(typeof(KernelTranslatorSpec).Assembly.GetManifestResourceStream(Name)!);return Reader.ReadToEnd(); }
        string[]Texts=[Head+Body+"\n}","global using Logical=Logical128;global using System;\n"+Part("EffectFrame.cs"),"using System;\n"+Part("EffectRandom.cs"),Part("EffectSprite.cs"),..Extra.Select(static Name=>"using System;\n"+Part(Name))];
        var Trees=Texts.Select((Text,Index)=>CSharpSyntaxTree.ParseText(Text,Options,Index+".cs"));
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(KernelTranslatorSpec).Assembly.Location).Distinct().Select(static File=>(MetadataReference)MetadataReference.CreateFromFile(File));
        var Compilation=CSharpCompilation.Create("Effects",Trees,References,new(OutputKind.DynamicallyLinkedLibrary));
        var Errors=Compilation.GetDiagnostics().Where(static Item=>Item.Severity==DiagnosticSeverity.Error).ToArray();
        Assert.True(Errors.Length==0,string.Join("\n",Errors.Take(4).Select(static Item=>Item.ToString())));
        var Result=KernelTranslator.Translate(Compilation,Compilation.Assembly.GetTypeByMetadataName("Fx")!);
        return new(Result.Program,[..Result.Diagnostics.Select(static Item=>Item.Id+":"+Item.Location.SourceTree!.GetText().Lines[Item.Location.GetLineSpan().StartLinePosition.Line].ToString().Trim())]);
    }
    internal sealed record ImmutableArrayView(KernelProgram?Program,string[]Problems);

    private const string Row="public struct Row{ public Vector3 Position;public float Age;public float Life; }\n";
    private const string Birth="[EffectBirth(PerSecond=nameof(Rate))]\npublic static void Born(ref Row Row,ref EffectRandom Random)=>Row.Life=Random.Unit();\n";
    private const string Show="public static EffectSprite Draw(in Row Row)=>new(Row.Position,1f,Vector3.One);\n";

    [Fact]public void Translate_AcceptsBirth(){
        {
            //GPU に送れない値を持つ効果でも、使わなければ翻訳できる。世界の場所は、差にして送る
            var (Program,Problems)=Translate(Row+Birth+"public static void Aim(ref Row Row,in Fx Fx,in EffectFrame Frame)=>Row.Position+=Frame.Local(Fx.Target)*Frame.Step;\n"+Show);
            Assert.Empty(Problems);
            var Particles=Program!.Particles!;
            Assert.Equal(new[]{ "Rate","Count","Target" },Particles.Inputs[0].Members);
            Assert.Equal(8+(1+1+3)+(1+1+3*4),Particles.RowWords);
            //粒の語は、残す値と、置いた物の番号、通し番号
            Assert.Equal(3+1+1+2,Program.Stride);
            Assert.Equal(new[]{ KernelPassKind.Update,KernelPassKind.Draw },Program.Passes.Select(static Pass=>Pass.Kind));
        }
        {
            //奥から並べる描き方では、鍵の計算が先に入る
            var (Program,Problems)=Translate(Row+Birth+"[EffectDraw(Look=EffectLook.Smoke)]\n"+Show);
            Assert.Empty(Problems);
            Assert.Equal(new[]{ KernelPassKind.Update,KernelPassKind.Key,KernelPassKind.Draw },Program!.Passes.Select(static Pass=>Pass.Kind));
        }
    }

    public static TheoryData<string,string,string>Mistakes=>new(){
        { "Age と Life がない","public struct Row{ public float Age; }\n[EffectBirth(PerSecond=nameof(Rate))]\npublic static void Born(ref Row Row){ Row.Age=0f; }","KERNEL007:public static void Born(ref Row Row){ Row.Age=0f; }" },
        { "数の決め方がない",Row+"[EffectBirth]\npublic static void Born(ref Row Row){ Row.Life=1f; }","KERNEL007:public static void Born(ref Row Row){ Row.Life=1f; }" },
        { "数の決め方が 2 つある",Row+"[EffectBirth(PerSecond=nameof(Rate),Count=nameof(Count))]\npublic static void Born(ref Row Row){ Row.Life=1f; }","KERNEL007:public static void Born(ref Row Row){ Row.Life=1f; }" },
        { "数でない値を指す",Row+"[EffectBirth(PerSecond=nameof(Name))]\npublic static void Born(ref Row Row){ Row.Life=1f; }","KERNEL007:public static void Born(ref Row Row){ Row.Life=1f; }" },
        { "出来事に 1 秒の数を付ける",Row+"[EffectBirth(PerSecond=nameof(Rate))]\npublic static void Born(ref Row Row,in Hit Hit){ Row.Life=1f; }","KERNEL007:public static void Born(ref Row Row,in Hit Hit){ Row.Life=1f; }" },
        { "生まれる段が粒を in で受ける",Row+"[EffectBirth(PerSecond=nameof(Rate))]\npublic static void Born(in Row Row){ }","KERNEL007:public static void Born(in Row Row){ }" },
        { "出来事の、送れない値を使う",Row+"public static void Born(ref Row Row,in Hit Hit){ if(Hit.Note==null){ Row.Life=1f; } }","KERNEL002:public static void Born(ref Row Row,in Hit Hit){ if(Hit.Note==null){ Row.Life=1f; } }" },
        { "描く物が EffectSprite でない",Row+Birth+"public struct Dot{ public Vector3 Position; }\npublic static Dot Draw(in Row Row)=>new Dot{ Position=Row.Position };","KERNEL007:public static Dot Draw(in Row Row)=>new Dot{ Position=Row.Position };" }
    };
    [Theory,MemberData(nameof(Mistakes))]public void Translate_ReportsBirthMistakes(string Name,string Body,string Wanted){
        var (Program,Problems)=Translate(Body);
        Assert.True(Program==null,Name);
        Assert.Equal([Wanted],Problems.Distinct());
    }
    [Fact]public void Translate_ReportsLimits(){
        const string Fx="KERNEL007:public struct Fx{ public float Rate;public int Count;public string Name;public Logical.Vector3 Target;";
        const string Smoke=Row+Birth+"[EffectDraw(Look=EffectLook.Smoke)]\n"+Show;
        {
            //並べ替えない粒は 1,048,576 個まで
            Assert.Empty(Translate(Row+Birth+Show,1<<20).Problems);
            Assert.Equal([Fx],Translate(Row+Birth+Show,(1<<20)+1).Problems);
            Assert.Equal([Fx],Translate(Row+Birth+Show,0).Problems);
        }
        {
            //奥から並べる粒は 65,536 個まで
            Assert.Empty(Translate(Smoke,1<<16).Problems);
            Assert.Equal([Fx],Translate(Smoke,(1<<16)+1).Problems);
        }
        {
            //生まれる段は 16 個まで。17 個目の行を示す
            static string Births(int Count)=>string.Concat(Enumerable.Range(1,Count).Select(static Index=>$"[EffectBirth(PerSecond=nameof(Rate))]\npublic static void Born{Index}(ref Row Row)=>Row.Life=1f;\n"));
            Assert.Empty(Translate(Row+Births(16)+Show).Problems);
            Assert.Equal(["KERNEL007:public static void Born17(ref Row Row)=>Row.Life=1f;"],Translate(Row+Births(17)+Show).Problems.Select(static Item=>Item.Replace("[EffectBirth(PerSecond=nameof(Rate))]","")));
        }
    }
}
