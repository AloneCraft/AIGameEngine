using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>左に名前、右に入力欄を並べる表。</summary>
internal sealed class DccFieldGrid:Grid{
    private readonly List<Action> Waiting=[];

    internal DccFieldGrid(){
        this.ColumnSpacing=UiScale.Gap;
        this.RowSpacing=UiScale.Gap;
        this.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        this.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
    }

    /// <summary>打ちかけの文字を、確定したものとして扱う。欄を作り直す前と、保存する前に呼ぶ。</summary>
    internal void Commit(){
        foreach(var Finish in this.Waiting){Finish();}
    }

    internal void Field(string Label,FrameworkElement Input,string Help){
        this.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var Text=new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(Input,Label);
        ToolTipService.SetToolTip(Input,Help);
        SetRow(Text,this.RowDefinitions.Count-1);
        SetRow(Input,this.RowDefinitions.Count-1);
        SetColumn(Input,1);
        this.Children.Add(Text);
        this.Children.Add(Input);
    }

    /// <summary>2 列分の幅で置く。</summary>
    internal void Wide(FrameworkElement Input){
        this.RowDefinitions.Add(new(){Height=GridLength.Auto});
        SetRow(Input,this.RowDefinitions.Count-1);
        SetColumnSpan(Input,2);
        this.Children.Add(Input);
    }

    internal NumberBox Number(string Label,double Value,double Least,double Most,double Step,Action<float> Changed,string Help){
        var Box=DccAsk.Number(Math.Round(Value,3),Least,Most,Step,Next=>Changed((float)Next));
        this.Field(Label,Box,Help);
        return Box;
    }

    internal TextBox Text(string Label,string Value,Action<string> Changed,string Help,bool IsLong=false){
        var Box=new TextBox{Text=Value,AcceptsReturn=IsLong};
        if(IsLong){
            Box.TextWrapping=TextWrapping.Wrap;
            Box.MinHeight=UiScale.Size(54);
        }
        // 入力欄は改行を 1 文字に直して持つので、比べるのは直した後の文字にする。
        var Known=Box.Text;
        void Finish(){
            if(Box.Text==Known){return;}
            Known=Box.Text;
            Changed(Known.Trim().ReplaceLineEndings("\n"));
        }
        Box.LostFocus+=(_,_)=>Finish();
        if(!IsLong){Box.KeyDown+=(_,Args)=>{if(Args.Key==Windows.System.VirtualKey.Enter){Finish();}};}
        this.Waiting.Add(Finish);
        this.Field(Label,Box,Help);
        return Box;
    }

    internal ComboBox Choice(string Label,IReadOnlyList<string> Items,int Selected,Action<int> Changed,string Help){
        var Box=DccPaneParts.Choice(Label,Items,Selected,Changed);
        this.Field(Label,Box,Help);
        return Box;
    }
}
