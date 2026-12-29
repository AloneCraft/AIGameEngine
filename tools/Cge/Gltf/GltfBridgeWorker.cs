using System.Text.Json;
using AIGameEngine.Import.Cli;
using AIGameEngine.Import.Gltf;

namespace AIGameEngine.Import.Gltf.Cli;

/// <summary>
/// <c>Program.cs</c> から切り出した実際のインポート処理 (ADR-0023)。1 回限りのモードと常駐サーバー（<c>AIGameEngine.Bridge.Hosting.BridgeServerHost</c>）の両方が同じロジックを共有する。<see cref="Console"/> を直接呼び出す代わりに、診断を値として返す。Console はプロセス全体の静的データであり、常駐サーバーの並行要求間で競合するためである。
/// </summary>
internal static class GltfBridgeWorker {
    public static(int ExitCode,string Output)Run(string InputPath,string OutputPath){
        var Result=GltfImporter.Import(InputPath);

        List<string>Lines=[];
        foreach(var Diagnostic in Result.Diagnostics){
            Lines.Add(Diagnostic.ToString()??string.Empty);
        }

        MeshBridgeDocument Document;
        if(Result.Success){
            Document=MeshBridgeDocument.ForMesh(Result.Mesh!);
        }else{
            Document=MeshBridgeDocument.ForFailure();
        }

        var Json=JsonSerializer.Serialize(Document);
        File.WriteAllText(OutputPath,Json);

        int ExitCode=1;
        if(Result.Success){ ExitCode=0; }
        return(ExitCode,string.Join(Environment.NewLine,Lines));
    }
}
