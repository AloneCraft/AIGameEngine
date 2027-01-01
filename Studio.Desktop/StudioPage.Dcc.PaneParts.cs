using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>道具の画面の並べ方と、後から動かすつまみ。</summary>
internal static partial class DccPaneParts{
    internal static StackPanel Slider(string Label,double Min,double Max,double Value,Action<double> Changed,out Slider Slider){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.##}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        Slider=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/40.0,Value=Value};
        AutomationProperties.SetName(Slider,Label);
        Slider.ValueChanged+=(_,Args)=>{
            Text.Text=$"{Label}: {Args.NewValue:0.##}";
            Changed(Args.NewValue);
        };
        Box.Children.Add(Text);
        Box.Children.Add(Slider);
        return Box;
    }

    internal static ComboBox Choices(string Label,IEnumerable<string> Items,Action<int> Changed){
        var Box=new ComboBox{MinWidth=160,HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(Box,Label);
        foreach(var Item in Items){Box.Items.Add(Item);}
        Box.SelectedIndex=0;
        Box.SelectionChanged+=(_,_)=>{if(Box.SelectedIndex>=0){Changed(Box.SelectedIndex);}};
        return Box;
    }

    /// <summary>上に操作、中央に絵、右に設定、下に結果を出す。</summary>
    internal static Grid Arrange(UIElement TopBar,UIElement Center,UIElement Options,UIElement Footer,double OptionsWidth=250){
        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(OptionsWidth)});
        Body.Children.Add(Center);
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Options};
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);
        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Bottom=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=Footer};
        Grid.SetRow(Bottom,2);
        Layout.Children.Add(Bottom);
        return Layout;
    }

    /// <summary>今、画面に出ているか。シートを閉じても部品は残るので、親の表示まで見る。</summary>
    internal static bool IsShown(FrameworkElement Element){
        if(!Element.IsLoaded){return false;}
        for(DependencyObject? Up=Element;Up!=null;Up=VisualTreeHelper.GetParent(Up)){
            if(Up is UIElement{Visibility:Visibility.Collapsed}){return false;}
        }
        return true;
    }

    internal static string SavedText((Authoring.Dcc.DccSavedAssetResult Saved,bool Placed) Result,bool Requested){
        var Text=$"保存しました · {Result.Saved.RelativePath}";
        if(Result.Placed){return Text+" · シーンに置きました。Ctrl+S でシーンも保存してください。";}
        if(Requested){return Text+" · シーンを開いていないため、置いていません。";}
        return Text;
    }
}
