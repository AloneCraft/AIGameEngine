using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace AIGameEngine.Studio;

/// <summary>
/// 詳細の欄に並べる 1 つの入力欄。「選んでいる」と「入力中」を分け、選んでいる間は矢印で隣の欄へ移れるようにする。
/// 入力中だけ地を紫にする。
/// </summary>
internal abstract partial class EditCell:Grid {
    private readonly Brush Plain;
    private readonly Border Grip=new(){Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)};
    /// <summary>内部で最後に入れた文字。これと違う文字が来たら、利用者の入力として扱う。</summary>
    private string Shown="";
    protected EditCell(string Name,string? Fill){
        this.Plain=Ui.Brush(Fill??"UiCell");
        this.Background=this.Plain;
        this.Box=new TextBox{IsReadOnly=true,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),IsSpellCheckEnabled=false};
        AutomationProperties.SetName(this.Box,Name);
        this.Children.Add(this.Box);
        this.Children.Add(this.Grip);
        this.Box.TextChanged+=(_,_)=>{
            if(this.Box.Text==this.Shown){return;}
            this.Shown=this.Box.Text;
            this.Typed(this.Box.Text);
        };
        this.Box.LostFocus+=(_,_)=>this.Finish(Keep:true);
        this.Grip.PointerPressed+=(_,Args)=>this.Press(Args);
        this.Grip.PointerMoved+=(_,Args)=>{
            if(Args.Pointer.IsInContact){this.Move(Args.GetCurrentPoint(null).Position);}
        };
        this.Grip.PointerReleased+=(_,Args)=>{
            this.Grip.ReleasePointerCapture(Args.Pointer);
            Args.Handled=true;
            if(this.Release()){this.Begin();}
        };
        this.Grip.PointerCaptureLost+=(_,_)=>this.Release();
    }

    internal TextBox Box{get;}
    internal bool Editing{get;private set;}
    /// <summary>値が変わったとき。</summary>
    internal event Action? Changed;
    /// <summary>入力やドラッグを始める前の控えを取り、戻す処理を返す。</summary>
    internal Func<Action>? Remember;
    private Action? Undo;

    protected static bool Held(VirtualKey Key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(Key)&CoreVirtualKeyStates.Down)!=0;
    protected void Show(string Text){
        this.Shown=Text;
        this.Box.Text=Text;
    }
    protected void NotifyChanged()=>this.Changed?.Invoke();
    protected void StartUndo()=>this.Undo=this.Remember?.Invoke();
    protected void Mark(bool Wrong){
        this.Box.BorderBrush=Ui.Brush(Wrong?"UiWarn":"UiClear");
        this.Box.BorderThickness=new Thickness(Wrong?1:0);
    }

    /// <summary>入力を始めたときに見せる、桁を省かない文字。</summary>
    protected abstract string Full();
    protected abstract void Typed(string Text);
    /// <summary>表示用の文字に戻す。</summary>
    internal abstract void Refresh();
    protected virtual void Started(){}

    private void Press(PointerRoutedEventArgs Args){
        if(!Args.GetCurrentPoint(this).Properties.IsLeftButtonPressed){return;}
        Args.Handled=true;
        this.Box.Focus(FocusState.Programmatic);
        this.Grip.CapturePointer(Args.Pointer);
        this.Pressed(Args.GetCurrentPoint(null).Position);
    }
    protected virtual void Pressed(Point At)=>this.IsPressed=true;
    protected virtual void Move(Point At){}
    /// <summary>押し終わりを処理し、動かさずに離したのなら true を返す。</summary>
    protected virtual bool Release(){
        var Tap=this.IsPressed;
        this.IsPressed=false;
        return Tap;
    }
    protected bool IsPressed{get;set;}

    /// <summary>全部選んだ状態で入力を始める。</summary>
    internal void Begin(){
        if(this.Editing){return;}
        this.Box.Focus(FocusState.Keyboard);
        this.Editing=true;
        this.Grip.IsHitTestVisible=false;
        this.Background=Ui.Brush("UiVioletDim");
        this.StartUndo();
        this.Started();
        this.Show(this.Full());
        this.Box.IsReadOnly=false;
        this.Box.SelectAll();
    }

    internal void Finish(bool Keep){
        if(this.Editing){
            this.Editing=false;
            this.Grip.IsHitTestVisible=true;
            this.Background=this.Plain;
            this.Box.IsReadOnly=true;
            if(!Keep){this.Cancel();}
        }
        this.Mark(false);
        this.Refresh();
    }
    /// <summary>始める前の値に戻す。</summary>
    protected void Cancel(){
        if(this.Undo is not { } Back){return;}
        this.Undo=null;
        Back();
        this.NotifyChanged();
    }

    /// <summary>入力中またはドラッグ中のキー。処理したら true。</summary>
    internal virtual bool HandleKey(VirtualKey Key){
        if(!this.Editing){return false;}
        if(Key==VirtualKey.Enter){this.Finish(Keep:true);return true;}
        if(Key==VirtualKey.Escape){this.Finish(Keep:false);return true;}
        return false;
    }
    /// <summary>選んだまま打つと、そのまま入力が始まる文字か。</summary>
    internal virtual bool StartsWith(VirtualKey Key)=>false;
}

/// <summary>文字の欄。</summary>
internal sealed partial class TextCell:EditCell {
    private readonly Func<string> Read;
    private readonly Action<string> Write;
    internal TextCell(string Name,Func<string> Read,Action<string> Write):base(Name,null){
        this.Read=Read;
        this.Write=Write;
        this.Refresh();
    }
    protected override string Full()=>this.Read();
    protected override void Typed(string Text){
        this.Write(Text);
        this.NotifyChanged();
    }
    /// <summary>素材のパスは、見分けの付くファイル名だけを見せる。全体は吹き出しと入力中に出す。</summary>
    internal override void Refresh(){
        var Text=this.Read();
        this.Show(Ui.ShortPath(Text));
        ToolTipService.SetToolTip(this,Text.Length>0?Text:null);
    }
}
