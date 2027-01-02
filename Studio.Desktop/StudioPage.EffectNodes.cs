using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Path=Microsoft.UI.Xaml.Shapes.Path;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>ブロックの入力 1 つの、ノードの図。左から右へ値が流れ、右端がブロックへ入る。</summary>
public sealed partial class StudioPage{
    /// <summary>選んでいるノードの番号。答えに近い順。</summary>
    private int NodeChosen;
    private string NodePlace="";

    /// <param name="Place">「段の名前/上からの番号:入力の番号」。<see cref="BlockCard"/> が付ける。</param>
    private static (EffectDocument Effect,EffectInput Input)?FindInput(IReadOnlyList<EffectDocument>Effects,string EffectName,string Place){
        var Colon=Place.LastIndexOf(':');
        var Steps=Place[..Colon].Split('/');
        if(Effects.FirstOrDefault(Item=>Item.Name==EffectName) is not {} Effect||Effect.Columns.FirstOrDefault(Item=>Item.Name==Steps[0]) is not {} Stage){return null;}
        var Blocks=Stage.Blocks;
        for(var Index=1;;Index+=2){
            if(Blocks.ElementAtOrDefault(int.Parse(Steps[Index])) is not {} Block){return null;}
            if(Index+1==Steps.Length){
                if(Block.Inputs.ElementAtOrDefault(int.Parse(Place[(Colon+1)..])) is not {} Input){return null;}
                return (Effect,Input);
            }
            if(Block.Children.ElementAtOrDefault(int.Parse(Steps[Index+1])) is not {} Branch){return null;}
            Blocks=Branch.Blocks;
        }
    }
    private void OpenNodes(string EffectName,string Place){
        if(this.NodePlace!=EffectName+"·"+Place){
            this.NodePlace=EffectName+"·"+Place;
            this.NodeChosen=0;
        }
        this.ReopenTool=()=>this.ShowNodes(EffectName,Place);
        this.ShowNodes(EffectName,Place);
    }
    private bool ShowNodes(string EffectName,string Place){
        if(FindInput(this.Effects,EffectName,Place) is not var (Effect,Input)){return false;}
        var Graph=EffectGraph.Read(Input.Text);
        var Nodes=Graph.Nodes;
        this.NodeChosen=Math.Min(this.NodeChosen,Nodes.Count-1);
        var Chosen=Nodes[this.NodeChosen];
        void Change(Action Edit)=>this.EditEffect(()=>{
            Edit();
            return Effect.Replace(Input.Span,Graph.Write());
        });
        var Rows=new StackPanel{Spacing=UiScale.Gap};
        Rows.Children.Add(this.ToolHead("flow",Place[..Place.IndexOf('/')]+" · "+Input.Name));
        Rows.Children.Add(new ScrollViewer{
            Content=this.NodeCanvas(Input.Name,Nodes,Chosen),HorizontalContentAlignment=HorizontalAlignment.Left,MaxHeight=UiScale.Size(230),HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        });

        // 選んだノードへの操作。
        var Tools=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var Width in new[]{new GridLength(1,GridUnitType.Star),new GridLength(1,GridUnitType.Star),GridLength.Auto}){Tools.ColumnDefinitions.Add(new(){Width=Width});}
        if(Chosen.Kind is EffectNodeKind.Constant or EffectNodeKind.Value or EffectNodeKind.Code){
            var Box=new TextBox{Text=Chosen.Text,Background=Ui.Brush("UiCell"),IsSpellCheckEnabled=false,FontFamily=this.Code.FontFamily};
            AutomationProperties.SetName(Box,T("選んだノードの値","Selected node value","Valor del nodo elegido","所选节点的值","선택한 노드 값"));
            void Commit(){
                if(Box.Text==Chosen.Text||this.BlocksTool.Visibility!=Visibility.Visible){return;}
                Change(()=>Graph.Replace(Chosen,EffectGraph.Read(Box.Text).Root));
            }
            Box.KeyDown+=(_,Args)=>{
                if(Args.Key!=VirtualKey.Enter){return;}
                Args.Handled=true;
                Commit();
            };
            Box.LostFocus+=(_,_)=>Commit();
            Tools.Children.Add(Box);
        }
        var Labels=EffectGraph.Functions.Select(static Item=>Item.Label).ToArray();
        var After=new ComboBox{ItemsSource=Labels,PlaceholderText=T("後ろにノードをはさむ","Insert node after","Insertar nodo detrás","在后面插入节点","뒤에 노드 끼우기"),HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(After,T("後ろにノードをはさむ","Insert node after","Insertar nodo detrás","在后面插入节点","뒤에 노드 끼우기"));
        After.SelectionChanged+=(_,_)=>{
            if(After.SelectedIndex>=0){Change(()=>Graph.Replace(Chosen,EffectGraph.Create(EffectGraph.Functions[After.SelectedIndex]),true));}
        };
        Grid.SetColumn(After,1);
        Tools.Children.Add(After);
        var Remove=Ui.Button("close",T("ノードを消す","Delete node","Borrar nodo","删除节点","노드 삭제"),()=>Change(()=>Graph.Remove(Chosen)));
        Grid.SetColumn(Remove,2);
        Tools.Children.Add(Remove);
        Rows.Children.Add(Tools);
        Rows.Children.Add(this.ValueNames(Effect,Name=>Change(()=>Graph.Replace(Chosen,new(EffectNodeKind.Value,Name)))));
        this.BlocksTool.Child=Rows;
        this.BlocksTool.Visibility=Visibility.Visible;
        return true;
    }

    /// <summary>つなげられる値。押すと、選んだノードと入れ替わる。</summary>
    private ScrollViewer ValueNames(EffectDocument Effect,Action<string>Pick){
        var Stage=Effect.Columns.First(Item=>this.NodePlace.StartsWith(Effect.Name+"·"+Item.Name+"/",StringComparison.Ordinal));
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Name in Effect.NamesIn(Stage)){Row.Children.Add(Ui.Button("field",Name,()=>Pick(Name)));}
        return new(){Content=Row,HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollMode=ScrollMode.Disabled};
    }

    private Canvas NodeCanvas(string Target,IReadOnlyList<EffectNode>Nodes,EffectNode Chosen){
        var (Width,Step,Line)=(UiScale.Size(132),UiScale.Size(164),UiScale.Row+4);
        // 縦の場所は、葉の行と、入力の数の多い方で決める。
        var Tall=Nodes.Max(static Item=>Math.Max(1,Item.Inputs.Count))*Line+Line;
        var Pitch=Nodes.Where(static Item=>Item.Inputs.Count>0).Select(static Item=>Item.Inputs.Count).DefaultIfEmpty(1).Max()>3?Tall/2:Line*2;
        var Canvas=new Canvas{HorizontalAlignment=HorizontalAlignment.Left,Width=(Nodes.Max(static Item=>Item.Column)+1)*Step+Width,Height=(Nodes.Max(static Item=>Item.Row)+1)*Pitch+Tall,Background=Ui.Brush("UiVoid")};
        Point Place(EffectNode Node)=>new(4+Node.Column*Step,4+Node.Row*Pitch);
        void Wire(Point From,Point To){
            var Middle=(From.X+To.X)/2;
            var Figure=new PathFigure{StartPoint=From};
            Figure.Segments.Add(new BezierSegment{Point1=new(Middle,From.Y),Point2=new(Middle,To.Y),Point3=To});
            var Shape=new PathGeometry();
            Shape.Figures.Add(Figure);
            Canvas.Children.Add(new Path{Data=Shape,Stroke=Ui.Brush("UiVioletSoft"),StrokeThickness=1.5,IsHitTestVisible=false});
        }
        foreach(var Node in Nodes){
            for(var Index=0;Index<Node.Inputs.Count;Index++){
                var (From,To)=(Place(Node.Inputs[Index]),Place(Node));
                Wire(new(From.X+Width,From.Y+Line/2),new(To.X,To.Y+Line*(Index+1.5)));
            }
        }
        var Answer=Place(Nodes[0]);
        Wire(new(Answer.X+Width,Answer.Y+Line/2),new(Answer.X+Step,Answer.Y+Line/2));
        var Goal=new Border{Child=Ui.Line("goto",Target),Background=Ui.Brush("UiPanel"),Height=Line,Padding=new Thickness(1)};
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(Goal,Answer.X+Step);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(Goal,Answer.Y);
        Canvas.Children.Add(Goal);
        for(var Number=0;Number<Nodes.Count;Number++){
            var (Node,Order)=(Nodes[Number],Number);
            var Body=new StackPanel();
            var Icon=Node.Kind switch{EffectNodeKind.Constant=>"number",EffectNodeKind.Value=>"field",EffectNodeKind.Code=>"code",_=>"method"};
            var Label=EffectGraph.Functions.FirstOrDefault(Item=>Item.Text==Node.Text&&Item.Inputs.Length==Node.Inputs.Count)?.Label??Node.Text;
            var Head=Ui.Line(Icon,Label);
            Head.Height=Line;
            Body.Children.Add(Head);
            for(var Index=0;Index<Node.Inputs.Count;Index++){Body.Children.Add(new TextBlock{Text=Node.InputName(Index),Height=Line,Foreground=Ui.Brush("UiSub"),Margin=new Thickness(4,0,0,0)});}
            var (Fill,Edge)=("UiCell","UiVioletDim");
            if(ReferenceEquals(Node,Chosen)){(Fill,Edge)=("UiVioletDim","UiFocus");}
            var Card=new Button{Content=Body,Width=Width,Padding=new Thickness(1),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top,Background=Ui.Brush(Fill),BorderBrush=Ui.Brush(Edge),BorderThickness=new Thickness(1)};
            AutomationProperties.SetName(Card,T("図の ","Graph ","Diagrama ","图 ","그림 ")+Order+" · "+Node.Text);
            Card.Click+=(_,_)=>{
                this.NodeChosen=Order;
                this.ReopenTool?.Invoke();
            };
            var Corner=Place(Node);
            Microsoft.UI.Xaml.Controls.Canvas.SetLeft(Card,Corner.X);
            Microsoft.UI.Xaml.Controls.Canvas.SetTop(Card,Corner.Y);
            Canvas.Children.Add(Card);
        }
        return Canvas;
    }
}
