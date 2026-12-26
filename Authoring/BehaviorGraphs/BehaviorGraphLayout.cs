using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AIGameEngine.Authoring;

/// <summary>
/// ノードの場所と、既定の名前の次の番号。C# の隣の別のファイルに置く。無くてもゲームの動きは変わらない。
/// </summary>
public sealed class BehaviorGraphLayout {
    private const int CurrentVersion=1;
    /// <summary>並べる時の間隔。</summary>
    public const int ColumnWidth=180,RowHeight=120;
    private sealed record GraphPart(SortedDictionary<string,int[]> Places,SortedDictionary<string,int> Next);
    private sealed record FilePart(int Version,SortedDictionary<string,GraphPart> Graphs);
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true,NewLine="\n",IndentSize=2,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    private readonly SortedDictionary<string,GraphPart> Graphs;
    private BehaviorGraphLayout(SortedDictionary<string,GraphPart> Graphs)=>this.Graphs=Graphs;

    /// <summary>C# のファイルに対する、場所のファイルの名前。</summary>
    public static string PathFor(string Source)=>Source+".graph.json";

    /// <summary>読む。無いか、読めない時は、何も覚えていない物を返す。場所が無いだけで、グラフは開ける。</summary>
    public static BehaviorGraphLayout Read(string? Text){
        SortedDictionary<string,GraphPart> Graphs=new(StringComparer.Ordinal);
        try{
            var Found=string.IsNullOrWhiteSpace(Text)?null:JsonSerializer.Deserialize<FilePart>(Text,Json);
            if(Found is {Version:CurrentVersion,Graphs:not null}){
                foreach(var (Name,Graph) in Found.Graphs){
                    if(Graph is null){continue;}
                    Graphs[Name]=new(new((Graph.Places??[]).Where(static Item=>Item.Value is {Length:2}).ToDictionary(),StringComparer.Ordinal),new((Graph.Next??[]).ToDictionary(),StringComparer.Ordinal));
                }
            }
        }catch(JsonException){}
        return new(Graphs);
    }
    /// <summary>保存する文字。何も覚えていなければ空。同じ中身からは、いつも同じ文字になる。</summary>
    public string Write()=>this.Write(Numbers:true);
    /// <summary>場所だけの文字。番号が違っても、同じになる。</summary>
    internal string WritePlaces()=>this.Write(Numbers:false);
    private string Write(bool Numbers){
        var Used=this.Graphs.Select(Item=>(Item.Key,Value:Numbers?Item.Value:Item.Value with{Next=[]})).Where(static Item=>Item.Value.Places.Count+Item.Value.Next.Count>0).ToDictionary();
        return Used.Count==0?"":JsonSerializer.Serialize(new FilePart(CurrentVersion,new(Used,StringComparer.Ordinal)),Json)+"\n";
    }
    private GraphPart Of(string Graph){
        if(!this.Graphs.TryGetValue(Graph,out var Found)){this.Graphs[Graph]=Found=new(new(StringComparer.Ordinal),new(StringComparer.Ordinal));}
        return Found;
    }
    /// <summary>動かした場所。動かしていなければ null。手で名前を変えたノードは、前の名前の場所を使う。</summary>
    internal BehaviorPlace? PlaceOf(string Graph,BehaviorNodeView Node){
        if(!this.Graphs.TryGetValue(Graph,out var Part)){return null;}
        foreach(var Name in Node.FormerNames.Reverse().Prepend(Node.Name)){
            if(Part.Places.TryGetValue(Name,out var Place)){return new(Place[0],Place[1]);}
        }
        return null;
    }
    internal void Place(string Graph,string Node,BehaviorPlace Place)=>this.Of(Graph).Places[Node]=[Place.X,Place.Y];
    internal void Rename(string Graph,string Old,string New){
        if(this.Graphs.TryGetValue(Graph,out var Part)&&Part.Places.Remove(Old,out var Place)){Part.Places[New]=Place;}
    }
    internal void Forget(string Graph,string Node){
        if(this.Graphs.TryGetValue(Graph,out var Part)){Part.Places.Remove(Node);}
    }
    /// <summary>
    /// <c>Wait1</c> のような、まだ使っていない名前。使った番号は、消した後も覚えておいて使い回さない。
    /// 前の保存にいるノードが、後から足した別のノードと取り違えられるのを防ぐ。
    /// </summary>
    internal string NextName(string Graph,string Word,IEnumerable<string> Known,Func<string,bool> IsTaken){
        foreach(var Name in Known){this.Remember(Graph,Name);}
        var Next=this.Of(Graph).Next;
        var Number=Next.GetValueOrDefault(Word,1);
        while(IsTaken(Word+Number)){Number++;}
        Next[Word]=Number+1;
        return Word+Number;
    }
    /// <summary><c>Wait7</c> のような既定の形の名前なら、7 までを使ったことにする。</summary>
    internal void Remember(string Graph,string Name){
        var Word=Name.TrimEnd('0','1','2','3','4','5','6','7','8','9');
        if(BehaviorNodeShape.Of(Word) is null||!int.TryParse(Name.AsSpan(Word.Length),NumberStyles.None,CultureInfo.InvariantCulture,out var Used)||Used==int.MaxValue){return;}
        var Next=this.Of(Graph).Next;
        Next[Word]=Math.Max(Next.GetValueOrDefault(Word,1),Used+1);
    }
    /// <summary>使った番号を、別の時の物から受け継ぐ。</summary>
    internal void KeepNumbers(BehaviorGraphLayout From){
        foreach(var (Graph,Part) in From.Graphs){
            foreach(var (Word,Number) in Part.Next){this.Of(Graph).Next[Word]=Math.Max(this.Of(Graph).Next.GetValueOrDefault(Word,1),Number);}
        }
    }

    /// <summary>全部のノードの場所。動かしていないノードは、親の下に並べる。</summary>
    public IReadOnlyDictionary<string,BehaviorPlace> Arrange(BehaviorGraphView Graph){
        Dictionary<string,BehaviorPlace> Tidy=new(StringComparer.Ordinal),Placed=new(StringComparer.Ordinal);
        var Column=0;
        // 始まりの木を先に、つないでいない木を右に並べる。
        var Heads=Graph.Nodes.Where(Node=>Node.Name==BehaviorGraphView.RootName).Concat(Graph.Nodes.Where(Node=>Node.Name!=BehaviorGraphView.RootName&&Graph.ParentOf(Node.Name) is null));
        foreach(var Head in Heads){Put(Head,0);}
        // 線が輪になったノードも、画面から消さない。
        foreach(var Node in Graph.Nodes){
            if(!Tidy.ContainsKey(Node.Name)){Put(Node,0);}
        }
        foreach(var Head in Graph.Nodes){Settle(Head);}
        return Placed;

        double Put(BehaviorNodeView Node,int Depth){
            Tidy[Node.Name]=default;
            List<double> Centers=[];
            foreach(var Name in Node.Children){
                if(!Tidy.ContainsKey(Name)&&Graph.Find(Name) is { } Child){Centers.Add(Put(Child,Depth+1));}
            }
            var Center=Centers.Count==0?Column++*(double)ColumnWidth:(Centers[0]+Centers[^1])/2;
            Tidy[Node.Name]=new((int)Math.Round(Center),Depth*RowHeight);
            return Center;
        }
        BehaviorPlace Settle(BehaviorNodeView Node){
            if(Placed.TryGetValue(Node.Name,out var Done)){return Done;}
            var Own=Tidy[Node.Name];
            Placed[Node.Name]=Own;
            if(this.PlaceOf(Graph.FullName,Node) is { } Kept){return Placed[Node.Name]=Kept;}
            if(Graph.ParentOf(Node.Name) is not { } Parent){return Own;}
            // 親を動かしてあれば、一緒に動かす。
            var (Now,Before)=(Settle(Parent),Tidy[Parent.Name]);
            return Placed[Node.Name]=new(Own.X+Now.X-Before.X,Own.Y+Now.Y-Before.Y);
        }
    }
}
