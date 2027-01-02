using AIGameEngine.Authoring;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal sealed partial class BehaviorGraphPane{
    // ---- キー ----

    private static bool Held(VirtualKey Key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(Key)&CoreVirtualKeyStates.Down)!=0;
    /// <summary>文字を書いている間は、その欄に任せる。</summary>
    private bool Press(VirtualKey Key,bool Writing){
        if(Writing||this.Editing is null){return false;}
        if(Held(VirtualKey.Control)){
            switch(Key){
                case VirtualKey.Z:return this.Run(Editing=>{if(Held(VirtualKey.Shift)){Editing.Redo();}else{Editing.Undo();}})||true;
                case VirtualKey.Y:return this.Run(static Editing=>Editing.Redo())||true;
                default:return false;
            }
        }
        switch(Key){
            case VirtualKey.Delete when this.Selected is not null:this.DeleteSelected();return true;
            case VirtualKey.F2 when this.Fields.Count>0:
                this.Fields[0].Box.Focus(FocusState.Keyboard);
                this.Fields[0].Box.SelectAll();
                return true;
            case VirtualKey.Escape when this.Drag is not null:this.CancelDrag();return true;
            case VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right when this.Focused=="card":return this.Walk(Key);
            default:return false;
        }
    }
    /// <summary>上は親、下は最初の子、左右は隣の兄弟へ移る。つないでいないノードと始まりは、横に並ぶ。</summary>
    private bool Walk(VirtualKey Key){
        if(this.Now is not {} Graph||this.Selected is not {} Name){return false;}
        var Parent=Graph.ParentOf(Name);
        if(Key is VirtualKey.Up or VirtualKey.Down){
            string? Next;
            if(Key==VirtualKey.Up){
                Next=Parent?.Name;
            }else{
                Next=Graph.Find(Name)?.Children.FirstOrDefault(this.Cards.ContainsKey);
            }
            if(Next is not null){this.Select(Next,Focus:true);}
            return true;
        }
        var Row=(Parent?.Children??Graph.Nodes.Where(Item=>Graph.ParentOf(Item.Name) is null).Select(static Item=>Item.Name)).Where(this.Cards.ContainsKey).Distinct().ToList();
        int Delta=1;
        if(Key==VirtualKey.Left){Delta=-1;}
        var Index=Row.IndexOf(Name)+Delta;
        if(Index>=0&&Index<Row.Count){this.Select(Row[Index],Focus:true);}
        return true;
    }
    private void DeleteSelected(){
        if(this.Now is not {} Graph||this.Selected is not {} Name){return;}
        var Next=Graph.ParentOf(Name)?.Name;
        this.Fields.Clear();
        if(this.Run(Editing=>Editing.Delete(Graph.FullName,Name))){this.Select(Next,Focus:true);}
    }

    // ---- 引く ----

    private void BeginDrag(Card Item,PointerRoutedEventArgs Args){
        var At=Args.GetCurrentPoint(this.Board);
        if(!At.Properties.IsLeftButtonPressed){return;}
        Args.Handled=true;
        this.Select(Item.Node);
        // 書きかけの欄を確定すると、カードを作り直していることがある。
        if(!this.Cards.TryGetValue(Item.Node,out var Now)){return;}
        Now.Focus(FocusState.Pointer);
        var Linking=Now.Port is not null&&Math.Abs(At.Position.X-(Canvas.GetLeft(Now)+CardWidth/2))<=10&&At.Position.Y>=Canvas.GetTop(Now)+CardHeight-10;
        this.Drag=(Now,At.Position,Linking,Held(VirtualKey.Shift));
        this.Dragged=false;
        Now.CapturePointer(Args.Pointer);
    }
    /// <summary>引いた後の場所。下のノードも一緒に動かす。Shift を押していれば、自分だけ動かす。</summary>
    private Dictionary<string,BehaviorPlace> Dropped(Point At){
        var (Item,From,_,Alone)=this.Drag!.Value;
        var Old=this.Places[Item.Node];
        static int Snap(double Value)=>(int)Math.Round(Value/Grid_)*Grid_;
        var (X,Y)=(Snap(Old.X+(At.X-From.X)/UiScale.Factor)-Old.X,Snap(Old.Y+(At.Y-From.Y)/UiScale.Factor)-Old.Y);
        var Moving=Family(this.Now!,Item.Node).Where(this.Places.ContainsKey).ToArray();
        return Moving.ToDictionary(static Name=>Name,Name=>{
            if(Alone&&Name!=Item.Node){return this.Places[Name];}
            return new BehaviorPlace(this.Places[Name].X+X,this.Places[Name].Y+Y);
        });
    }
    private void MoveDrag(PointerRoutedEventArgs Args){
        if(this.Drag is not {} Drag){return;}
        var At=Args.GetCurrentPoint(this.Board).Position;
        if(!this.Dragged&&Math.Abs(At.X-Drag.From.X)+Math.Abs(At.Y-Drag.From.Y)<DragStart){return;}
        this.Dragged=true;
        Args.Handled=true;
        if(Drag.Linking){
            if(this.Wire is null){
                this.Wire=new(){Stroke=Ui.Brush("UiVioletSoft"),StrokeThickness=2,IsHitTestVisible=false,X1=Canvas.GetLeft(Drag.Card)+CardWidth/2,Y1=Canvas.GetTop(Drag.Card)+CardHeight};
                this.Board.Children.Add(this.Wire);
            }
            (this.Wire.X2,this.Wire.Y2)=(At.X,At.Y);
            return;
        }
        var Next=new Dictionary<string,BehaviorPlace>(this.Places);
        foreach(var (Name,Place) in this.Dropped(At)){Next[Name]=Place;}
        this.DrawWires(Next);
        this.Place(Next);
    }
    private void EndDrag(PointerRoutedEventArgs Args){
        if(this.Drag is not {} Drag){return;}
        var At=Args.GetCurrentPoint(this.Board).Position;
        Dictionary<string,BehaviorPlace>? Moves=null;
        if(this.Dragged&&!Drag.Linking){Moves=this.Dropped(At);}
        var Dragged=this.Dragged;
        this.Drag=null;
        this.ClearDrag();
        Drag.Card.ReleasePointerCapture(Args.Pointer);
        Args.Handled=true;
        if(!Dragged){return;}
        if(Moves is not null){
            this.Run(Editing=>Editing.Move(this.Graph!,Moves));
            return;
        }
        var Target=this.Cards.Values.LastOrDefault(Item=>At.X>=Canvas.GetLeft(Item)&&At.X<Canvas.GetLeft(Item)+CardWidth&&At.Y>=Canvas.GetTop(Item)&&At.Y<Canvas.GetTop(Item)+CardHeight);
        if(Target is null){this.Say(T("つなぐ相手のノードの上で離してください。","Release over the node to connect to.","Suelta sobre el nodo a conectar.","请在要连接的节点上松开。","연결할 노드 위에서 놓으세요."));return;}
        this.Run(Editing=>Editing.Connect(this.Graph!,Drag.Card.Node,Target.Node));
    }
    private void CancelDrag(){
        if(this.Drag is null){return;}
        this.Drag=null;
        this.ClearDrag();
        this.DrawWires(this.Places);
        this.Place(this.Places);
    }
    private void ClearDrag(){
        this.Dragged=false;
        if(this.Wire is not null){this.Board.Children.Remove(this.Wire);}
        this.Wire=null;
    }

    // ---- 実行中のノード ----

    /// <summary>動いているゲームの様子を見せる。空なら、印を消す。</summary>
    internal void ShowRunning(IReadOnlyList<BehaviorWatched> Watched){
        this.Watched=Watched;
        this.MarkRunning();
    }
    private void MarkRunning(){
        var Mine=this.Watched.Where(Item=>Item.Graph==this.Graph).ToArray();
        var Names=Mine.Select(static Item=>Item.Entity).ToArray();
        this.Filling=true;
        if(!Names.SequenceEqual(this.Entities.ItemsSource as string[]??[])){this.Entities.ItemsSource=Names;}
        // 見ていた物が消えたら、残っている最初の物を見る。
        if(!Names.Contains(this.Entity)){this.Entity=Names.FirstOrDefault();}
        this.Entities.SelectedItem=this.Entity;
        if(Names.Length==0){this.Entities.Visibility=Visibility.Collapsed;}
        else{this.Entities.Visibility=Visibility.Visible;}
        this.Filling=false;
        var Running=Mine.FirstOrDefault(Item=>Item.Entity==this.Entity)?.Running.ToHashSet()??[];
        var Graph=this.Now;
        foreach(var (Name,Item) in this.Cards){
            var IsRunning=Running.Contains(Name);
            var Wrong=Graph?.Find(Name)?.HasError==true;
            if(IsRunning){Item.Running.Visibility=Visibility.Visible;}
            else{Item.Running.Visibility=Visibility.Collapsed;}
            string BackgroundKey="UiCell";
            if(Name==this.Selected){BackgroundKey="UiVioletDim";}
            Item.Frame.Background=Ui.Brush(BackgroundKey);
            string BorderKey="UiHover";
            if(IsRunning){BorderKey="UiWarn";}
            else if(Wrong){BorderKey="UiError";}
            else if(Name==this.Selected){BorderKey="UiViolet";}
            Item.Frame.BorderBrush=Ui.Brush(BorderKey);
            double BorderWidth=1;
            if(IsRunning){BorderWidth=2;}
            Item.Frame.BorderThickness=new Thickness(BorderWidth);
            string Suffix="";
            if(IsRunning){Suffix=T(" 実行中"," running"," en ejecución"," 执行中"," 실행 중");}
            AutomationProperties.SetName(Item,Item.Label+Suffix);
        }
    }
}
