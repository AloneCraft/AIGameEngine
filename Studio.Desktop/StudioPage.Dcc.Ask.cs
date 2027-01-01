using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>消える物があるときに、ボタンの横で確かめる。</summary>
internal static class DccAsk{
    /// <summary>「はい」に当たるボタンを押したときだけ、<paramref name="Work"/> を行う。</summary>
    internal static void Show(FrameworkElement Anchor,string Question,string Yes,Action<string> Notify,Action Work){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text(Question,Quiet:true));
        Panel.Children.Add(Ui.Button("ok",Yes,()=>{
            Popup.Hide();
            DccRecipeBar.Attempt(Notify,Work);
        }));
        Popup.ShowAt(Anchor);
    }

    /// <summary>名前の付いた入力欄を、縦に 1 つ足す。</summary>
    internal static T Field<T>(Panel Into,string Label,T Input)where T:FrameworkElement{
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Input,Label);
        Into.Children.Add(new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center});
        Into.Children.Add(Input);
        return Input;
    }

    /// <summary>入力を終えたとき（Enter か、ほかを押したとき）に、変わっていれば知らせる。</summary>
    internal static TextBox Typed(string Value,double Width,Action<string> Changed){
        var Box=new TextBox{Text=Value,MinWidth=UiScale.Size(Width)};
        void Finish(){
            if(Box.Text==Value){return;}
            Value=Box.Text;
            Changed(Box.Text.Trim());
        }
        Box.LostFocus+=(_,_)=>Finish();
        Box.KeyDown+=(_,Args)=>{if(Args.Key==Windows.System.VirtualKey.Enter){Finish();}};
        return Box;
    }

    internal static NumberBox Number(double Value,double Least,double Most,double Step,Action<double> Changed){
        var Made=new NumberBox{Minimum=Least,Maximum=Most,SmallChange=Step,Value=Value,MinWidth=UiScale.Size(72)};
        Made.ValueChanged+=(_,Args)=>{if(!double.IsNaN(Args.NewValue)&&Args.NewValue!=Args.OldValue){Changed(Args.NewValue);}};
        return Made;
    }
}
