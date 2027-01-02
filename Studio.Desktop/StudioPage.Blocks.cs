using AIGameEngine.Authoring;
using Microsoft.CodeAnalysis.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 効果の「ブロック」の画面。段を左から右へ、段の中の文を上から下へ並べる。
/// 正本はコード欄の文字なので、直すたびにコード欄を書き換え、そこから図を作り直す。
/// </summary>
public sealed partial class StudioPage{
    /// <summary>今の図の元になった文字と、読んだ結果。</summary>
    private string? BlocksSource;
    private IReadOnlyList<EffectDocument>Effects=[];
    /// <summary>下の段で開いている物。図を作り直しても、同じ物を開いたままにする。</summary>
    private Func<bool>?ReopenTool;

    private void ToggleBlocks(object Sender,RoutedEventArgs Args)=>this.RefreshBlocks();

    private void RefreshBlocks(){
        if(this.BlocksPanel==null||this.BlocksToggle==null){return;}
        // 改行を 1 文字にそろえる。保存するときに、元のファイルの改行へ戻る。
        var Source=this.Code.Text.ReplaceLineEndings("\n");
        var CanShow=this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true&&Source.Contains("[Effect",StringComparison.Ordinal);
        this.BlocksToggle.Visibility=ShownIf(CanShow);
        var Visible=CanShow&&this.BlocksToggle.IsChecked==true;
        this.BlocksPanel.Visibility=ShownIf(Visible);
        if(this.CodeEditorHost!=null&&this.GraphDock!=null){
            if(Visible&&this.GraphDock.Visibility==Visibility.Visible){this.GraphDock.Visibility=Visibility.Collapsed;this.GraphTab.IsChecked=false;}
            this.CodeEditorHost.Visibility=Visible||this.GraphDock.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            if(this.CodeTextTab!=null){this.CodeTextTab.IsChecked=!Visible&&this.GraphDock.Visibility!=Visibility.Visible;}
        }
        if(!Visible){
            this.BlocksSource=null;
            this.CloseBlocksTool();
            return;
        }
        if(this.BlocksSource==Source){return;}
        this.BlocksSource=Source;
        this.Effects=EffectDocument.Read(Source);
        var Mistakes=this.Effects.Any(static Item=>Item.HasMistakes);
        this.BlocksColumns.Children.Clear();
        foreach(var Effect in this.Effects){
            this.BlocksColumns.Children.Add(this.ValuesColumn(Effect));
            for(var Index=0;Index<Effect.Columns.Count;Index++){this.BlocksColumns.Children.Add(this.StageColumn(Effect,Index));}
        }
        this.SayBlocks("");
        if(Mistakes){
            this.SayBlocks(T("コードに書き間違いがあります。コードを直すと、図でも直せるようになります。","The code has a mistake. Fix the code and you can edit it in the graph again.","El código tiene un error. Corrígelo y podrás editarlo también en el grafo.","代码有书写错误。修正代码后即可在图中编辑。","코드에 잘못 쓴 곳이 있습니다. 코드를 고치면 그래프에서도 고칠 수 있습니다."));
            this.CloseBlocksTool();
        }else if(this.ReopenTool?.Invoke()==false){
            this.CloseBlocksTool();
        }
        foreach(var Column in this.BlocksColumns.Children.OfType<StackPanel>()){Column.IsHitTestVisible=!Mistakes;}
    }
    private static Visibility ShownIf(bool Value){
        if(Value){return Visibility.Visible;}
        return Visibility.Collapsed;
    }
    private void SayBlocks(string Text){
        this.BlocksStatus.Text=Text;
        this.BlocksStatus.Visibility=ShownIf(Text.Length>0);
    }
    private void CloseBlocksTool(){
        this.ReopenTool=null;
        this.BlocksTool.Child=null;
        this.BlocksTool.Visibility=Visibility.Collapsed;
    }

    /// <summary>コードを書き換える。式として読めなければ、理由を見せて何も変えない。</summary>
    private bool EditEffect(Func<string>Make){
        try{
            this.Code.Text=Make();
            // 元と同じ文字になったときは、知らせが来ない。
            this.RefreshBlocks();
            return true;
        }catch(Exception Error) when(Error is FormatException or InvalidOperationException){
            this.SayBlocks(Error.Message);
            return false;
        }
    }

    private static StackPanel Column(string Icon,string Title,string Note){
        var Made=new StackPanel{Spacing=UiScale.Gap,Width=UiScale.Size(236),VerticalAlignment=VerticalAlignment.Top};
        var Head=Ui.Line(Icon,Title,Note,Ui.Brush("UiVioletSoft"));
        Head.Background=Ui.Brush("UiPanel");
        AutomationProperties.SetName(Made,Title);
        Made.Children.Add(Head);
        return Made;
    }
    private StackPanel ValuesColumn(EffectDocument Effect){
        var Made=Column("sliders",Effect.Name,T("値","Values","Valores","值","값"));
        foreach(var Value in Effect.Values){
            var Row=this.InputRow(Value.Name,Value.Default,Text=>Effect.SetDefault(Value,Text),T("値 · ","Value · ","Valor · ","值 · ","값 · ")+Effect.Name+" · "+Value.Name,null);
            var Tip=Value.Type;
            if(Value.Note.Length>0){Tip+="\n"+Value.Note;}
            ToolTipService.SetToolTip(Row,Tip);
            Made.Children.Add(Row);
        }
        return Made;
    }
    private StackPanel StageColumn(EffectDocument Effect,int Index){
        var Stage=Effect.Columns[Index];
        var (Icon,Kind)=Stage.Kind switch{
            EffectStageKind.Birth=>("plus",T("生まれる","Birth","Nacer","生成","생성")),EffectStageKind.Grid=>("cube",T("格子","Grid","Rejilla","网格","격자")),EffectStageKind.Draw=>("eye",T("描く","Draw","Dibujar","绘制","그리기")),_=>("motion",T("動く","Move","Mover","运动","움직임")),
        };
        if(Stage.Note.Length>0){Kind+=" · "+Stage.Note;}
        var Made=Column(Icon,Stage.Name,Kind);
        for(var Row=0;Row<Stage.Blocks.Count;Row++){
            var (Before,After)=((EffectBlock?)null,(EffectBlock?)null);
            if(Row>0){Before=Stage.Blocks[Row-1];}
            if(Row+1<Stage.Blocks.Count){After=Stage.Blocks[Row+1];}
            Made.Children.Add(this.BlockCard(Effect,Stage.Blocks[Row],Before,After,Stage.End>=0,Stage.Name+"/"+Row));
        }
        if(Stage.End>=0&&Stage.Kind!=EffectStageKind.Draw){
            Made.Children.Add(Ui.Button("plus",T("部品を足す","Add part","Añadir pieza","添加部件","부품 추가"),()=>this.OpenEffectParts(Effect.Name,Stage.Name)));
        }
        return Made;
    }

    /// <summary>ブロック 1 つ。</summary>
    /// <param name="Place">段の名前と、上からの番号。図を作り直した後に、同じ入力を見つけるのに使う。</param>
    private FrameworkElement BlockCard(EffectDocument Effect,EffectBlock Block,EffectBlock?Before,EffectBlock?After,bool CanChange,string Place){
        var Body=new StackPanel{Spacing=UiScale.Gap};
        var Card=new Border{Child=Body,Background=Ui.Brush("UiPanel"),BorderBrush=Ui.Brush("UiVioletDim"),BorderThickness=new Thickness(2,0,0,0),Padding=new Thickness(1)};
        AutomationProperties.SetName(Card,T("ブロック · ","Block · ","Bloque · ","积木 · ","블록 · ")+Place+" · "+Block.Title);
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var Icon="method";
        if(Block.IsCode){Icon="code";}else if(Block.Children.Count>0){Icon="flow";}
        Head.Children.Add(Ui.Line(Icon,Block.Title));
        void Act(string Picture,string Name,Action Click){
            var Button=Ui.IconButton(Picture,Name+" · "+Place,Click);
            Grid.SetColumn(Button,Head.ColumnDefinitions.Count);
            Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Head.Children.Add(Button);
        }
        if(CanChange){
            if(Before!=null){Act("back",T("前へ","Move earlier","Antes","前移","앞으로"),()=>this.EditEffect(()=>Effect.Swap(Before,Block)));}
            if(After!=null){Act("forward",T("後ろへ","Move later","Después","后移","뒤로"),()=>this.EditEffect(()=>Effect.Swap(Block,After)));}
            Act("close",T("消す","Delete","Borrar","删除","삭제"),()=>this.EditEffect(()=>Effect.Remove(Block)));
        }
        Act("code",T("コードを見る","View code","Ver código","查看代码","코드 보기"),()=>this.ShowBlockCode(Block.Span));
        Body.Children.Add(Head);
        if(Block.Note.Length>0){Body.Children.Add(Ui.Text(Block.Note,Quiet:true));}
        for(var Index=0;Index<Block.Inputs.Count;Index++){
            var (Input,Path)=(Block.Inputs[Index],Place+":"+Index);
            Body.Children.Add(this.InputRow(Input.Name,Input.Text,Text=>Effect.Replace(Input.Span,Text),T("入力 · ","Input · ","Entrada · ","输入 · ","입력 · ")+Path,()=>this.OpenNodes(Effect.Name,Path)));
        }
        for(var Index=0;Index<Block.Children.Count;Index++){
            var Branch=Block.Children[Index];
            var Inside=new StackPanel{Spacing=UiScale.Gap,Margin=new Thickness(UiScale.Size(9),0,0,0)};
            Inside.Children.Add(Ui.Text(Branch.Title,Quiet:true));
            for(var Row=0;Row<Branch.Blocks.Count;Row++){Inside.Children.Add(this.BlockCard(Effect,Branch.Blocks[Row],null,null,false,Place+"/"+Index+"/"+Row));}
            Body.Children.Add(Inside);
        }
        return Card;
    }
    private void ShowBlockCode(TextSpan Span){
        this.BlocksToggle.IsChecked=false;
        this.Code.Focus(FocusState.Programmatic);
        var (Start,End)=(this.CodeOffset(Span.Start),this.CodeOffset(Span.End));
        this.Code.Select(Start,End-Start);
    }
    /// <summary>改行を 1 文字にそろえた場所を、コード欄の場所にする。</summary>
    private int CodeOffset(int Offset){
        var Text=this.Code.Text;
        if(!Text.Contains("\r\n",StringComparison.Ordinal)){return Offset;}
        var Place=0;
        for(var Left=Offset;Left>0;Left--){
            if(Text[Place]=='\r'&&Place+1<Text.Length&&Text[Place+1]=='\n'){Place++;}
            Place++;
        }
        return Place;
    }

    /// <summary>名前と、式を書く欄と、ノードの図を開くボタン。Enter か、欄を離れたときに書き換える。</summary>
    private Grid InputRow(string Name,string Text,Func<string,string>Make,string Path,Action?OpenNodes){
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var Width in new[]{new GridLength(UiScale.Size(76)),new GridLength(1,GridUnitType.Star),GridLength.Auto}){Row.ColumnDefinitions.Add(new(){Width=Width});}
        Row.Children.Add(new TextBlock{Text=Name,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Foreground=Ui.Brush("UiSub")});
        var Box=new TextBox{Text=Text,Background=Ui.Brush("UiCell"),IsSpellCheckEnabled=false,FontFamily=this.Code.FontFamily};
        AutomationProperties.SetName(Box,Path);
        ToolTipService.SetToolTip(Box,Text);
        void Commit(){
            if(Box.Text==Text||this.BlocksPanel.Visibility!=Visibility.Visible){return;}
            this.EditEffect(()=>Make(Box.Text));
        }
        Box.KeyDown+=(_,Args)=>{
            if(Args.Key==VirtualKey.Enter){Commit();}
            else if(Args.Key==VirtualKey.Escape){Box.Text=Text;}
            else{return;}
            Args.Handled=true;
        };
        Box.LostFocus+=(_,_)=>Commit();
        Grid.SetColumn(Box,1);
        Row.Children.Add(Box);
        if(OpenNodes!=null){
            var Button=Ui.IconButton("flow",Path.Replace(T("入力","Input","Entrada","输入","입력"),T("ノード","Node","Nodo","节点","노드"),StringComparison.Ordinal),OpenNodes);
            Grid.SetColumn(Button,2);
            Row.Children.Add(Button);
        }
        return Row;
    }

    /// <summary>足せる部品の一覧。</summary>
    private void OpenEffectParts(string EffectName,string StageName){
        var Rows=new StackPanel{Spacing=UiScale.Gap};
        Rows.Children.Add(this.ToolHead("plus",T($"「{StageName}」に足す",$"Add to “{StageName}”",$"Añadir a «{StageName}»",$"添加到“{StageName}”",$"“{StageName}”에 추가")));
        foreach(var Part in EffectParts.All){
            Rows.Children.Add(Ui.Button("method",Part.Name+T("　","  ","  ","　","  ")+Part.Note,()=>{
                var Effect=this.Effects.First(Item=>Item.Name==EffectName);
                var Stage=Effect.Columns.First(Item=>Item.Name==StageName);
                this.CloseBlocksTool();
                this.EditEffect(()=>Effect.Add(Stage,EffectParts.CodeFor(Part,Stage.Particle,Stage.Frame)));
            }));
        }
        this.BlocksTool.Child=Rows;
        this.BlocksTool.Visibility=Visibility.Visible;
        this.ReopenTool=()=>false;
    }
    private Grid ToolHead(string Icon,string Title){
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Head.Children.Add(Ui.Line(Icon,Title,null,Ui.Brush("UiVioletSoft")));
        var Close=Ui.IconButton("close",T("図の下の欄を閉じる","Close the panel below the graph","Cerrar el panel bajo el grafo","关闭图下方面板","그래프 아래 패널 닫기"),this.CloseBlocksTool);
        Grid.SetColumn(Close,1);
        Head.Children.Add(Close);
        return Head;
    }
}
