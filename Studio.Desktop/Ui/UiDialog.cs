namespace AIGameEngine.Studio;

/// <summary>確認と短い入力に使うダイアログ。画面とは別の場所に出るため、共通スタイルを自分で持つ。</summary>
public sealed partial class UiDialog:ContentDialog {
    public UiDialog(){
        this.DefaultStyleKey=typeof(ContentDialog);
        this.RequestedTheme=ElementTheme.Dark;
        var Theme=new StudioTheme();
        this.Resources.MergedDictionaries.Add(Theme);
        this.Resources["ContentDialogPadding"]=new Thickness(2);
        this.Background=Ui.Brush("UiPanel");
        this.Foreground=Ui.Brush("UiInk");
        this.CornerRadius=new CornerRadius(0);
        this.BorderThickness=new Thickness(0);
        this.PrimaryButtonStyle=(Style)Theme["UiDialogPrimary"];
        this.CloseButtonStyle=(Style)Theme["UiDialogButton"];
    }
}
