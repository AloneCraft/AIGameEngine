namespace AIGameEngine.Authoring;

/// <summary>ノードにつなげる子の数。</summary>
public enum BehaviorChildren {
    None,
    One,
    Many,
}
/// <summary>ノードの設定 1 つの決まり。</summary>
/// <param name="Key">C# の引数の名前。</param>
/// <param name="Label">画面に出す名前。</param>
/// <param name="Default">書いていない時の値。空なら、書かなくても動く。null なら、必ず書く。</param>
/// <param name="Choices">選んで書く時の候補。空なら、式を書く。</param>
public sealed record BehaviorValueShape(string Key,string Label,string? Default,params string[] Choices);
/// <summary>ノードの種類の決まり。</summary>
/// <param name="Word">C# に書く言葉。</param>
/// <param name="Label">画面に出す名前。</param>
public sealed record BehaviorNodeShape(string Word,string Label,BehaviorChildren Children,params BehaviorValueShape[] Values) {
    public const string ActionKey="Action",StartKey="Start",GraphKey="Graph",TargetKey="Target",ConditionKey="Condition",WhenKey="When",AbortKey="Abort";
    private static readonly string[] Counts=["BehaviorCount.All","BehaviorCount.Any"];
    /// <summary>エンジンにある種類の全部。</summary>
    public static readonly IReadOnlyList<BehaviorNodeShape> All=[
        new("Sequence","順番",BehaviorChildren.Many),
        new("Selector","選ぶ",BehaviorChildren.Many),
        new("Parallel","同時",BehaviorChildren.Many,new BehaviorValueShape("Success","成功の数","BehaviorCount.All",Counts),new BehaviorValueShape("Failure","失敗の数","BehaviorCount.Any",Counts)),
        new("Repeat","繰り返す",BehaviorChildren.One,new BehaviorValueShape("Times","回数（0 は終わらない）","0"),
            new BehaviorValueShape("Until","この結果まで","BehaviorResult.Running","BehaviorResult.Running","BehaviorResult.Success","BehaviorResult.Failure")),
        new("Invert","逆にする",BehaviorChildren.One),
        new("Cooldown","間を空ける",BehaviorChildren.One,new BehaviorValueShape("Seconds","秒",null)),
        new("Timeout","時間切れ",BehaviorChildren.One,new BehaviorValueShape("Seconds","秒",null)),
        new("Condition","調べる",BehaviorChildren.None,new BehaviorValueShape(ConditionKey,"条件",null)),
        new("Wait","待つ",BehaviorChildren.None,new BehaviorValueShape("Seconds","秒",null)),
        new("Set","値を書く",BehaviorChildren.None,new BehaviorValueShape(TargetKey,"書く所",null),new BehaviorValueShape("Value","値",null)),
        new("Do","行動",BehaviorChildren.None,new BehaviorValueShape(ActionKey,"行動の部品",null),new BehaviorValueShape(StartKey,"始める時に書く値","")),
        new("Graph","別のグラフ",BehaviorChildren.None,new BehaviorValueShape(GraphKey,"グラフ",null)),
    ];
    /// <summary>どのノードにも付けられる条件。</summary>
    public static readonly IReadOnlyList<BehaviorValueShape> When=[
        new(WhenKey,"行う条件",""),
        new(AbortKey,"変わった時","BehaviorAbort.Both","BehaviorAbort.Both","BehaviorAbort.Self","BehaviorAbort.Lower","BehaviorAbort.None"),
    ];
    public static BehaviorNodeShape? Of(string Word)=>All.FirstOrDefault(Shape=>Shape.Word==Word);
}

/// <summary>ノードかグラフにある間違い。</summary>
/// <param name="Text">理由。</param>
/// <param name="IsWarning">動きはするが、たぶん意図と違う。</param>
public sealed record BehaviorProblem(string Text,bool IsWarning=false);

/// <summary>C# の宣言 1 つを、画面の 1 枚として見た物。</summary>
/// <param name="Word">種類。読めなければ空。</param>
/// <param name="Children">つないだ子の名前。書いた順。</param>
/// <param name="Values">設定。書いていない物は、文字が空。</param>
/// <param name="FormerNames">前の名前。</param>
/// <param name="Line">宣言のある行。1 から数える。</param>
/// <param name="Start">宣言の始まり。文字の番号。</param>
/// <param name="Length">宣言の長さ。</param>
public sealed record BehaviorNodeView(string Name,string Word,IReadOnlyList<string> Children,IReadOnlyDictionary<string,string> Values,
    IReadOnlyList<string> FormerNames,IReadOnlyList<BehaviorProblem> Problems,int Line,int Start,int Length) {
    public BehaviorNodeShape? Shape=>BehaviorNodeShape.Of(this.Word);
    public bool HasError=>this.Problems.Any(static Problem=>!Problem.IsWarning);
}

/// <summary>グラフ 1 つ。</summary>
/// <param name="Name">型の名前。</param>
/// <param name="FullName">名前空間の付いた名前。</param>
/// <param name="Nodes">書いた順。</param>
/// <param name="Parts"><c>Read</c> と <c>Write</c> で宣言した部品。</param>
public sealed record BehaviorGraphView(string Name,string FullName,IReadOnlyList<BehaviorNodeView> Nodes,IReadOnlyList<BehaviorPartView> Parts,IReadOnlyList<BehaviorProblem> Problems) {
    public const string RootName="Root";
    public BehaviorNodeView? Find(string Name)=>this.Nodes.FirstOrDefault(Node=>Node.Name==Name);
    public BehaviorNodeView? ParentOf(string Name)=>this.Nodes.FirstOrDefault(Node=>Node.Children.Contains(Name));
}
/// <param name="Name">式の中で使う名前。</param>
/// <param name="Type">部品の型。</param>
/// <param name="Writes">書けるか。</param>
public sealed record BehaviorPartView(string Name,string Type,bool Writes);

/// <summary>画面の上の場所。</summary>
public readonly record struct BehaviorPlace(int X,int Y);
