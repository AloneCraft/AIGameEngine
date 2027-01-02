using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public enum EffectNodeKind{
    /// <summary>数や <c>true</c>。文字を直接書き換えられる。</summary>
    Constant,
    /// <summary>効果の値、粒の値、変数。</summary>
    Value,
    /// <summary>足す、掛けるなど。</summary>
    Operator,
    /// <summary>関数か、<c>new Vector3(…)</c>。</summary>
    Call,
    /// <summary>ノードにできない C#。文字のまま持つ。</summary>
    Code
}
/// <summary>ノード 1 つ。<see cref="Inputs"/> は、つながっているノード。</summary>
public sealed class EffectNode(EffectNodeKind Kind,string Text,params EffectNode[]Inputs){
    public EffectNodeKind Kind{get;}=Kind;
    /// <summary>数、名前、記号、呼ぶ相手。</summary>
    public string Text{get;set;}=Text;
    public List<EffectNode>Inputs{get;}=[..Inputs];
    /// <summary>画面での場所。右ほど答えに近い。保存はしない。</summary>
    public int Column{get;internal set;}
    public int Row{get;internal set;}

    /// <summary>入力の名前。</summary>
    public string InputName(int Index){
        if(this.Kind==EffectNodeKind.Operator){
            if(this.Inputs.Count==1){return "";}
            return "AB".Substring(Index,1);
        }
        return EffectGraph.Functions.FirstOrDefault(Item=>Item.Text==this.Text&&Item.Inputs.Length==this.Inputs.Count)?.Inputs[Index]??(Index+1).ToString(CultureInfo.InvariantCulture);
    }
    public bool IsSame(EffectNode Other)=>this.Kind==Other.Kind&&this.Text==Other.Text&&this.Inputs.Count==Other.Inputs.Count&&this.Inputs.Zip(Other.Inputs,static (A,B)=>A.IsSame(B)).All(static Same=>Same);
}
/// <summary>足せるノード。</summary>
public sealed record EffectFunction(string Label,EffectNodeKind Kind,string Text,string[]Inputs,string[]Samples);

/// <summary>
/// 入力の式 1 つの、ノードの図。正本は C# の式で、図は開くたびに作る。
/// 式にできない図は作れないので、書いた C# を読み直すと、いつも同じ図になる。
/// </summary>
public sealed class EffectGraph{
    private EffectGraph(EffectNode Root){
        this.Root=Root;
        this.Arrange();
    }
    /// <summary>答えになるノード。</summary>
    public EffectNode Root{get;private set;}
    /// <summary>全部のノード。答えに近い物が先。</summary>
    public IReadOnlyList<EffectNode>Nodes=>[..Below(this.Root)];

    /// <exception cref="FormatException"><paramref name="Expression"/> が式として読めない。</exception>
    public static EffectGraph Read(string Expression){
        var Parsed=SyntaxFactory.ParseExpression(Expression);
        if(Parsed.ContainsDiagnostics||Parsed.FullSpan.Length!=Expression.Length){throw new FormatException(T($"「{Expression}」は C# の式として読めません。",$"“{Expression}” cannot be read as a C# expression.",$"«{Expression}» no se puede leer como expresión de C#.",$"无法将“{Expression}”作为 C# 表达式读取。",$"‘{Expression}’은(는) C# 식으로 읽을 수 없습니다."));}
        return new(Of(Parsed));
    }
    /// <summary>図を C# の式にする。</summary>
    public string Write()=>Write(this.Root,0);

    /// <summary>ノードを、別のノードに置き換える。<paramref name="Keep"/> があれば、元のノードを新しいノードの 1 番目の入力につなぐ。</summary>
    public void Replace(EffectNode Old,EffectNode New,bool Keep=false){
        if(Below(New).Contains(this.Root)||Below(New).Contains(Old)){throw new InvalidOperationException(T("ノードを輪につなぐことはできません。","Nodes cannot be connected into a loop.","Los nodos no se pueden conectar en bucle.","节点不能连接成环。","노드를 고리로 연결할 수 없습니다."));}
        if(Keep){
            if(New.Inputs.Count==0){throw new InvalidOperationException(T("入力のないノードには、つなげません。","You cannot connect to a node without inputs.","No se puede conectar a un nodo sin entradas.","无法连接到没有输入的节点。","입력이 없는 노드에는 연결할 수 없습니다."));}
            New.Inputs[0]=Old;
        }
        if(ReferenceEquals(this.Root,Old)){
            this.Root=New;
        }else{
            var Owner=Below(this.Root).First(Item=>Item!=New&&Item.Inputs.Contains(Old));
            Owner.Inputs[Owner.Inputs.IndexOf(Old)]=New;
        }
        this.Arrange();
    }
    /// <summary>ノードを消し、入力の 1 番目を代わりにつなぐ。入力のないノードは 0 にする。</summary>
    public void Remove(EffectNode Node){
        var Next=new EffectNode(EffectNodeKind.Constant,"0f");
        if(Node.Inputs.Count>0){
            Next=Node.Inputs[0];
            Node.Inputs.Clear();
        }
        this.Replace(Node,Next);
    }

    private static IEnumerable<EffectNode>Below(EffectNode Node)=>Node.Inputs.SelectMany(Below).Prepend(Node);
    /// <summary>答えを右端に置き、入力を左へ並べる。線が交わらない。</summary>
    private void Arrange(){
        var Deepest=0;
        void Measure(EffectNode Node,int Depth){
            Deepest=Math.Max(Deepest,Depth);
            foreach(var Input in Node.Inputs){Measure(Input,Depth+1);}
        }
        Measure(this.Root,0);
        var Next=0;
        void Place(EffectNode Node,int Depth){
            Node.Column=Deepest-Depth;
            if(Node.Inputs.Count==0){
                Node.Row=Next++;
                return;
            }
            foreach(var Input in Node.Inputs){Place(Input,Depth+1);}
            Node.Row=(Node.Inputs[0].Row+Node.Inputs[^1].Row)/2;
        }
        Place(this.Root,0);
    }

    private static readonly Dictionary<string,int>Strength=new(StringComparer.Ordinal){
        ["||"]=1,["&&"]=2,["|"]=3,["^"]=4,["&"]=5,["=="]=6,["!="]=6,["<"]=7,[">"]=7,["<="]=7,[">="]=7,["<<"]=8,[">>"]=8,["+"]=9,["-"]=9,["*"]=10,["/"]=10,["%"]=10
    };
    private const int Unary=11,Primary=12;

    private static EffectNode Of(ExpressionSyntax Value){
        switch(Value){
            case ParenthesizedExpressionSyntax Inside:return Of(Inside.Expression);
            case LiteralExpressionSyntax:return new(EffectNodeKind.Constant,Value.ToString());
            case PrefixUnaryExpressionSyntax{Operand:LiteralExpressionSyntax,OperatorToken.Text:"-"}Negative:return new(EffectNodeKind.Constant,"-"+Negative.Operand);
            case PrefixUnaryExpressionSyntax{OperatorToken.Text:"-" or "!" or "~"}Prefix:return new(EffectNodeKind.Operator,Prefix.OperatorToken.Text,Of(Prefix.Operand));
            case BinaryExpressionSyntax Binary when Strength.ContainsKey(Binary.OperatorToken.Text):return new(EffectNodeKind.Operator,Binary.OperatorToken.Text,Of(Binary.Left),Of(Binary.Right));
            case CastExpressionSyntax Cast:return new(EffectNodeKind.Call,"("+Cast.Type+")",Of(Cast.Expression));
            case IdentifierNameSyntax:return new(EffectNodeKind.Value,Value.ToString());
            case MemberAccessExpressionSyntax Member when IsName(Member):return new(EffectNodeKind.Value,Value.ToString());
            case MemberAccessExpressionSyntax Member:return new(EffectNodeKind.Call,"."+Member.Name,Of(Member.Expression));
            case InvocationExpressionSyntax Call when IsPlain(Call.ArgumentList)&&IsName(Call.Expression):return new(EffectNodeKind.Call,Call.Expression.ToString(),Arguments(Call.ArgumentList));
            case ObjectCreationExpressionSyntax{Initializer:null,ArgumentList:{} Given}Creation when IsPlain(Given):return new(EffectNodeKind.Call,"new "+Creation.Type,Arguments(Given));
            case ImplicitObjectCreationExpressionSyntax{Initializer:null}Creation when IsPlain(Creation.ArgumentList):return new(EffectNodeKind.Call,"new",Arguments(Creation.ArgumentList));
            default:return new(EffectNodeKind.Code,Value.ToString());
        }
    }
    private static bool IsName(ExpressionSyntax Value)=>Value is IdentifierNameSyntax or PredefinedTypeSyntax||Value is MemberAccessExpressionSyntax Member&&IsName(Member.Expression);
    private static bool IsPlain(ArgumentListSyntax List)=>List.Arguments.All(static Item=>Item.NameColon==null&&Item.RefKindKeyword.RawKind==0);
    private static EffectNode[]Arguments(ArgumentListSyntax List)=>[..List.Arguments.Select(static Item=>Of(Item.Expression))];

    /// <param name="Outer">外側の結び付きの強さ。これより弱ければ、かっこで囲む。</param>
    private static string Write(EffectNode Node,int Outer){
        var (Text,Mine)=(Node.Text,Primary);
        switch(Node.Kind){
            case EffectNodeKind.Constant:
                if(Text.StartsWith('-')){Mine=Unary;}
                break;
            case EffectNodeKind.Code:
                Mine=0;
                break;
            case EffectNodeKind.Operator when Node.Inputs.Count==1:
                Mine=Unary;
                Text+=Write(Node.Inputs[0],Primary);
                break;
            case EffectNodeKind.Operator:
                Mine=Strength[Node.Text];
                // 右側は、同じ強さでもかっこを残す。A-(B-C) の答えが変わらないように。
                Text=Write(Node.Inputs[0],Mine)+Node.Text+Write(Node.Inputs[1],Mine+1);
                break;
            case EffectNodeKind.Call when Node.Text.StartsWith('('):
                Mine=Unary;
                Text+=Write(Node.Inputs[0],Primary);
                break;
            case EffectNodeKind.Call when Node.Text.StartsWith('.'):
                Text=Write(Node.Inputs[0],Primary)+Text;
                break;
            case EffectNodeKind.Call:
                Text+="("+string.Join(",",Node.Inputs.Select(static Item=>Write(Item,0)))+")";
                break;
        }
        if(Mine<Outer){return "("+Text+")";}
        return Text;
    }

    /// <summary>足せるノードの一覧。どれも GPU で動く。</summary>
    public static IReadOnlyList<EffectFunction>Functions=>[
        new(T("足す","Add","Sumar","加","더하기"),EffectNodeKind.Operator,"+",["A","B"],["0f","0f"]),new(T("引く","Subtract","Restar","减","빼기"),EffectNodeKind.Operator,"-",["A","B"],["0f","0f"]),
        new(T("掛ける","Multiply","Multiplicar","乘","곱하기"),EffectNodeKind.Operator,"*",["A","B"],["1f","1f"]),new(T("割る","Divide","Dividir","除","나누기"),EffectNodeKind.Operator,"/",["A","B"],["1f","1f"]),
        new(T("間を取る","Blend","Interpolar","插值","사이값"),EffectNodeKind.Call,"float.Lerp",["A","B",T("割合","Ratio","Proporción","比例","비율")],["0f","1f","0.5f"]),new(T("間を取る（向き）","Blend (direction)","Interpolar (dirección)","插值（方向）","사이값(방향)"),EffectNodeKind.Call,"Vector3.Lerp",["A","B",T("割合","Ratio","Proporción","比例","비율")],["Vector3.Zero","Vector3.One","0.5f"]),
        new(T("範囲に収める","Clamp","Limitar","限制范围","범위 제한"),EffectNodeKind.Call,"Math.Clamp",[T("値","Value","Valor","值","값"),T("下","Min","Mín.","下限","하한"),T("上","Max","Máx.","上限","상한")],["0f","0f","1f"]),new(T("小さい方","Smaller","El menor","较小值","작은 쪽"),EffectNodeKind.Call,"MathF.Min",["A","B"],["0f","1f"]),new(T("大きい方","Larger","El mayor","较大值","큰 쪽"),EffectNodeKind.Call,"MathF.Max",["A","B"],["0f","0f"]),
        new(T("サイン","Sine","Seno","正弦","사인"),EffectNodeKind.Call,"MathF.Sin",[T("角度","Angle","Ángulo","角度","각도")],["0f"]),new(T("コサイン","Cosine","Coseno","余弦","코사인"),EffectNodeKind.Call,"MathF.Cos",[T("角度","Angle","Ángulo","角度","각도")],["0f"]),new(T("平方根","Square root","Raíz cuadrada","平方根","제곱근"),EffectNodeKind.Call,"MathF.Sqrt",[T("値","Value","Valor","值","값")],["1f"]),
        new(T("累乗","Power","Potencia","幂","거듭제곱"),EffectNodeKind.Call,"MathF.Pow",[T("値","Value","Valor","值","값"),T("指数","Exponent","Exponente","指数","지수")],["1f","2f"]),new(T("絶対値","Absolute value","Valor absoluto","绝对值","절댓값"),EffectNodeKind.Call,"MathF.Abs",[T("値","Value","Valor","值","값")],["0f"]),new(T("切り捨て","Floor","Redondear abajo","向下取整","버림"),EffectNodeKind.Call,"MathF.Floor",[T("値","Value","Valor","值","값")],["0f"]),
        new(T("向き","Direction","Dirección","方向","방향"),EffectNodeKind.Call,"new Vector3",["X","Y","Z"],["0f","1f","0f"]),new(T("向きをそろえる","Normalize direction","Normalizar dirección","归一化方向","방향 맞추기"),EffectNodeKind.Call,"Vector3.Normalize",[T("向き","Direction","Dirección","方向","방향")],["Vector3.UnitY"]),new(T("内積","Dot product","Producto escalar","点积","내적"),EffectNodeKind.Call,"Vector3.Dot",["A","B"],["Vector3.UnitY","Vector3.UnitY"]),
        new(T("うねる空気","Turbulent air","Aire turbulento","湍流空气","일렁이는 공기"),EffectNodeKind.Call,"Motion.Turbulence",[T("場所","Position","Posición","位置","위치"),T("細かさ","Fineness","Finura","细密度","세밀함"),T("時刻","Time","Tiempo","时刻","시각")],["Vector3.Zero","0.7f","0f"]),
    ];
    public static EffectNode Create(EffectFunction Function)=>new(Function.Kind,Function.Text,[..Function.Samples.Select(static Text=>Of(SyntaxFactory.ParseExpression(Text)))]);
}
