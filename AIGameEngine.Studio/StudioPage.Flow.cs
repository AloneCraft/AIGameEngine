using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private sealed record FlowTarget(string Label,TextSpan?Span);
    private sealed record FlowView(FlowTarget Entry,IEnumerable<FlowTarget>Paths,bool Fork=false);
    private CancellationTokenSource?FlowPending;
    private bool SelectingFlowTarget;
    private string?FlowSource;
    private SyntaxNode?FlowRoot;
    private void ToggleFlow(object Sender,RoutedEventArgs Args)=>this.RefreshFlow();
    private void FlowSelectionChanged(object Sender,RoutedEventArgs Args){
        if(!this.SelectingFlowTarget){this.RefreshFlow();}
    }
    private async void RefreshFlow(){
        this.FlowPending?.Cancel();
        if(this.FlowPanel==null||this.FlowToggle==null){return;}
        var Visible=this.CanAnalyze&&this.FlowToggle.IsChecked==true;
        if(Visible){
            this.FlowPanel.Visibility=Visibility.Visible;
        }else{
            this.FlowPanel.Visibility=Visibility.Collapsed;
        }
        if(!Visible){
            this.FlowNodes.Children.Clear();
            this.FlowRoot=null;
            this.FlowSource=null;
            return;
        }
        var Source=this.Code.Text;
        var Position=this.Code.SelectionStart;
        var Document=this.Current;
        using var Pending=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.FlowPending=Pending;
        try{
            var Root=this.FlowRoot;
            if(Root==null||this.FlowSource!=Source){
                this.FlowNodes.Children.Clear();
                this.FlowStatus.Text="制御フローを解析しています…";
                await Task.Delay(100,Pending.Token);
                Root=await Task.Run(()=>CSharpSyntaxTree.ParseText(Source,cancellationToken:Pending.Token).GetRoot(Pending.Token),Pending.Token);
            }
            if(Pending.IsCancellationRequested||this.Current!=Document||this.Code.Text!=Source){return;}
            this.FlowRoot=Root;
            this.FlowSource=Source;
            this.FlowNodes.Children.Clear();
            var View=FindFlow(Root,Position);
            if(View==null){
                this.FlowStatus.Text="制御文の近くにカーソルを置いてください。";
            }else{
                this.FlowStatus.Text="制御フロー · ノードを選んでコードへ移動";
            }
            if(View==null){return;}
            this.FlowNodes.Children.Add(this.FlowButton(View.Entry,Source,true));
            var Paths=View.Paths.ToArray();
            if(View.Fork&&Paths.Length>=2){
                this.ShowBranches(Paths.Take(2),Source);
                foreach(var Target in Paths.Skip(2)){this.FlowNodes.Children.Add(this.FlowButton(Target,Source,false));}
            }else{
                foreach(var Target in Paths){this.FlowNodes.Children.Add(this.FlowButton(Target,Source,false));}
            }
        }catch(OperationCanceledException){}catch(Exception Error){this.FlowStatus.Text=Error.GetBaseException().Message;}finally{if(this.FlowPending==Pending){this.FlowPending=null;}}
    }
    private void ShowBranches(IEnumerable<FlowTarget>Paths,string Source){
        var Stroke=new SolidColorBrush(Color.FromArgb(255,117,194,244));
        var Connectors=new Grid{Height=15};
        for(int Column=0;Column<4;Column++){Connectors.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});}
        var Join=new Border{Width=1,Height=7,Background=Stroke,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Center};
        Grid.SetColumnSpan(Join,4);
        Connectors.Children.Add(Join);
        var Fork=new Border{Height=8,VerticalAlignment=VerticalAlignment.Bottom,BorderBrush=Stroke,BorderThickness=new Thickness(1,1,1,0)};
        Grid.SetColumn(Fork,1);
        Grid.SetColumnSpan(Fork,2);
        Connectors.Children.Add(Fork);
        this.FlowNodes.Children.Add(Connectors);
        var Row=new Grid{ColumnSpacing=8};
        foreach(var Target in Paths){
            var Button=this.FlowButton(Target,Source,false);
            Button.Margin=new Thickness();
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Grid.SetColumn(Button,Row.Children.Count);
            Row.Children.Add(Button);
        }
        this.FlowNodes.Children.Add(Row);
    }
    private Button FlowButton(FlowTarget Target,string Source,bool Entry){
        string 選んだ値;
        if(Entry){
            選んだ値="◇  ";
        }else{
            選んだ値="↳  ";
        }
        var Label=new TextBlock{
            Text=選んだ値+Target.Label,TextWrapping=TextWrapping.Wrap,
            MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis,
        };
        double 選んだ値2;
        if(Entry){
            選んだ値2=0;
        }else{
            選んだ値2=18;
        }
        var 枠の色=Color.FromArgb(255,83,119,145);
        if(Entry){
            枠の色=Color.FromArgb(255,117,194,244);
        }
        var Button=new Button{
            Content=Label,IsEnabled=Target.Span is{Length:>0},
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(選んだ値2,0,0,0),
            BorderBrush=new SolidColorBrush(枠の色),
        };
        AutomationProperties.SetName(Button,Target.Label);
        Button.Click+=(_,_)=>{
            if(this.Code.Text!=Source||Target.Span is not{}Span){return;}
            this.SelectingFlowTarget=true;
            try{
                this.Code.Focus(FocusState.Programmatic);
                this.Code.Select(Span.Start,Span.Length);
            }finally{this.SelectingFlowTarget=false;}
        };
        return Button;
    }
    private static FlowView?FindFlow(SyntaxNode Root,int Position){
        if(Root.FullSpan.IsEmpty){return null;}
        var Token=Root.FindToken(Math.Clamp(Position,0,Root.FullSpan.End-1));
        var Node=Token.Parent?.AncestorsAndSelf().FirstOrDefault(S=>
            S is IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax
                or CommonForEachStatementSyntax or SwitchStatementSyntax or SwitchExpressionSyntax or ConditionalExpressionSyntax);
        if(Node==null){return null;}
        var After=Node.GetLastToken().GetNextToken();
        FlowTarget Next(string Label){
            TextSpan?後ろ=null;
            if(After.RawKind!=0&&!After.Span.IsEmpty){
                後ろ=After.Span;
            }
            return new(Label,後ろ);
        }
        static FlowTarget Body(string Label,StatementSyntax Body)=>new(Label,Body.GetFirstToken().Span);
        static FlowTarget Condition(string Keyword,ExpressionSyntax Expression)=>new(Keyword+" "+Expression,Expression.Span);
        FlowView Loop(FlowTarget Test,StatementSyntax BodyNode,string Enter,string Exit)=>new(Test,
            [Body(Enter,BodyNode),new("反復 ↺ 判定へ",Test.Span),Next(Exit)]);
        FlowTarget 偽の行き先(IfStatementSyntax If){
            if(If.Else is{}Else){
                return Body("false · else の本体",Else.Statement);
            }else{
                return Next("false · if の次へ");
            }
        }
        IEnumerable<FlowTarget>一致しないときの行き先(SwitchStatementSyntax Switch){
            if(Switch.Sections.Any(S=>S.Labels.Any(L=>L is DefaultSwitchLabelSyntax))){
                return[];
            }else{
                return[Next("一致なし · switch の次へ")];
            }
        }
        static string 腕の条件(SwitchExpressionArmSyntax Arm){
            if(Arm.WhenClause is{}When){
                return" "+When;
            }else{
                return"";
            }
        }
        return Node switch{
            IfStatementSyntax If=>new(Condition("if",If.Condition),
                [Body("true · if の本体",If.Statement),
                    偽の行き先(If)],Fork:true),
            ConditionalExpressionSyntax Conditional=>new(Condition("?:",Conditional.Condition),
                [Condition("true ·",Conditional.WhenTrue),Condition("false ·",Conditional.WhenFalse)],Fork:true),
            WhileStatementSyntax While=>Loop(Condition("while",While.Condition),While.Statement,"true · ループ本体","false · ループの次へ"),
            DoStatementSyntax Do=>new(new("do · 最初に本体",Do.DoKeyword.Span),
                [Body("本体",Do.Statement),Condition("while",Do.Condition),Body("true ↺ 本体へ",Do.Statement),Next("false · ループの次へ")]),
            ForStatementSyntax For when For.Condition is{}Test=>Loop(Condition("for",Test),For.Statement,"true · ループ本体","false · ループの次へ"),
            ForStatementSyntax For=>new(new("for · 条件式なし",For.ForKeyword.Span),
                [Body("ループ本体",For.Statement),new("反復 ↺ 本体へ",For.Statement.GetFirstToken().Span)]),
            CommonForEachStatementSyntax Each=>new(Condition("foreach",Each.Expression),
                [Body("次の要素あり · ループ本体",Each.Statement),Next("要素なし · ループの次へ"),
                    new("反復 ↺ 次の要素を確認",Each.Expression.Span)],Fork:true),
            SwitchStatementSyntax Switch=>new(Condition("switch",Switch.Expression),
                Switch.Sections.SelectMany(S=>S.Labels.Select(L=>new FlowTarget(L.ToString(),L.Span)))
                    .Concat(一致しないときの行き先(Switch)),
                Fork:Switch.Sections.Sum(S=>S.Labels.Count)==2&&Switch.Sections.Any(S=>S.Labels.Any(L=>L is DefaultSwitchLabelSyntax))),
            SwitchExpressionSyntax Switch=>new(Condition("switch",Switch.GoverningExpression),
                Switch.Arms.Select(Arm=>new FlowTarget(Arm.Pattern+腕の条件(Arm)+" → "+Arm.Expression,Arm.Expression.Span)),
                Fork:Switch.Arms.Count==2),
            _=>null,
        };
    }
}
