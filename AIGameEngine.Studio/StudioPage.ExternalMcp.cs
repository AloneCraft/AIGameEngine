using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using ModelContextProtocol.Client;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private static readonly JsonSerializerOptions McpDisplayJson=new(){WriteIndented=true};
    private static string McpProfileDirectory=>Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIGameEngine","McpServers");
    private async void OpenExternalMcpTools(object Sender,RoutedEventArgs Args){
        this.SettingsDock.Visibility=Visibility.Collapsed;
        using var DialogLifetime=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        var Servers=new ComboBox{Header="登録済みサーバー",DisplayMemberPath=nameof(McpServerProfile.Name),
            HorizontalAlignment=HorizontalAlignment.Stretch};
        var Name=new TextBox{Header="サーバー名",Padding=new Thickness(1)};
        var Command=new TextBox{Header="実行ファイルまたはコマンド",Padding=new Thickness(1)};
        var Arguments=new TextBox{Header="引数（JSON 配列）",Text="[]",Padding=new Thickness(1)};
        var Add=new Button{Content="新規"};
        var Save=new Button{Content="保存"};
        var Remove=new Button{Content="登録を削除",IsEnabled=false};
        var Connect=new Button{Content="接続"};
        var Disconnect=new Button{Content="切断",IsEnabled=false};
        var Tools=new ComboBox{Header="ツール",DisplayMemberPath=nameof(McpClientTool.Name),
            HorizontalAlignment=HorizontalAlignment.Stretch,IsEnabled=false};
        var Schema=new TextBox{Header="ツール定義",IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            MaxHeight=110,Padding=new Thickness(1),Visibility=Visibility.Collapsed};
        var Input=new TextBox{Header="ツールの引数（JSON オブジェクト）",Text="{}",AcceptsReturn=true,
            TextWrapping=TextWrapping.Wrap,MaxHeight=110,Padding=new Thickness(1),IsEnabled=false};
        var Invoke=new Button{Content="実行",IsEnabled=false};
        var Output=new TextBox{Header="結果",IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            MaxHeight=150,Padding=new Thickness(1),Visibility=Visibility.Collapsed};
        var Status=new TextBlock{TextWrapping=TextWrapping.Wrap};
        AutomationProperties.SetLiveSetting(Status,AutomationLiveSetting.Polite);
        var Commands=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,Children={Add,Save,Remove,Connect,Disconnect}};
        var Panel=new StackPanel{Spacing=2,Children={Servers,Name,Command,Arguments,Commands,Tools,Schema,Input,Invoke,Status,Output}};
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="外部 MCP ツール",
            Content=new ScrollViewer{Content=Panel,MaxHeight=540},CloseButtonText="閉じる"};
        McpClient?Client=null;
        Task?Pending=null;
        void Reload(Guid?Selected=null){
            if(!Directory.Exists(McpProfileDirectory)){
                Servers.ItemsSource=Array.Empty<McpServerProfile>();
                return;
            }
            var Profiles=new List<McpServerProfile>();
            foreach(var FileName in Directory.EnumerateFiles(McpProfileDirectory,"*.json")){
                if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(FileName),"N",out var Id)){continue;}
                try{
                    var Profile=JsonSerializer.Deserialize<McpServerProfile>(File.ReadAllText(FileName));
                    if(Profile is not null&&Profile.Id==Id&&Profile.Arguments is not null&&
                        !string.IsNullOrWhiteSpace(Profile.Name)&&!string.IsNullOrWhiteSpace(Profile.Command)){
                        Profiles.Add(Profile);
                    }
                }catch(JsonException){
                    Status.Text="読み込めない MCP サーバー登録があります。";
                }
            }
            Servers.ItemsSource=Profiles.OrderBy(Profile=>Profile.Name,StringComparer.CurrentCulture).ToArray();
            Servers.SelectedItem=Profiles.Find(Profile=>Profile.Id==Selected);
        }
        void SetBusy(bool Busy){
            var CanConfigure=!Busy&&Client is null;
            Servers.IsEnabled=Name.IsEnabled=Command.IsEnabled=Arguments.IsEnabled=Add.IsEnabled=Save.IsEnabled=CanConfigure;
            Remove.IsEnabled=CanConfigure&&Servers.SelectedItem is McpServerProfile;
            Connect.IsEnabled=CanConfigure&&Servers.SelectedItem is McpServerProfile;
            Tools.IsEnabled=Disconnect.IsEnabled=!Busy&&Client is not null;
            Input.IsEnabled=Invoke.IsEnabled=Tools.IsEnabled&&Tools.SelectedItem is McpClientTool;
        }
        async Task Execute(Func<Task>Action){
            try{
                SetBusy(true);
                Status.Text="";
                await Action();
            }catch(OperationCanceledException)when(DialogLifetime.IsCancellationRequested){
            }catch(Exception Error){
                Status.Text=Error.Message;
            }finally{
                SetBusy(false);
            }
        }
        Servers.SelectionChanged+=(_,_)=>{
            if(Servers.SelectedItem is McpServerProfile Profile){
                Name.Text=Profile.Name;
                Command.Text=Profile.Command;
                Arguments.Text=JsonSerializer.Serialize(Profile.Arguments);
            }
            SetBusy(false);
        };
        Add.Click+=(_,_)=>{
            Servers.SelectedIndex=-1;
            Name.Text=Command.Text="";
            Arguments.Text="[]";
            Name.Focus(FocusState.Programmatic);
        };
        Save.Click+=(_,_)=>Pending=Execute(()=>{
            var ServerName=Name.Text.Trim();
            var Executable=Command.Text.Trim();
            if(ServerName.Length==0||Executable.Length==0){
                throw new ArgumentException("サーバー名と起動コマンドを入力してください。");
            }
            var ArgsList=JsonSerializer.Deserialize<string[]>(Arguments.Text);
            if(ArgsList is null||ArgsList.Any(Argument=>Argument is null)){
                throw new ArgumentException("引数は文字列の JSON 配列で入力してください。");
            }
            var Id=(Servers.SelectedItem as McpServerProfile)?.Id??Guid.NewGuid();
            var Profile=new McpServerProfile(Id,ServerName,Executable,ArgsList);
            Directory.CreateDirectory(McpProfileDirectory);
            var FileName=ProfilePath(Id);
            var Temporary=Path.Combine(McpProfileDirectory,Guid.NewGuid().ToString("N")+".tmp");
            try{
                File.WriteAllText(Temporary,JsonSerializer.Serialize(Profile,McpDisplayJson));
                File.Move(Temporary,FileName,overwrite:true);
            }finally{
                File.Delete(Temporary);
            }
            Reload(Id);
            Status.Text="サーバーを登録しました。";
            return Task.CompletedTask;
        });
        Remove.Click+=(_,_)=>Pending=Execute(()=>{
            if(Servers.SelectedItem is McpServerProfile Profile){File.Delete(ProfilePath(Profile.Id));}
            Reload();
            Name.Text=Command.Text="";
            Arguments.Text="[]";
            Status.Text="登録を削除しました。";
            return Task.CompletedTask;
        });
        Connect.Click+=(_,_)=>Pending=Execute(async()=>{
            if(Servers.SelectedItem is not McpServerProfile Profile){return;}
            using var Timeout=CancellationTokenSource.CreateLinkedTokenSource(DialogLifetime.Token);
            Timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var Connection=await McpClient.CreateAsync(new StdioClientTransport(new(){
                Name=Profile.Name,Command=Profile.Command,Arguments=Profile.Arguments
            }),cancellationToken:Timeout.Token);
            try{
                var Listed=await Connection.ListToolsAsync(cancellationToken:Timeout.Token);
                DialogLifetime.Token.ThrowIfCancellationRequested();
                Client=Connection;
                Tools.ItemsSource=Listed;
                Status.Text=$"{Profile.Name} に接続しました · {Listed.Count} 件";
            }catch{
                await Connection.DisposeAsync();
                throw;
            }
        });
        Disconnect.Click+=(_,_)=>Pending=Execute(async()=>{
            var Connection=Client;
            Client=null;
            Tools.ItemsSource=null;
            Output.Visibility=Visibility.Collapsed;
            if(Connection is not null){await Connection.DisposeAsync();}
            Status.Text="切断しました。";
        });
        Tools.SelectionChanged+=(_,_)=>{
            if(Tools.SelectedItem is McpClientTool Tool){
                Schema.Text=Tool.Description+Environment.NewLine+JsonSerializer.Serialize(Tool.JsonSchema,McpDisplayJson);
                Schema.Visibility=Visibility.Visible;
                Input.Text="{}";
            }else{
                Schema.Visibility=Visibility.Collapsed;
            }
            Input.IsEnabled=Invoke.IsEnabled=Tools.IsEnabled&&Tools.SelectedItem is McpClientTool;
        };
        Invoke.Click+=(_,_)=>Pending=Execute(async()=>{
            if(Client is not{}Connection||Tools.SelectedItem is not McpClientTool Tool){return;}
            Output.Visibility=Visibility.Collapsed;
            var Parameters=JsonSerializer.Deserialize<Dictionary<string,object?>>(Input.Text)
                ??throw new ArgumentException("引数は JSON オブジェクトで入力してください。");
            var Result=await Connection.CallToolAsync(Tool.Name,Parameters,cancellationToken:DialogLifetime.Token);
            Output.Text=JsonSerializer.Serialize(Result,McpDisplayJson);
            Output.Visibility=Visibility.Visible;
            if(Result.IsError==true){
                Status.Text="ツールがエラーを返しました。";
            }else{
                Status.Text="実行が完了しました。";
            }
        });
        try{
            Reload();
            SetBusy(false);
            await Dialog.ShowAsync();
        }catch(Exception Error){
            this.ShowError(Error);
        }finally{
            DialogLifetime.Cancel();
            if(Pending is not null){await Pending;}
            if(Client is not null){
                try{await Client.DisposeAsync();}catch(Exception Error){this.ShowError(Error);}
            }
        }
    }
    private static string ProfilePath(Guid Id)=>Path.Combine(McpProfileDirectory,Id.ToString("N")+".json");
    private sealed record McpServerProfile(Guid Id,string Name,string Command,string[]Arguments);
}
