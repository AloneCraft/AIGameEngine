using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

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
        this.RecordDccHistory("Release","公開の前の検査を保存: "+Saved,"Author",new Dictionary<string,string>{["OutputDir"]=Path.GetDirectoryName(Saved)!,["Passed"]=Report.Count(DccAuditState.Passed).ToString()});
    }

    private (Vector3 Position,Quaternion Rotation,float FovDegrees) PublicityView(string Camera,string Scene){
        if(Camera.Length>0){
            foreach(var (Name,At,Turn,Fov) in DccPublicityCamera.InScene(Scene)){
                if(Name==Camera){return (At,Turn,Fov);}
            }
            throw new InvalidOperationException($"カメラ「{Camera}」が、開いているシーンにありません。選び直してください。");
        }
        var (Position,Rotation)=this.NavigationPreview.ViewPose;
        return (Position,Rotation,this.NavigationPreview.Lens.FovY*180f/MathF.PI);
    }

    /// <summary>開いているシーンを、今の編集のままゲームと同じ描画で描き、看板 2 枚と予告映像にする。</summary>
    private async Task<DccPublicityFiles> WritePublicity(DccPublicityRecipe Recipe,Action<string> Progress,CancellationToken Asked){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("広報素材の書き出しは、Windows 版の Studio で使えます。");}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token,Asked);
        var (Game,Scene,Root)=(this.Game!,this.RequireOpenScene(),this.CurrentGameDirectory());
        var Document=Recipe.ReadTimeline(Root);
        var ScenePath=this.Current?.Path;
        if(ScenePath==null||!IsScenePath(ScenePath)){ScenePath=this.OpenScenePath!;}
        var Usual=this.PublicityView(Recipe.Camera??"",Scene);
        Recipe.Save(Root);
        Progress("ゲームを用意しています…");
        GameVersion Version;
        try{
            Version=await this.LatestVersion(Game,new(){[ScenePath]=DccTimelineVideo.Prepare(Document,Scene)},Stop.Token);
        }catch(GameBuildException Error){
            this.ExplainBuildError(Error);
            throw new InvalidOperationException("ゲームをビルドできないため、画面を描けません。理由はログにあります。",Error);
        }
        var Source=new GameViewSource(Version,SceneName(Scene));
        var Folder=Recipe.NewFolder(Root);
        var Output=Path.Combine(Root,Folder);
        try{
            var Made=await Task.Run(()=>{
                Directory.CreateDirectory(Output);
                foreach(var (Name,Width,Height) in new[]{(LargeCover,1920,1080),(SmallCover,1280,720)}){
                    Report($"看板を描いています… {Width}×{Height}");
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
                return DccTimelineVideo.Write(Document,Scene,Root,Path.Combine(Output,"予告"),VideoFps,Draw,Done=>Report($"予告映像を描いています… {Done} / {Count} 枚"),Stop.Token);
            });
            var Notes=new List<string>(Made.Notes??[]);
            if(Made.Mp4Path==null){Notes.Insert(0,"MP4 は作れませんでした。"+Made.Mp4Problem+"PNG の連番と音は残っています。");}
            this.RefreshFilesIfOpen();
            this.RecordDccHistory("Release","広報素材を書き出し: "+Recipe.Title,"Author",new Dictionary<string,string>{["OutputDir"]=Folder});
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
