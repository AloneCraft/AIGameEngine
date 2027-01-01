using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Behaviour;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>演出を作り、保存し、開き直し、シーンに置き、動画にする。</summary>
public sealed class DccTimelineTests:IDisposable{
    private readonly string GameDir=Path.Combine(Path.GetTempPath(),"aige_dcc_timeline_"+Guid.NewGuid().ToString("N"));
    private static readonly Document Scene=new("Scenes/Test.json","""
        {"schemaVersion":3,"root":{"id":"11111111-1111-4111-8111-111111111111","name":"根","components":[],"children":[
          {"id":"22222222-2222-4222-8222-222222222222","name":"賢者","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":0,"F":2}}},
            {"type":"AIGameEngine.Runtime.Windows.PrimitiveMaterial","members":{"ColorR":0.2}}],"children":[
            {"id":"33333333-3333-4333-8333-333333333333","name":"顔","components":[{"type":"AIGameEngine.Runtime.Windows.MorphWeight","members":{"Name":"jawOpen"}}],"children":[]}]},
          {"id":"44444444-4444-4444-8444-444444444444","name":"灯","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{}},
            {"type":"AIGameEngine.Runtime.Lighting.PointLight","members":{"Flux":{"Lumens":3000}}}],"children":[]}]}}
        ""","r1");

    public DccTimelineTests()=>Directory.CreateDirectory(this.GameDir);
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private static JsonObject Child(JsonNode Parent,string Name)=>Parent["children"]!.AsArray().OfType<JsonObject>().Single(Node=>(string?)Node["name"]==Name);
    private static JsonObject Root(string Text)=>JsonNode.Parse(Text)!["root"]!.AsObject();
    private static JsonObject Members(JsonNode Node,string Type)=>Node["components"]!.AsArray().OfType<JsonObject>().Single(Part=>((string?)Part["type"])!.EndsWith("."+Type,StringComparison.Ordinal))["members"]!.AsObject();
    private static bool Has(JsonNode Node,string Type)=>Node["components"]!.AsArray().OfType<JsonObject>().Any(Part=>((string?)Part["type"])!.EndsWith("."+Type,StringComparison.Ordinal));
    private static Dictionary<(string,SequenceProperty),SequenceValue> At(string Json,float Seconds){
        var Result=new Dictionary<(string,SequenceProperty),SequenceValue>();
        SequenceAsset.Parse(Json).Evaluate(LogicalScalar.FromSingle(Seconds),(Node,Property,Value)=>Result[(Node,Property)]=Value);
        return Result;
    }
    private static float Single(LogicalScalar Value){
        Assert.True(Value.TryToSingle(out var Result));
        return Result;
    }
    private static DccTimelineDocument Sample(){
        var Document=new DccTimelineDocument{Sequence=new(){SequenceId="出会い",LengthTicks=120}};
        DccTimelineScene.SetKey(Document,"賢者","Position",0,[1,0,2]);
        DccTimelineScene.SetKey(Document,"賢者","Position",60,[3,0,2]);
        DccTimelineScene.SetKey(Document,"賢者","Rotation",0,[0,90,0]);
        DccTimelineScene.SetKey(Document,"灯","Light",0,[1500]);
        DccTimelineEdits.InsertCut(Document.CameraCuts,new(0,60,"引き",60f));
        DccTimelineEdits.InsertCut(Document.CameraCuts,new(60,120,"寄り",30f));
        DccTimelineEdits.AddNotify(Document.Sequence,DccTimelineSubtitles.Create(30,"賢者","ようこそ","Welcome",1));
        DccTimelineEdits.AddNotify(Document.Sequence,new(30,"扉が開く",""));
        return Document;
    }

    [Fact,Trait("Category","Unit")]public void InsertCut(){
        {
            //重なった所は後から足した方になり、前のカットは分かれて残る
            var Cuts=new List<DccCameraCut>{new(0,180,"引き",55f)};
            Assert.Equal(1,DccTimelineEdits.InsertCut(Cuts,new(60,90,"寄り",35f)));
            Assert.Equal([new(0,60,"引き",55f),new(60,90,"寄り",35f),new(90,180,"引き",55f)],Cuts);
            Assert.Equal("寄り",DccTimelineEdits.CutAt(Cuts,60)!.CameraName);
        }
        {
            //終わりが始まりより前のカットは断る
            Assert.Throws<InvalidOperationException>(()=>DccTimelineEdits.InsertCut([],new(10,10,"引き",55f)));
        }
    }

    [Fact,Trait("Category","Unit")]public void AddNotify(){
        var Sequence=new DccSequenceAsset{SequenceId="試験",LengthTicks=60};
        DccTimelineEdits.AddNotify(Sequence,new(10,"Sub:賢者","やあ"));
        DccTimelineEdits.AddNotify(Sequence,new(10,"Emo:Joy","賢者"));
        DccTimelineEdits.AddNotify(Sequence,new(10,"扉","1"));
        {
            //同じ時刻でも、名前の違う合図は残る
            Assert.Equal(3,Sequence.Notifies.Count);
        }
        {
            //同じ時刻の同じ名前だけを置き換える
            DccTimelineEdits.AddNotify(Sequence,new(10,"扉","2"));
            Assert.Equal(3,Sequence.Notifies.Count);
            Assert.Equal("2",Sequence.Notifies.Single(static Notify=>Notify.Name=="扉").Payload);
        }
    }

    [Fact,Trait("Category","Unit")]public void SaveTimelineAsset(){
        var Document=Sample();
        Document.Sounds.Add(new(){Name="声",StartTick=30,Patch=new(DccWaveKind.Triangle,200f,0.01f,0.05f,0.6f,0.05f,2000f,Loop:false,Seed:1u),Seconds=0.5f});
        Document.VideoWidth=1920;
        Document.VideoHeight=1080;
        var Saved=DccAssetBridge.SaveTimelineAsset(this.GameDir,Document);
        {
            //開き直すと、キー、カット、音、動画の大きさまで同じになる
            Assert.Equal(Document.ToJson(),DccTimelineDocument.ReadJson(File.ReadAllText(Saved.Saved.FullPath)).ToJson());
            Assert.Equal("Assets/Sequences/出会い.timeline.json",Saved.Saved.RelativePath);
        }
        {
            //ゲームと同じ読み手で読める。位置は m、回転と画角は回転数になる
            var Json=File.ReadAllText(Path.Combine(this.GameDir,Saved.RuntimePath));
            var Half=At(Json,0.5f);
            Assert.Equal(2f,Single(Half[("賢者",SequenceProperty.Position)].Number.R),3);
            Assert.Equal(0.25f,Single(Half[("賢者",SequenceProperty.Rotation)].Number.U),3);
            Assert.Equal(1500f,Single(Half[("灯",SequenceProperty.Light)].Number.R),1);
            Assert.Equal("引き",Half[("",SequenceProperty.Camera)].Text);
            Assert.Equal(60f/360f,Single(Half[("引き",SequenceProperty.Fov)].Number.R),4);
            Assert.Equal("寄り",At(Json,1f)[("",SequenceProperty.Camera)].Text);
            var Events=new List<string>();
            SequenceAsset.Parse(Json).Collect(LogicalScalar.Zero,LogicalScalar.FromInt64(2),true,Events);
            Assert.Equal(["扉が開く"],Events);
        }
        {
            //字幕は文の表と区間になり、ゲームの読み手で読める
            Assert.Equal("s1",AIGameEngine.Ui.SubtitleCues.Parse(Saved.Cues).At(1f));
            Assert.Equal("賢者：ようこそ",(string?)JsonNode.Parse(File.ReadAllText(Path.Combine(this.GameDir,Saved.TextPath)))!["ja"]!["s1"]);
            Assert.NotEmpty(DccTimelineAudio.ReadWav(Path.Combine(this.GameDir,Saved.SoundPath)).Channels);
        }
        {
            //手で書いた時間割は上書きしない
            File.WriteAllText(Path.Combine(this.GameDir,"Assets/Sequences/手書き.sequence.json"),"{}");
            Document.Rename("手書き");
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveTimelineAsset(this.GameDir,Document));
        }
        {
            //ゲームで動かせない項目は、黙って捨てずに知らせる
            var Odd=new DccTimelineDocument();
            DccTimelineEdits.SetKey(Odd.Sequence,"賢者.Weight",0,0.5);
            DccTimelineEdits.SetKey(Odd.Sequence,"賢者.Position.R",0,1);
            Assert.Equal(2,DccTimelineRuntime.Export(Odd).Skipped.Count);
        }
    }

    [Fact,Trait("Category","Unit")]public void Place(){
        var Document=Sample();
        DccTimelineEdits.SetKey(Document.Sequence,"賢者.MouthOpen",0,0.3);
        var Saved=DccAssetBridge.SaveTimelineAsset(this.GameDir,Document);
        var Placed=DccTimelineScene.Place(Scene,this.GameDir,Document,Saved);
        var Root_=Root(Placed.Text);
        {
            //再生の部品、目印、カットのカメラが付く
            var Player=Child(Root_,"演出 出会い");
            Assert.Equal(Saved.RuntimePath,(string?)Members(Player,"Sequence")["Asset"]);
            Assert.True(Has(Player,"TimelinePlayback"));
            Assert.Equal("賢者",(string?)Members(Child(Root_,"賢者"),"SequenceTarget")["Name"]);
            Assert.Equal("賢者/口",(string?)Members(Child(Child(Root_,"賢者"),"顔"),"SequenceTarget")["Name"]);
            Assert.Equal(Saved.Cues,(string?)Members(Child(Root_,"演出 出会い の音と字幕"),"Subtitles")["Cues"]);
            Assert.True(File.Exists(Path.Combine(this.GameDir,DccTimelinePlaybackSource.Path)));
        }
        {
            //ほかにカメラがなければ、最初のカットのカメラだけを使う状態にする
            Assert.True((bool)Members(Child(Root_,"引き"),"Camera")["Active"]!);
            Assert.False((bool)Members(Child(Root_,"寄り"),"Camera")["Active"]!);
        }
        {
            //2 度置いても増えない。動かしたカメラの場所は残る
            var Edited=JsonNode.Parse(Placed.Text)!;
            Members(Child(Edited["root"]!,"寄り"),"Transform")["Position"]!["R"]=9;
            var Again=DccTimelineScene.Place(Scene with{Text=Edited.ToJsonString()},this.GameDir,Document,Saved);
            Assert.Equal(Placed.Id,Again.Id);
            Assert.Equal(Root_["children"]!.AsArray().Count,Root(Again.Text)["children"]!.AsArray().Count);
            Assert.Equal(9,(int)Members(Child(Root(Again.Text),"寄り"),"Transform")["Position"]!["R"]!);
        }
        {
            //別のシーンにゲームのカメラがあれば、演出のカメラは止めて置く
            Directory.CreateDirectory(Path.Combine(this.GameDir,"Scenes"));
            File.WriteAllText(Path.Combine(this.GameDir,"Scenes/Player.json"),"""{"root":{"name":"人","components":[{"type":"AIGameEngine.Runtime.Windows.Camera","members":{}}],"children":[]}}""");
            var Quiet=Root(DccTimelineScene.Place(Scene,this.GameDir,Document,Saved).Text);
            Assert.False((bool)Members(Child(Quiet,"引き"),"Camera")["Active"]!);
        }
        {
            //シーンにない物は、名前を知らせる
            DccTimelineScene.SetKey(Document,"竜","Position",0,[0,0,0]);
            var Missing=DccTimelineScene.Place(Scene,this.GameDir,Document,DccAssetBridge.SaveTimelineAsset(this.GameDir,Document));
            Assert.Contains(Missing.Notes,static Note=>Note.Contains("竜",StringComparison.Ordinal));
        }
    }

    [Fact,Trait("Category","Unit")]public void ReadValue(){
        {
            //今の値を、項目ごとに読む
            Assert.Equal([1,0,2],DccTimelineScene.ReadValue(Scene.Text,"賢者","Position")!);
            Assert.Equal([0.2,0.6,0.6],DccTimelineScene.ReadValue(Scene.Text,"賢者","Color")!);
            Assert.Equal([3000],DccTimelineScene.ReadValue(Scene.Text,"灯","Light")!);
        }
        {
            //その物にない項目は選べない
            Assert.Null(DccTimelineScene.ReadValue(Scene.Text,"灯","Fov"));
            Assert.DoesNotContain(DccTimelineScene.Targets(Scene.Text).Single(static Target=>Target.Name=="灯").Items,static Item=>Item.Id=="Fov");
        }
    }

    [Fact,Trait("Category","Unit")]public void ApplyAt(){
        var Document=Sample();
        var Saved=DccAssetBridge.SaveTimelineAsset(this.GameDir,Document);
        var Placed=DccTimelineScene.Place(Scene,this.GameDir,Document,Saved);
        var (Text,Camera)=DccTimelineScene.ApplyAt(Placed.Text,Document,90);
        Assert.Equal(3,DccTimelineScene.ReadValue(Text,"賢者","Position")![0],3);
        Assert.Equal(1500,DccTimelineScene.ReadValue(Text,"灯","Light")![0],1);
        Assert.Equal(30f,Camera!.Value.FovDegrees,2);
        //元のシーンは変わらない
        Assert.Equal(1,DccTimelineScene.ReadValue(Placed.Text,"賢者","Position")![0]);
    }

    [Fact,Trait("Category","Unit")]public void WithoutEarlierFrames(){
        var Before=Scene.Text.Replace("\"components\":[],\"children\":[","\"components\":[{\"type\":\"AIGameEngine.Runtime.Lighting.PostProcessVolume\",\"members\":{\"BloomIntensity\":0.1,\"MotionBlurAmount\":0.5}}],\"children\":[",StringComparison.Ordinal);
        var After=SceneEditing.WithoutEarlierFrames(Before);
        //前のコマを使う処理だけを止め、ほかの見た目は変えない
        var Post=Members(Root(After),"PostProcessVolume");
        Assert.Equal(("None",0m,0.1m),((string)Post["AntiAliasing"]!,(decimal)Post["MotionBlurAmount"]!,(decimal)Post["BloomIntensity"]!));
        Assert.Equal(Child(Root(Before),"賢者").ToJsonString(),Child(Root(After),"賢者").ToJsonString());
    }

    [Fact,Trait("Category","Unit")]public void Write(){
        var Document=Sample();
        Document.VideoWidth=32;
        Document.VideoHeight=18;
        var Placed=DccTimelineScene.Place(Scene,this.GameDir,Document,DccAssetBridge.SaveTimelineAsset(this.GameDir,Document));
        var Out=Path.Combine(this.GameDir,"Exports/出会い");
        var Seen=new List<DccTimelineFrame>();
        byte[] Render(DccTimelineFrame Frame){
            Seen.Add(Frame);
            return new byte[Frame.Width*Frame.Height*4];
        }
        {
            //時刻どおりのシーン、カメラ、字幕で描く。ffmpeg がなければ、ないと分かる
            var Result=DccTimelineVideo.Write(Document,Placed.Text,this.GameDir,Out,10,Render,Ffmpeg:"ない-ffmpeg");
            Assert.Equal(20,Result.FramePngPaths.Count);
            Assert.All(Result.FramePngPaths,static Path_=>Assert.True(File.Exists(Path_)));
            Assert.Equal("引き",Seen[0].CameraName);
            Assert.Equal("寄り",Seen[^1].CameraName);
            Assert.Equal("",Seen[0].Subtitle);
            Assert.Equal("賢者：ようこそ",Seen[6].Subtitle);
            Assert.NotEqual(Seen[0].SceneText,Seen[9].SceneText);
            Assert.Null(Result.Mp4Path);
            Assert.Contains("見つかりません",Result.Mp4Problem,StringComparison.Ordinal);
        }
        {
            //短く書き直すと、前の絵は残らない
            DccTimelineEdits.SetLength(Document,60);
            Assert.Equal(10,DccTimelineVideo.Write(Document,Placed.Text,this.GameDir,Out,10,Render,Ffmpeg:"ない-ffmpeg").FramePngPaths.Count);
            Assert.Equal(10,Directory.GetFiles(Path.Combine(Out,"frames")).Length);
        }
        {
            //途中でやめると、書きかけを残さない
            using var Stop=new CancellationTokenSource();
            Assert.ThrowsAny<OperationCanceledException>(()=>DccTimelineVideo.Write(Document,Placed.Text,this.GameDir,Out,10,Render,Done=>{if(Done==3){Stop.Cancel();}},Stop.Token));
            Assert.Empty(Directory.GetFiles(Path.Combine(Out,"frames")));
        }
        if(OperatingSystem.IsWindows()){
            //ffmpeg があって失敗したときは、終わり方と理由を返す
            var Fake=Path.Combine(this.GameDir,"ffmpeg.cmd");
            File.WriteAllText(Fake,"@echo Unknown encoder 1>&2\r\n@exit /b 3\r\n");
            var Result=DccTimelineVideo.Write(Document,Placed.Text,this.GameDir,Out,10,Render,Ffmpeg:Fake);
            Assert.Contains("終了コード 3",Result.Mp4Problem,StringComparison.Ordinal);
            Assert.Contains("Unknown encoder",Result.Mp4Problem,StringComparison.Ordinal);
        }
    }

    [Fact,Trait("Category","Unit")]public void ParseSimpleScript(){
        {
            //感情の印は、日本語でも英語でも字幕に残らない
            var Script=DccDialogueCutsceneBuilder.ParseSimpleScript("出会い","賢者: 待て！ | Wait! [Anger]\n勇者: わかった。 [喜] [1.5秒]");
            Assert.Equal(("待て！","Wait!",DccDialogueEmotion.Anger),(Script.Lines[0].TextJa,Script.Lines[0].TextEn,Script.Lines[0].Emotion));
            Assert.Equal(1.5f,Script.Lines[1].DurationSeconds);
            //文字に戻して読み直しても同じになる
            var Again=DccDialogueCutsceneBuilder.ParseSimpleScript("出会い",DccDialogueCutsceneBuilder.ToSimpleText(Script));
            Assert.Equal(Script.ToJson(),Again.ToJson());
        }
        {
            //声の高さは話者の名前だけで決まり、起動し直しても変わらない
            Assert.Equal(DccDialogueCutsceneBuilder.ParseSimpleScript("甲","賢者: あ").Lines[0].VoicePitchHz,DccDialogueCutsceneBuilder.ParseSimpleScript("乙","賢者: い").Lines[0].VoicePitchHz);
        }
        {
            //空の台本は、見本にせずに断る
            Assert.Throws<InvalidOperationException>(()=>DccDialogueCutsceneBuilder.ParseSimpleScript("空"," \n "));
            Assert.Throws<ArgumentException>(()=>DccDialogueScript.CreateSample("unknown"));
        }
    }

    [Fact,Trait("Category","Unit")]public void RecordedVoiceDecidesLengthAndMouth(){
        var Pcm=new float[16000];
        for(var Index=4000;Index<12000;Index++){Pcm[Index]=MathF.Sin(Index*0.2f)*0.8f;}
        Directory.CreateDirectory(Path.Combine(this.GameDir,"Assets/Voices"));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(this.GameDir,"Assets/Voices/a.wav"),Pcm,16000);
        var Script=DccDialogueCutsceneBuilder.ParseSimpleScript("録音","賢者: やあ [声:Assets/Voices/a.wav]");
        var Made=DccDialogueCutsceneBuilder.Build(Script,GameDirectory:this.GameDir);
        Assert.Equal(60,Made.CameraCuts[0].EndTick);
        var Mouth=Made.Sequence.ScalarTracks.Single(static Track=>Track.TargetPath=="賢者.MouthOpen").Keys;
        Assert.True(Mouth.Where(static Key=>Key.Tick<10).All(static Key=>Key.Value<0.2));
        Assert.Contains(Mouth,static Key=>Key.Tick is >20 and <40&&Key.Value>0.4);
        Script.Lines[0].VoiceWavPath="Assets/Voices/ない.wav";
        Assert.Throws<InvalidOperationException>(()=>DccDialogueCutsceneBuilder.Build(Script,GameDirectory:this.GameDir));
    }

    [Fact,Trait("Category","Unit")]public void ApplyPerformance(){
        DccVideoPoseSample[] Samples=[..Enumerable.Range(0,30).Select(static Frame=>new DccVideoPoseSample(Frame,new(Frame*0.1f,0.9f,Frame*0.05f),new(-0.1f,0f,0f),new(0.1f,0f,0f),true,true,Frame%10/10f,0.5f,0.2f))];
        var Taken=DccPerformanceCapture.ExtractFromVideo("a.mp4",Samples,0f,30);
        {
            //保存して開き直しても、位置まで同じになる
            var Opened=DccCapturedPerformance.ReadJson(Taken.ToJson());
            Assert.Equal(Taken.PoseFrames,Opened.PoseFrames);
            Assert.NotEqual(Vector3.Zero,Opened.PoseFrames[^1].HipPosition);
        }
        var Document=new DccTimelineDocument();
        DccTimelineEdits.SetKey(Document.Sequence,"カメラ.Fov",0,40);
        DccTimelineEdits.SetKey(Document.Sequence,"賢者.MouthOpen",0,1);
        var Placement=new DccPerformancePlacement("賢者",0,new(1f,0f,2f),Vector3.Zero,Body:true,Feet:false,Face:true,Voice:true);
        {
            //書き換わる物だけを先に知らせる
            Assert.Equal(["賢者.MouthOpen"],DccPerformanceTimeline.Existing(Document,Taken,Placement));
        }
        var Applied=DccPerformanceTimeline.Apply(Document,Taken,Placement);
        {
            //画角など、関係のないキーは残る。声を録っていなければ、声は入らない
            Assert.Single(Document.Sequence.ScalarTracks.Single(static Track=>Track.TargetPath=="カメラ.Fov").Keys);
            Assert.DoesNotContain(Applied,static Name=>Name.Contains("声",StringComparison.Ordinal));
        }
        {
            //体は今の場所から動き始め、取り込みの Z は逆向きの F になる
            var Last=DccTimelineScene.ApplyAt(Scene.Text,Document,Document.Sequence.LengthTicks);
            var Place=DccTimelineScene.ReadValue(Last.Text,"賢者","Position")!;
            Assert.Equal(1+2.9,Place[0],2);
            Assert.Equal(2-1.45,Place[2],2);
        }
    }

    [Fact,Trait("Category","Unit")]public void SavePerformanceAsset(){
        var Voice=DccPerformanceCapture.DirectFromVoice([..Enumerable.Range(0,22050).Select(static Index=>MathF.Sin(Index*0.1f)*0.4f)],22050);
        {
            //声は隣の WAV に書き、開き直した演技から、演出の音として入れられる
            var Saved=DccAssetBridge.SavePerformanceAsset(this.GameDir,"挨拶",Voice);
            Assert.Equal("Assets/Performances/挨拶.performance.json",Saved.RelativePath);
            var Opened=DccCapturedPerformance.ReadJson(File.ReadAllText(Saved.FullPath));
            Assert.Equal("Assets/Performances/挨拶.wav",Opened.VoiceWavPath);
            Assert.Equal(22050,DccTimelineAudio.ReadWav(Path.Combine(this.GameDir,Opened.VoiceWavPath)).Channels[0].Length);
            var Document=new DccTimelineDocument();
            DccPerformanceTimeline.Apply(Document,Opened,new("賢者",30,Vector3.Zero,Vector3.Zero,Body:true,Feet:false,Face:false,Voice:true));
            Assert.Equal((30L,Opened.VoiceWavPath),(Document.Sounds.Single().StartTick,Document.Sounds.Single().WavPath));
            //声だけの取り込みに、体の動きはない
            Assert.Empty(Document.Sequence.ScalarTracks);
        }
        {
            //名前がなければ断る
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SavePerformanceAsset(this.GameDir," ",Voice));
        }
    }

    [Fact,Trait("Category","Unit")]public void LoadPoseJson(){
        var Source=Path.Combine(this.GameDir,"pose.json");
        {
            //位置のない行を、原点にいたことにしない
            File.WriteAllText(Source,"""[{"FrameIndex":0,"Hip":[0,0.9,0],"LeftFoot":[0,0,0]}]""");
            Assert.Contains("RightFoot",Assert.Throws<InvalidDataException>(()=>DccPerformanceFileLoader.LoadPoseJson(Source)).Message);
        }
        {
            //コマがなければ断る
            File.WriteAllText(Source,"[]");
            Assert.Throws<InvalidDataException>(()=>DccPerformanceFileLoader.LoadPoseJson(Source));
        }
    }

    [Fact,Trait("Category","Unit")]public void EstimateFrame(){
        var Frame=new DccVideoFrameRgba(0,2,2,new byte[16]);
        DccVideoPoseSample Ask(string Reply)=>new DccHttpPoseInferenceProvider(new("http://127.0.0.1:1/pose"),new HttpClient(new Answer(Reply))).EstimateFrame(Frame,null);
        {
            //位置がそろった返事は、そのまま使う
            Assert.Equal(new Vector3(1f,2f,3f),Ask("""{"hip":[1,2,3],"leftFoot":[0,0,0],"rightFoot":[0,0,0]}""").HipPosition);
        }
        {
            //位置のない返事を、仮の位置で埋めない
            Assert.Throws<InvalidDataException>(()=>Ask("{}"));
        }
    }

    private sealed class Answer(string Text):HttpMessageHandler{
        protected override HttpResponseMessage Send(HttpRequestMessage Request,CancellationToken Stop)=>new(System.Net.HttpStatusCode.OK){Content=new StringContent(Text)};
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage Request,CancellationToken Stop)=>Task.FromResult(this.Send(Request,Stop));
    }

    [Fact,Trait("Category","Unit")]public void PlaceCinematicCamera(){
        var Recipe=DccCinematicCameraRecipe.CreatePreset("orbit","回り込み");
        Recipe.SubjectName="賢者";
        Recipe.HandheldShakeAmount=0f;
        {
            //写す物が、頼んだ場所に実際に写る
            var Eval=DccCinematicCameraEngine.Evaluate(Recipe);
            Assert.All(Eval.RailPoints,Point=>Assert.True(Vector2.Distance(Point.Screen,new(Recipe.SubjectScreenX,Recipe.SubjectScreenY))<0.01f));
            //ピントが合わなければ、合格と言わない
            Recipe.FocusDistanceMeters=1f;
            Assert.False(DccCinematicCameraEngine.Evaluate(Recipe).FramingPassed);
            Recipe.FocusDistanceMeters=4.2f;
            Assert.True(DccCinematicCameraEngine.Evaluate(Recipe).FramingPassed);
            //F 値が小さいほど、遠くが大きくぼける
            var Small=DccCinematicCameraEngine.Evaluate(Recipe).BokehBlurStrength;
            var Before=Recipe.ApertureFStop;
            Recipe.ApertureFStop=Before/2f;
            Assert.Equal(Small*2f,DccCinematicCameraEngine.Evaluate(Recipe).BokehBlurStrength,5);
            Recipe.ApertureFStop=Before;
        }
        var WithPost=Scene with{Text=Scene.Text.Replace("\"components\":[],\"children\":[","\"components\":[{\"type\":\"AIGameEngine.Runtime.Lighting.PostProcessVolume\",\"members\":{\"BloomIntensity\":0.1}}],\"children\":[",StringComparison.Ordinal)};
        var (Saved,Placed)=DccAssetBridge.PlaceCinematicCamera(this.GameDir,Recipe,WithPost);
        {
            //保存した設定を開き直せる。ゲームの読む時間割もできる
            Assert.Equal(Recipe.ToJson(),DccCinematicCameraRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
            var Values=At(File.ReadAllText(Path.Combine(this.GameDir,Saved.SidecarRelativePaths[0])),2f);
            Assert.Equal(1f,Single(Values[("Cam_回り込み",SequenceProperty.Position)].Number.R),1);
        }
        {
            //ピントはカメラの中だけに効き、ほかの画面の設定は写す
            var Focus=Members(Child(Child(Root(Placed.Text),"Cam_回り込み"),"ピント（自動）"),"PostProcessVolume");
            Assert.Equal(4.2m,(decimal)Focus["FocusDistanceMeters"]!);
            Assert.Equal(0.1m,(decimal)Focus["BloomIntensity"]!);
            Assert.False((bool)Focus["Unbound"]!);
        }
        {
            //使えない値と、ない物は断る
            Recipe.SubjectName="竜";
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.PlaceCinematicCamera(this.GameDir,Recipe,WithPost));
            Recipe.FocalLengthMm=0f;
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveCinematicCameraAsset(this.GameDir,Recipe));
        }
    }
}
