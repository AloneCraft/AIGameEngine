using AIGameEngine.Authoring;
using Microsoft.UI.Input;
using Windows.Foundation;
using Windows.System;

namespace AIGameEngine.Studio;

/// <summary>
/// 数値の欄。数字は右詰め、名前や単位は左端に出す。押すと入力、左右に動かすと増減する。
/// 表示では小数を 3 桁までにするが、保存する値は丸めない。
/// </summary>
internal sealed partial class NumberCell:EditCell {
    private const double DragStart=3;
    private readonly Func<string?> Read;
    private readonly Action<string> Write;
    private readonly bool Whole;
    private readonly decimal Step;
    private readonly TextBlock Ruler=new();
    private string? From;
    private Point Start;
    private double Last;
    private decimal Sum;
    private bool Dragging{
        get;
        set{
            if(field!=value){AnyDragging=value;}
            field=value;
        }
    }
    /// <summary>どれかの数値をドラッグしている間は真。</summary>
    internal static bool AnyDragging{get;private set;}

    /// <param name="Prefix">左端に出す名前か単位。</param>
    /// <param name="Fill">軸の色の名前。null なら普通の地。</param>
    internal NumberCell(string Name,string? Prefix,string? Fill,bool Whole,decimal Step,Func<string?> Read,Action<string> Write):base(Name,Fill){
        this.Whole=Whole;
        this.Step=Step;
        this.Read=Read;
        this.Write=Write;
        this.Box.TextAlignment=TextAlignment.Right;
        this.ProtectedCursor=InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        if(Prefix!=null){
            var Label=new TextBlock{Text=Prefix,Margin=new Thickness(1,0,0,0),VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            if(Fill==null){Label.Foreground=Ui.Brush("UiSub");}
            else{Label.Foreground=Ui.Brush(Fill.Replace("Fill",""));}
            this.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            this.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            this.Children.Insert(0,Label);
            SetColumn(this.Box,1);
            SetColumnSpan((FrameworkElement)this.Children[^1],2);
        }
        this.SizeChanged+=(_,_)=>{
            if(!this.Editing){this.Refresh();}
        };
        this.Refresh();
    }

    /// <summary>整数の部分が欄に入っているか。入らなければ、並べ方を縦に変える。</summary>
    internal bool Fits{get;private set;}=true;
    internal event Action? FitChanged;

    protected override string Full()=>this.Read()??"";
    protected override void Started()=>this.From=this.Read();

    internal override void Refresh(){
        if(this.Read() is not { } Value){
            this.Show("");
            this.Box.PlaceholderText="—";
            return;
        }
        var Room=this.Box.ActualWidth-2;
        var Text=NumberInput.Shorten(Value,3);
        var Fit=true;
        if(Room>0){
            this.Ruler.FontFamily=this.Box.FontFamily;
            this.Ruler.FontSize=this.Box.FontSize;
            for(var Digits=3;Digits>=0;Digits--){
                Text=NumberInput.Shorten(Value,Digits);
                this.Ruler.Text=Text;
                this.Ruler.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                Fit=this.Ruler.DesiredSize.Width<=Room;
                if(Fit){break;}
            }
        }
        this.Show(Text);
        // 桁を省いたときは、全部の桁を吹き出しで見せる。
        ToolTipService.SetToolTip(this,Text==Value?null:Value);
        if(Fit!=this.Fits){
            this.Fits=Fit;
            this.FitChanged?.Invoke();
        }
    }

    protected override void Typed(string Text){
        if(!this.Editing){this.From??=this.Read();}
        if(NumberInput.TryRead(Text,this.From,this.Whole,out var Number)){
            this.Mark(false);
            this.Put(Number);
        }else{
            this.Mark(Text.Trim().Length>0&&!NumberInput.MayContinue(Text));
        }
    }
    private void Put(string Number){
        if(Number==this.Read()){return;}
        this.Write(Number);
        this.NotifyChanged();
    }

    private decimal Times(){
        if(Held(VirtualKey.Shift)){return 10;}
        if(Held(VirtualKey.Control)&&!this.Whole){return .1m;}
        return 1;
    }

    protected override void Pressed(Point At){
        base.Pressed(At);
        this.Start=At;
        this.Dragging=false;
    }
    protected override void Move(Point At){
        if(!this.IsPressed||this.Read() is not { } Value){return;}
        if(!this.Dragging){
            if(Math.Abs(At.X-this.Start.X)<DragStart){return;}
            if(!decimal.TryParse(Value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out this.Sum)){return;}
            this.Dragging=true;
            this.Last=At.X;
            this.From=Value;
            this.StartUndo();
            return;
        }
        // 大きな値ほど、同じ距離で大きく変える。
        var First=Math.Abs(decimal.Parse(this.From!,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture));
        var Rate=.4m;
        if(!this.Whole){Rate=Math.Max(1,Math.Min(First,1_000_000)*.2m);}
        try{
            this.Sum+=(decimal)(At.X-this.Last)*this.Step/2*this.Times()*Rate;
        }catch(OverflowException){return;}
        this.Last=At.X;
        this.Put(NumberInput.Shorten(this.Sum.ToString(System.Globalization.CultureInfo.InvariantCulture),this.Whole?0:4));
        this.Refresh();
    }
    protected override bool Release(){
        var Tap=base.Release()&&!this.Dragging;
        this.Dragging=false;
        return Tap;
    }

    internal override bool HandleKey(VirtualKey Key){
        if(this.Dragging&&Key==VirtualKey.Escape){
            this.Release();
            this.Cancel();
            this.Refresh();
            return true;
        }
        if(this.Editing&&Key is VirtualKey.Up or VirtualKey.Down&&this.Editing&&this.Read() is { } Value){
            var Amount=this.Step*this.Times();
            if(Key==VirtualKey.Down){Amount=-Amount;}
            this.Mark(false);
            this.Put(NumberInput.Add(Value,Amount,this.Whole));
            this.Show(this.Full());
            this.Box.SelectAll();
            return true;
        }
        return base.HandleKey(Key);
    }
    internal override bool StartsWith(VirtualKey Key)=>!Held(VirtualKey.Control)&&!Held(VirtualKey.Menu)&&
        (Key is >=VirtualKey.Number0 and <=VirtualKey.Number9 or >=VirtualKey.NumberPad0 and <=VirtualKey.NumberPad9
            or VirtualKey.Subtract or VirtualKey.Decimal or VirtualKey.Multiply or VirtualKey.Divide
        ||(int)Key is 189 or 190 or 191);
}
