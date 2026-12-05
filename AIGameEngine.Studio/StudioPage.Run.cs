using System.Diagnostics;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private BrowserGamePreview?BrowserPreview;
    private(string Platform,bool Aot)SelectedTarget=>(string)((ComboBoxItem)this.BuildTarget.SelectedItem).Tag switch{
        "AndroidAot"=>("Android",true),
        "BrowserAot"=>("Browser",true),
        string Platform=>(Platform,false)
    };
    private async Task BuildForRun(string Name,string Target,bool Aot,bool LaunchAndroid,string?PublishDirectory=null){
        BuildResult Result;
        if(LaunchAndroid){
            Result=await this.Workspace.DeployAndroid(Name,this.Lifetime.Token,Aot,Vulkan:Target=="AndroidVulkan");
        }else if(PublishDirectory!=null){
            Result=await this.Workspace.PublishBrowserPreview(Name,PublishDirectory,this.Lifetime.Token,Aot);
        }else{
            Result=await this.Workspace.Build(Name,this.Lifetime.Token,Target,Aot);
        }
        this.Inspector.Text=Result.Output;
        this.LogTab.IsChecked=true;
        this.Inspector.Visibility=Visibility.Visible;
        if(Result.ExitCode!=0){
            string 選んだ値;
            if(LaunchAndroid){
                選んだ値="Android での実行に失敗しました。端末の接続と下部のビルドログを確認してください。";
            }else{
                選んだ値="ビルドに失敗しました。下部のビルドログを確認してください。";
            }
            throw new IOException(選んだ値);
        }
    }
    private async void RunGame(object Sender,RoutedEventArgs Args)=>await this.Run(Sender,Name=>{
        var(Target,Aot)=this.SelectedTarget;
        return this.RunSelectedGame(Name,Target,Aot);
    });
    private async Task RunSelectedGame(string Name,string Target,bool Aot){
        bool Android=Target is"Android"or"AndroidVulkan";
        if(Android){
            this.Status.Text="Android 端末にインストールしています…";
        }else{
            this.Status.Text="実行用にビルドしています…";
        }
        if(Target=="Browser"&&this.BrowserPreview is{}Previous){
            this.BrowserPreview=null;
            await Previous.DisposeAsync();
        }
        string?PublishDirectory;
        if(Target=="Browser"){
            string 前の値=this.Workspace.GameDirectory(Name);
            string 選んだ値;
            if(Aot){
                選んだ値="browser-preview-aot";
            }else{
                選んだ値="browser-preview";
            }
            PublishDirectory=Path.Combine(前の値,".cge",選んだ値);
        }else{
            PublishDirectory=null;
        }
        await this.BuildForRun(Name,Target,Aot,Android,PublishDirectory);
        if(Target=="Browser"){
            var Root=Path.Combine(PublishDirectory!,"wwwroot");
            var Preview=await BrowserGamePreview.Start(Root,this.Lifetime.Token);
            try{
                this.Lifetime.Token.ThrowIfCancellationRequested();
                using var Browser=Process.Start(new ProcessStartInfo(Preview.Url){UseShellExecute=true});
            }catch{
                await Preview.DisposeAsync();
                throw;
            }
            this.BrowserPreview=Preview;
            this.Status.Text="ブラウザー · "+Preview.Url;
        }else if(Target=="Windows"){
            var Dll=Playtest.AssemblyPath(this.Workspace,Name);
            var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Dll)!,UseShellExecute=false,CreateNoWindow=true};
            Info.ArgumentList.Add(Dll);
            using var GameProcess=Process.Start(Info)??throw new IOException("ゲームを起動できません。");
            this.Status.Text="Windows ゲームを起動しました";
        }else{
            if(Target=="AndroidVulkan"){
                this.Status.Text="Android · Vulkan を起動しました";
            }else{
                this.Status.Text="Android 端末で起動しました";
            }
        }
        this.Feedback("saved",this.StatusPanel);
    }
}
