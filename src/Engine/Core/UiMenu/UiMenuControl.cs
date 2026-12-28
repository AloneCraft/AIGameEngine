using System.Numerics;
namespace CSharpGameEngine.Ui;
/// <summary>1 フレームの入力。ボタンは、押されている間ずっと true。</summary>
/// <param name="Pointer">カーソルか指の場所。使わないか、画面の外なら <see langword="null"/>。</param>
/// <param name="MoveX">右が正。</param>
/// <param name="MoveY">下が正。</param>
/// <param name="Scroll">このフレームに送る行の数。下が正。</param>
/// <param name="Access">このフレームに押された 1 文字。無ければ空。</param>
/// <param name="Reach">指で押す場所の、縦と横の長さの下限。狭い行は、押せる場所だけがここまで広がる。カーソルなら 0。</param>
public readonly record struct UiMenuInput(Vector2?Pointer=null,bool Held=false,float MoveX=0f,float MoveY=0f,bool Submit=false,bool Cancel=false,float Scroll=0f,string Access="",float Reach=0f) {
    /// <summary>傾きの大きい方の向き。倒し方が浅ければ <see langword="null"/>。</summary>
    internal UiArrow?Arrow{
        get{
            const float Enough=0.5f;
            if(MathF.Abs(this.MoveX)>MathF.Abs(this.MoveY)){
                if(this.MoveX>Enough){ return UiArrow.Right; }
                if(this.MoveX<-Enough){ return UiArrow.Left; }
                return null;
            }
            if(this.MoveY>Enough){ return UiArrow.Down; }
            if(this.MoveY<-Enough){ return UiArrow.Up; }
            return null;
        }
    }
}
/// <summary>キー、ゲームパッド、マウス、指の入力を、意味の操作へ直す。持つのは、押し続けの時間のような、捨ててもよい物だけ。</summary>
public sealed class UiMenuControl {
    /// <summary>最初に動いてから、繰り返すまでの秒数。</summary>
    public const float FirstRepeatSeconds=0.4f;
    public const float RepeatSeconds=0.1f;
    /// <summary>これより大きく動いたら、押したのではなく送る操作とみなす長さ。</summary>
    public const float DragLength=24f;
    /// <summary>戻るボタンを指す名前。画面ファイルの部品の名前には <c>:</c> を使えないので、重ならない。</summary>
    internal const string BackName=":back";
    /// <summary>押してから離すまでの間に、していること。</summary>
    private enum Press:byte { None,Item,Bar,Drag }

    private UiMenuInput Before;
    private UiArrow?Direction;
    /// <summary>次に繰り返すまでの秒数。</summary>
    private float Waiting;
    private Press Now;
    private Vector2 PressedAt;
    /// <summary>値を置いている <c>slider</c> の <see cref="UiNode.Key"/>。</summary>
    private string Bar="";
    /// <summary>押した時に、一番上に見えていた行。</summary>
    private int FirstRow;
    /// <summary>1 行に満たない、車輪の残り。</summary>
    private float Wheel;
    public UiMenuScroll Scroll { get; }=new();
    /// <summary>カーソルの下の部品の <see cref="UiNode.Key"/>。</summary>
    public string Hovered { get;private set; }="";
    /// <summary>押している部品の <see cref="UiNode.Key"/>。</summary>
    public string Pressed { get;private set; }="";
    /// <summary>直前の <see cref="Step"/> で、遊ぶ人が選んだ部品の <see cref="UiNode.Key"/>。開いた時や戻った時のように、エンジンが選んだ物は入れない。</summary>
    public string Chose { get;private set; }="";
    /// <summary>直前の <see cref="Step"/> で、遊ぶ人が決定した部品の <see cref="UiNode.Key"/>。</summary>
    public IReadOnlyList<string>Activated=>this.ActivatedKeys;
    private readonly List<string>ActivatedKeys=[];
    /// <summary>画面が開いたか、操作を受ける画面が替わった時に呼ぶ。もう押されているボタンは、離すまで数えない。</summary>
    public void Restart(in UiMenuInput Now){
        this.Before=Now with { Pointer=null };
        this.Direction=Now.Arrow;
        this.Waiting=float.PositiveInfinity;
        this.Now=Press.None;
        this.Wheel=0f;
        this.Hovered="";
        this.Pressed="";
        this.Scroll.First.Clear();
        this.Scroll.FollowsSelection=true;
    }
    /// <param name="Position">選んでいた物が、上から何番目だったか。その物が消えていれば、同じ位置の物を選ぶ。</param>
    /// <param name="Shown">遊ぶ人が見ていた、前のフレームの場所。まだ無ければ <see langword="null"/>。</param>
    public UiMenuState Step(UiMenu Menu,UiMenuState At,in UiMenuInput Input,float Seconds,UiMenuLayout?Shown,ICollection<UiMenuSignal>Signals,int Position=0){
        ArgumentNullException.ThrowIfNull(Menu);
        ArgumentNullException.ThrowIfNull(Signals);
        At=Menu.Settle(At,Position);
        var (Path,Selected,Row)=(At.Path,At.Selected,At.Row);
        this.Chose="";
        this.ActivatedKeys.Clear();
        if(Shown is not null){ this.StepPointer(Menu,ref At,in Input,Shown,Signals); }
        this.StepWheel(Menu,At,Input.Scroll);
        var HasMoved=this.StepArrow(Menu,ref At,in Input,Seconds,Signals);
        // 何も書かない入力（default）では、字は null になる。
        var HasKey=!HasMoved&&Input.Access is { Length:1 }&&this.PressAccess(Menu,ref At,Input.Access[0],Signals);
        if(Input.Submit&&!this.Before.Submit){ this.Decide(Menu,ref At,Signals); }
        if(Input.Cancel&&!this.Before.Cancel){ this.Back(Menu,ref At,Signals); }
        if(HasMoved||HasKey||At.Path!=Path){ this.Scroll.FollowsSelection=true; }
        if(At.Path==Path&&(At.Selected!=Selected||At.Row!=Row)){ this.Chose=Menu.Chosen(At)?.Key??""; }
        this.Before=Input;
        return At;
    }
    /// <summary>選んでいる物を決定する。文の残りを出しただけなら、決定とは数えない。</summary>
    private void Decide(UiMenu Menu,ref UiMenuState At,ICollection<UiMenuSignal>Signals){
        if(Menu.ShowAll(ref At)){ return; }
        var Key=Menu.Chosen(At)?.Key??"";
        if(Menu.Decide(ref At,Signals)){ this.ActivatedKeys.Add(Key); }
    }
    private void Back(UiMenu Menu,ref UiMenuState At,ICollection<UiMenuSignal>Signals){
        if(Menu.Back(ref At,Signals)){ this.ActivatedKeys.Add(BackName); }
    }
    private bool PressAccess(UiMenu Menu,ref UiMenuState At,char Letter,ICollection<UiMenuSignal>Signals){
        if(Menu.ByAccess(At,Letter) is not { }Found){ return false; }
        if(Menu.ShowAll(ref At)){ return true; }
        Menu.Point(ref At,Found.Key);
        this.Decide(Menu,ref At,Signals);
        return true;
    }

    /// <returns>このフレームに、選択を動かす入力があったか。</returns>
    private bool StepArrow(UiMenu Menu,ref UiMenuState At,in UiMenuInput Input,float Seconds,ICollection<UiMenuSignal>Signals){
        if(Input.Arrow is not { }Arrow){
            this.Direction=null;
            return false;
        }
        if(this.Direction!=Arrow){
            this.Direction=Arrow;
            this.Waiting=FirstRepeatSeconds;
            Menu.Arrow(ref At,Arrow,Signals);
            return true;
        }
        this.Waiting-=Seconds;
        if(this.Waiting>0f){ return false; }
        this.Waiting=Math.Max(0f,this.Waiting+RepeatSeconds);
        Menu.Arrow(ref At,Arrow,Signals,true);
        return true;
    }

    private void StepWheel(UiMenu Menu,UiMenuState At,float Rows){
        if(Rows==0f){ return; }
        this.Wheel+=Rows;
        var Whole=(int)this.Wheel;
        this.Wheel-=Whole;
        if(Whole!=0){ this.SendTo(Menu.Opened(At)[^1],this.FirstOf(Menu,At)+Whole); }
    }
    private int FirstOf(UiMenu Menu,UiMenuState At)=>this.Scroll.First.GetValueOrDefault(Menu.Opened(At)[^1].Name);
    /// <summary>行き過ぎた分は、並べる時に直る。</summary>
    private void SendTo(UiNode Menu,int First){
        this.Scroll.First[Menu.Name]=Math.Max(0,First);
        this.Scroll.FollowsSelection=false;
    }

    private void StepPointer(UiMenu Menu,ref UiMenuState At,in UiMenuInput Input,UiMenuLayout Shown,ICollection<UiMenuSignal>Signals){
        var Last=this.Before.Pointer;
        this.Hovered="";
        // 指は、離したフレームに場所が無くなる。最後の場所で離したとみなす。
        if((Input.Pointer??Last) is not { }Point){
            this.Now=Press.None;
            this.Pressed="";
            return;
        }
        var Reach=Input.Reach;
        if(Input.Pointer is null){ Reach=this.Before.Reach; }
        var Hit=Shown.HitAt(Point,Reach);
        var Name=NameOf(Hit.Box);
        if(Input.Pointer is not null){ this.Hovered=Name; }
        var HasMoved=Last is not null&&Last!=Point;
        if(Input.Held&&!this.Before.Held){
            this.Now=Press.Item;
            this.Pressed=Name;
            this.PressedAt=Point;
            this.FirstRow=this.FirstOf(Menu,At);
            if(Hit.BarShare is not null){
                this.Now=Press.Bar;
                this.Bar=Name;
                Menu.Point(ref At,Name);
                this.PlaceValue(Menu,At,Point,Shown,Signals);
            }
        }else if(Input.Held){
            if(this.Now==Press.Bar&&HasMoved){ this.PlaceValue(Menu,At,Point,Shown,Signals); }
            if(this.Now==Press.Item&&Vector2.Distance(Point,this.PressedAt)>DragLength){
                this.Now=Press.Drag;
                this.Pressed="";
            }
            if(this.Now==Press.Drag){ this.DragRows(Menu,At,Point,Shown); }
        }else if(this.Before.Held){
            if(this.Now==Press.Item&&Name==this.Pressed){ this.Release(Menu,ref At,Hit,Signals); }
            this.Now=Press.None;
            this.Pressed="";
        }else if(HasMoved&&Hit.Box?.Part is { }Part&&Menu.ItemsOf(Menu.Opened(At)[^1]).Any(Item=>Item.Part==Part)){
            Menu.Point(ref At,Name);
        }
    }
    private static string NameOf(UiBox?Box){
        if(Box is null){ return ""; }
        return Box.Node?.Key??BackName;
    }
    /// <summary>押した物の上で離した。</summary>
    private void Release(UiMenu Menu,ref UiMenuState At,UiMenuHit Hit,ICollection<UiMenuSignal>Signals){
        if(Hit.Box is null){
            // 何も無い所なら、一番外側まで戻る。画面は閉じない。
            while(!Hit.IsOnSurface&&At.Path.Length>0){ Menu.Back(ref At,Signals); }
            return;
        }
        if(Hit.Box.Node is not { }Node){
            this.Back(Menu,ref At,Signals);
            return;
        }
        // 字が出そろう前なら、残りを出すだけにする。選んでいる物も、開いている階層も変えない。
        if(Menu.ShowAll(ref At)){ return; }
        if(Menu.Point(ref At,Node.Key)){ this.Decide(Menu,ref At,Signals); }
    }
    private void PlaceValue(UiMenu Menu,UiMenuState At,Vector2 Point,UiMenuLayout Shown,ICollection<UiMenuSignal>Signals){
        if(Shown.Row(this.Bar) is not { }Row||Menu.Chosen(At) is not { Range:{ }Range }Chosen||Chosen.Key!=this.Bar){ return; }
        Menu.Place(At,Range.At(Row.BarShareAt(Point)),Signals);
    }
    private void DragRows(UiMenu Menu,UiMenuState At,Vector2 Point,UiMenuLayout Shown){
        var Deepest=Menu.Opened(At)[^1];
        if(Shown.Surface(Deepest.Name) is not { }Surface||Menu.ItemsOf(Deepest).Select(Item=>Shown.Row(Item.Key)).FirstOrDefault(static Box=>Box is not null) is not { }Row){ return; }
        var Length=UiFlowLayout.Along(Row.Size,Surface.IsRow)+Menu.StyleOf(Deepest.Part).Gap;
        if(Length<=0f){ return; }
        this.SendTo(Deepest,this.FirstRow+(int)(UiFlowLayout.Along(this.PressedAt-Point,Surface.IsRow)/Length));
    }
}
