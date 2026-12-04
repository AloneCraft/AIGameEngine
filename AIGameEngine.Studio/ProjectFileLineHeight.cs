using Microsoft.UI.Xaml.Data;
namespace AIGameEngine.Studio;
public sealed class ProjectFileLineHeight:IValueConverter{
    public object Convert(object Value,Type TargetType,object Parameter,string Language){
        if(Value is double FontSize){
            return Math.Ceiling(FontSize*7/6);
        }else{
            return 14d;
        }
    }
    public object ConvertBack(object Value,Type TargetType,object Parameter,string Language)=>
        throw new NotSupportedException();
}
