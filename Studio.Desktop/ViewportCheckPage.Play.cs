using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

/// <summary>ブラウザー版の「実行」と「停止」。ゲームは、編集画面の上に重ねた枠の中で動く。</summary>
public sealed partial class ViewportCheckPage{
    private BrowserFilesPane? Workspace;
    /// <summary>用意している間のプロジェクト。</summary>
    private string? Preparing;
    private bool Cancelled;
    private bool Playing;
    private string PlayLines="";
    private readonly DispatcherTimer PlayClock=new(){Interval=TimeSpan.FromSeconds(1)};
    private readonly Stopwatch PlayWait=new();
    private string PlayStep="";

    internal void AttachPlay(BrowserFilesPane Pane){
        this.Workspace=Pane;
        this.PlayButton.Visibility=Visibility.Visible;
        this.PlayButton.Click+=async(_,_)=>await this.Play();
        this.StopButton.Click+=(_,_)=>this.StopPlay();
        this.ClosePlayLog.Click+=(_,_)=>this.ShowPlayLog("");
        this.PlayClock.Tick+=(_,_)=>this.ShowPlayStep();
        this.PlayArea.SizeChanged+=(_,_)=>this.PlacePlay();
        this.SizeChanged+=(_,_)=>this.PlacePlay();
    }

    private async Task Play(){
        if(this.Preparing!=null||this.Workspace is not {} Pane){return;}
        this.StopPlay();
        this.ShowPlayLog("");
        this.PlayStatus.Text="";
        this.PlayButton.IsEnabled=false;
        try{
            // ゲームが固まっても編集を失わないように、先に保存する。
            if(!await Pane.SaveForPlay()){
                this.PlayStatus.Text="保存できないため、実行しません。ファイル画面の下に理由があります。";
                return;
            }
            var Project=Pane.CurrentProject;
            if(Project==null){
                var Ready=await BrowserPlayer.Projects();
                if(Ready.Length!=1){
                    this.PlayStatus.Text="ファイル画面で、実行するプロジェクトのファイルを 1 つ開いてください。";
                    return;
                }
                Project=Ready[0];
            }
            this.Preparing=Project;
            this.Cancelled=false;
            this.StopButton.Visibility=Visibility.Visible;
            this.StartPlayStep("変更を調べています");
            var Answer=await BrowserPlayer.Prepare(Project,(Step,Count)=>{
                if(Step=="opening"){this.StartPlayStep("コンパイラーを準備しています。最初だけ時間がかかります");}
                else{this.StartPlayStep($"変わったファイル {Count} 個をコンパイルしています");}
            });
            this.EndPlayStep();
            if(this.Cancelled){
                this.PlayStatus.Text="中止しました。";
                return;
            }
            await this.ShowAnswer(Project,Answer);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.EndPlayStep();
            if(this.Cancelled){this.PlayStatus.Text="中止しました。";}
            else{
                this.PlayStatus.Text="実行できませんでした。";
                this.ShowPlayLog(Error.Message);
            }
        }finally{
            this.Preparing=null;
            this.PlayButton.IsEnabled=true;
            this.StopButton.Visibility=this.Playing?Visibility.Visible:Visibility.Collapsed;
        }
    }

    private async Task ShowAnswer(string Project,JsonElement Answer){
        switch(Answer.GetProperty("state").GetString()){
            case "nokit":
                this.PlayStatus.Text=Project+" には、ブラウザーで動かすための束がありません。";
                this.ShowPlayLog("Windows で、エンジンのフォルダーから「dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit ゲーム名」を実行して束を作り、「フォルダーを取り込む」でプロジェクトを取り込み直してください。\n編集したファイルは、取り込み直しても上書きされません。");
                return;
            case "stale":
                this.PlayStatus.Text="束を作り直さないと動かせない変更があります。古い版は動かしません。";
                this.ShowPlayLog("素材、プロジェクトの設定、ファイルの追加と削除は、ブラウザーの中では組み込めません。\n束を作ったときと違うファイル："+string.Join("、",Answer.GetProperty("files").EnumerateArray().Select(File=>File.GetString()))
                    +Rest(Answer.GetProperty("count").GetInt32(),Answer.GetProperty("files").GetArrayLength())+"\nWindows で束を作り直し、取り込み直してください。");
                return;
            case "failed":
                var Errors=Answer.GetProperty("errors");
                this.PlayStatus.Text=$"誤りが {Answer.GetProperty("count").GetInt32()} 件あるため、実行しません。";
                this.ShowPlayLog(string.Join("\n",Errors.EnumerateArray().Select(static Item=>Item.GetString()))
                    +Rest(Answer.GetProperty("count").GetInt32(),Errors.GetArrayLength()));
                return;
        }
        this.Playing=true;
        this.ClearInput();
        this.PlayArea.Visibility=Visibility.Visible;
        this.UpdateLayout();
        this.PlacePlay();
        this.PlayStatus.Text="ゲームを開いています";
        if(Answer.GetProperty("baked").GetArrayLength()>0){
            this.ShowPlayLog("シーンを変えましたが、歩ける場所の地図と割れた形は、束を作ったときのままです。床や壁を動かしたときは、Windows で束を作り直してください。");
        }
        var Took=Answer.GetProperty("preparedMs").GetDouble()/1000;
        await BrowserPlayer.Start(Project,Answer.GetProperty("run").GetString()!,(Kind,Text,Stopped)=>{
            if(!this.Playing){return;}
            if(Kind=="shown"){
                if(!this.PlayFailed){this.PlayStatus.Text=$"実行中 · 用意 {Took:0.0} 秒 · 開くまで {int.Parse(Text)/1000.0:0.0} 秒";}
                return;
            }
            if(Stopped){
                this.PlayFailed=true;
                this.PlayStatus.Text="ゲームで誤りが起きました。";
            }
            this.ShowPlayLog(this.PlayLines.Length==0?Text:this.PlayLines+"\n"+Text);
        });
    }
    private bool PlayFailed;
    private static string Rest(int Count,int Shown){
        if(Count>Shown){return $"\nほか {Count-Shown} 件";}
        return "";
    }

    private void StopPlay(){
        if(this.Preparing is {} Project){
            this.Cancelled=true;
            this.StartPlayStep("中止しています");
            BrowserPlayer.Cancel(Project);
            return;
        }
        if(!this.Playing){return;}
        this.Playing=false;
        this.PlayFailed=false;
        BrowserPlayer.Stop();
        this.PlayArea.Visibility=Visibility.Collapsed;
        this.StopButton.Visibility=Visibility.Collapsed;
        this.PlayStatus.Text="停止しました。";
    }

    /// <summary>ゲームの枠を、編集画面の場所に合わせる。XAML の単位は CSS の画素と同じ。</summary>
    private void PlacePlay(){
        if(!this.Playing){return;}
        var At=this.PlayArea.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
        BrowserPlayer.Place(At.X,At.Y,this.PlayArea.ActualWidth,this.PlayArea.ActualHeight);
    }

    private void StartPlayStep(string Text){
        this.PlayStep=Text;
        this.PlayWait.Restart();
        this.PlayClock.Start();
        this.ShowPlayStep();
    }
    private void ShowPlayStep()=>this.PlayStatus.Text=$"{this.PlayStep} · {this.PlayWait.Elapsed.TotalSeconds:0} 秒";
    private void EndPlayStep()=>this.PlayClock.Stop();

    /// <summary>長く動くゲームの記録で画面が重くならないように、新しいほうだけを残す。</summary>
    private void ShowPlayLog(string Text){
        const int Limit=65536;
        if(Text.Length>Limit){Text=Text[^Limit..];}
        this.PlayLines=Text;
        this.PlayLog.Text=Text;
        if(Text.Length==0){this.PlayLogPanel.Visibility=Visibility.Collapsed;}
        else{this.PlayLogPanel.Visibility=Visibility.Visible;}
    }
}
