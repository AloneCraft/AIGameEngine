using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AIGameEngine.Studio;

/// <summary>
/// ツールメニュー。分類を選ぶと、右にその道具が出る。道具の一覧は XAML の 1 か所にあり、
/// 全ツール検索と <c>tools/StudioCli</c> も同じ一覧を読む。
/// </summary>
public sealed partial class StudioPage{
    /// <summary>道具のボタン。<c>Tag</c> の最初の語が道具の番号。</summary>
    private void OpenTool(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Tool=((string)((FrameworkElement)Sender).Tag).Split(' ')[0];
        if(Tool=="seq.add-key"){
            this.SetCenter(Center.Timeline);
            this.AddTimelineKey(this.TimelineAddKeyButton,new RoutedEventArgs());
        }else if(Tool=="seq.export-video"){
            this.SetCenter(Center.Timeline);
            this.WriteTimelineVideoFiles(this.TimelineWriteFilesButton,new RoutedEventArgs());
        }else{
            this.OpenDccWorkspace(Tool);
        }
    });

    /// <summary>分類のボタンは、道具を選ぶ途中なので、押してもメニューを閉じない。</summary>
    private bool IsToolGroup(Button Item)=>this.ToolGroups.Children.Contains(Item);
    private IEnumerable<Button> ToolGroupButtons=>this.ToolGroups.Children.OfType<Button>();
    // メニューの層は、外へ出した窓へ移ることがあるので、メニューの中だけを探す。
    private StackPanel ToolPage(Button Group)=>(StackPanel)this.ToolMenu.FindName((string)Group.Tag);
    /// <summary>道具が入っている分類の名前。検索の言葉にする。</summary>
    private string ToolGroupName(Button Item)=>
        this.ToolGroupButtons.Where(Group=>this.ToolPage(Group).Children.Contains(Item)).Select(static Group=>Ui.GetLabel(Group)!).FirstOrDefault()??"";

    private void PickToolGroup(object Sender,RoutedEventArgs Args){
        var Picked=(Button)Sender;
        foreach(var Group in this.ToolGroupButtons){
            var Shown=Group==Picked;
            this.ToolPage(Group).Visibility=Shown?Visibility.Visible:Visibility.Collapsed;
            Group.Background=Ui.Brush(Shown?"UiVioletDim":"UiVoid");
        }
    }

    /// <summary>右矢印で分類の道具へ入り、左矢印で分類へ戻る。扱わなかったときは偽。</summary>
    private bool MoveInToolMenu(VirtualKey Key){
        if(this.ToolMenu.Visibility!=Visibility.Visible||this.XamlRoot is not {} Screen||FocusManager.GetFocusedElement(Screen) is not Button Focused){return false;}
        if(Key==VirtualKey.Right&&this.IsToolGroup(Focused)){
            this.PickToolGroup(Focused,new RoutedEventArgs());
            this.ToolPage(Focused).UpdateLayout();
            (FocusManager.FindFirstFocusableElement(this.ToolPage(Focused)) as Control)?.Focus(FocusState.Keyboard);
            return true;
        }
        if(Key!=VirtualKey.Left){return false;}
        var Back=this.ToolGroupButtons.FirstOrDefault(Group=>this.ToolPage(Group).Children.Contains(Focused));
        Back?.Focus(FocusState.Keyboard);
        return Back!=null;
    }
}
