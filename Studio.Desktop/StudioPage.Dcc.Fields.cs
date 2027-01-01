using System.Globalization;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>道具の画面の、名前と入力欄を並べた行。</summary>
internal static class DccFields{
    private static Grid Row(string Label,FrameworkElement Field){
        var Made=new Grid{ColumnSpacing=UiScale.Gap};
        Made.ColumnDefinitions.Add(new(){Width=new GridLength(84)});
        Made.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Made.Children.Add(new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
        AutomationProperties.SetName(Field,Label);
        Field.HorizontalAlignment=HorizontalAlignment.Stretch;
        Grid.SetColumn(Field,1);
        Made.Children.Add(Field);
        return Made;
    }

    internal static Grid Text(string Label,string Value,Action<string> Changed,string Hint="",bool HasLines=false){
        var Box=new TextBox{Text=Value,PlaceholderText=Hint,AcceptsReturn=HasLines,TextWrapping=HasLines?TextWrapping.Wrap:TextWrapping.NoWrap};
        // 欄を作っただけでも、後から知らせが届く。値が変わったときだけ伝える。
        var Known=Value.ReplaceLineEndings("\n");
        Box.TextChanged+=(_,_)=>{
            // 入力欄は改行を \r で持つ。ゲームのファイルでは \n にそろえる。
            var Next=Box.Text.ReplaceLineEndings("\n");
            if(Next==Known){return;}
            Known=Next;
            Changed(Next);
        };
        return Row(Label,Box);
    }
    /// <summary>打っている途中では変えず、欄を離れたときに決める。名前のように、途中の字では困る物に使う。</summary>
    internal static Grid Name(string Label,string Value,Action<string> Changed){
        var Box=new TextBox{Text=Value};
        var Known=Value;
        void Commit(){
            if(Box.Text==Known){return;}
            Known=Box.Text;
            Changed(Box.Text);
        }
        Box.LostFocus+=(_,_)=>Commit();
        Box.KeyDown+=(_,Args)=>{if(Args.Key==Windows.System.VirtualKey.Enter){Commit();}};
        return Row(Label,Box);
    }
    /// <summary>数。読めない間は、前の値のままにして欄の色で知らせる。</summary>
    internal static Grid Number(string Label,float Value,Action<float> Changed){
        var Box=new TextBox{Text=Value.ToString("0.##",CultureInfo.InvariantCulture)};
        var Known=Box.Text;
        Box.TextChanged+=(_,_)=>{
            if(Box.Text==Known){return;}
            Known=Box.Text;
            if(!float.TryParse(Box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Next)||!float.IsFinite(Next)){
                Box.Foreground=Ui.Brush("UiWarn");
                return;
            }
            Box.ClearValue(Control.ForegroundProperty);
            Changed(Next);
        };
        return Row(Label,Box);
    }
    internal static Grid Choice(string Label,IReadOnlyList<(string Value,string Shown)> Items,string Value,Action<string> Changed){
        var Box=new ComboBox();
        foreach(var (_,Shown) in Items){Box.Items.Add(Shown);}
        Box.SelectedIndex=Items.ToList().FindIndex(Item=>Item.Value==Value);
        Box.SelectionChanged+=(_,_)=>{
            if(Box.SelectedIndex<0||Items[Box.SelectedIndex].Value==Value){return;}
            Value=Items[Box.SelectedIndex].Value;
            Changed(Value);
        };
        return Row(Label,Box);
    }
    internal static CheckBox Check(string Label,bool Value,Action<bool> Changed){
        var Box=new CheckBox{Content=Label,IsChecked=Value};
        AutomationProperties.SetName(Box,Label);
        Box.Click+=(_,_)=>Changed(Box.IsChecked==true);
        return Box;
    }
    internal static ToggleButton Tab(string Icon,string Label,Action Click){
        var Made=new ToggleButton();
        Ui.SetIcon(Made,Icon);
        Ui.SetLabel(Made,Label);
        AutomationProperties.SetName(Made,Label);
        Made.Click+=(_,_)=>Click();
        return Made;
    }
    internal static TextBlock Note(string Text)=>new(){Text=Text,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap};
    /// <summary>消す前や入れ替える前に、確かめる小さな枠を出す。</summary>
    internal static void Ask(FrameworkElement Anchor,string Question,string Answer,Action Work){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text(Question,Quiet:true));
        Panel.Children.Add(Ui.Button("trash",Answer,()=>{
            Popup.Hide();
            Work();
        }));
        Popup.ShowAt(Anchor);
    }

    /// <summary>上の帯、左の広い所、右の欄、下の知らせ。どの道具も同じ並びにする。</summary>
    internal static Grid Layout(UIElement Top,UIElement Main,UIElement Side,UIElement Foot,double SideWidth=290){
        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(SideWidth)});
        Body.Children.Add(Main);
        var Scroll=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Side};
        Grid.SetColumn(Scroll,1);
        Body.Children.Add(Scroll);
        var Made=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Made.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Made.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Made.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Made.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),
            Child=new ScrollViewer{Content=Top,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Made.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=Foot};
        Grid.SetRow(Footer,2);
        Made.Children.Add(Footer);
        return Made;
    }
}
