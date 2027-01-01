using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccReleaseAuditTests:IDisposable{
    private const string Name="試しの遊び";
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"cge-audit-"+Guid.NewGuid().ToString("N"))).FullName;
    private readonly GameWorkspace Workspace;
    private readonly string Game;

    public DccReleaseAuditTests(){
        var Engine=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(Engine.FullName,"AIGameEngine.slnx"))){Engine=Engine.Parent!;}
        this.Workspace=new(Engine.FullName,Directory.CreateDirectory(Path.Combine(this.Root,"Games")).FullName,null);
        this.Workspace.Create(Name,"ThirdPerson");
        this.Game=this.Workspace.GameDirectory(Name);
    }

    public void Dispose()=>Directory.Delete(this.Root,recursive:true);

    private void Put(string Relative,string Text){
        var Full=Path.Combine(this.Game,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text);
    }

    private DccAuditItem Item(string Category)=>DccReleaseAudit.Run(this.Workspace,Name).Items.Single(Item=>Item.Category==Category);

    private void Play(int Errors){
        this.Put(".cge/playtests/1/report.json",$$"""{"surfaceWidth":1280,"surfaceHeight":720,"frames":60,"d3d12Errors":{{Errors}},"d3d12DebugLayerEnabled":true}""");
        File.SetLastWriteTimeUtc(Path.Combine(this.Game,".cge/playtests/1/report.json"),DateTime.UtcNow.AddSeconds(5));
    }

    [Fact,Trait("Category","Unit")]
    public void Run(){
        {
            //何も測っていなければ、合格にも公開できるにもしない
            var Report=DccReleaseAudit.Run(this.Workspace,Name);
            Assert.False(Report.Ready);
            Assert.Equal(DccAuditState.NotMeasured,Report.Items.Single(static Item=>Item.Category=="速さ").State);
            Assert.Equal(DccAuditState.NotMeasured,Report.Items.Single(static Item=>Item.Category=="起動と描画").State);
            Assert.Equal(DccAuditState.NotMeasured,Report.Items.Single(static Item=>Item.Category=="世界観").State);
        }
        {
            //動かした記録を読む。その後でゲームが変われば、合格のままにしない
            this.Play(Errors:0);
            Assert.Equal(DccAuditState.Passed,this.Item("起動と描画").State);
            this.Put("Assets/後から.txt","変えた");
            File.SetLastWriteTimeUtc(Path.Combine(this.Game,"Assets/後から.txt"),DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(DccAuditState.NeedsCheck,this.Item("起動と描画").State);
            File.Delete(Path.Combine(this.Game,"Assets/後から.txt"));
            this.Play(Errors:3);
            Assert.Equal(DccAuditState.NeedsCheck,this.Item("起動と描画").State);
        }
        {
            //波の頭がつぶれた音を見つける
            DccVideoFileWriter.WriteWavMono16(Path.Combine(this.Game,"Assets/静か.wav"),[0.1f,-0.1f,0.1f,0f],48000);
            Assert.Equal(DccAuditState.Passed,this.Item("音").State);
            DccVideoFileWriter.WriteWavMono16(Path.Combine(this.Game,"Assets/割れ.wav"),[1f,1f,1f,1f],48000);
            Assert.Equal(DccAuditState.NeedsCheck,this.Item("音").State);
        }
        {
            //いちばん小さい字を、画面に出る大きさで見る
            this.Put("Assets/UI/見た目.cgeuitheme","""{"schema":"cge-ui-theme/2","rules":{"text":{"size":30},"text#小さい":{"size":12}}}""");
            var Letters=this.Item("字の大きさ");
            Assert.Equal(DccAuditState.NeedsCheck,Letters.State);
            Assert.Contains("12",Letters.Message,StringComparison.Ordinal);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Save(){
        var Report=DccReleaseAudit.Run(this.Workspace,Name);
        var Saved=DccReleaseAudit.Save(this.Game,Report);
        Assert.Contains("NotMeasured",File.ReadAllText(Path.Combine(this.Game,Saved)),StringComparison.Ordinal);
    }

    [Fact,Trait("Category","Unit")]
    public void PublicityRecipe(){
        var Recipe=DccPublicityRecipe.Load(this.Game,Name);
        Assert.Equal(Name,Recipe.Title);
        Recipe.Title="灯の旅";
        Recipe.Seconds=2;
        Recipe.Save(this.Game);
        Recipe=DccPublicityRecipe.Load(this.Game,Name);
        Assert.Equal("灯の旅",Recipe.Title);
        {
            //演出を選ばなければ、頼んだ長さの映像になり、本物の描画へ 1 枚ずつ頼む
            var Document=Recipe.ReadTimeline(this.Game);
            Document.VideoWidth=4;
            Document.VideoHeight=2;
            var Asked=0;
            var Scene=this.Workspace.Read(Name,GameWorkspace.MainScene(this.Workspace.Inspect(Name).Files)!).Text;
            var Output=Path.Combine(this.Game,Recipe.NewFolder(this.Game));
            var Written=DccTimelineVideo.Write(Document,Scene,this.Game,Output,5,Frame=>{
                Asked++;
                return new byte[Frame.Width*Frame.Height*4];
            },Ffmpeg:"ない道具");
            Assert.Equal(10,Asked);
            Assert.Equal(10,Written.FramePngPaths.Count);
            //同じ時に 2 回書き出しても、前の物に重ねない
            Assert.NotEqual(Output,Path.Combine(this.Game,Recipe.NewFolder(this.Game)));
        }
        {
            Recipe.Timeline="ない演出";
            Assert.Throws<InvalidOperationException>(()=>Recipe.ReadTimeline(this.Game));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void CameraInScene(){
        //親の位置を足す。奥行きのないカメラは、看板に使えないので出さない
        var Found=DccPublicityCamera.InScene("""
            {"root":{"name":"面","components":[],"children":[
                {"name":"台","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":10,"U":0,"F":0}}}],"children":[
                    {"name":"丘の上","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":2,"F":3}}},{"type":"AIGameEngine.Runtime.Windows.Camera","members":{"FovY":0.125}}],"children":[]}]},
                {"name":"平ら","components":[{"type":"AIGameEngine.Runtime.Windows.Camera","members":{"Projection":"Orthographic"}}],"children":[]}]}}
            """);
        var Only=Assert.Single(Found);
        Assert.Equal(("丘の上",new Vector3(11f,2f,3f),45f),(Only.Name,Only.Position,Only.FovDegrees));
    }

    [Fact,Trait("Category","Unit")]
    public void CameraAt(){
        var Start=(new Vector3(1f,2f,3f),Quaternion.Identity,50f);
        var (First,Last)=(DccPublicityCamera.At(Start,0f),DccPublicityCamera.At(Start,1f));
        Assert.Equal(First.Position,Last.Position);
        Assert.NotEqual(First.Rotation,Last.Rotation);
        Assert.True(Last.FovDegrees<First.FovDegrees);
        Assert.Equal(1f,DccPublicityCamera.TitleOpacity(1f,2f));
        Assert.Equal(0f,DccPublicityCamera.TitleOpacity(2f,2f));
    }
}
