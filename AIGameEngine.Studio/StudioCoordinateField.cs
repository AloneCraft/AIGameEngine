using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
namespace AIGameEngine.Studio;
internal static class StudioCoordinateField{
    internal static FrameworkElement Create(TextBox input,string raw,int digits){
        input.Text=raw;
        input.TextAlignment=TextAlignment.Right;
        var normal=new Run();
        var faint=new Run();
        var exponent=new Run();
        var display=new TextBlock{TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
            IsHitTestVisible=false,Margin=new Thickness(1),MaxLines=1,TextWrapping=TextWrapping.NoWrap};
        display.Inlines.Add(normal);
        display.Inlines.Add(faint);
        display.Inlines.Add(exponent);
        var grid=new Grid();
        grid.Children.Add(input);
        grid.Children.Add(display);
        var transparent=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var localForeground=input.ReadLocalValue(Control.ForegroundProperty);
        SolidColorBrush ReadableForeground(){
            if(localForeground is SolidColorBrush 指定の色){
                return 指定の色;
            }
            if(input.ActualTheme==ElementTheme.Dark){
                return new SolidColorBrush(Microsoft.UI.Colors.White);
            }else{
                return new SolidColorBrush(Microsoft.UI.Colors.Black);
            }
        }
        void ShowValue(){
            var parts=StudioNumberFormat.Split(input.Text,digits);
            normal.Text=parts.Normal;
            faint.Text=parts.Faint;
            exponent.Text=parts.Exponent;
            display.FontSize=input.FontSize;
            display.FontFamily=input.FontFamily;
            var brush=ReadableForeground();
            display.Foreground=brush;
            normal.Foreground=brush;
            exponent.Foreground=brush;
            faint.Foreground=new SolidColorBrush(brush.Color){Opacity=.52};
            input.Foreground=transparent;
            display.Visibility=Visibility.Visible;
        }
        void ShowEditor(){
            display.Visibility=Visibility.Collapsed;
            input.Foreground=ReadableForeground();
        }
        input.GotFocus+=(_,_)=>ShowEditor();
        input.LostFocus+=(_,_)=>ShowValue();
        input.TextChanged+=(_,_)=>{if(input.FocusState==FocusState.Unfocused){ShowValue();}};
        grid.Loaded+=(_,_)=>{if(input.FocusState==FocusState.Unfocused){ShowValue();}};
        grid.ActualThemeChanged+=(_,_)=>{if(input.FocusState==FocusState.Unfocused){ShowValue();}};
        ShowValue();
        return grid;
    }
}
