using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private sealed record FlowTarget(string Label,TextSpan? Span);
    private sealed record FlowView(FlowTarget Entry,IEnumerable<FlowTarget> Paths,bool Fork=false);
    private CancellationTokenSource? FlowPending;
    private bool SelectingFlowTarget;
    private string? FlowSource;
    private SyntaxNode? FlowRoot;

    private void ToggleFlow(object Sender,RoutedEventArgs Args){
        if(this.FlowToggle?.IsChecked==true&&this.DependencyToggle?.IsChecked==true){this.DependencyToggle.IsChecked=false;}
        this.RefreshFlow();
    }
    private void CloseFlow(object Sender,RoutedEventArgs Args){
        if(this.FlowToggle!=null){this.FlowToggle.IsChecked=false;}
    }
    private void FlowSelectionChanged(object Sender,RoutedEventArgs Args){
        if(!this.SelectingFlowTarget){this.RefreshFlow();}
    }

    private async void RefreshFlow(){
        this.FlowPending?.Cancel();
        if(this.FlowPanel==null||this.FlowToggle==null){return;}
        var Visible=this.CanAnalyze&&this.FlowToggle.IsChecked==true;
        this.FlowPanel.Visibility=Visible?Visibility.Visible:Visibility.Collapsed;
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
                this.FlowStatus.Text=T("制御フローを解析しています…","Analyzing control flow…","Analizando el flujo de control…","正在分析控制流…","제어 흐름을 분석하는 중…");
                await Task.Delay(100,Pending.Token);
                Root=await Task.Run(()=>CSharpSyntaxTree.ParseText(Source,cancellationToken:Pending.Token).GetRoot(Pending.Token),Pending.Token);
            }
            if(Pending.IsCancellationRequested||this.Current!=Document||this.Code.Text!=Source){return;}
            this.FlowRoot=Root;
            this.FlowSource=Source;
            this.FlowNodes.Children.Clear();
            var View=FindFlow(Root,Position);
            if(View==null){
                var Total=CountFlowStatements(Root);
                this.FlowStatus.Text=Total==0
                    ?T("このファイルには制御文（if / for / while / switch 等）がありません。","This file has no control statements (if / for / while / switch etc.).","Este archivo no tiene sentencias de control (if / for / while / switch, etc.).","此文件没有控制语句（if / for / while / switch 等）。","이 파일에는 제어문(if / for / while / switch 등)이 없습니다.")
                    :T($"制御文の近くにカーソルを置いてください（このファイルに {Total} 件）。",$"Place the cursor near a control statement ({Total} in this file).",$"Coloca el cursor junto a una sentencia de control ({Total} en este archivo).",$"请将光标放到控制语句附近（本文件有 {Total} 处）。",$"제어문 근처에 커서를 두세요(이 파일에 {Total}개).");
                return;
            }
            this.FlowStatus.Text=T("制御フロー · ノードを選んでコードへ移動","Control flow · select a node to go to code","Flujo de control · elige un nodo para ir al código","控制流 · 选择节点跳转到代码","제어 흐름 · 노드를 선택해 코드로 이동");
            this.FlowNodes.Children.Add(this.FlowButton(View.Entry,Source,true));
            var Paths=View.Paths.ToArray();
            if(View.Fork&&Paths.Length>=2){
                this.ShowBranches(Paths.Take(2),Source);
                foreach(var Target in Paths.Skip(2)){this.FlowNodes.Children.Add(this.FlowButton(Target,Source,false));}
            }else{
                foreach(var Target in Paths){this.FlowNodes.Children.Add(this.FlowButton(Target,Source,false));}
            }
        }catch(OperationCanceledException){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.FlowStatus.Text=Error.GetBaseException().Message;}
        finally{if(this.FlowPending==Pending){this.FlowPending=null;}}
    }

    private void ShowBranches(IEnumerable<FlowTarget> Paths,string Source){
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

        var Row=new Grid{ColumnSpacing=2};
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
        var Label=new TextBlock{
            Text=(Entry?"◇  ":"↳  ")+Target.Label,TextWrapping=TextWrapping.Wrap,
            MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis,
        };
        var Button=new Button{
            Content=Label,IsEnabled=Target.Span is {Length:>0},
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(Entry?0:18,0,0,0),
            BorderBrush=new SolidColorBrush(Entry?Color.FromArgb(255,117,194,244):Color.FromArgb(255,83,119,145)),
        };
        AutomationProperties.SetName(Button,Target.Label);
        Button.Click+=(_,_)=>{
            if(this.Code.Text!=Source||Target.Span is not {} Span){return;}
            this.SelectingFlowTarget=true;
            try{
                this.Code.Focus(FocusState.Programmatic);
                this.Code.Select(Span.Start,Span.Length);
            }finally{this.SelectingFlowTarget=false;}
        };
        return Button;
    }

    private static int CountFlowStatements(SyntaxNode Root)=>Root.DescendantNodes().Count(S=>
        S is IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax
            or CommonForEachStatementSyntax or SwitchStatementSyntax or SwitchExpressionSyntax or ConditionalExpressionSyntax);

    private static FlowView? FindFlow(SyntaxNode Root,int Position){
        if(Root.FullSpan.IsEmpty){return null;}
        var Token=Root.FindToken(Math.Clamp(Position,0,Root.FullSpan.End-1));
        var Node=Token.Parent?.AncestorsAndSelf().FirstOrDefault(S=>
            S is IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax
                or CommonForEachStatementSyntax or SwitchStatementSyntax or SwitchExpressionSyntax or ConditionalExpressionSyntax);
        if(Node==null){return null;}
        var After=Node.GetLastToken().GetNextToken();
        FlowTarget Next(string Label)=>new(Label,After.RawKind!=0&&!After.Span.IsEmpty?After.Span:null);
        static FlowTarget Body(string Label,StatementSyntax Body)=>new(Label,Body.GetFirstToken().Span);
        static FlowTarget Condition(string Keyword,ExpressionSyntax Expression)=>new(Keyword+" "+Expression,Expression.Span);
        FlowView Loop(FlowTarget Test,StatementSyntax BodyNode,string Enter,string Exit)=>new(Test,
            [Body(Enter,BodyNode),new(T("反復 ↺ 判定へ","Repeat ↺ to condition","Repetir ↺ a la condición","重复 ↺ 回到判断","반복 ↺ 판정으로"),Test.Span),Next(Exit)]);
        return Node switch{
            IfStatementSyntax If=>new(Condition("if",If.Condition),
                [Body(T("true · if の本体","true · if body","true · cuerpo del if","true · if 主体","true · if 본문"),If.Statement),
                    If.Else is {} Else?Body(T("false · else の本体","false · else body","false · cuerpo del else","false · else 主体","false · else 본문"),Else.Statement):Next(T("false · if の次へ","false · after if","false · después del if","false · 到 if 之后","false · if 다음으로"))],Fork:true),
            ConditionalExpressionSyntax Conditional=>new(Condition("?:",Conditional.Condition),
                [Condition("true ·",Conditional.WhenTrue),Condition("false ·",Conditional.WhenFalse)],Fork:true),
            WhileStatementSyntax While=>Loop(Condition("while",While.Condition),While.Statement,T("true · ループ本体","true · loop body","true · cuerpo del bucle","true · 循环体","true · 루프 본문"),T("false · ループの次へ","false · after loop","false · después del bucle","false · 到循环之后","false · 루프 다음으로")),
            DoStatementSyntax Do=>new(new(T("do · 最初に本体","do · body first","do · primero el cuerpo","do · 先执行主体","do · 먼저 본문"),Do.DoKeyword.Span),
                [Body(T("本体","Body","Cuerpo","主体","본문"),Do.Statement),Condition("while",Do.Condition),Body(T("true ↺ 本体へ","true ↺ to body","true ↺ al cuerpo","true ↺ 回到主体","true ↺ 본문으로"),Do.Statement),Next(T("false · ループの次へ","false · after loop","false · después del bucle","false · 到循环之后","false · 루프 다음으로"))]),
            ForStatementSyntax For when For.Condition is {} Test=>Loop(Condition("for",Test),For.Statement,T("true · ループ本体","true · loop body","true · cuerpo del bucle","true · 循环体","true · 루프 본문"),T("false · ループの次へ","false · after loop","false · después del bucle","false · 到循环之后","false · 루프 다음으로")),
            ForStatementSyntax For=>new(new(T("for · 条件式なし","for · no condition","for · sin condición","for · 无条件","for · 조건식 없음"),For.ForKeyword.Span),
                [Body(T("ループ本体","Loop body","Cuerpo del bucle","循环体","루프 본문"),For.Statement),new(T("反復 ↺ 本体へ","Repeat ↺ to body","Repetir ↺ al cuerpo","重复 ↺ 回到主体","반복 ↺ 본문으로"),For.Statement.GetFirstToken().Span)]),
            CommonForEachStatementSyntax Each=>new(Condition("foreach",Each.Expression),
                [Body(T("次の要素あり · ループ本体","More items · loop body","Hay más · cuerpo del bucle","有下一个元素 · 循环体","다음 요소 있음 · 루프 본문"),Each.Statement),Next(T("要素なし · ループの次へ","No more · after loop","Sin más · después del bucle","无元素 · 到循环之后","요소 없음 · 루프 다음으로")),
                    new(T("反復 ↺ 次の要素を確認","Repeat ↺ check next item","Repetir ↺ siguiente elemento","重复 ↺ 检查下一个元素","반복 ↺ 다음 요소 확인"),Each.Expression.Span)],Fork:true),
            SwitchStatementSyntax Switch=>new(Condition("switch",Switch.Expression),
                Switch.Sections.SelectMany(S=>S.Labels.Select(L=>new FlowTarget(L.ToString(),L.Span)))
                    .Concat(Switch.Sections.Any(S=>S.Labels.Any(L=>L is DefaultSwitchLabelSyntax))?[]:[Next(T("一致なし · switch の次へ","No match · after switch","Sin coincidencia · después del switch","无匹配 · 到 switch 之后","일치 없음 · switch 다음으로"))]),
                Fork:Switch.Sections.Sum(S=>S.Labels.Count)==2&&Switch.Sections.Any(S=>S.Labels.Any(L=>L is DefaultSwitchLabelSyntax))),
            SwitchExpressionSyntax Switch=>new(Condition("switch",Switch.GoverningExpression),
                Switch.Arms.Select(Arm=>new FlowTarget(Arm.Pattern+(Arm.WhenClause is {} When?" "+When:"")+" → "+Arm.Expression,Arm.Expression.Span)),
                Fork:Switch.Arms.Count==2),
            _=>null,
        };
    }
}
