namespace AIGameEngine.Studio;

/// <summary>
/// ホイールで中身を拡大する領域の目印。目印の中では、Ctrl＋ホイールは画面全体の拡大に使わない。
/// 中身の拡大を持つ部品を作ったら、ホイールを受ける要素にこの目印を付ける。
/// </summary>
internal static class OwnWheel{
    private static readonly DependencyProperty Marked=DependencyProperty.RegisterAttached("Marked",typeof(bool),typeof(OwnWheel),new PropertyMetadata(false));
    internal static void Mark(DependencyObject Area)=>Area.SetValue(Marked,true);
    internal static bool Holds(object?Source){
        for(var Element=Source as DependencyObject;Element!=null;Element=VisualTreeHelper.GetParent(Element)){
            if((bool)Element.GetValue(Marked)){return true;}
        }
        return false;
    }
}
