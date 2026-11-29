using Microsoft.UI.Xaml.Data;

namespace AIGameEngine.Studio;

public sealed class ProjectFileLineHeight:IValueConverter {
    public object Convert(object Value,Type TargetType,object Parameter,string Language)=>
        Value is double FontSize?Math.Ceiling(FontSize*7/6):14d;

    public object ConvertBack(object Value,Type TargetType,object Parameter,string Language)=>
        throw new NotSupportedException();
}
