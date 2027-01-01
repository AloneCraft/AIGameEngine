namespace AIGameEngine.Studio;

/// <summary>画面の中の四角い場所。</summary>
internal readonly record struct DockArea(double X,double Y,double Width,double Height){
    internal double Right=>this.X+this.Width;
    internal double Bottom=>this.Y+this.Height;
    internal bool Contains(double AtX,double AtY)=>AtX>=this.X&&AtY>=this.Y&&AtX<this.Right&&AtY<this.Bottom;
}
/// <summary>1 つのタブの組の場所。</summary>
internal sealed record DockPlace(DockTabs Tabs,DockArea Area,bool Floating);
/// <summary>2 つの場所の間の、つかんで動かせる境。<paramref name="Length"/> は、枠全体の長さ。</summary>
internal sealed record DockDivider(int[] Path,int Index,bool Columns,DockArea Area,double Length);
/// <summary>窓を離せる目印。<paramref name="Beside"/> が null なら、全体の端へ付ける。</summary>
internal sealed record DockTarget(string? Beside,DockSide Side,DockArea Mark,DockArea Preview);

/// <summary>窓の並びから、画面の中の場所と、つかんだ窓を離せる場所を求める。</summary>
internal sealed record DockArrangement(DockPlace[] Places,DockDivider[] Dividers){
    /// <summary>窓が読めなくならない、いちばん小さい長さ。全体が狭いときは、割合どおりに詰める。</summary>
    internal const double LeastWidth=140,LeastHeight=90;
    internal const double MarkSize=34,MarkGap=4;

    /// <param name="Alone">これがある場所だけを、全体に広げる。</param>
    internal static DockArrangement Of(DockLayout Layout,double Width,double Height,double Gap,string? Alone=null){
        var Places=new List<DockPlace>();
        var Dividers=new List<DockDivider>();
        var Whole=new DockArea(0,0,Math.Max(0,Width),Math.Max(0,Height));
        if(Alone!=null&&Layout.GroupOf(Alone) is {} Only&&Layout.FloatOf(Alone)==null){Places.Add(new(Only,Whole,false));}
        else if(Layout.Root is {} Root){Add(Root,Whole,[]);}
        foreach(var Float in Layout.Floats){
            if(Float.Outside){continue;}
            var (W,H)=(Math.Min(Float.Width,Whole.Width),Math.Min(Float.Height,Whole.Height));
            Places.Add(new(Float.Tabs,new(Math.Clamp(Float.X,0,Whole.Width-W),Math.Clamp(Float.Y,0,Whole.Height-H),W,H),true));
        }
        return new([..Places],[..Dividers]);
        void Add(DockNode Node,DockArea Area,int[] Path){
            if(Node is DockTabs Tabs){Places.Add(new(Tabs,Area,false));return;}
            var Split=(DockSplit)Node;
            var Length=Math.Max(0,(Split.Columns?Area.Width:Area.Height)-Gap*(Split.Children.Length-1));
            var Sizes=Share(Split.Children.Select(Child=>Child.Weight).ToArray(),Length,Split.Columns?LeastWidth:LeastHeight);
            var At=Split.Columns?Area.X:Area.Y;
            for(var Index=0;Index<Sizes.Length;Index++){
                Add(Split.Children[Index],Split.Columns?Area with{X=At,Width=Sizes[Index]}:Area with{Y=At,Height=Sizes[Index]},[..Path,Index]);
                At+=Sizes[Index];
                if(Index+1<Sizes.Length){
                    Dividers.Add(new(Path,Index,Split.Columns,Split.Columns?Area with{X=At,Width=Gap}:Area with{Y=At,Height=Gap},Length));
                }
                At+=Gap;
            }
        }
    }
    /// <summary>割合で長さを分ける。短くなりすぎるものは最小の長さにし、残りを分け直す。</summary>
    internal static double[] Share(double[] Weights,double Length,double Least){
        var Result=new double[Weights.Length];
        var Fixed=new bool[Weights.Length];
        if(Length<Least*Weights.Length){Least=0;}
        for(var Again=true;Again;){
            Again=false;
            var Left=Length-Enumerable.Range(0,Weights.Length).Where(Index=>Fixed[Index]).Sum(Index=>Result[Index]);
            var Total=Enumerable.Range(0,Weights.Length).Where(Index=>!Fixed[Index]).Sum(Index=>Weights[Index]);
            for(var Index=0;Index<Weights.Length;Index++){
                if(Fixed[Index]){continue;}
                Result[Index]=Total>0?Left*Weights[Index]/Total:0;
                if(Result[Index]<Least){
                    (Result[Index],Fixed[Index],Again)=(Least,true,true);
                    break;
                }
            }
        }
        return Result;
    }

    internal DockPlace? PlaceAt(double X,double Y)=>this.Places.LastOrDefault(Place=>Place.Area.Contains(X,Y));

    /// <summary>つかんだ窓の下にある場所。その窓だけの浮いた窓は、真下の窓に付けられるように除く。</summary>
    private DockPlace? PlaceUnder(string Pane,double X,double Y)=>
        this.Places.LastOrDefault(Place=>Place.Area.Contains(X,Y)&&!(Place.Floating&&Place.Tabs.Panes is [var Only]&&Only==Pane));

    /// <summary>
    /// つかんだ窓を持ったままポインターがあるときの、離せる場所。下にあるタブの組の中央に 5 つ、全体の端に 4 つ出す。
    /// </summary>
    internal DockTarget[] Targets(string Pane,double X,double Y,double Width,double Height){
        var Found=new List<DockTarget>();
        if(this.PlaceUnder(Pane,X,Y) is {} Place&&!(Place.Tabs.Panes is [var Only]&&Only==Pane)){
            var Area=Place.Area;
            var (MidX,MidY)=(Area.X+Area.Width/2,Area.Y+Area.Height/2);
            var Step=MarkSize+MarkGap;
            DockArea Mark(int Across,int Down)=>new(MidX-MarkSize/2+Across*Step,MidY-MarkSize/2+Down*Step,MarkSize,MarkSize);
            var Beside=Place.Tabs.Panes.First(Item=>Item!=Pane);
            Found.Add(new(Beside,DockSide.Center,Mark(0,0),Area));
            // 浮いた窓の中は分けない。
            if(!Place.Floating){
                Found.Add(new(Beside,DockSide.Left,Mark(-1,0),Area with{Width=Area.Width/2}));
                Found.Add(new(Beside,DockSide.Right,Mark(1,0),Area with{X=MidX,Width=Area.Width/2}));
                Found.Add(new(Beside,DockSide.Top,Mark(0,-1),Area with{Height=Area.Height/2}));
                Found.Add(new(Beside,DockSide.Bottom,Mark(0,1),Area with{Y=MidY,Height=Area.Height/2}));
            }
        }
        var (W,H)=(Width/4,Height/4);
        Found.Add(new(null,DockSide.Left,new(MarkGap,Height/2-MarkSize/2,MarkSize,MarkSize),new(0,0,W,Height)));
        Found.Add(new(null,DockSide.Right,new(Width-MarkSize-MarkGap,Height/2-MarkSize/2,MarkSize,MarkSize),new(Width-W,0,W,Height)));
        Found.Add(new(null,DockSide.Top,new(Width/2-MarkSize/2,MarkGap,MarkSize,MarkSize),new(0,0,Width,H)));
        Found.Add(new(null,DockSide.Bottom,new(Width/2-MarkSize/2,Height-MarkSize-MarkGap,MarkSize,MarkSize),new(0,Height-H,Width,H)));
        return [..Found];
    }
    /// <summary>離したときに付く場所。目印の上か、タブの並びの上でなければ null。</summary>
    internal DockTarget? Drop(string Pane,double X,double Y,double Width,double Height,double Strip){
        var Targets=this.Targets(Pane,X,Y,Width,Height);
        if(Targets.FirstOrDefault(Target=>Target.Mark.Contains(X,Y)) is {} Marked){return Marked;}
        if(this.PlaceUnder(Pane,X,Y) is {} Place&&Y<Place.Area.Y+Strip){return Targets.FirstOrDefault(Target=>Target.Beside!=null&&Target.Side==DockSide.Center);}
        return null;
    }
}
