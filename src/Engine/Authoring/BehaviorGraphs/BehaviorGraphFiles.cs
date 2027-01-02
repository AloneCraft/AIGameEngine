using System.Text;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>ゲームの中で宣言してある、グラフから呼べる型。</summary>
/// <param name="Actions"><c>Do</c> に書ける行動の部品。</param>
/// <param name="Graphs"><c>Graph</c> に書けるグラフ。</param>
public sealed record BehaviorTypeNames(IReadOnlyList<string> Actions,IReadOnlyList<string> Graphs);

/// <summary>グラフの編集に使う、ゲームのフォルダーの読み書き。</summary>
public static class BehaviorGraphFiles{
    /// <summary>C# のファイルの隣にある、場所のファイルを読む。無ければ null。</summary>
    public static string? ReadLayout(GameWorkspace Workspace,string Game,string Source){
        var Target=LayoutPath(Workspace,Game,Source);
        return File.Exists(Target)?File.ReadAllText(Target,Encoding.UTF8):null;
    }
    /// <summary>場所のファイルを書く。空なら、ファイルを消す。中身が同じなら触らない。</summary>
    public static void SaveLayout(GameWorkspace Workspace,string Game,string Source,string Text){
        var Target=LayoutPath(Workspace,Game,Source);
        if((File.Exists(Target)?File.ReadAllText(Target,Encoding.UTF8):"")==Text){return;}
        if(Text.Length==0){
            File.Delete(Target);
            return;
        }
        var Temporary=Path.Combine(Path.GetDirectoryName(Target)!,"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllText(Temporary,Text,new UTF8Encoding(false));
            File.Move(Temporary,Target,overwrite:true);
        }finally{File.Delete(Temporary);}
    }
    private static string LayoutPath(GameWorkspace Workspace,string Game,string Source){
        if(!Source.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){throw new ArgumentException(T("C# のファイルを指定してください。","Specify a C# file.","Indica un archivo C#.","请指定 C# 文件。","C# 파일을 지정하세요."));}
        // ゲームの外や、リンクの先を指していないかは、C# のファイルを読む時の決まりで調べる。
        Workspace.Read(Game,Source);
        var Target=Path.Combine(Workspace.GameDirectory(Game),BehaviorGraphLayout.PathFor(Source));
        if(new FileInfo(Target).LinkTarget!=null){throw new IOException(T("リンク先の編集はできません。","Linked files cannot be edited.","No se pueden editar archivos enlazados.","不能编辑链接目标。","링크 대상은 편집할 수 없습니다."));}
        return Target;
    }
    /// <summary>行動の部品とグラフの名前を集める。同じ名前が 2 つあれば、名前空間を付ける。</summary>
    /// <param name="Texts">C# の文字。</param>
    public static BehaviorTypeNames FindTypes(IEnumerable<string> Texts){
        List<(string Name,string Full)> Actions=[],Graphs=[];
        foreach(var Text in Texts){
            if(!Text.Contains("IBehavior",StringComparison.Ordinal)){continue;}
            foreach(var Type in BehaviorGraphSyntax.Read(Text).Root.DescendantNodes().OfType<StructDeclarationSyntax>()){
                (string,string) Name=(Type.Identifier.ValueText,BehaviorGraphSyntax.FullNameOf(Type));
                if(BehaviorGraphSyntax.HasBase(Type,"IBehaviorAction")){Actions.Add(Name);}
                if(BehaviorGraphSyntax.IsGraph(Type)){Graphs.Add(Name);}
            }
        }
        return new(Short(Actions),Short(Graphs));
        static IReadOnlyList<string> Short(List<(string Name,string Full)> Found)=>[..Found.Distinct().GroupBy(static Item=>Item.Name,StringComparer.Ordinal)
            .SelectMany(static Group=>Group.Count()==1?[Group.Key]:Group.Select(static Item=>Item.Full)).Order(StringComparer.Ordinal)];
    }
}
