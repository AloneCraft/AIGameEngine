using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis.Text;

[assembly:SupportedOSPlatform("browser")]

namespace AIGameEngine.Compiler;

internal static class Program {
    // 呼び出しは JavaScript から受ける。
    private static void Main(){}
}

/// <param name="Path">ゲームのフォルダーからの相対。ゲームの外のファイルは束の中の名前。</param>
internal sealed record BrowserDiagnostic(string Id,bool IsError,string Message,string Path,int Line,int Column);
/// <param name="Kind"><c>same</c> は束の dll のまま、<c>delta</c> は違いだけ、<c>full</c> は dll の全体。作れなければ <c>failed</c>。</param>
internal sealed record BrowserResult(string Kind,BrowserDiagnostic[] Diagnostics,int GeneratedMs,int EmittedMs);
[JsonSerializable(typeof(BrowserResult))]
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class BrowserJson:JsonSerializerContext;

/// <summary>1 つのゲームのコンパイラー。<c>worker.js</c> が、束の中身とファイルの文字を渡す。</summary>
public static partial class BrowserCompiler {
    private static readonly Dictionary<string,byte[]> Files=new(StringComparer.Ordinal);
    private static KitIndex? Kit;
    private static IncrementalGameCompiler? Compiler;
    /// <summary>今の文字。束のものと、編集したもの。</summary>
    private static Dictionary<string,SourceText> Texts=new(StringComparer.Ordinal);
    private static byte[][] Parts=[];
    private static byte[]? Adopted;

    /// <summary>束の中身を 1 つ受け取る。</summary>
    [JSExport]
    public static void Put(string Name,byte[] Bytes)=>Files[Name]=Bytes;

    /// <summary>
    /// 束から最初の状態を作る。束の dll は、束の中の文字から作ったものなので、それを違いの元にする。
    /// </summary>
    /// <param name="Dll">束の中の、ゲームの dll。</param>
    [JSExport]
    public static void Open(string Index,byte[] Dll){
        Kit=KitIndex.Read(Index);
        Adopted=Dll;
        Texts=Kit.Sources.Concat(Kit.Additional).ToDictionary(Item=>Item.Name,Item=>SourceText.From(Files.TryGetValue(Item.Name,out var Bytes)?Encoding.UTF8.GetString(Bytes):"",Encoding.UTF8),StringComparer.Ordinal);
        AssemblyLoadContext.Default.Resolving+=static(Context,Name)=>Context.Assemblies.FirstOrDefault(Item=>Item.GetName().Name==Name.Name);
        Compiler=KitCompiler.Create(Kit,Item=>Files[Item.Name],static Images=>[..Images.Select(static Bytes=>AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(Bytes)))],KitCompiler.KeptResources(Dll),Path=>Texts[Path],Parallel:false);
        Files.Clear();
        Compiler.Adopt(Dll);
        Compiler.Ready();
    }

    /// <summary>ファイルの今の文字を渡す。</summary>
    /// <returns>前と違えば真。</returns>
    [JSExport]
    public static bool Edit(string Path,string Text){
        var Next=SourceText.From(Text,Encoding.UTF8);
        Texts[Path]=Next;
        if(Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){return Compiler!.SetSource(Path,Next);}
        return Compiler!.SetAdditional(Path,()=>Next);
    }
    /// <summary>
    /// 今の文字から作る。コンパイラーは、小さな仕事を <see cref="Task.Run(Action)"/> に頼んで、その場で待つことがある。
    /// スレッドが 1 つのブラウザーでは待てないが、作業の列の中からなら、待つ仕事を自分で済ませられる。
    /// </summary>
    [JSExport]
    [return:JSMarshalAs<JSType.Promise<JSType.String>>]
    public static Task<string> Build()=>Task.Run(Make);
    private static string Make(){
        var Made=Compiler!.Compile(Quick:true);
        var Kind="full";
        Parts=[Made.Assembly];
        if(!Made.Succeeded){Kind="failed";}
        else if(Made.Delta is { } Delta){
            Kind="delta";
            Parts=[Delta.Metadata,Delta.Code,Delta.Symbols];
            // 束の dll ではなく、後で全体を作った版との違いなら、その版も要る。
            if(!ReferenceEquals(Made.Assembly,Adopted)){Parts=[..Parts,Made.Assembly];}
        }
        return JsonSerializer.Serialize(new BrowserResult(Kind,[..Made.Diagnostics.Select(static Item=>new BrowserDiagnostic(Item.Id,Item.IsError,Item.Message,Shown(Item.Path),Item.Line,Item.Column))],
            (int)Made.Generated.TotalMilliseconds,(int)Made.Emitted.TotalMilliseconds),BrowserJson.Default.BrowserResult);
    }
    private static string Shown(string Path)=>Path.StartsWith(KitIndex.GameRoot,StringComparison.Ordinal)?Path[KitIndex.GameRoot.Length..]:Path;
    [JSExport]
    public static byte[] Part(int Index)=>Parts[Index];
    [JSExport]
    public static int Count()=>Parts.Length;
    [JSExport]
    public static double Memory()=>GC.GetTotalMemory(false);
}
