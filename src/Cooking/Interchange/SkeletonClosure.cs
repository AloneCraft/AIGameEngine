using System.Collections.Immutable;
namespace CSharpGameEngine.Interchange;
/// <summary>関節にしたいノードから、親子が途切れない骨格を作る。</summary>
public static class SkeletonClosure {
    /// <returns>骨格の関節にするノード（親が先に並ぶ）と、骨格の外側の親（無ければ -1）。</returns>
    public static (int[]Joints,int RootParentNode)Under(ImmutableArray<InterchangeNode>Nodes,IEnumerable<int>Required){
        var Wanted=Required.Distinct().ToArray();
        if(Wanted.Length==0){ return ([],-1); }
        // 全部の関節に共通する、いちばん近い親。それ自身が関節なら、その親を骨格の外側にする。
        var Common=Chain(Nodes,Wanted[0]);
        foreach(var Joint in Wanted){
            var Own=Chain(Nodes,Joint).ToHashSet();
            Common=Common.Where(Own.Contains).ToList();
        }
        var Parent=Common.Count==0?-1:Common[0];
        if(Parent>=0&&Wanted.Contains(Parent)){ Parent=Nodes[Parent].ParentIndex; }
        var Closure=new SortedSet<int>();
        foreach(var Joint in Wanted){
            for(var Current=Joint;Current>=0&&Current!=Parent;Current=Nodes[Current].ParentIndex){ Closure.Add(Current); }
        }
        return ([..Closure],Parent);
    }
    /// <summary>1 つ目の骨格に、指定のノードを関節として足す。そのスキンの関節の番号も合わせる。</summary>
    public static InterchangeDocument Include(InterchangeDocument Document,IEnumerable<int>Nodes){
        var Skeleton=Document.Skeletons[0];
        var Extra=Nodes.Where(Node=>!Skeleton.JointNodes.Contains(Node)).ToArray();
        if(Extra.Length==0){ return Document; }
        var (Joints,RootParent)=Under(Document.Nodes,Skeleton.JointNodes.Concat(Extra));
        var Index=Joints.Select((Node,Index)=>(Node,Index)).ToDictionary(static Pair=>Pair.Node,static Pair=>Pair.Index);
        var Flags=Joints.Select(Node=>Skeleton.JointNodes.IndexOf(Node) is>=0 and var Old?Skeleton.JointFlags[Old]:InterchangeJointFlags.Helper).ToImmutableArray();
        return Document with {
            Skeletons=Document.Skeletons.SetItem(0,new(Skeleton.Name,[..Joints],Flags,RootParent)),
            Skins=[..Document.Skins.Select(Skin=>Skin.SkeletonIndex!=0?Skin:Skin with { JointMap=[..Skin.JointMap.Select(Joint=>Index[Skeleton.JointNodes[Joint]])] })]
        };
    }
    private static List<int>Chain(ImmutableArray<InterchangeNode>Nodes,int Node){
        List<int>Result=[];
        for(var Current=Node;Current>=0;Current=Nodes[Current].ParentIndex){ Result.Add(Current); }
        return Result;
    }
}
