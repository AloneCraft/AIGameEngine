using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Tests;

public sealed class DccTimelineMomentTests:IDisposable{
    private const string Scene="""
        {"schemaVersion":3,"id":"s","name":"場","root":{"id":"1","name":"場","components":[],"children":[
        {"id":"2","name":"主役","components":[{"type":"AIGameEngine.Runtime.Transform","members":{"Position":{"R":0,"U":0,"F":0}}}],"children":[]}]}}
        """;
    private readonly string GameDir=Directory.CreateTempSubdirectory("timeline-moment-").FullName;
    public void Dispose()=>Directory.Delete(this.GameDir,true);

    [Fact,Trait("Category","Unit")]public void VideoShowsWeatherAndFeel(){
        var Document=new DccTimelineDocument{VideoWidth=32,VideoHeight=18};
        DccTimelineEdits.SetKey(Document.Sequence,"Sky.Hour",0,12);
        DccTimelineEdits.SetKey(Document.Sequence,"Sky.Hour",180,18);
        DccTimelineEdits.SetKey(Document.Sequence,"Fog.Density",0,0.5);
        DccTimelineEdits.SetKey(Document.Sequence,"主役.Position.R",0,0);
        DccTimelineEdits.SetKey(Document.Sequence,"主役.Position.R",180,180);
        DccTimelineEdits.AddNotify(Document.Sequence,new(60,"GameFeel:重い","Metal"));
        var Seen=new List<DccTimelineFrame>();
        DccWrittenVideoResult Write()=>DccTimelineVideo.Write(Document,Scene,this.GameDir,Path.Combine(this.GameDir,"Exports"),30,Frame=>{
            Seen.Add(Frame);
            return new byte[Frame.Width*Frame.Height*4];
        },Ffmpeg:"ない-ffmpeg");
        {
            //手触りの設定がなければ、止めずに描き、無いと知らせる
            var Result=Write();
            Assert.Contains(Result.Notes!,static Note=>Note.Contains("重い.gamefeel.json",StringComparison.Ordinal));
            Assert.All(Seen,static Frame=>Assert.Equal(Frame.Tick,Frame.Feel.Tick));
        }
        {
            //空と霧がシーンに入り、太陽は時刻で変わる。足した部品はコマが進んでも同じ物のまま
            Assert.Contains("HeightFog",Seen[0].SceneText,StringComparison.Ordinal);
            Assert.NotEqual(Seen[0].SceneText,Seen[^1].SceneText);
            static string[] Ids(string Text)=>[..System.Text.RegularExpressions.Regex.Matches(Text,"\"id\": *\"([^\"]+)\"").Select(static Found=>Found.Groups[1].Value)];
            Assert.Equal(Ids(Seen[0].SceneText),Ids(Seen[^1].SceneText));
            Assert.Equal(SceneShape.Of(DccTimelineVideo.Prepare(Document,Scene)),SceneShape.Of(Seen[^1].SceneText));
        }
        {
            //手触りを保存すると、当たった直後の絵が止まり、最後には追い付く
            var Recipe=DccGameFeelRecipe.ReadJson(new DccGameFeelRecipe{Name="重い",HitstopFrames=6}.ToJson());
            DccAssetBridge.SaveGameFeelAsset(this.GameDir,Recipe,new float[10],16000);
            Seen.Clear();
            Write();
            Assert.True(Seen.Single(static Frame=>Frame.Tick==66).Feel.Tick<=61);
            Assert.Contains(Seen,static Frame=>Frame.Feel.ShakeX!=0||Frame.Feel.ShakeY!=0);
            Assert.Equal(Seen[^1].Tick,Seen[^1].Feel.Tick);
        }
    }
}
