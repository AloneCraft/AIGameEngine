namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private string? AiApiKey;

    private void OpenAiConnection(object Sender,RoutedEventArgs Args){
        this.SettingsDock.Visibility=Visibility.Visible;
        this.SettingsScroll.ChangeView(null,0,null,true);
        this.AiApiKeyInput.Focus(FocusState.Programmatic);
    }

    private void ApplyAiKey(object Sender,RoutedEventArgs Args){
        var Key=this.AiApiKeyInput.Password.Trim();
        this.AiApiKeyInput.Password="";
        if(Key.Length==0||Key.Any(Character=>Character<'!'||Character>'~')){
            this.AiConnectionStatus.Text="API キーを入力してください。";
            return;
        }
        this.AiApiKey=Key;
        this.ClearAiKeyButton.IsEnabled=true;
        this.AiConnectionStatus.Text="OpenAI API を選択中（この起動中のみ）";
    }

    private void ClearAiKey(object Sender,RoutedEventArgs Args){
        this.AiApiKey=null;
        this.AiApiKeyInput.Password="";
        this.ClearAiKeyButton.IsEnabled=false;
        this.AiConnectionStatus.Text="Codex CLI";
    }
}
