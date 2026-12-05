using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private string FabExportFolder="";
    private const int DefaultFabPort=31337;
    private int?FabPort;
    private async void ImportFromFab(object Sender,RoutedEventArgs Args){
        try{
            if(this.Game is not{}Game){throw new InvalidOperationException("先にゲームを開いてください。");}
            var LauncherPort=FabSocket.ReadLauncherPort();
            var Port=new NumberBox{Header="ソケットポート",Value=this.FabPort??LauncherPort??DefaultFabPort,Minimum=1024,Maximum=65535,TextAlignment=TextAlignment.Right};
            var Panel=new StackPanel{Spacing=2};
            Panel.Children.Add(new HyperlinkButton{Content="Fab を開く",NavigateUri=new Uri("https://www.fab.com/")});
            Panel.Children.Add(new TextBlock{Text="Epic Games Launcher の Fab で Custom (socket port) を選び、同じポート番号を指定します。",TextWrapping=TextWrapping.Wrap});
            Panel.Children.Add(Port);
            var Connect=new ContentDialog{Title="Fab に接続",XamlRoot=this.XamlRoot,Content=Panel,
                PrimaryButtonText="受信を開始",SecondaryButtonText="書き出しフォルダー",CloseButtonText="閉じる"};
            Port.ValueChanged+=(_,_)=>Connect.IsPrimaryButtonEnabled=Port.Value is>=1024 and<=65535&&Port.Value==Math.Truncate(Port.Value);
            switch(await Connect.ShowAsync()){
            case ContentDialogResult.Primary:
                var SelectedPort=(int)Port.Value;
                if(SelectedPort==(LauncherPort??DefaultFabPort)){
                    this.FabPort=null;
                }else{
                    this.FabPort=SelectedPort;
                }
                var Paths=await this.ReceiveFabExport(SelectedPort);
                if(Paths==null){return;}
                if(Paths.Length==0){throw new InvalidDataException("Fab のデータに .blend、.fbx、.glb、.gltf のファイル参照がありません。Fab で書き出し形式を確認してください。");}
                await this.ChooseFabFile(Paths,PathName=>{
                    if(this.Game==Game){
                        return this.ImportAssetPath(PathName);
                    }else{
                        return Task.CompletedTask;
                    }
                });
                break;
            case ContentDialogResult.Secondary:
                await this.ImportFabFolder();
                break;
            }
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){
        }catch(Exception Error){this.ShowError(Error);}
    }
    private async Task<string[]?>ReceiveFabExport(int Port){
        var Listener=FabSocket.Listen(Port);
        using var Cancel=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        var Waiting=new ContentDialog{Title="Fab の書き出しを待機中",XamlRoot=this.XamlRoot,
            Content=new TextBlock{Text=$"ポート {Port} で待機しています。Fab で素材の形式を選び、Export を押してください。",TextWrapping=TextWrapping.Wrap},
            CloseButtonText="受信を中止"};
        try{
            var Dialog=Waiting.ShowAsync().AsTask();
            var Receive=FabSocket.ReceiveAsync(Listener,Cancel.Token);
            if(await Task.WhenAny(Dialog,Receive)==Dialog){
                Cancel.Cancel();
                try{await Receive;}catch(OperationCanceledException)when(Cancel.IsCancellationRequested){}
                return null;
            }
            Waiting.Hide();
            await Dialog;
            return await Receive;
        }finally{Listener.Stop();}
    }
    private async Task ImportFabFolder(){
        if(this.Game is not{}Game){return;}
        var Folder=new TextBox{Header="Fab のエクスポート先",Text=this.FabExportFolder};
        var Settings=new StackPanel{Spacing=2};
        Settings.Children.Add(new TextBlock{Text="Fab Launcher の Custom (disk location) に設定したフォルダーを指定してください。",TextWrapping=TextWrapping.Wrap});
        Settings.Children.Add(Folder);
        var Prompt=new ContentDialog{Title="Fab から取り込む",XamlRoot=this.XamlRoot,Content=Settings,
            PrimaryButtonText="素材を探す",CloseButtonText="閉じる",IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Folder.Text)};
        Folder.TextChanged+=(_,_)=>Prompt.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Folder.Text);
        if(await Prompt.ShowAsync()!=ContentDialogResult.Primary){return;}
        var PathName=Path.GetFullPath(Folder.Text.Trim().Trim('"'));
        var Files=await Task.Run(()=>ListFabFiles(PathName),this.Lifetime.Token);
        this.FabExportFolder=PathName;
        if(Files.Length==0){throw new InvalidDataException("このフォルダーに .blend、.fbx、.glb、.gltf が見つかりません。ZIP の場合は先に展開してください。");}
        await this.ChooseFabFile(Files,FileName=>{
            if(this.Game==Game){
                return this.ImportAssetPath(Path.Combine(PathName,FileName));
            }else{
                return Task.CompletedTask;
            }
        });
    }
    private async Task ChooseFabFile(string[]Files,Func<string,Task>Import){
        var Choices=new ListView{ItemsSource=Files,MaxHeight=360,SelectionMode=ListViewSelectionMode.Single,
            ItemContainerStyle=(Style)this.Resources["CompactListRow"],FontSize=this.Files.FontSize};
        var Select=new ContentDialog{Title="取り込む Fab ファイル",XamlRoot=this.XamlRoot,Content=Choices,
            PrimaryButtonText="取り込む",CloseButtonText="閉じる",IsPrimaryButtonEnabled=false};
        Choices.SelectionChanged+=(_,_)=>Select.IsPrimaryButtonEnabled=Choices.SelectedItem!=null;
        if(await Select.ShowAsync()!=ContentDialogResult.Primary||Choices.SelectedItem is not string FileName){return;}
        await Import(FileName);
        this.AssetLibraryToggle.IsChecked=true;
    }
    private static string[]ListFabFiles(string DirectoryName){
        const int Limit=500;
        var Options=new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=12,IgnoreInaccessible=true,
            AttributesToSkip=System.IO.FileAttributes.ReparsePoint};
        var Files=Directory.EnumerateFiles(DirectoryName,"*",Options).Where(FabSocket.IsModel).Take(Limit+1).ToArray();
        if(Files.Length>Limit){throw new InvalidDataException("ファイルが多いため、Fab の商品フォルダーを指定してください。");}
        return Files.Select(FileName=>Path.GetRelativePath(DirectoryName,FileName)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
