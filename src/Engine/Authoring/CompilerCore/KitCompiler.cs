using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Compiler;

/// <summary>
/// 束の中身から <see cref="IncrementalGameCompiler"/> を作る。束を作る Windows と、束を使うブラウザーの両方が、これを使う。
/// ファイルには触れない。生成器の並びなどが少しでも違うと、作った dll との違いを書き出せない。
/// </summary>
public static class KitCompiler{
    /// <param name="Read">束の中のファイルの、縮めていない中身。</param>
    /// <param name="Load">生成器の dll を読み込む。</param>
    /// <param name="Resources">ゲームの dll に埋め込むもの。</param>
    /// <param name="Text">C# とシーンなどの今の文字。</param>
    public static IncrementalGameCompiler Create(KitIndex Kit,Func<KitEntry,byte[]> Read,Func<IEnumerable<byte[]>,IEnumerable<Assembly>> Load,ImmutableArray<ResourceDescription> Resources,Func<string,SourceText> Text,bool Parallel){
        var Arguments=CSharpCommandLineParser.Default.Parse(Kit.Options,KitIndex.GameRoot,sdkDirectory:null);
        // 元の C# と dll の名前は引数にないので、その誤りだけは起きる。
        var Bad=Arguments.Errors.FirstOrDefault(Error=>Error.Severity==DiagnosticSeverity.Error&&Error.Id is not ("CS2008" or "CS1562"));
        if(Bad!=null){throw new InvalidDataException(T("束の中の、コンパイルの設定を読めません。","Cannot read the compile settings in the bundle. ","No se puede leer la configuración de compilación del paquete. ","无法读取包中的编译设置。","묶음 안의 컴파일 설정을 읽을 수 없습니다. ")+Bad.GetMessage());}
        var References=Kit.References.Select(MetadataReference(Item)=>MetadataReference.CreateFromImage(Read(Item),filePath:Item.Name)).ToImmutableArray();
        var Loaded=Load(Kit.Generators.Select(Read)).ToDictionary(Item=>Item.GetName().Name!);
        var Generators=Kit.Steps.Select(Item=>Start(Loaded[Item.Assembly].GetType(Item.Type,throwOnError:true)!)).ToImmutableArray();
        var Configuration=AnalyzerConfigSet.Create(Kit.Settings.Select(Item=>AnalyzerConfig.Parse(SourceText.From(new MemoryStream(Read(Item))),Item.Name)).ToList());
        var Emit=Arguments.EmitOptions.WithEmitMetadataOnly(false).WithIncludePrivateMembers(true)
            .WithDebugInformationFormat(DebugInformationFormat.PortablePdb).WithPdbFilePath(Kit.Game+".pdb");
        // 違いを当てられるのは、最適化していない dll だけ。名前の付け替えが PC で変わらないように、場所を解決する部品は付けない。
        var Options=Arguments.CompilationOptions.WithConcurrentBuild(Parallel).WithOptimizationLevel(OptimizationLevel.Debug).WithDeterministic(true)
            .WithAssemblyIdentityComparer(DesktopAssemblyIdentityComparer.Default).WithSourceReferenceResolver(null).WithXmlReferenceResolver(null);
        var Made=new IncrementalGameCompiler(new(Kit.Game,Arguments.ParseOptions,Options,Emit,References,Generators,[],Configuration,Resources));
        Made.SetFiles([..Kit.Sources.Select(Item=>Item.Name)],[..Kit.Additional.Select(Item=>Item.Name)],Text);
        return Made;
    }
    /// <summary>dll の中の生成器の型の名前を、名前の順に返す。</summary>
    internal static IEnumerable<string> Found(Assembly From){
        Type[] Types;
        try{Types=From.GetTypes();}
        // 編集画面用の部品など、コンパイラーが持たない dll を使う型は読めない。生成器はその中にない。
        catch(ReflectionTypeLoadException Error){Types=[..Error.Types.OfType<Type>()];}
        return Types.Where(static Item=>!Item.IsAbstract&&IsGenerator(Item)).Select(static Item=>Item.FullName!).Order(StringComparer.Ordinal);
    }
    private static ISourceGenerator Start(Type Item){
        var Made=Activator.CreateInstance(Item,nonPublic:true);
        if(Made is IIncrementalGenerator Step){return Step.AsSourceGenerator();}
        return (ISourceGenerator)Made!;
    }
    private static bool IsGenerator(Type Item)=>Item.GetCustomAttributesData().Any(static Mark=>Mark.AttributeType.FullName=="Microsoft.CodeAnalysis.GeneratorAttribute"
        &&(Mark.ConstructorArguments is not [{Value:null},..])
        // 言語を書かない生成器は、C# 用とみなす。
        &&(Mark.ConstructorArguments.Count==0||Mark.ConstructorArguments.SelectMany(static Value=>Value.Value is IEnumerable<CustomAttributeTypedArgument> Many?Many.Select(static One=>One.Value as string):[Value.Value as string]).Contains(LanguageNames.CSharp)));

    /// <summary>作ってある dll に埋め込まれたもの。普通のビルドが入れたものが、すべてある。中身は写さず、<paramref name="Assembly"/> の中を指す。</summary>
    public static ImmutableArray<ResourceDescription> KeptResources(byte[] Assembly){
        using var Image=new PEReader(ImmutableCollectionsMarshal.AsImmutableArray(Assembly));
        var Reader=Image.GetMetadataReader();
        var Found=ImmutableArray.CreateBuilder<ResourceDescription>();
        if(!Image.PEHeaders.TryGetDirectoryOffset(Image.PEHeaders.CorHeader!.ResourcesDirectory,out var Start)){return [];}
        foreach(var Handle in Reader.ManifestResources){
            var Item=Reader.GetManifestResource(Handle);
            if(!Item.Implementation.IsNil){continue;}
            var At=Start+checked((int)Item.Offset);
            // 中身の前に、4 バイトの長さがある。
            var Length=BinaryPrimitives.ReadInt32LittleEndian(Assembly.AsSpan(At,4));
            Found.Add(new(Reader.GetString(Item.Name),()=>new MemoryStream(Assembly,At+4,Length,writable:false),(Item.Attributes&ManifestResourceAttributes.VisibilityMask)==ManifestResourceAttributes.Public));
        }
        return Found.ToImmutable();
    }
}
