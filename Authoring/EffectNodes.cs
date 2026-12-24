using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring;

public enum EffectNodeKind {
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
public sealed class EffectNode(EffectNodeKind Kind,string Text,params EffectNode[]Inputs) {
    public EffectNodeKind Kind { get; }=Kind;
    /// <summary>数、名前、記号、呼ぶ相手。</summary>
    public string Text { get; set; }=Text;
    public List<EffectNode>Inputs { get; }=[..Inputs];
    /// <summary>画面での場所。右ほど答えに近い。保存はしない。</summary>
    public int Column { get; internal set; }
    public int Row { get; internal set; }

    /// <summary>入力の名前。</summary>
    public string InputName(int Index){
        if(this.Kind==EffectNodeKind.Operator){
            if(this.Inputs.Count==1){ return ""; }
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
public sealed class EffectGraph {
    private EffectGraph(EffectNode Root){
        this.Root=Root;
        this.Arrange();
    }
    /// <summary>答えになるノード。</summary>
    public EffectNode Root { get; private set; }
    /// <summary>全部のノード。答えに近い物が先。</summary>
    public IReadOnlyList<EffectNode>Nodes=>[..Below(this.Root)];

    /// <exception cref="FormatException"><paramref name="Expression"/> が式として読めない。</exception>
    public static EffectGraph Read(string Expression){
        var Parsed=SyntaxFactory.ParseExpression(Expression);
        if(Parsed.ContainsDiagnostics||Parsed.FullSpan.Length!=Expression.Length){ throw new FormatException($"「{Expression}」は C# の式として読めません。"); }
        return new(Of(Parsed));
    }
    /// <summary>図を C# の式にする。</summary>
    public string Write()=>Write(this.Root,0);

    /// <summary>ノードを、別のノードに置き換える。<paramref name="Keep"/> があれば、元のノードを新しいノードの 1 番目の入力につなぐ。</summary>
    public void Replace(EffectNode Old,EffectNode New,bool Keep=false){
        if(Below(New).Contains(this.Root)||Below(New).Contains(Old)){ throw new InvalidOperationException("ノードを輪につなぐことはできません。"); }
        if(Keep){
            if(New.Inputs.Count==0){ throw new InvalidOperationException("入力のないノードには、つなげません。"); }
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
            foreach(var Input in Node.Inputs){ Measure(Input,Depth+1); }
        }
        Measure(this.Root,0);
        var Next=0;
        void Place(EffectNode Node,int Depth){
            Node.Column=Deepest-Depth;
            if(Node.Inputs.Count==0){
                Node.Row=Next++;
                return;
            }
            foreach(var Input in Node.Inputs){ Place(Input,Depth+1); }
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
            case PrefixUnaryExpressionSyntax { Operand:LiteralExpressionSyntax,OperatorToken.Text:"-" }Negative:return new(EffectNodeKind.Constant,"-"+Negative.Operand);
            case PrefixUnaryExpressionSyntax { OperatorToken.Text:"-" or "!" or "~" }Prefix:return new(EffectNodeKind.Operator,Prefix.OperatorToken.Text,Of(Prefix.Operand));
            case BinaryExpressionSyntax Binary when Strength.ContainsKey(Binary.OperatorToken.Text):return new(EffectNodeKind.Operator,Binary.OperatorToken.Text,Of(Binary.Left),Of(Binary.Right));
            case CastExpressionSyntax Cast:return new(EffectNodeKind.Call,"("+Cast.Type+")",Of(Cast.Expression));
            case IdentifierNameSyntax:return new(EffectNodeKind.Value,Value.ToString());
            case MemberAccessExpressionSyntax Member when IsName(Member):return new(EffectNodeKind.Value,Value.ToString());
            case MemberAccessExpressionSyntax Member:return new(EffectNodeKind.Call,"."+Member.Name,Of(Member.Expression));
            case InvocationExpressionSyntax Call when IsPlain(Call.ArgumentList)&&IsName(Call.Expression):return new(EffectNodeKind.Call,Call.Expression.ToString(),Arguments(Call.ArgumentList));
            case ObjectCreationExpressionSyntax { Initializer:null,ArgumentList:{ } Given }Creation when IsPlain(Given):return new(EffectNodeKind.Call,"new "+Creation.Type,Arguments(Given));
            case ImplicitObjectCreationExpressionSyntax { Initializer:null }Creation when IsPlain(Creation.ArgumentList):return new(EffectNodeKind.Call,"new",Arguments(Creation.ArgumentList));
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
                if(Text.StartsWith('-')){ Mine=Unary; }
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
        if(Mine<Outer){ return "("+Text+")"; }
        return Text;
    }

    /// <summary>足せるノードの一覧。どれも GPU で動く。</summary>
    public static IReadOnlyList<EffectFunction>Functions { get; }=[
        new("足す",EffectNodeKind.Operator,"+",["A","B"],["0f","0f"]),new("引く",EffectNodeKind.Operator,"-",["A","B"],["0f","0f"]),
        new("掛ける",EffectNodeKind.Operator,"*",["A","B"],["1f","1f"]),new("割る",EffectNodeKind.Operator,"/",["A","B"],["1f","1f"]),
        new("間を取る",EffectNodeKind.Call,"float.Lerp",["A","B","割合"],["0f","1f","0.5f"]),new("間を取る（向き）",EffectNodeKind.Call,"Vector3.Lerp",["A","B","割合"],["Vector3.Zero","Vector3.One","0.5f"]),
        new("範囲に収める",EffectNodeKind.Call,"Math.Clamp",["値","下","上"],["0f","0f","1f"]),new("小さい方",EffectNodeKind.Call,"MathF.Min",["A","B"],["0f","1f"]),new("大きい方",EffectNodeKind.Call,"MathF.Max",["A","B"],["0f","0f"]),
        new("サイン",EffectNodeKind.Call,"MathF.Sin",["角度"],["0f"]),new("コサイン",EffectNodeKind.Call,"MathF.Cos",["角度"],["0f"]),new("平方根",EffectNodeKind.Call,"MathF.Sqrt",["値"],["1f"]),
        new("累乗",EffectNodeKind.Call,"MathF.Pow",["値","指数"],["1f","2f"]),new("絶対値",EffectNodeKind.Call,"MathF.Abs",["値"],["0f"]),new("切り捨て",EffectNodeKind.Call,"MathF.Floor",["値"],["0f"]),
        new("向き",EffectNodeKind.Call,"new Vector3",["X","Y","Z"],["0f","1f","0f"]),new("向きをそろえる",EffectNodeKind.Call,"Vector3.Normalize",["向き"],["Vector3.UnitY"]),new("内積",EffectNodeKind.Call,"Vector3.Dot",["A","B"],["Vector3.UnitY","Vector3.UnitY"]),
        new("うねる空気",EffectNodeKind.Call,"Motion.Turbulence",["場所","細かさ","時刻"],["Vector3.Zero","0.7f","0f"]),
    ];
    public static EffectNode Create(EffectFunction Function)=>new(Function.Kind,Function.Text,[..Function.Samples.Select(static Text=>Of(SyntaxFactory.ParseExpression(Text)))]);
}
