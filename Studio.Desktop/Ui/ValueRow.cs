namespace AIGameEngine.Studio;

/// <summary>1 つの値の欄を横に並べる。数字が入りきらない幅では、縦に並べ替える。</summary>
internal sealed partial class ValueRow:Grid {
    private readonly List<(FrameworkElement Cell,bool Fixed)> Cells=[];
    private bool Tall;
    private double Width0;

    internal ValueRow(){
        this.ColumnSpacing=UiScale.Gap;
        this.RowSpacing=UiScale.Gap;
        this.SizeChanged+=(_,Args)=>{
            if(Args.NewSize.Width==this.Width0){return;}
            this.Width0=Args.NewSize.Width;
            this.Arrange(false);
        };
    }

    internal void AddCell(FrameworkElement Cell,bool Fixed=false){
        this.Cells.Add((Cell,Fixed));
        this.Children.Add(Cell);
        if(Cell is NumberCell Number){
            Number.FitChanged+=()=>{
                if(!Number.Fits&&this.Cells.Count>1){this.DispatcherQueue.TryEnqueue(()=>this.Arrange(true));}
            };
        }
        this.Place();
    }
    private void Arrange(bool Next){
        if(this.Tall==Next){return;}
        this.Tall=Next;
        this.Place();
    }
    private void Place(){
        this.ColumnDefinitions.Clear();
        this.RowDefinitions.Clear();
        var Index=0;
        if(this.Tall){this.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});}
        foreach(var (Cell,Fixed) in this.Cells){
            SetColumn(Cell,this.Tall?0:Index);
            SetRow(Cell,this.Tall?Index:0);
            if(this.Tall){this.RowDefinitions.Add(new(){Height=GridLength.Auto});}
            else{this.ColumnDefinitions.Add(new(){Width=Fixed?GridLength.Auto:new GridLength(1,GridUnitType.Star)});}
            Index++;
        }
    }
}
