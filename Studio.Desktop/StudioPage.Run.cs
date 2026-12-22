using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private BrowserGamePreview? BrowserPreview;
    private (string Platform,bool Aot) SelectedTarget=>this.TargetTag switch {
        "AndroidAot"=>("Android",true),
        "BrowserAot"=>("Browser",true),
        string Platform=>(Platform,false)
    };

    private async Task BuildForRun(string Name,string Target,bool Aot,bool LaunchAndroid,string? PublishDirectory=null){
        await this.BuildTurn.WaitAsync(this.Lifetime.Token);
        BuildResult Result;
        var Began=DateTime.UtcNow;
        try{
            Result=LaunchAndroid
                ?await this.Workspace.DeployAndroid(Name,this.Lifetime.Token,Aot)
                :PublishDirectory!=null
                    ?await this.Workspace.PublishBrowserPreview(Name,PublishDirectory,this.Lifetime.Token,Aot)
                    :await this.Workspace.Build(Name,this.Lifetime.Token,Target,Aot);
            if(Result.ExitCode==0&&Target=="Windows"){MarkBuilt(this.Workspace.GameDirectory(Name),Began);}
        }finally{this.BuildTurn.Release();}
        this.Inspector.Text=Result.Output;
        if(Result.ExitCode!=0){
            this.Inspector.Text=WithErrorsFirst(Result.Output);
            this.LogTab.IsChecked=true;
            // 直前に成功したときの型を使い続けるので、最新のコードとは違うことがあると知らせる。
            this.CatalogStale=this.Catalog!=null;
            this.RefreshDetail();
            throw new IOException(LaunchAndroid
                ?"Android での実行に失敗しました。端末の接続と下部のビルドログを確認してください。"
                :"ビルドに失敗しました。下部のビルドログを確認してください。");
        }
        // ビルドで C# の型の一覧が新しくなるので、詳細の欄を合わせる。
        this.ReadCatalog();
        this.RefreshDetail();
        if(Target=="Windows"){this.RestartGameView();}
    }

    /// <summary>長い出力の中からエラーの行を抜き出し、先頭に並べる。元の出力もその下に残す。</summary>
    private static string WithErrorsFirst(string Output){
        var Errors=Output.Split('\n').Select(Line=>Line.Trim()).Where(Line=>System.Text.RegularExpressions.Regex.IsMatch(Line,@"\berror [A-Z]+\d+"))
            // MSBuild は同じエラーを最後にもう一度並べる。末尾のプロジェクトのパスは、どの行も同じなので省く。
            .Select(Line=>System.Text.RegularExpressions.Regex.Replace(Line,@"\s*\[[^\[\]]+proj[^\[\]]*\]$","")).Distinct().ToArray();
        if(Errors.Length==0){return Output;}
        return $"エラー {Errors.Length} 件"+Environment.NewLine+string.Join(Environment.NewLine,Errors)
            +Environment.NewLine+Environment.NewLine+"すべての出力"+Environment.NewLine+Output;
    }

    private async void RunGame(object Sender,RoutedEventArgs Args)=>await this.Run(Sender,async Name=>{
        var (Target,Aot)=this.SelectedTarget;
        this.Status.Text=Target=="Android"?"Android 端末にインストールしています…":"実行用にビルドしています…";
        if(Target=="Browser"&&this.BrowserPreview is { } Previous){
            this.BrowserPreview=null;
            await Previous.DisposeAsync();
        }
        var PublishDirectory=Target=="Browser"?Path.Combine(this.Workspace.GameDirectory(Name),".cge",Aot?"browser-preview-aot":"browser-preview"):null;
        await this.BuildForRun(Name,Target,Aot,Target=="Android",PublishDirectory);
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
            this.Status.Text="Android 端末で起動しました";
        }
        this.Feedback("saved",this.StatusPanel);
    });
}
