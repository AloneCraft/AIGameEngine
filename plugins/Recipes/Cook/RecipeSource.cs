using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>ゲームの <c>Recipes</c> フォルダーの C# を、その場でコンパイルして読み込む。ゲームのほかのコードは見えない。</summary>
internal sealed class RecipeSource:IDisposable {
    /// <summary>ゲームのプロジェクトで、書かなくても使える名前。</summary>
    private const string Usings="""
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;
    private readonly Context?Loaded;
    private readonly Type[]Recipes;
    private RecipeSource(Context?Loaded,IEnumerable<Type>Types){
        this.Loaded=Loaded;
        this.Recipes=[..Types.Where(static Type=>!Type.IsAbstract&&(typeof(IShapeRecipe).IsAssignableFrom(Type)||typeof(IMotionRecipe).IsAssignableFrom(Type)||typeof(IPictureRecipe).IsAssignableFrom(Type)))
            .OrderBy(static Type=>Type.FullName,StringComparer.Ordinal)];
    }

    internal static RecipeSource Load(string ProjectDirectory){
        var BuiltIn=typeof(RecipeSource).Assembly.GetExportedTypes();
        var Folder=Path.Combine(Path.GetFullPath(ProjectDirectory),"Recipes");
        if(!Directory.Exists(Folder)){ return new(null,BuiltIn); }
        var Files=Directory.GetFiles(Folder,"*.cs",SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        if(Files.Length==0){ return new(null,BuiltIn); }
        var Parse=CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp14);
        var Trees=Files.Select(File=>CSharpSyntaxTree.ParseText(SourceText.From(System.IO.File.ReadAllText(File),System.Text.Encoding.UTF8),Parse,File)).Prepend(CSharpSyntaxTree.ParseText(Usings,Parse));
        var Options=new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release,allowUnsafe:true,deterministic:true,nullableContextOptions:NullableContextOptions.Enable);
        using var Bytes=new MemoryStream();
        var Result=CSharpCompilation.Create("Recipes",Trees,References(),Options).Emit(Bytes);
        if(!Result.Success){ throw new RecipeException([..Result.Diagnostics.Where(static Item=>Item.Severity==DiagnosticSeverity.Error).Select(TextOf)]); }
        Bytes.Position=0;
        var Context=new Context();
        return new(Context,BuiltIn.Concat(Context.LoadFromStream(Bytes).GetTypes()));
    }
    /// <summary>ビルドが、ファイルと行を開ける知らせにする形。</summary>
    private static string TextOf(Diagnostic Item){
        var At=Item.Location.GetLineSpan();
        return $"{At.Path}({At.StartLinePosition.Line+1},{At.StartLinePosition.Character+1}): error {Item.Id}: {Item.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}";
    }
    private static IEnumerable<MetadataReference>References(){
        var Own=Path.GetDirectoryName(typeof(RecipeSource).Assembly.Location)!;
        var Files=Directory.GetFiles(Own,"*.dll").Concat(((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator));
        foreach(var File in Files.DistinctBy(Path.GetFileName,StringComparer.OrdinalIgnoreCase)){
            if(IsManaged(File)){ yield return MetadataReference.CreateFromFile(File); }
        }
    }
    private static bool IsManaged(string File){
        try{
            AssemblyName.GetAssemblyName(File);
            return true;
        }catch(Exception Error) when(Error is BadImageFormatException or IOException){
            return false;
        }
    }

    /// <summary>名前で型を探す。同じ名前がなければ、名前空間を省ける。</summary>
    internal Type Find(string Name){
        if(this.Recipes.FirstOrDefault(Type=>Type.FullName==Name) is { } Exact){ return Exact; }
        var Short=this.Recipes.Where(Type=>Type.Name==Name).ToArray();
        if(Short.Length==1){ return Short[0]; }
        if(Short.Length>1){ throw new RecipeException($"error RCP003: Several recipes are named '{Name}' ({string.Join(", ",Short.Select(static Type=>Type.FullName))}); write the full name."); }
        throw new RecipeException($"error RCP002: No recipe is named '{Name}' (there are: {string.Join(", ",this.Recipes.Select(static Type=>Type.Name))}). Write it in the project's Recipes folder.");
    }
    public void Dispose()=>this.Loaded?.Unload();

    /// <summary>レシピから見える型を、このモジュールが読み込んだ物と同じにする。</summary>
    private sealed class Context():AssemblyLoadContext(isCollectible:true) {
        protected override Assembly?Load(AssemblyName Name){
            var Own=typeof(RecipeSource).Assembly;
            if(Name.Name==Own.GetName().Name){ return Own; }
            return (GetLoadContext(Own)??Default).LoadFromAssemblyName(Name);
        }
    }
}
