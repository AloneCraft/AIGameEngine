using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>公開の前の検査と、本物の画面を使う広報素材の書き出し。</summary>
public sealed partial class StudioPage{
    private const string LargeCover="看板.png";
    private const string SmallCover="看板_小.png";

    private DccReleasePackagePane CreateReleasePane(){
        var Name=this.Game!;
        return new(Text=>this.Status.Text=Text,this.CurrentGameDirectory,Name,
            new((Fps,Guide)=>DccReleaseAudit.Run(this.Workspace,Name,Fps,Guide),this.KeepReleaseAudit,this.WritePublicity,()=>this.ReadOpenScene() is {} Text?[..DccPublicityCamera.InScene(Text).Select(static Item=>Item.Name)]:[],()=>this.OpenProfile(this.ProfileButton,new RoutedEventArgs()),this.RevealFile),
            new(this.SaveBalanceToAssets,this.WriteBalanceToGame));
    }

    private void KeepReleaseAudit(DccReleaseAuditReport Report,string Saved){
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Release",T("公開の前の検査を保存: ","Save pre-release check: ","Guardar revisión previa al lanzamiento: ","保存发布前检查：","공개 전 검사 저장: ")+Saved,"Author",new Dictionary<string,string>{["OutputDir"]=Path.GetDirectoryName(Saved)!,["Passed"]=Report.Count(DccAuditState.Passed).ToString()});
    }

    private (Vector3 Position,Quaternion Rotation,float FovDegrees) PublicityView(string Camera,string Scene){
        if(Camera.Length>0){
            foreach(var (Name,At,Turn,Fov) in DccPublicityCamera.InScene(Scene)){
                if(Name==Camera){return (At,Turn,Fov);}
            }
            throw new InvalidOperationException(T($"カメラ「{Camera}」が、開いているシーンにありません。選び直してください。",$"Camera “{Camera}” isn't in the open scene. Choose again.",$"La cámara «{Camera}» no está en la escena abierta. Elige otra.",$"打开的场景中没有相机“{Camera}”。请重新选择。",$"카메라 “{Camera}”이(가) 열린 씬에 없습니다. 다시 고르세요."));
        }
        var (Position,Rotation)=this.NavigationPreview.ViewPose;
        return (Position,Rotation,this.NavigationPreview.Lens.FovY*180f/MathF.PI);
    }

    /// <summary>開いているシーンを、今の編集のままゲームと同じ描画で描き、看板 2 枚と予告映像にする。</summary>
    private async Task<DccPublicityFiles> WritePublicity(DccPublicityRecipe Recipe,Action<string> Progress,CancellationToken Asked){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("広報素材の書き出しは、Windows 版の Studio で使えます。","Exporting publicity material is available in the Windows version of Studio.","La exportación de material promocional está en la versión de Windows de Studio.","导出宣传素材仅支持 Windows 版 Studio。","홍보 자료 내보내기는 Windows판 Studio에서 쓸 수 있습니다."));}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token,Asked);
        var (Game,Scene,Root)=(this.Game!,this.RequireOpenScene(),this.CurrentGameDirectory());
        var Document=Recipe.ReadTimeline(Root);
        var ScenePath=this.Current?.Path;
        if(ScenePath==null||!IsScenePath(ScenePath)){ScenePath=this.OpenScenePath!;}
        var Usual=this.PublicityView(Recipe.Camera??"",Scene);
        Recipe.Save(Root);
        Progress(T("ゲームを用意しています…","Preparing the game…","Preparando el juego…","正在准备游戏…","게임을 준비 중…"));
        GameVersion Version;
        try{
            Version=await this.LatestVersion(Game,new(){[ScenePath]=DccTimelineVideo.Prepare(Document,Scene)},Stop.Token);
        }catch(GameBuildException Error){
            this.ExplainBuildError(Error);
            throw new InvalidOperationException(T("ゲームをビルドできないため、画面を描けません。理由はログにあります。","Can't render because the game fails to build. See the log for the reason.","No se puede dibujar porque el juego no compila. El motivo está en el registro.","游戏无法构建，不能绘制画面。原因见日志。","게임을 빌드할 수 없어 화면을 그릴 수 없습니다. 이유는 로그에 있습니다."),Error);
        }
        var Source=new GameViewSource(Version,SceneName(Scene));
        var Folder=Recipe.NewFolder(Root);
        var Output=Path.Combine(Root,Folder);
        try{
            var Made=await Task.Run(()=>{
                Directory.CreateDirectory(Output);
                foreach(var (Name,Width,Height) in new[]{(LargeCover,1920,1080),(SmallCover,1280,720)}){
                    Report(T($"看板を描いています… {Width}×{Height}",$"Rendering key art… {Width}×{Height}",$"Dibujando portada… {Width}×{Height}",$"正在绘制宣传图… {Width}×{Height}",$"대표 이미지를 그리는 중… {Width}×{Height}"));
                    // 小さい方も、縮めずにその大きさで描く
                    using var Still=new TimelineFrameRenderer(ViewHost,Source,Text=>SceneComposition.Expand(Text,Root),Usual,Stop.Token);
                    var Pixels=Still.Render(new(0,0,Width,Height,DccTimelineVideo.Prepare(Document,Scene),null,null,"",new(0,0f,0f,0f)));
                    PublicityPicture.DrawTitle(Pixels,Width,Height,Recipe.Title,Recipe.Tagline);
                    DccVideoFileWriter.WritePngRgba8(Path.Combine(Output,Name),Width,Height,Pixels);
                }
                var Count=DccTimelineVideo.FrameCount(Document,VideoFps);
                using var Renderer=new TimelineFrameRenderer(ViewHost,Source,Text=>SceneComposition.Expand(Text,Root),Usual,Stop.Token);
                byte[] Draw(DccTimelineFrame Frame){
                    if(Recipe.Timeline.Length==0){Frame=Frame with{Camera=DccPublicityCamera.At(Usual,Frame.Index/(float)Math.Max(1,Count-1))};}
                    var Pixels=Renderer.Render(Frame);
                    PublicityPicture.DrawTitle(Pixels,Frame.Width,Frame.Height,Recipe.Title,Recipe.Tagline,DccPublicityCamera.TitleOpacity(Frame.Index/(float)VideoFps,Recipe.TitleSeconds));
                    return Pixels;
                }
                return DccTimelineVideo.Write(Document,Scene,Root,Path.Combine(Output,"予告"),VideoFps,Draw,Done=>Report(T($"予告映像を描いています… {Done} / {Count} 枚",$"Rendering trailer… {Done} / {Count} frames",$"Dibujando tráiler… {Done} / {Count} fotogramas",$"正在绘制预告片… {Done} / {Count} 帧",$"예고 영상을 그리는 중… {Done} / {Count}장")),Stop.Token);
            });
            var Notes=new List<string>(Made.Notes??[]);
            if(Made.Mp4Path==null){Notes.Insert(0,T("MP4 は作れませんでした。","The MP4 could not be made. ","No se pudo crear el MP4. ","未能生成 MP4。","MP4를 만들지 못했습니다. ")+Made.Mp4Problem+T("PNG の連番と音は残っています。","The PNG sequence and audio remain.","Quedan la secuencia PNG y el audio.","PNG 序列和声音仍保留。","PNG 연속 이미지와 소리는 남아 있습니다."));}
            this.RefreshFilesIfOpen();
            this.RecordDccHistory("Release",T("広報素材を書き出し: ","Export promotional material: ","Exportar material promocional: ","导出宣传素材：","홍보 소재 내보내기: ")+Recipe.Title,"Author",new Dictionary<string,string>{["OutputDir"]=Folder});
            return new(Folder,Folder+"/"+LargeCover,Folder+"/"+SmallCover,Made.FramePngPaths.Count,Made.Mp4Path!=null,Notes);
        }catch{
            // 今回作ったフォルダーだけを片付け、書きかけを完成品と間違えないようにする
            if(Directory.Exists(Output)){Directory.Delete(Output,recursive:true);}
            throw;
        }
        void Report(string Text)=>this.DispatcherQueue.TryEnqueue(()=>{if(!Stop.IsCancellationRequested){Progress(Text);}});
    }
}

/// <param name="Folder">ゲームのフォルダーから見た書き出し先。</param>
internal sealed record DccPublicityFiles(string Folder,string LargeCover,string SmallCover,int FrameCount,bool HasMp4,IReadOnlyList<string> Notes);
