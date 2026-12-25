using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring;

/// <summary>
/// C# のファイル 1 つにあるグラフの編集。C# の文字が正本で、グラフはそこから読む。操作は C# の文字の書き換えになる。
/// 1 回の操作が、元に戻す 1 回になる。できない操作は、理由を付けて断り、何も変えない。
/// </summary>
public sealed class BehaviorGraphEditing {
    private sealed record Moment(string Text,string Layout);
    /// <summary>戻せる操作の数。</summary>
    internal const int HistoryLimit=200;
    private readonly List<Moment> Past=[],Future=[];
    private BehaviorGraphSyntax Source;
    private BehaviorGraphLayout Layout;
    private string Path_="";
    private CompilerDiagnostic[] Diagnostics=[];
    /// <summary>前の保存に入っているかもしれない名前。最後にファイルへ書いた時の、ノードの名前。</summary>
    private HashSet<(string Graph,string Node)> SavedNames;
    private string SavedPlaces;

    /// <param name="Text">C# の文字。</param>
    /// <param name="Layout">場所のファイルの文字。無ければ null。</param>
    public BehaviorGraphEditing(string Text,string? Layout=null){
        this.Source=BehaviorGraphSyntax.Read(Text);
        this.Layout=BehaviorGraphLayout.Read(Layout);
        (this.SavedNames,this.SavedPlaces)=(this.NamesNow(),this.Layout.WritePlaces());
        this.Graphs=this.ReadGraphs();
    }
    /// <summary>今の C# の文字。</summary>
    public string Text=>this.Source.Text;
    /// <summary>今の場所の文字。何も動かしていなければ空。</summary>
    public string LayoutText=>this.Layout.Write();
    /// <summary>今のグラフ。書いた順。</summary>
    public IReadOnlyList<BehaviorGraphView> Graphs{get;private set;}
    /// <summary>保存していない場所の変更があるか。使った番号だけの違いは、見える違いがないので数えない。ほかの変更と一緒に書く。</summary>
    public bool PlacesChanged=>this.Layout.WritePlaces()!=this.SavedPlaces;
    public bool CanUndo=>this.Past.Count>0;
    public bool CanRedo=>this.Future.Count>0;
    /// <summary>グラフを書いてあるファイルか。</summary>
    public static bool HasGraph(string Text)=>Text.Contains("IBehaviorGraph",StringComparison.Ordinal)&&BehaviorGraphSyntax.Read(Text).Graphs.Count>0;

    public BehaviorGraphView Graph(string FullName)=>this.Graphs.FirstOrDefault(Graph=>Graph.FullName==FullName)
        ??throw new InvalidOperationException($"グラフ「{FullName}」が、このファイルにありません。");
    /// <summary>ノードの場所。</summary>
    public IReadOnlyDictionary<string,BehaviorPlace> Places(string Graph)=>this.Layout.Arrange(this.Graph(Graph));

    // ---- 操作 ----

    /// <summary>グラフを足す。</summary>
    public string AddGraph(string Name){
        CheckName(Name);
        var Before=this.Source.Graphs.Select(static Graph=>Graph.FullName).ToHashSet(StringComparer.Ordinal);
        if(this.Source.Root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Any(Type=>Type.Identifier.ValueText==Name)){throw new ArgumentException($"「{Name}」という型が、もうあります。");}
        this.Change(BehaviorGraphText.AddGraph(this.Source,Name));
        return this.Graphs.First(Graph=>!Before.Contains(Graph.FullName)).FullName;
    }
    /// <summary>
    /// ノードを足し、付けた名前を返す。名前は <c>Wait1</c> のように、種類と番号になる。
    /// </summary>
    /// <param name="Word">種類。</param>
    /// <param name="Values">設定。必ず要る物が無ければ断る。</param>
    /// <param name="Parent">つなぐ親。null なら、つながない。</param>
    /// <param name="Place">場所。null なら、自動で並べる。</param>
    public string AddNode(string Graph,string Word,IReadOnlyDictionary<string,string>? Values=null,string? Parent=null,BehaviorPlace? Place=null){
        var Part=this.Source.Graph(Graph);
        var Shape=BehaviorNodeShape.Of(Word)??throw new ArgumentException($"「{Word}」という種類のノードはありません。");
        var Next=this.CopyLayout();
        var Known=Part.Nodes.SelectMany(static Node=>Node.FormerNames.Prepend(Node.Name)).ToArray();
        var Name=Next.NextName(Graph,Word,Known,Name=>Part.HasMember(Name)||Known.Contains(Name));
        var Code=CodeOf(Shape,Values??new Dictionary<string,string>());
        var Text=BehaviorGraphText.AddNode(this.Source,Part,Name,Code);
        if(Parent is not null){Text=Connected(BehaviorGraphSyntax.Read(Text),Graph,Parent,Name,int.MaxValue);}
        if(Place is { } At){Next.Place(Graph,Name,At);}
        this.Change(Text,Next);
        return Name;
    }
    private static string CodeOf(BehaviorNodeShape Shape,IReadOnlyDictionary<string,string> Values){
        foreach(var Key in Values.Keys){
            if(!Shape.Values.Any(Value=>Value.Key==Key)){throw new ArgumentException($"「{Shape.Label}」に「{Key}」という設定はありません。");}
        }
        string Get(string Key){
            var Rule=Shape.Values.First(Value=>Value.Key==Key);
            var Text=Values.GetValueOrDefault(Key,"").Trim();
            if(Text.Length==0&&Rule.Default is null){throw new ArgumentException($"「{Rule.Label}」を入れてください。");}
            if(Text.Length>0){CheckValue(Rule,Text);}
            return Text;
        }
        switch(Shape.Word){
            case "Do":{
                var (Action,Start)=(Get(BehaviorNodeShape.ActionKey),Get(BehaviorNodeShape.StartKey));
                return Start.Length==0?$"Do<{Action}>()":SyntaxFactory.ParseExpression(Start) is ObjectCreationExpressionSyntax Made&&Made.Type.ToString()==Action?$"Do({Start})":$"Do<{Action}>({Start})";
            }
            case "Graph":return $"Graph<{Get(BehaviorNodeShape.GraphKey)}>()";
            case "Set":return $"Set(ref {Get(BehaviorNodeShape.TargetKey)},{Get("Value")})";
            case "Parallel":{
                var Counts=Shape.Values.Select(Rule=>(Rule,Text:Get(Rule.Key))).ToArray();
                return Counts.All(static Item=>Item.Text.Length==0)?"Parallel()":$"Parallel({string.Join(',',Counts.Select(static Item=>Item.Text.Length==0?Item.Rule.Default:Item.Text))})";
            }
        }
        // 子はまだ無いので、子を持つ種類の設定には名前を付けて書く。
        var Written=Shape.Values.Select(Rule=>(Rule.Key,Text:Get(Rule.Key))).Where(static Item=>Item.Text.Length>0);
        return $"{Shape.Word}({string.Join(',',Written.Select(Item=>Shape.Children==BehaviorChildren.None?Item.Text:Item.Key+":"+Item.Text))})";
    }

    /// <summary>線をつなぐ。もう別の親があれば、そこから外す。</summary>
    /// <param name="Index">何番目の子にするか。大きければ最後。</param>
    public void Connect(string Graph,string Parent,string Child,int Index=int.MaxValue)=>this.Change(Connected(this.Source,Graph,Parent,Child,Index));
    private static string Connected(BehaviorGraphSyntax Source,string Graph,string Parent,string Child,int Index){
        var Part=Source.Graph(Graph);
        Part.Node(Child);
        var To=Part.Node(Parent);
        if(To.Shape is not { } Shape){throw new InvalidOperationException($"「{Parent}」の書き方を直してから、つないでください。");}
        if(Shape.Children==BehaviorChildren.None){throw new InvalidOperationException($"「{Shape.Label}」のノードには、子をつなげません。");}
        if(Child==BehaviorGraphView.RootName){throw new InvalidOperationException($"始まりの「{Child}」は、ほかのノードの子にできません。");}
        if(To.ChildNames.Contains(Child)){throw new InvalidOperationException($"「{Child}」は、もう「{Parent}」につないであります。");}
        HashSet<string> Seen=new(StringComparer.Ordinal);
        for(var Above=Parent;Above is not null&&Seen.Add(Above);Above=Part.Nodes.FirstOrDefault(Node=>Node.ChildNames.Contains(Above))?.Name){
            if(Above==Child){throw new InvalidOperationException("線が輪になるので、つなげません。繰り返す時は Repeat を使います。");}
        }
        Source=Disconnected(Source,Graph,Child);
        Part=Source.Graph(Graph);
        return BehaviorGraphText.Connect(Source,Part,Part.Node(Parent),Child,Math.Max(0,Index));
    }
    /// <summary>親から外す。ノードは残る。</summary>
    public void Disconnect(string Graph,string Child)=>this.Change(Disconnected(this.Source,Graph,Child).Text);
    private static BehaviorGraphSyntax Disconnected(BehaviorGraphSyntax Source,string Graph,string Child){
        while(Source.Graph(Graph).Nodes.FirstOrDefault(Node=>Node.ChildNames.Contains(Child)) is { } Parent){
            Source=BehaviorGraphSyntax.Read(BehaviorGraphText.Disconnect(Source,Parent,Child));
        }
        return Source;
    }
    /// <summary>親の中での順番を変える。</summary>
    public void MoveChild(string Graph,string Child,int Index){
        var Parent=this.Source.Graph(Graph).Nodes.FirstOrDefault(Node=>Node.ChildNames.Contains(Child))??throw new InvalidOperationException($"「{Child}」は、どこにもつないでいません。");
        this.Change(BehaviorGraphText.MoveChild(this.Source,Parent,Child,Index));
    }
    /// <summary>ノードを消す。子は残り、つないでいないノードになる。</summary>
    public void Delete(string Graph,params IReadOnlyCollection<string> Names){
        if(Names.Contains(BehaviorGraphView.RootName)){throw new InvalidOperationException($"始まりの「{BehaviorGraphView.RootName}」は消せません。");}
        var Next=this.CopyLayout();
        var Source=this.Source;
        foreach(var Name in Names){
            Source.Graph(Graph).Node(Name);
            Source=Disconnected(Source,Graph,Name);
            Source=BehaviorGraphSyntax.Read(BehaviorGraphText.Delete(Source,Source.Graph(Graph).Node(Name)));
            Next.Forget(Graph,Name);
        }
        this.RememberNumbers(Graph,Names,Next);
        this.Change(Source.Text,Next);
    }
    /// <summary>手で書いた <c>Wait7</c> を消した時も、7 を使い回さない。</summary>
    private void RememberNumbers(string Graph,IReadOnlyCollection<string> Names,BehaviorGraphLayout Next){
        foreach(var Node in this.Source.Graph(Graph).Nodes.Where(Node=>Names.Contains(Node.Name))){
            foreach(var Name in Node.FormerNames.Prepend(Node.Name)){Next.Remember(Graph,Name);}
        }
    }
    /// <summary>名前を変える。前の名前の保存から続けられるように、<c>[FormerName]</c> を付ける。まだ保存していない名前には付けない。</summary>
    public void Rename(string Graph,string Old,string New){
        if(Old==New){return;}
        CheckName(New);
        var Part=this.Source.Graph(Graph);
        var Node=Part.Node(Old);
        if(Old==BehaviorGraphView.RootName||New==BehaviorGraphView.RootName){throw new InvalidOperationException($"「{BehaviorGraphView.RootName}」は始まりの名前なので、変えたり、付けたりできません。");}
        if(Part.HasMember(New)){throw new ArgumentException($"「{New}」は、もう使っています。");}
        if(Part.Nodes.FirstOrDefault(Item=>Item!=Node&&Item.FormerNames.Contains(New)) is { } Other){throw new ArgumentException($"「{New}」は、「{Other.Name}」の前の名前です。前の保存と取り違えるので、使えません。");}
        var Next=this.CopyLayout();
        Next.Rename(Graph,Old,New);
        Next.Remember(Graph,Old);
        this.Change(BehaviorGraphText.Rename(this.Source,Part,Node,New,Keep:this.SavedNames.Contains((Graph,Old))),Next);
    }
    /// <summary>設定を書く。空にすると、書いていない時の値に戻る。</summary>
    /// <param name="Key"><see cref="BehaviorValueShape.Key"/>。</param>
    public void SetValue(string Graph,string Name,string Key,string Value){
        var Part=this.Source.Graph(Graph);
        var Node=Part.Node(Name);
        if(Node.Shape is not { } Shape){throw new InvalidOperationException($"「{Name}」の書き方を直してから、値を変えてください。");}
        var Rule=Shape.Values.Concat(BehaviorNodeShape.When).FirstOrDefault(Item=>Item.Key==Key)??throw new ArgumentException($"「{Shape.Label}」に「{Key}」という設定はありません。");
        Value=Value.Trim();
        if(Value==Node.ValueOf(Key)){return;}
        if(Value.Length==0){
            if(Rule.Default is null){throw new ArgumentException($"「{Rule.Label}」を入れてください。");}
            if(Shape.Word=="Parallel"&&Shape.Values.Contains(Rule)){Value=Rule.Default;}
        }else{
            CheckValue(Rule,Value);
        }
        this.Change(BehaviorGraphText.SetValue(this.Source,Part,Node,Key,Value));
    }
    /// <summary>画面の上の場所を変える。C# は変わらない。</summary>
    public void Move(string Graph,IReadOnlyDictionary<string,BehaviorPlace> Places){
        var Part=this.Source.Graph(Graph);
        var Next=this.CopyLayout();
        foreach(var (Name,Place) in Places){
            Part.Node(Name);
            Next.Place(Graph,Name,Place);
        }
        this.Change(this.Text,Next);
    }

    private static void CheckName(string Name){
        if(!SyntaxFacts.IsValidIdentifier(Name)){throw new ArgumentException($"「{Name}」は名前にできません。文字で始め、文字と数字と _ だけを使ってください。");}
    }
    /// <summary>1 つの式か型として読めるか。読めない文字を書くと、ほかの行まで壊れる。</summary>
    private static void CheckValue(BehaviorValueShape Rule,string Text){
        var IsType=Rule.Key is BehaviorNodeShape.ActionKey or BehaviorNodeShape.GraphKey;
        SyntaxNode Read=IsType?SyntaxFactory.ParseTypeName(Text):SyntaxFactory.ParseExpression(Text);
        if(Read.ContainsDiagnostics||Read.FullSpan.Length!=Text.Length||Read.DescendantTrivia().Any(static Item=>Item.IsKind(SyntaxKind.SingleLineCommentTrivia)||Item.IsDirective)
            ||IsType&&Read is not (NameSyntax or PredefinedTypeSyntax)||Read is AssignmentExpressionSyntax){
            throw new ArgumentException($"「{Rule.Label}」の「{Text}」は、C# の{(IsType?"型の名前":"式")}として読めません。");
        }
    }

    // ---- 元に戻す ----

    private BehaviorGraphLayout CopyLayout()=>BehaviorGraphLayout.Read(this.LayoutText);
    private void Change(string Text,BehaviorGraphLayout? Next=null){
        Next??=this.Layout;
        var Now=new Moment(this.Text,this.LayoutText);
        if(Text==Now.Text&&Next.Write()==Now.Layout){return;}
        Keep(this.Past,Now);
        this.Future.Clear();
        this.Show(Text,Next);
    }
    private static void Keep(List<Moment> To,Moment Item){
        To.Add(Item);
        if(To.Count>HistoryLimit){To.RemoveAt(0);}
    }
    private void Show(string Text,BehaviorGraphLayout Next){
        this.Layout=Next;
        if(Text!=this.Text){
            this.Source=BehaviorGraphSyntax.Read(Text);
            // 前の文字への知らせは、行が合わなくなっている。
            this.Diagnostics=[];
        }
        this.Graphs=this.ReadGraphs();
    }
    public void Undo()=>this.Step(this.Past,this.Future);
    public void Redo()=>this.Step(this.Future,this.Past);
    private void Step(List<Moment> From,List<Moment> To){
        if(From.Count==0){return;}
        var Next=From[^1];
        From.RemoveAt(From.Count-1);
        Keep(To,new(this.Text,this.LayoutText));
        // 番号だけは戻さない。戻してから足した時に、消した名前をもう一度使わないようにする。
        var Restored=BehaviorGraphLayout.Read(Next.Layout);
        Restored.KeepNumbers(this.Layout);
        this.Show(Next.Text,Restored);
    }
    /// <summary>コード欄などで、外から文字が変わった。これも 1 回で元に戻せる。</summary>
    public void Load(string Text)=>this.Change(Text);
    /// <summary>C# と場所をファイルへ書いた。ここからの名前の変更には、前の名前の印を付ける。</summary>
    public void MarkSaved()=>(this.SavedNames,this.SavedPlaces)=(this.NamesNow(),this.Layout.WritePlaces());
    private HashSet<(string,string)> NamesNow()=>[..this.Source.Graphs.SelectMany(static Graph=>Graph.Nodes.Select(Node=>(Graph.FullName,Node.Name)))];

    // ---- 間違いの知らせ ----

    /// <summary>コンパイラーの知らせを、その場所のノードに付ける。文字を変えると消える。</summary>
    /// <param name="File">このファイルの場所。知らせの場所と、終わりが同じかで見分ける。</param>
    public void ShowDiagnostics(string File,IEnumerable<CompilerDiagnostic> Found){
        this.Path_=File.Replace('\\','/');
        this.Diagnostics=[..Found.Where(Item=>this.IsHere(Item.File))];
        this.Graphs=this.ReadGraphs();
    }
    private bool IsHere(string File){
        File=File.Replace('\\','/');
        return File.Equals(this.Path_,StringComparison.OrdinalIgnoreCase)||File.EndsWith("/"+this.Path_,StringComparison.OrdinalIgnoreCase);
    }
    private IReadOnlyList<BehaviorGraphView> ReadGraphs(){
        var Lines=this.Source.Root.SyntaxTree.GetText().Lines;
        return [..this.Source.Graphs.Select(Graph=>{
            var View=Graph.View();
            if(this.Diagnostics.Length==0){return View;}
            List<BehaviorProblem> Outside=[];
            var Nodes=View.Nodes.ToArray();
            foreach(var Item in this.Diagnostics.Where(Item=>Item.Line>=1&&Item.Line<=Lines.Count)){
                var At=Math.Min(Lines[Item.Line-1].Start+Math.Max(0,Item.Column-1),Lines[Item.Line-1].EndIncludingLineBreak);
                var Problem=new BehaviorProblem($"{Item.Code}: {Item.Message}",Item.Severity!="error");
                var Index=Array.FindIndex(Nodes,Node=>At>=Node.Start&&At<=Node.Start+Node.Length);
                if(Index>=0){Nodes[Index]=Nodes[Index] with{Problems=[..Nodes[Index].Problems,Problem]};}
                else if(Graph.Types.Any(Type=>Type.Span.Contains(At))){Outside.Add(Problem);}
            }
            return View with{Nodes=Nodes,Problems=[..View.Problems,..Outside]};
        })];
    }
}
