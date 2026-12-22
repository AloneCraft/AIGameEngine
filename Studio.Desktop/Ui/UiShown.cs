using Microsoft.UI.Xaml.Data;

namespace AIGameEngine.Studio;

/// <summary>真のときだけ部品を表示する。</summary>
public sealed partial class UiShown:IValueConverter {
    public object Convert(object Value,Type Target,object Parameter,string Language){
        if(Value is true){return Visibility.Visible;}
        return Visibility.Collapsed;
    }
    public object ConvertBack(object Value,Type Target,object Parameter,string Language)=>throw new NotSupportedException();
}
