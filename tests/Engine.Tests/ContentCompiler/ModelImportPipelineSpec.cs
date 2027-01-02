using System.Diagnostics;
using AIGameEngine.Cook.Cli;
using AIGameEngine.Cooking;
using AIGameEngine.Interchange;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>取り込んだモデルの名前の付け方、上限、知らせの打ち切りを確かめる。</summary>
public sealed class ModelImportPipelineSpec{
    private static InterchangeDocument Nodes(IEnumerable<string>Names)=>new(){
        Nodes=[..Names.Select(static Name=>new InterchangeNode(Name,-1,InterchangeTransform.Identity,-1,[],-1,-1,-1,InterchangeNodeFlags.None,[],[]))]
    };

    [Fact,Trait("Category","Unit")]public void Normalize(){
        {
            //重なった名前には ~2 から順に番号を付ける。元からある番号付きの名前は避ける
            var Result=ModelImportPipeline.Normalize(Nodes(["窓","窓~3","窓","窓","窓","扉","扉"]));
            Assert.Equal(["窓","窓~3","窓~2","窓~4","窓~5","扉","扉~2"],Result.Document!.Nodes.Select(static Node=>Node.Name));
            var Materials=new InterchangeDocument{Materials=[..new[]{"壁","壁~2","壁","壁"}.Select(static Name=>new InterchangeMaterial{Name=Name})]};
            Assert.Equal(["壁","壁~2","壁~3","壁~4"],ModelImportPipeline.Normalize(Materials).Document!.Materials.Select(static Material=>Material.Name));
        }
        {
            //同じ名前が 6 万個重なっても、番号を ~2 から試し直さないので、すぐに終わる（試し直すと 18 億回になる）
            var Clock=Stopwatch.StartNew();
            var Result=ModelImportPipeline.Normalize(Nodes(Enumerable.Repeat("窓",60000)));
            Assert.Equal("窓~60000",Result.Document!.Nodes[^1].Name);
            Assert.InRange(Clock.Elapsed.TotalSeconds,0,20);
        }
        {
            //数の上限を超えたときは、種類、今の数、上限を 1 つの文で示す
            var Result=ModelImportPipeline.Normalize(new InterchangeDocument{Materials=[..Enumerable.Range(0,72609).Select(static Index=>new InterchangeMaterial{Name="材質"+Index})]});
            Assert.Null(Result.Document);
            Assert.Equal("材質が 72,609 個あり、上限の 65,535 個を超えています。",Assert.Single(Result.Diagnostics,static Diagnostic=>Diagnostic.Code=="IMP803").Message);
            Assert.DoesNotContain(ModelImportPipeline.Normalize(new InterchangeDocument{Materials=[..Enumerable.Range(0,65535).Select(static Index=>new InterchangeMaterial{Name="材質"+Index})]}).Diagnostics,static Diagnostic=>Diagnostic.Code=="IMP803");
        }
    }

    [Fact,Trait("Category","Unit")]public void Diagnostics(){
        static ImportDiagnostic Note(ImportSeverity Severity,int Number)=>new(Severity,"IMP999","試験",ImportPhase.Normalize,Number.ToString(),new("町.glb"));
        {
            //上限までは、そのまま全部を出す
            var List=new ImportDiagnosticList();
            for(var Index=0;Index<256;Index++){List.Add(Note(ImportSeverity.Info,Index));}
            Assert.Equal(Enumerable.Range(0,256).Select(static Index=>Index.ToString()),List.ToImmutable().Select(static Item=>Item.Message));
        }
        {
            //上限を超えたら、最後の 1 行で、ほかに何件あるかを知らせる
            var List=new ImportDiagnosticList();
            for(var Index=0;Index<1008;Index++){List.Add(Note(ImportSeverity.Warning,Index));}
            var Result=List.ToImmutable();
            Assert.Equal(256,Result.Length);
            Assert.Equal((ImportSeverity.Warning,"IMP804","知らせが多いため、ほかに 753 件を省きました。"),(Result[^1].Severity,Result[^1].Code,Result[^1].Message));
            Assert.Equal("254",Result[^2].Message);
        }
        {
            //重い知らせを、軽い知らせより先に残す。誤りは捨てない
            var List=new ImportDiagnosticList();
            for(var Index=0;Index<300;Index++){List.Add(Note(ImportSeverity.Info,Index));}
            List.Add(Note(ImportSeverity.Warning,1000));
            List.Add(Note(ImportSeverity.Error,2000));
            var Result=List.ToImmutable();
            Assert.Equal(256,Result.Length);
            Assert.Contains(Result,static Item=>Item.Message=="1000");
            Assert.Contains(Result,static Item=>Item.Message=="2000");
            Assert.Equal("知らせが多いため、ほかに 47 件を省きました。",Result[^1].Message);
            //省いたのが参考の知らせだけなら、警告とは呼ばない
            Assert.Equal(ImportSeverity.Info,Result[^1].Severity);
        }
    }
}
