using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccMusicMakingTests{
    private const int Rate=16000;

    private static DccMusicMap Song(params DccMusicNote[] Notes)=>new(){Title="試しの曲",Bpm=120,Notes=[..Notes]};

    /// <summary>その時刻の前後で、その高さの音がどれだけ鳴っているか。</summary>
    private static double Strength(float[] Pcm,int SampleRate,double From,double Seconds,int Midi){
        var Hertz=440.0*Math.Pow(2.0,(Midi-69)/12.0);
        var (Real,Imaginary)=(0.0,0.0);
        var First=(int)(From*SampleRate);
        var Count=(int)(Seconds*SampleRate);
        for(var Index=0;Index<Count;Index++){
            var Angle=2*Math.PI*Hertz*Index/SampleRate;
            var Window=0.5-0.5*Math.Cos(2*Math.PI*Index/Count);
            Real+=Pcm[(First+Index)%Pcm.Length]*Window*Math.Cos(Angle);
            Imaginary+=Pcm[(First+Index)%Pcm.Length]*Window*Math.Sin(Angle);
        }
        return Math.Sqrt(Real*Real+Imaginary*Imaginary)/Count;
    }

    [Fact,Trait("Category","Unit")]public void RenderPlaysEveryNoteAtItsTime(){
        {
            //120 BPM の 1 拍は 0.5 秒。4 つの音符が順に鳴る。
            var Music=DccMusicRenderer.Render(Song(new(60,0,4,0.9f),new(64,4,4,0.9f),new(67,8,4,0.9f),new(72,12,4,0.9f)),Rate);
            Assert.Equal(2.0,Music.Seconds,3);
            int[] Order=[60,64,67,72];
            for(var Beat=0;Beat<4;Beat++){
                var Loudest=Order.MaxBy(Midi=>Strength(Music.MonoPcm,Rate,Beat*0.5+0.2,0.25,Midi));
                Assert.Equal(Order[Beat],Loudest);
            }
            Assert.True(Music.Report.Passed);
        }
        {
            //速さを半分にすると、長さが 2 倍になる
            var Map=Song(new(60,0,4,0.9f),new(67,8,4,0.9f));
            Map.Bpm=60;
            var Music=DccMusicRenderer.Render(Map,Rate);
            Assert.Equal(4.0,Music.Seconds,3);
            Assert.True(Strength(Music.MonoPcm,Rate,2.2,0.4,67)>Strength(Music.MonoPcm,Rate,2.2,0.4,60)*4);
        }
        {
            //音符が小節の外にあれば、曲も延びる
            Assert.Equal(3,DccMusicRenderer.BarCount(Song(new DccMusicNote(60,32,4,0.9f))));
        }
        {
            //音符がなければ断る
            Assert.Throws<InvalidOperationException>(()=>DccMusicRenderer.Render(Song(),Rate));
        }
    }

    [Fact,Trait("Category","Unit")]public void PianoRollDrawsAndHitsTheSamePlace(){
        var Map=Song(new DccMusicNote(61,0,8,0.9f));
        var Layout=DccPianoRollLayout.For(Map,1000,600,0,32);
        foreach(var Midi in new[]{48,61,66,84}){
            foreach(var Step in new[]{0,7,31}){
                Assert.True(Layout.TryCellAt(Layout.LeftOf(Step)+0.5,Layout.TopOf(Midi)+0.5,out var HitMidi,out var HitStep));
                Assert.Equal((Midi,Step),(HitMidi,HitStep));
            }
        }
        {
            //鍵盤の上は音符の場所ではない
            Assert.False(Layout.TryCellAt(DccPianoRollLayout.KeyWidth-1,10,out _,out _));
        }
        {
            //外に出る音符があれば、その高さまで見せる
            var Wide=DccPianoRollLayout.For(Song(new DccMusicNote(30,0,1,1f),new DccMusicNote(99,0,1,1f)),1000,600,0,16);
            Assert.InRange(30,Wide.LowestMidi,Wide.HighestMidi);
            Assert.InRange(99,Wide.LowestMidi,Wide.HighestMidi);
        }
    }

    [Fact,Trait("Category","Unit")]public void PianoRollToggleNeverStacksNotes(){
        var Map=Song();
        {
            //黒鍵も置ける
            Assert.True(DccPianoRollEditing.Toggle(Map,61,0,4));
            Assert.Equal(new DccMusicNote(61,0,4,0.85f),Assert.Single(Map.Notes));
        }
        {
            //長い音の途中を押すと、重ねずに消す
            Assert.False(DccPianoRollEditing.Toggle(Map,61,2,4));
            Assert.Empty(Map.Notes);
        }
        {
            //次の音と曲の終わりを越えない
            Assert.True(DccPianoRollEditing.Toggle(Map,60,4,4));
            Assert.True(DccPianoRollEditing.Toggle(Map,60,2,8));
            Assert.True(DccPianoRollEditing.Toggle(Map,60,14,8));
            Assert.Equal([(2,2),(4,4),(14,2)],Map.Notes.OrderBy(static Note=>Note.StartSixteenth).Select(static Note=>(Note.StartSixteenth,Note.DurationSixteenth)));
        }
    }

    [Fact,Trait("Category","Unit")]public void HummingBecomesTheTuneThatWasSung(){
        //ド レ ミ ミ（歌い直し） 休み ソ。声らしく、倍音と揺れを付ける。
        (int Midi,double Start,double Seconds)[] Tune=[(60,0.3,0.45),(62,0.8,0.45),(64,1.3,0.45),(64,1.8,0.45),(67,2.8,0.9)];
        var Pcm=new float[Rate*4];
        foreach(var Sung in Tune){
            var Phase=0.0;
            for(var Index=0;Index<(int)(Sung.Seconds*Rate);Index++){
                var Time=(double)Index/Rate;
                Phase+=440.0*Math.Pow(2.0,(Sung.Midi-69+0.2*Math.Sin(Time*34))/12.0)/Rate;
                var Shape=Math.Min(1,Math.Min(Time/0.04,(Sung.Seconds-Time)/0.06));
                Pcm[(int)(Sung.Start*Rate)+Index]=(float)(Shape*0.4*(Math.Sin(2*Math.PI*Phase)+0.6*Math.Sin(4*Math.PI*Phase)+0.3*Math.Sin(6*Math.PI*Phase)));
            }
        }
        var Map=DccHummingTranscriber.TranscribeHummingToMusicMap("鼻歌.wav",Pcm,Rate,120);
        Assert.Equal([60,62,64,64,67],Map.Notes.Select(static Note=>Note.MidiNote));
        Assert.Equal([0,4,8,12,20],Map.Notes.Select(static Note=>Note.StartSixteenth));
        {
            //声が入っていなければ、作り話の曲にせずに断る
            Assert.Throws<InvalidOperationException>(()=>DccHummingTranscriber.TranscribeHummingToMusicMap("無音.wav",new float[Rate],Rate));
        }
    }

    [Fact,Trait("Category","Unit")]public void AdaptiveLayersShareLengthAndFollowBpmIntensityAndDistance(){
        var Recipe=DccAdaptiveAudioRecipe.CreateDefault("変わる曲");
        var Layers=DccAdaptiveAudioEngine.RenderLayers(Recipe,null,Rate);
        Assert.Equal(Layers.Base.Length,Layers.Battle.Length);
        Assert.Equal(Layers.Base.Length,Layers.Pinch.Length);
        {
            //速さが長さに出る
            Recipe.Bpm=62;
            Assert.Equal(Layers.Base.Length*2,DccAdaptiveAudioEngine.RenderLayers(Recipe,null,Rate).Base.Length);
            Recipe.Bpm=124;
        }
        {
            //戦闘の強さが音に出る
            Recipe.ReverbWet=0f;
            Recipe.CombatIntensity=0f;
            var Calm=DccAdaptiveAudioEngine.Mix(Recipe,Layers).MonoPcm;
            Recipe.CombatIntensity=1f;
            var Hard=DccAdaptiveAudioEngine.Mix(Recipe,Layers).MonoPcm;
            Assert.Equal(Layers.Base,Calm);
            Assert.NotEqual(Calm,Hard);
        }
        {
            //場所から鳴らすときだけ、距離で小さくなる
            Recipe.ListenerDistanceMeters=15.5f;
            Assert.Equal(1f,DccAdaptiveAudioEngine.Mix(Recipe,Layers).AttenuationGain);
            Recipe.HeardEverywhere=false;
            Assert.Equal(0.5f,DccAdaptiveAudioEngine.Mix(Recipe,Layers).AttenuationGain,3);
        }
        {
            //元の曲を選ぶと、その曲が基本の音になる
            var Map=Song(new DccMusicNote(69,0,16,0.9f));
            var Built=DccAdaptiveAudioEngine.RenderLayers(Recipe,Map,Rate);
            Assert.Equal(1,Built.BarCount);
            Assert.True(Strength(Built.Base,Rate,0.2,1.0,69)>Strength(Built.Base,Rate,0.2,1.0,65)*10);
        }
    }

    [Fact]public void SavedMusicIsPlacedOnceAndKeepsTheAuthorsChanges(){
        WithGame(Dir=>{
            var Map=Song(new DccMusicNote(60,0,4,0.9f));
            var Music=DccMusicRenderer.Render(Map,Rate);
            var Saved=DccAssetBridge.SaveMusicAsset(Dir,Map,Music.MonoPcm,Rate);
            Assert.Equal(Map.ToJson(),DccMusicMap.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
            var (Pcm,ReadRate)=DccVideoFileWriter.ReadWavMono16(Path.Combine(Dir,Saved.SidecarRelativePaths[0]));
            Assert.Equal((Music.MonoPcm.Length,Rate),(Pcm.Length,ReadRate));

            var First=DccMusicScene.Place(EmptyScene(),Map.Title,Saved.SidecarRelativePaths[0]);
            //作者が音量を下げてから、もう一度置く
            var Edited=First.Text.Replace("\"Loop\": true","\"Volume\": 0.3, \"Loop\": true");
            var Again=DccMusicScene.Place(EmptyScene() with{Text=Edited},Map.Title,Saved.SidecarRelativePaths[0]);
            Assert.Equal(First.Id,Again.Id);
            var Node=Assert.Single(Children(JsonNode.Parse(Again.Text)!["root"]!));
            Assert.Equal(0.3,(double)Members(Node!,"AudioSource")["Volume"]!,3);
            Assert.Equal(Saved.SidecarRelativePaths[0],(string?)Members(Node!,"AudioSource")["Sound"]);
        });
    }

    [Fact]public void SavingMusicLeavesSoundsTheAuthorPutThere(){
        WithGame(Dir=>{
            var Full=Path.Combine(Dir,"Assets","Audio","試しの曲.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
            File.WriteAllText(Full,"人が入れた音");
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveMusicAsset(Dir,Song(new DccMusicNote(60,0,4,0.9f)),new float[10],Rate));
            Assert.Equal("人が入れた音",File.ReadAllText(Full));
        });
    }

    [Fact]public void AdaptiveMusicIsSavedAsLayersAndPlacedOnce(){
        WithGame(Dir=>{
            var Recipe=DccAdaptiveAudioRecipe.CreateDefault("変わる曲");
            Recipe.HeardEverywhere=false;
            Recipe.SourceMusic="Assets/Audio/元.music.json";
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.ReadSourceMusic(Dir,Recipe));
            Recipe.SourceMusic="";
            var Saved=DccAssetBridge.SaveAdaptiveAudioAsset(Dir,Recipe,DccAdaptiveAudioEngine.RenderLayers(Recipe,null,Rate));
            Assert.Equal(Recipe.ToJson(),DccAdaptiveAudioRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
            Assert.All(Saved.SidecarRelativePaths,Rel=>Assert.True(File.Exists(Path.Combine(Dir,Rel))));

            var First=DccMusicScene.Place(EmptyScene(),Recipe,Saved.SidecarRelativePaths);
            Recipe.HeardEverywhere=true;
            var Again=DccMusicScene.Place(EmptyScene() with{Text=First.Text},Recipe,Saved.SidecarRelativePaths);
            Assert.Equal(First.Id,Again.Id);
            var Top=Children(JsonNode.Parse(Again.Text)!["root"]!);
            Assert.Equal(2,Top.Count);
            var Music=Top.Single(Node=>(string?)Node!["id"]==First.Id)!;
            Assert.Equal("Battle",(string?)Members(Music,"AdaptiveMusic")["Mood"]);
            var Sources=Children(Music).Select(Node=>Members(Node!,"AudioSource")).ToArray();
            Assert.Equal(Saved.SidecarRelativePaths.Take(3),Sources.Select(static Part=>(string)Part["Sound"]!));
            Assert.Contains(Music["components"]!.AsArray(),static Part=>(string?)Part!["type"]=="GameMusic.FollowEar");
            Assert.True((double)Members(Top.Single(static Node=>((string)Node!["name"]!).StartsWith("響き",StringComparison.Ordinal))!,"ReverbZone")["Seconds"]!>1);
        });
    }

    private static Document EmptyScene()=>new("Scenes/試し.json","""{"schemaVersion":3,"namespace":"T","className":"S","root":{"id":"11111111-1111-4111-8111-111111111111","name":"S","components":[],"children":[]}}""","r");
    private static JsonArray Children(JsonNode Node)=>Node["children"]!.AsArray();
    private static JsonObject Members(JsonNode Node,string Type)=>Node["components"]!.AsArray().Single(Part=>((string)Part!["type"]!).EndsWith("."+Type,StringComparison.Ordinal))!["members"]!.AsObject();
    private static void WithGame(Action<string> Work){
        var Dir=Path.Combine(Path.GetTempPath(),"aige_dcc_music_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        try{Work(Dir);}finally{Directory.Delete(Dir,recursive:true);}
    }
}
