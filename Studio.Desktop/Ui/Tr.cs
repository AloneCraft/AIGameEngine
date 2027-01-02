using AIGameEngine.Contracts;
using Microsoft.UI.Xaml.Markup;

namespace AIGameEngine.Studio;

/// <summary>XAML の文字を、選んでいる表示言語で返す。訳は使う場所に並べて書く。</summary>
public sealed partial class Tr:MarkupExtension{
    public string Ja{get;set;}="";
    public string En{get;set;}="";
    public string Es{get;set;}="";
    public string Zh{get;set;}="";
    public string Ko{get;set;}="";
    protected override object ProvideValue()=>UiText.T(this.Ja,this.En,this.Es,this.Zh,this.Ko);
}
