using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.AuthoringTests;

public sealed class DccExportFilesTests {
    [Fact]
    public void VideoFileWriterWritesPngWavAndManifestDeterministically(){
        var Dir=Path.Combine(Path.GetTempPath(),"aige-dcc-video-"+Guid.NewGuid().ToString("N"));
        try{
            var Project=new DccLiveVideoProject{
                ProjectId="TestExport",
                Sequence=new DccSequenceAsset{
                    SequenceId="seq-1",
                    LengthTicks=30,
                    ScalarTracks=[new DccScalarTrack{TargetPath="Camera.Fov",Keys=[new(0,55),new(30,45)]}]
                },
                CameraCuts=[new DccCameraCut(0,30,"MainCam",55f)],
                BackgroundAudioPatch=new DccAudioPatch(DccWaveKind.Sine,220f,0.01f,0.05f,0.5f,0.05f,4000f,Loop:false,Seed:1u)
            };
            var Package=DccVideoExporter.ExportDeterministic(Project,Fps:10,Width:16,Height:9,Language:"ja",Mode:DccVideoRenderMode.RealtimeGame);
            var Written=DccVideoFileWriter.WritePackageToDirectory(Package,Dir,TryMuxMp4:false);

            Assert.True(File.Exists(Written.ManifestPath));
            Assert.True(File.Exists(Written.AudioWavPath));
            Assert.Equal(Package.Frames.Count,Written.FramePngPaths.Count);
            var FirstPng=File.ReadAllBytes(Written.FramePngPaths[0]);
            Assert.Equal(new byte[]{137,80,78,71,13,10,26,10},FirstPng[..8]);

            var (ReadPcm,SampleRate)=DccVideoFileWriter.ReadWavMono16(Written.AudioWavPath);
            Assert.Equal(Package.AudioSampleRate,SampleRate);
            Assert.Equal(Package.MixedAudioPcm.Length,ReadPcm.Length);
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
