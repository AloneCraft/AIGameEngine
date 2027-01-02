using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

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
                this.PlayStatus.Text=T("保存できないため、実行しません。ファイル画面の下に理由があります。","Not run because it cannot be saved. The reason is at the bottom of the Files screen.","No se ejecuta porque no se puede guardar. El motivo está al pie de la pantalla de archivos.","由于无法保存，未运行。原因见文件画面下方。","저장할 수 없어 실행하지 않습니다. 이유는 파일 화면 아래에 있습니다.");
                return;
            }
            var Project=Pane.CurrentProject;
            if(Project==null){
                var Ready=await BrowserPlayer.Projects();
                if(Ready.Length!=1){
                    this.PlayStatus.Text=T("ファイル画面で、実行するプロジェクトのファイルを 1 つ開いてください。","On the Files screen, open one file of the project to run.","En la pantalla de archivos, abra un archivo del proyecto que quiere ejecutar.","请在文件画面中打开要运行项目的任一文件。","파일 화면에서 실행할 프로젝트의 파일을 하나 여세요.");
                    return;
                }
                Project=Ready[0];
            }
            this.Preparing=Project;
            this.Cancelled=false;
            this.StopButton.Visibility=Visibility.Visible;
            this.StartPlayStep(T("変更を調べています","Checking changes","Comprobando cambios","正在检查更改","변경을 확인하는 중"));
            var Answer=await BrowserPlayer.Prepare(Project,(Step,Count)=>{
                if(Step=="opening"){this.StartPlayStep(T("コンパイラーを準備しています。最初だけ時間がかかります","Preparing the compiler. Only the first time takes a while","Preparando el compilador. Solo tarda la primera vez","正在准备编译器。仅首次需要一些时间","컴파일러를 준비하는 중입니다. 처음에만 시간이 걸립니다"));}
                else{this.StartPlayStep(T($"変わったファイル {Count} 個をコンパイルしています",$"Compiling {Count} changed files",$"Compilando {Count} archivos modificados",$"正在编译 {Count} 个更改的文件",$"바뀐 파일 {Count}개를 컴파일하는 중"));}
            });
            this.EndPlayStep();
            if(this.Cancelled){
                this.PlayStatus.Text=T("中止しました。","Cancelled.","Cancelado.","已取消。","중지했습니다.");
                return;
            }
            await this.ShowAnswer(Project,Answer);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.EndPlayStep();
            if(this.Cancelled){this.PlayStatus.Text=T("中止しました。","Cancelled.","Cancelado.","已取消。","중지했습니다.");}
            else{
                this.PlayStatus.Text=T("実行できませんでした。","Could not run.","No se pudo ejecutar.","运行失败。","실행할 수 없었습니다.");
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
                this.PlayStatus.Text=Project+T(" には、ブラウザーで動かすための束がありません。"," has no bundle for running in a browser."," no tiene un paquete para ejecutarse en el navegador."," 没有可在浏览器中运行的包。","에는 브라우저에서 실행할 번들이 없습니다.");
                this.ShowPlayLog(T("Windows で、エンジンのフォルダーから「dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit ゲーム名」を実行して束を作り、「フォルダーを取り込む」でプロジェクトを取り込み直してください。\n編集したファイルは、取り込み直しても上書きされません。","On Windows, run \"dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit <game name>\" from the engine folder to build the bundle, then import the project again with \"Import folder\".\nImporting again does not overwrite files you edited.","En Windows, ejecute «dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit <nombre del juego>» desde la carpeta del motor para crear el paquete y vuelva a importar el proyecto con «Importar carpeta».\nAl volver a importar no se sobrescriben los archivos editados.","请在 Windows 上从引擎文件夹运行“dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit 游戏名”生成包，然后用“导入文件夹”重新导入项目。\n已编辑的文件在重新导入时不会被覆盖。","Windows에서 엔진 폴더에서 \"dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit 게임이름\"을 실행해 번들을 만들고, \"폴더 가져오기\"로 프로젝트를 다시 가져오세요.\n편집한 파일은 다시 가져와도 덮어쓰지 않습니다."));
                return;
            case "stale":
                this.PlayStatus.Text=T("束を作り直さないと動かせない変更があります。古い版は動かしません。","Some changes require rebuilding the bundle. The old version is not run.","Hay cambios que obligan a volver a crear el paquete. No se ejecuta la versión antigua.","有些更改必须重新生成包才能运行。不会运行旧版本。","번들을 다시 만들어야 하는 변경이 있습니다. 이전 버전은 실행하지 않습니다.");
                this.ShowPlayLog(T("素材、プロジェクトの設定、ファイルの追加と削除は、ブラウザーの中では組み込めません。\n束を作ったときと違うファイル：","Assets, project settings, and added or removed files cannot be built inside the browser.\nFiles that differ from when the bundle was made: ","Los recursos, los ajustes del proyecto y los archivos añadidos o eliminados no se pueden incorporar dentro del navegador.\nArchivos distintos de cuando se creó el paquete: ","素材、项目设置以及文件的增删无法在浏览器内构建。\n与生成包时不同的文件：","에셋, 프로젝트 설정, 파일 추가·삭제는 브라우저 안에서 반영할 수 없습니다.\n번들을 만들 때와 다른 파일: ")+string.Join(T("、",", ",", ","、",", "),Answer.GetProperty("files").EnumerateArray().Select(File=>File.GetString()))
                    +Rest(Answer.GetProperty("count").GetInt32(),Answer.GetProperty("files").GetArrayLength())+T("\nWindows で束を作り直し、取り込み直してください。","\nRebuild the bundle on Windows and import it again.","\nVuelva a crear el paquete en Windows e impórtelo de nuevo.","\n请在 Windows 上重新生成包并重新导入。","\nWindows에서 번들을 다시 만들고 다시 가져오세요."));
                return;
            case "failed":
                var Errors=Answer.GetProperty("errors");
                this.PlayStatus.Text=T($"誤りが {Answer.GetProperty("count").GetInt32()} 件あるため、実行しません。",$"Not run because there are {Answer.GetProperty("count").GetInt32()} errors.",$"No se ejecuta porque hay {Answer.GetProperty("count").GetInt32()} errores.",$"有 {Answer.GetProperty("count").GetInt32()} 个错误，未运行。",$"오류가 {Answer.GetProperty("count").GetInt32()}건 있어 실행하지 않습니다.");
                this.ShowPlayLog(string.Join("\n",Errors.EnumerateArray().Select(static Item=>Item.GetString()))
                    +Rest(Answer.GetProperty("count").GetInt32(),Errors.GetArrayLength()));
                return;
        }
        this.Playing=true;
        this.ClearInput();
        this.PlayArea.Visibility=Visibility.Visible;
        this.UpdateLayout();
        this.PlacePlay();
        this.PlayStatus.Text=T("ゲームを開いています","Opening the game","Abriendo el juego","正在打开游戏","게임을 여는 중");
        if(Answer.GetProperty("baked").GetArrayLength()>0){
            this.ShowPlayLog(T("シーンを変えましたが、歩ける場所の地図と割れた形は、束を作ったときのままです。床や壁を動かしたときは、Windows で束を作り直してください。","The scene was changed, but the walkable-area map and the fracture shapes are as they were when the bundle was made. If you moved floors or walls, rebuild the bundle on Windows.","La escena cambió, pero el mapa de zonas transitables y las formas de fractura siguen como al crear el paquete. Si movió suelos o paredes, vuelva a crear el paquete en Windows.","场景已更改，但可行走区域地图和破碎形状仍是生成包时的状态。如果移动了地板或墙壁，请在 Windows 上重新生成包。","씬을 바꿨지만 걸을 수 있는 영역 지도와 파괴 형태는 번들을 만들 때 그대로입니다. 바닥이나 벽을 옮겼다면 Windows에서 번들을 다시 만드세요."));
        }
        var Took=Answer.GetProperty("preparedMs").GetDouble()/1000;
        await BrowserPlayer.Start(Project,Answer.GetProperty("run").GetString()!,(Kind,Text,Stopped)=>{
            if(!this.Playing){return;}
            if(Kind=="shown"){
                if(!this.PlayFailed){this.PlayStatus.Text=T($"実行中 · 用意 {Took:0.0} 秒 · 開くまで {int.Parse(Text)/1000.0:0.0} 秒",$"Running · prepared in {Took:0.0} s · opened in {int.Parse(Text)/1000.0:0.0} s",$"En ejecución · preparación {Took:0.0} s · apertura {int.Parse(Text)/1000.0:0.0} s",$"运行中 · 准备 {Took:0.0} 秒 · 打开用时 {int.Parse(Text)/1000.0:0.0} 秒",$"실행 중 · 준비 {Took:0.0}초 · 열기까지 {int.Parse(Text)/1000.0:0.0}초");}
                return;
            }
            if(Stopped){
                this.PlayFailed=true;
                this.PlayStatus.Text=T("ゲームで誤りが起きました。","An error occurred in the game.","Se produjo un error en el juego.","游戏中发生了错误。","게임에서 오류가 발생했습니다.");
            }
            this.ShowPlayLog(this.PlayLines.Length==0?Text:this.PlayLines+"\n"+Text);
        });
    }
    private bool PlayFailed;
    private static string Rest(int Count,int Shown){
        if(Count>Shown){return T($"\nほか {Count-Shown} 件",$"\n{Count-Shown} more",$"\n{Count-Shown} más",$"\n另有 {Count-Shown} 项",$"\n그 밖에 {Count-Shown}건");}
        return "";
    }

    private void StopPlay(){
        if(this.Preparing is {} Project){
            this.Cancelled=true;
            this.StartPlayStep(T("中止しています","Cancelling","Cancelando","正在取消","중지하는 중"));
            BrowserPlayer.Cancel(Project);
            return;
        }
        if(!this.Playing){return;}
        this.Playing=false;
        this.PlayFailed=false;
        BrowserPlayer.Stop();
        this.PlayArea.Visibility=Visibility.Collapsed;
        this.StopButton.Visibility=Visibility.Collapsed;
        this.PlayStatus.Text=T("停止しました。","Stopped.","Detenido.","已停止。","정지했습니다.");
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
    private void ShowPlayStep()=>this.PlayStatus.Text=T($"{this.PlayStep} · {this.PlayWait.Elapsed.TotalSeconds:0} 秒",$"{this.PlayStep} · {this.PlayWait.Elapsed.TotalSeconds:0} s",$"{this.PlayStep} · {this.PlayWait.Elapsed.TotalSeconds:0} s",$"{this.PlayStep} · {this.PlayWait.Elapsed.TotalSeconds:0} 秒",$"{this.PlayStep} · {this.PlayWait.Elapsed.TotalSeconds:0}초");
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
