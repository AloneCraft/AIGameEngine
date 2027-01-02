using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>ノードにつなげる子の数。</summary>
public enum BehaviorChildren{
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
public sealed record BehaviorNodeShape(string Word,string Label,BehaviorChildren Children,params BehaviorValueShape[] Values){
    public const string ActionKey="Action",StartKey="Start",GraphKey="Graph",TargetKey="Target",ConditionKey="Condition",WhenKey="When",AbortKey="Abort";
    private static readonly string[] Counts=["BehaviorCount.All","BehaviorCount.Any"];
    /// <summary>エンジンにある種類の全部。</summary>
    public static IReadOnlyList<BehaviorNodeShape> All{
        get{
            if(!global::AIGameEngine.Contracts.UiText.ApiNames){return AllByLanguage[(int)global::AIGameEngine.Contracts.UiText.Current]??=CreateAll();}
            //API の名前で出すときは、C# に書く言葉と引数の名前にする。
            return ApiAll??=[..CreateAll().Select(static Shape=>Shape with{Label=Shape.Word,Values=[..Shape.Values.Select(static Value=>Value with{Label=Value.Key})]})];
        }
    }
    private static IReadOnlyList<BehaviorNodeShape>? ApiAll;
    private static readonly IReadOnlyList<BehaviorNodeShape>?[] AllByLanguage=new IReadOnlyList<BehaviorNodeShape>?[Enum.GetValues<global::AIGameEngine.Contracts.UiLanguage>().Length];
    private static IReadOnlyList<BehaviorNodeShape> CreateAll()=>[
        new("Sequence",T("順番","Sequence","Secuencia","顺序","순서"),BehaviorChildren.Many),
        new("Selector",T("選ぶ","Select","Elegir","选择","선택"),BehaviorChildren.Many),
        new("Parallel",T("同時","Parallel","Simultáneo","同时","동시"),BehaviorChildren.Many,new BehaviorValueShape("Success",T("成功の数","Success count","Número de éxitos","成功数","성공 수"),"BehaviorCount.All",Counts),new BehaviorValueShape("Failure",T("失敗の数","Failure count","Número de fallos","失败数","실패 수"),"BehaviorCount.Any",Counts)),
        new("Repeat",T("繰り返す","Repeat","Repetir","重复","반복"),BehaviorChildren.One,new BehaviorValueShape("Times",T("回数（0 は終わらない）","Times (0 = forever)","Veces (0 = sin fin)","次数（0 为不结束）","횟수(0은 끝없음)"),"0"),
            new BehaviorValueShape("Until",T("この結果まで","Until result","Hasta este resultado","直到此结果","이 결과까지"),"BehaviorResult.Running","BehaviorResult.Running","BehaviorResult.Success","BehaviorResult.Failure")),
        new("Invert",T("逆にする","Invert","Invertir","取反","반전"),BehaviorChildren.One),
        new("Cooldown",T("間を空ける","Cooldown","Pausa","间隔","간격 두기"),BehaviorChildren.One,new BehaviorValueShape("Seconds",T("秒","Seconds","Segundos","秒","초"),null)),
        new("Timeout",T("時間切れ","Timeout","Tiempo límite","超时","시간 초과"),BehaviorChildren.One,new BehaviorValueShape("Seconds",T("秒","Seconds","Segundos","秒","초"),null)),
        new("Condition",T("調べる","Check","Comprobar","检查","확인"),BehaviorChildren.None,new BehaviorValueShape(ConditionKey,T("条件","Condition","Condición","条件","조건"),null)),
        new("Wait",T("待つ","Wait","Esperar","等待","대기"),BehaviorChildren.None,new BehaviorValueShape("Seconds",T("秒","Seconds","Segundos","秒","초"),null)),
        new("Set",T("値を書く","Set value","Escribir valor","写入值","값 쓰기"),BehaviorChildren.None,new BehaviorValueShape(TargetKey,T("書く所","Target","Destino","写入位置","쓸 곳"),null),new BehaviorValueShape("Value",T("値","Value","Valor","值","값"),null)),
        new("Do",T("行動","Action","Acción","行动","행동"),BehaviorChildren.None,new BehaviorValueShape(ActionKey,T("行動の部品","Action component","Componente de acción","行动部件","행동 부품"),null),new BehaviorValueShape(StartKey,T("始める時に書く値","Values written at start","Valores al empezar","开始时写入的值","시작할 때 쓸 값"),"")),
        new("Graph",T("別のグラフ","Other graph","Otro grafo","其他图","다른 그래프"),BehaviorChildren.None,new BehaviorValueShape(GraphKey,T("グラフ","Graph","Grafo","图","그래프"),null)),
    ];
    /// <summary>どのノードにも付けられる条件。</summary>
    public static IReadOnlyList<BehaviorValueShape> When{
        get{
            if(!global::AIGameEngine.Contracts.UiText.ApiNames){return WhenByLanguage[(int)global::AIGameEngine.Contracts.UiText.Current]??=CreateWhen();}
            return ApiWhen??=[..CreateWhen().Select(static Value=>Value with{Label=Value.Key})];
        }
    }
    private static IReadOnlyList<BehaviorValueShape>? ApiWhen;
    private static readonly IReadOnlyList<BehaviorValueShape>?[] WhenByLanguage=new IReadOnlyList<BehaviorValueShape>?[Enum.GetValues<global::AIGameEngine.Contracts.UiLanguage>().Length];
    private static IReadOnlyList<BehaviorValueShape> CreateWhen()=>[
        new(WhenKey,T("行う条件","Run condition","Condición de ejecución","执行条件","실행 조건"),""),
        new(AbortKey,T("変わった時","When it changes","Cuando cambia","发生变化时","바뀌었을 때"),"BehaviorAbort.Both","BehaviorAbort.Both","BehaviorAbort.Self","BehaviorAbort.Lower","BehaviorAbort.None"),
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
    IReadOnlyList<string> FormerNames,IReadOnlyList<BehaviorProblem> Problems,int Line,int Start,int Length){
    public BehaviorNodeShape? Shape=>BehaviorNodeShape.Of(this.Word);
    public bool HasError=>this.Problems.Any(static Problem=>!Problem.IsWarning);
}

/// <summary>グラフ 1 つ。</summary>
/// <param name="Name">型の名前。</param>
/// <param name="FullName">名前空間の付いた名前。</param>
/// <param name="Nodes">書いた順。</param>
/// <param name="Parts"><c>Read</c> と <c>Write</c> で宣言した部品。</param>
public sealed record BehaviorGraphView(string Name,string FullName,IReadOnlyList<BehaviorNodeView> Nodes,IReadOnlyList<BehaviorPartView> Parts,IReadOnlyList<BehaviorProblem> Problems){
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
