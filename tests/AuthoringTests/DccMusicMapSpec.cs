using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccMusicMapSpec {
    [Fact,Trait("Category","Unit")]public void MusicClock_ComputesDeterministicBeatsAndNextBarSwitchFromFixedTicks(){
        var Map=new DccMusicMap{
            Title="ForestTheme",
            Bpm=120,
            BeatsPerBar=4,
            Sections=[
                new DccMusicSection("Explore",StartBar:0,BarCount:4,["Strings","Woodwind"]),
                new DccMusicSection("Battle",StartBar:4,BarCount:4,["Strings","Woodwind","Percussion"])
            ]
        };
        //120 BPM = 2拍/秒 = 30ティック/拍、4/4拍子 = 120ティック/小節
        var Pos0=DccMusicClock.EvaluateAtTick(Map,0);
        Assert.Equal((0,0,30L,120L),(Pos0.Bar,Pos0.Beat,Pos0.TicksPerBeat,Pos0.TicksPerBar));
        var PosMid=DccMusicClock.EvaluateAtTick(Map,150);
        Assert.Equal((1,1),(PosMid.Bar,PosMid.Beat));
        //150ティック時点で戦闘切替を要求すると、次の小節頭（240ティック）で切り替わる
        Assert.Equal(240L,DccMusicClock.ComputeNextBarBoundaryTick(Map,150));
        Assert.Equal(120L,DccMusicClock.ComputeNextBarBoundaryTick(Map,120));
    }

    [Fact,Trait("Category","Unit")]public void TranscribeHumming_ExtractsNoteAndAdaptiveSectionsWithoutLeakingRawPath(){
        var SampleRate=48000;
        //A4 (440 Hz) の鼻歌を0.5秒生成
        var Pcm=new float[SampleRate/2];
        for(var Index=0;Index<Pcm.Length;Index++){
            Pcm[Index]=0.6f*MathF.Sin(2f*MathF.PI*440f*Index/SampleRate);
        }
        var Map=DccHummingTranscriber.TranscribeHummingToMusicMap("/home/user/.dcc-local-media/my_hum_take3.wav",Pcm,SampleRate,Bpm:120);
        Assert.NotEmpty(Map.Notes);
        Assert.InRange(Map.Notes[0].MidiNote,68,70);
        Assert.Contains(Map.Sections,static S=>S.Name=="Explore");
        Assert.Contains(Map.Sections,static S=>S.Name=="Battle"&&S.ActiveLayers.Contains("Percussion"));
        var Json=Map.ToJson();
        Assert.DoesNotContain("my_hum_take3",Json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".dcc-local-media",Json,StringComparison.OrdinalIgnoreCase);
        var Restored=DccMusicMap.ReadJson(Json);
        Assert.Equal(Map.Notes.Count,Restored.Notes.Count);
    }

    [Fact,Trait("Category","Unit")]public void ExtractImpactPatch_ConvertsEverydayTapIntoDeterministicSfxRecipe(){
        var SampleRate=48000;
        //机を叩いたような320 Hz減衰波
        var Tap=new float[SampleRate/4];
        for(var Index=0;Index<Tap.Length;Index++){
            var T=(float)Index/SampleRate;
            Tap[Index]=0.8f*MathF.Exp(-T*25f)*MathF.Sin(2f*MathF.PI*320f*T);
        }
        var Patch=DccHummingTranscriber.ExtractImpactPatchFromEverydaySound("/home/user/.dcc-local-media/desk_tap.wav",Tap,SampleRate);
        Assert.InRange(Patch.FrequencyHz,260f,380f);
        Assert.False(Patch.Loop);
        var Rendered=DccAudioSynthEngine.Render(Patch,Seconds:0.25f,SampleRate:SampleRate);
        Assert.True(DccAiEarInspector.Inspect(Rendered,SampleRate,ExpectLoop:false).PeakAmplitude>0.1f);
    }
}
