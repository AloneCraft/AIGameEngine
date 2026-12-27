using CSharpGameEngine.Content.Models;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>骨で動くモデルの部品の一覧。<c>Order</c> は、描画側が骨の付いた形を並べる順番（<c>StageModelAssets</c> と同じ）。</summary>
internal static class SkinnedParts {
    /// <param name="Names">その形を置くノードと、その親の名前。根の側から順に並べて <c>/</c> でつないだもの。</param>
    internal readonly record struct Part(int Order,List<string>Names);
    /// <param name="Submeshes">モデルの形の番号から、材質ごとの区切りの数を返す。</param>
    internal static List<Part>List(ModelData Model,Func<int,int>Submeshes){
        Dictionary<(int Mesh,int Submesh,int Skin),int>Found=[];
        List<Part>Result=[];
        for(var Index=0;Index<Model.Nodes.Length;Index++){
            var Node=Model.Nodes[Index];
            if(Node.MeshIndex<0||Node.SkinIndex<0){ continue; }
            var Path=Node.Name;
            for(var Parent=Node.ParentIndex;Parent>=0;Parent=Model.Nodes[Parent].ParentIndex){ Path=$"{Model.Nodes[Parent].Name}/{Path}"; }
            for(var Submesh=0;Submesh<Submeshes(Node.MeshIndex);Submesh++){
                var Key=(Node.MeshIndex,Submesh,Node.SkinIndex);
                if(!Found.TryGetValue(Key,out var Order)){
                    Found[Key]=Order=Result.Count;
                    Result.Add(new(Order,[]));
                }
                Result[Order].Names.Add(Path);
            }
        }
        return Result;
    }
    /// <summary>指定した名前が、ノードか、その親の名前に当たるか。<c>体/primitive2</c> のように、続きの名前でも指定できる。大文字と小文字は区別しない。</summary>
    internal static bool Matches(in Part Part,string Wanted){
        foreach(var Name in Wanted.Split('|',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            foreach(var Path in Part.Names){
                if($"/{Path}/".Contains($"/{Name}/",StringComparison.OrdinalIgnoreCase)){ return true; }
            }
        }
        return false;
    }
}
