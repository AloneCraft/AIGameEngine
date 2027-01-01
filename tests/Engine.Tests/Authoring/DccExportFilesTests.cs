using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.AuthoringTests;

public sealed class DccExportFilesTests {
    [Fact]
    public void WrittenPngAndWavReadBackTheSame(){
        var Dir=Path.Combine(Path.GetTempPath(),"aige-dcc-video-"+Guid.NewGuid().ToString("N"));
        try{
            byte[] Pixels=[255,0,0,255,0,255,0,128];
            var Png=Path.Combine(Dir,"絵.png");
            DccVideoFileWriter.WritePngRgba8(Png,2,1,Pixels);
            var Picture=DccPicture.Load(Png);
            Assert.Equal((2,1),(Picture.Width,Picture.Height));
            Assert.Equal(Pixels,Picture.Rgba8);

            var Wav=Path.Combine(Dir,"音.wav");
            DccVideoFileWriter.WriteWavStereo16(Wav,[0.5f,-0.5f,0.25f,0.25f],48000);
            var (Channels,SampleRate)=DccTimelineAudio.ReadWav(Wav);
            Assert.Equal(48000,SampleRate);
            Assert.Equal(2,Channels.Length);
            Assert.Equal(-0.5f,Channels[1][0],3);
        }finally{
            if(Directory.Exists(Dir)){Directory.Delete(Dir,recursive:true);}
        }
    }

    [Fact]
    public void PerformanceFileLoaderReadsPoseJsonAndVoiceWav(){
        var Dir=Path.Combine(Path.GetTempPath(),"aige-dcc-perf-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        try{
            var PosePath=Path.Combine(Dir,"acting.json");
            File.WriteAllText(PosePath,"""
                [
                  {"frameIndex":0,"hip":[0,0.9,0],"leftFoot":[-0.1,-0.05,0],"rightFoot":[0.1,0.02,0],"leftPlanted":true,"rightPlanted":false,"mouthOpen":0.5,"smile":0.4,"browRaise":0.2},
                  {"frameIndex":1,"hip":[0,0.92,0.1],"leftFoot":[-0.1,-0.02,0],"rightFoot":[0.1,0.0,0.1],"leftPlanted":true,"rightPlanted":true,"mouthOpen":0.7,"smile":0.5,"browRaise":0.3}
                ]
                """);
            var Perf=DccPerformanceFileLoader.LoadPoseJson(PosePath,GroundHeight:0f,Fps:30);
            Assert.Equal(2,Perf.PoseFrames.Count);
            Assert.True(Perf.PoseFrames[0].LeftFoot.Y>=0f);
            Assert.DoesNotContain("acting.json",Perf.ToJson(),StringComparison.Ordinal);

            var WavPath=Path.Combine(Dir,"voice.wav");
            var Pcm=Enumerable.Range(0,4410).Select(I=>MathF.Sin(2f*MathF.PI*300f*I/44100f)*0.5f).ToArray();
            DccVideoFileWriter.WriteWavMono16(WavPath,Pcm,44100);
            var VoicePerf=DccPerformanceFileLoader.LoadVoiceWav(WavPath,Fps:30);
            Assert.True(VoicePerf.FacialFrames.Count>=2);
        }finally{
            if(Directory.Exists(Dir)){Directory.Delete(Dir,recursive:true);}
        }
    }

    [Fact]
    public void LocalPreviewGeneratorRequiresApprovalAndProducesProvenance(){
        var Gen=new DccLocalPreviewGenerator("LocalPreviewAI");
        var Unapproved=new DccExternalGenerationRequest("LocalPreviewAI","preview-v1","門","CC0",0m,AuthorApproved:false);
        Assert.Throws<UnauthorizedAccessException>(()=>DccExternalGeneratorGateway.Run(Gen,Unapproved,DateTimeOffset.UtcNow));

        var Approved=Unapproved with{AuthorApproved=true};
        var Result=DccExternalGeneratorGateway.Run(Gen,Approved,DateTimeOffset.UtcNow);
        Assert.NotEmpty(Result.Payload);
        Assert.Equal("LocalPreviewAI",Result.Provenance.ProviderName);
        Assert.Equal("門",Result.Provenance.Prompt);
    }
}
