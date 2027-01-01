using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>道具の画面で使う、小さな入力の部品。</summary>
internal static partial class DccPaneParts{
    /// <summary>名前と今の値を上に出すつまみ。</summary>
    internal static StackPanel Slider(string Label,double Min,double Max,double Value,Action<float> OnChange)=>Slider(Label,Min,Max,(Max-Min)/100,Value,OnChange);

    internal static StackPanel Slider(string Label,double Min,double Max,double Step,double Value,Action<float> OnChange){
        var Header=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var Bar=new Slider{Minimum=Min,Maximum=Max,StepFrequency=Step,Value=Value};
        AutomationProperties.SetName(Bar,Label);
        Bar.ValueChanged+=(_,Args)=>{
            Header.Text=$"{Label}: {Args.NewValue:0.##}";
            OnChange((float)Args.NewValue);
        };
        var Box=new StackPanel{Spacing=UiScale.Gap};
        Box.Children.Add(Header);
        Box.Children.Add(Bar);
        return Box;
    }

    /// <summary>「#RRGGBB」で色を決める欄。読めない文字なら、元の色に戻して理由を出す。</summary>
    internal static Grid Color(string Label,string Hex,Action<string> Notify,Action<string> OnChange){
        var Sample=new Border{Width=UiScale.Size(18),Background=Ui.Tint(Hex)};
        var Box=new TextBox{Text=Hex};
        AutomationProperties.SetName(Box,Label);
        void Commit(){
            if(Box.Text==Hex){return;}
            if(DccRecipeBar.Attempt(Notify,()=>{
                var Next=AIGameEngine.Authoring.Dcc.DccColor.ToHex(AIGameEngine.Authoring.Dcc.DccColor.Parse(Box.Text));
                OnChange(Next);
                Hex=Next;
            })){Sample.Background=Ui.Tint(Hex);}
            Box.Text=Hex;
        }
        Box.LostFocus+=(_,_)=>Commit();
        Box.KeyDown+=(_,Args)=>{
            if(Args.Key==Windows.System.VirtualKey.Enter){Commit();}
        };
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(84))});
        Row.Children.Add(new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center});
        Grid.SetColumn(Sample,1);
        Row.Children.Add(Sample);
        Grid.SetColumn(Box,2);
        Row.Children.Add(Box);
        return Row;
    }

    /// <summary>絵の表示の大きさが変わったら描き直す。画素数を合わせ直した絵で、表示の大きさが少し動いても、くり返さない。</summary>
    internal static void RedrawWhenResized(Image View,Action Redraw){
        var (Width,Height)=(0d,0d);
        View.SizeChanged+=(_,Args)=>{
            if(Math.Abs(Args.NewSize.Width-Width)<1&&Math.Abs(Args.NewSize.Height-Height)<1){return;}
            (Width,Height)=(Args.NewSize.Width,Args.NewSize.Height);
            Redraw();
        };
    }

    /// <summary>整数を打ち込む欄。範囲の外や、数でない文字は、元の値に戻す。</summary>
    internal static Grid Number(string Label,int Value,int Min,int Max,Action<int> OnChange){
        var Box=new TextBox{Text=Value.ToString()};
        AutomationProperties.SetName(Box,Label);
        Box.TextChanged+=(_,_)=>{
            if(int.TryParse(Box.Text,out var Next)&&Next>=Min&&Next<=Max){
                Value=Next;
                OnChange(Next);
            }
        };
        Box.LostFocus+=(_,_)=>Box.Text=Value.ToString();
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(52))});
        Row.Children.Add(new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center});
        Grid.SetColumn(Box,1);
        Row.Children.Add(Box);
        return Row;
    }

    internal static ToggleButton Toggle(string Icon,string Label,Action OnClick){
        var Made=new ToggleButton();
        Ui.SetIcon(Made,Icon);
        Ui.SetLabel(Made,Label);
        Made.Click+=(_,_)=>OnClick();
        return Made;
    }

    internal static CheckBox Check(string Label,bool Value,Action<bool> OnChange){
        var Box=new CheckBox{IsChecked=Value};
        Ui.SetLabel(Box,Label);
        Box.Click+=(_,_)=>OnChange(Box.IsChecked==true);
        return Box;
    }

    internal static TextBlock Note(string Text)=>new(){Text=Text,Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap,FontSize=UiScale.Small};

    /// <summary>同じ幅のボタンを、2 つずつ並べる。</summary>
    internal static Grid Pairs(params ReadOnlySpan<FrameworkElement> Items){
        var Box=new Grid{ColumnSpacing=UiScale.Gap,RowSpacing=UiScale.Gap};
        Box.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Box.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        for(var Index=0;Index<Items.Length;Index++){
            if(Index%2==0){Box.RowDefinitions.Add(new(){Height=GridLength.Auto});}
            Items[Index].HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(Items[Index],Index%2);
            Grid.SetRow(Items[Index],Index/2);
            Box.Children.Add(Items[Index]);
        }
        return Box;
    }

    /// <summary>上に道具、中央に絵、右に設定、下に説明を置く。道具の画面はどれもこの形にする。</summary>
    internal static Grid Layout(IEnumerable<FrameworkElement> Tools,FrameworkElement Main,FrameworkElement Settings,double SettingsWidth,TextBlock Summary){
        var Bar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Tool in Tools){Bar.Children.Add(Tool);}
        return Arrange(Bar,Main,Settings,Summary,SettingsWidth);
    }

    internal static ComboBox Choice(string Label,IReadOnlyList<string> Items,int Selected,Action<int> OnChange){
        var Box=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(Box,Label);
        foreach(var Item in Items){Box.Items.Add(Item);}
        Box.SelectedIndex=Selected;
        Box.SelectionChanged+=(_,_)=>{
            if(Box.SelectedIndex>=0){OnChange(Box.SelectedIndex);}
        };
        return Box;
    }
}
