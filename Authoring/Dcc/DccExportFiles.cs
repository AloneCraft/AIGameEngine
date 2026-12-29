using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccWrittenVideoResult(
    string OutputDirectory,
    string ManifestPath,
    string AudioWavPath,
    IReadOnlyList<string> FramePngPaths,
    string? Mp4Path,
    string DeterministicHash);

/// <summary>
/// <see cref="DccExportedVideoPackage"/> を標準 16-bit PCM WAV・連番 PNG・マニフェスト JSON として実ファイルへ書き出す。
/// 環境に ffmpeg が存在する場合は MP4 結合も自動実行する。
/// </summary>
public static class DccVideoFileWriter {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    public static DccWrittenVideoResult WritePackageToDirectory(DccExportedVideoPackage Package,string OutputDirectory,bool TryMuxMp4=true){
        ArgumentNullException.ThrowIfNull(Package);
        if(string.IsNullOrWhiteSpace(OutputDirectory)){
            throw new ArgumentException("Output directory is required.",nameof(OutputDirectory));
        }
        Directory.CreateDirectory(OutputDirectory);
        var FramesDir=Path.Combine(OutputDirectory,"frames");
        Directory.CreateDirectory(FramesDir);

        var FramePaths=new List<string>(Package.Frames.Count);
        foreach(var Frame in Package.Frames){
            var FramePath=Path.Combine(FramesDir,$"frame_{Frame.FrameIndex:0000}.png");
            WritePngRgba8(FramePath,Package.Width,Package.Height,Frame.Rgba8Pixels);
            FramePaths.Add(FramePath);
        }

        var WavPath=Path.Combine(OutputDirectory,"audio.wav");
        WriteWavMono16(WavPath,Package.MixedAudioPcm,Package.AudioSampleRate);

        string? Mp4Path=null;
        if(TryMuxMp4){
            Mp4Path=TryEncodeMp4WithFfmpeg(FramesDir,WavPath,Path.Combine(OutputDirectory,"output.mp4"),Package.Fps);
        }

        var ManifestPath=Path.Combine(OutputDirectory,"export-manifest.json");
        var Manifest=new{
            fps=Package.Fps,
            width=Package.Width,
            height=Package.Height,
            renderMode=Package.RenderMode.ToString(),
            frameCount=Package.Frames.Count,
            sampleRate=Package.AudioSampleRate,
            audioSamples=Package.MixedAudioPcm.Length,
            audioVideoSyncDriftFrames=Package.AudioVideoSyncDriftFrames,
            deterministicHash=Package.DeterministicHash,
            audioWav="audio.wav",
            mp4=Mp4Path is null?null:Path.GetFileName(Mp4Path),
            frames=Package.Frames.Select(static F=>new{
                index=F.FrameIndex,
                tick=F.Tick,
                camera=F.ActiveCamera,
                subtitle=F.ActiveSubtitle,
                replay=F.ReplayStateSummary,
                file=$"frames/frame_{F.FrameIndex:0000}.png"
            }).ToArray()
        };
        File.WriteAllText(ManifestPath,JsonSerializer.Serialize(Manifest,JsonOptions),Encoding.UTF8);
        return new DccWrittenVideoResult(OutputDirectory,ManifestPath,WavPath,FramePaths,Mp4Path,Package.DeterministicHash);
    }

    public static DccWrittenVideoResult WriteRenderedPackageToDirectory(DccRenderedVideoPackage Rendered,string OutputDirectory,bool TryMuxMp4=true){
        ArgumentNullException.ThrowIfNull(Rendered);
        var Package=Rendered.Package;
        if(string.IsNullOrWhiteSpace(OutputDirectory)){
            throw new ArgumentException("Output directory is required.",nameof(OutputDirectory));
        }
        Directory.CreateDirectory(OutputDirectory);
        var FramesDir=Path.Combine(OutputDirectory,"frames");
        Directory.CreateDirectory(FramesDir);

        var FramePaths=new List<string>(Package.Frames.Count);
        foreach(var Frame in Package.Frames){
            var FramePath=Path.Combine(FramesDir,$"frame_{Frame.FrameIndex:0000}.png");
            WritePngRgba8(FramePath,Package.Width,Package.Height,Frame.Rgba8Pixels);
            FramePaths.Add(FramePath);
        }

        var WavPath=Path.Combine(OutputDirectory,"audio.wav");
        if(Rendered.StereoAudioInterleaved.Length>=2){
            WriteWavStereo16(WavPath,Rendered.StereoAudioInterleaved,Package.AudioSampleRate);
        }else{
            WriteWavMono16(WavPath,Package.MixedAudioPcm,Package.AudioSampleRate);
        }

        string? Mp4Path=null;
        if(TryMuxMp4){
            Mp4Path=TryEncodeMp4WithFfmpeg(FramesDir,WavPath,Path.Combine(OutputDirectory,"output.mp4"),Package.Fps);
        }

        var ManifestPath=Path.Combine(OutputDirectory,"export-manifest.json");
        var Manifest=new{
            fps=Package.Fps,
            width=Package.Width,
            height=Package.Height,
            renderMode=Package.RenderMode.ToString(),
            renderSource=Rendered.RendererName,
            frameCount=Package.Frames.Count,
            sampleRate=Package.AudioSampleRate,
            audioChannels=Rendered.StereoAudioInterleaved.Length>=2?2:1,
            audioTrackCount=Rendered.AudioTrackCount,
            duckingApplied=Rendered.DuckingApplied,
            aiEarPassed=Rendered.AiEarReport.Passed,
            loudnessLufs=Math.Round(Rendered.AiEarReport.EstimatedLoudnessLufs,2),
            audioSamples=Package.MixedAudioPcm.Length,
            audioVideoSyncDriftFrames=Package.AudioVideoSyncDriftFrames,
            deterministicHash=Package.DeterministicHash,
            audioWav="audio.wav",
            mp4=Mp4Path is null?null:Path.GetFileName(Mp4Path),
            frames=Package.Frames.Select(static F=>new{
                index=F.FrameIndex,
                tick=F.Tick,
                camera=F.ActiveCamera,
                subtitle=F.ActiveSubtitle,
                replay=F.ReplayStateSummary,
                file=$"frames/frame_{F.FrameIndex:0000}.png"
            }).ToArray()
        };
        File.WriteAllText(ManifestPath,JsonSerializer.Serialize(Manifest,JsonOptions),Encoding.UTF8);
        return new DccWrittenVideoResult(OutputDirectory,ManifestPath,WavPath,FramePaths,Mp4Path,Package.DeterministicHash);
    }

    public static void WriteWavStereo16(string FilePath,ReadOnlySpan<float> StereoInterleaved,int SampleRate){
        if(SampleRate<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        var Dir=Path.GetDirectoryName(FilePath);
        if(!string.IsNullOrEmpty(Dir)){Directory.CreateDirectory(Dir);}
        var SampleCount=StereoInterleaved.Length&~1;
        var DataBytes=SampleCount*2;
        using var Stream=File.Create(FilePath);
        using var Writer=new BinaryWriter(Stream,Encoding.ASCII,leaveOpen:false);
        Writer.Write("RIFF"u8);
        Writer.Write(36+DataBytes);
        Writer.Write("WAVE"u8);
        Writer.Write("fmt "u8);
        Writer.Write(16);
        Writer.Write((short)1); // PCM
        Writer.Write((short)2); // Stereo
        Writer.Write(SampleRate);
        Writer.Write(SampleRate*4); // ByteRate
        Writer.Write((short)4); // BlockAlign
        Writer.Write((short)16); // BitsPerSample
        Writer.Write("data"u8);
        Writer.Write(DataBytes);
        for(var I=0;I<SampleCount;I++){
            var Clamped=Math.Clamp(StereoInterleaved[I],-1f,1f);
            Writer.Write((short)Math.Round(Clamped*32767f));
        }
    }

    public static void WriteWavMono16(string FilePath,ReadOnlySpan<float> MonoPcm,int SampleRate){
        if(SampleRate<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        var Dir=Path.GetDirectoryName(FilePath);
        if(!string.IsNullOrEmpty(Dir)){Directory.CreateDirectory(Dir);}
        var DataBytes=MonoPcm.Length*2;
        using var Stream=File.Create(FilePath);
        using var Writer=new BinaryWriter(Stream,Encoding.ASCII,leaveOpen:false);
        Writer.Write("RIFF"u8);
        Writer.Write(36+DataBytes);
        Writer.Write("WAVE"u8);
        Writer.Write("fmt "u8);
        Writer.Write(16);
        Writer.Write((short)1); // PCM
        Writer.Write((short)1); // Mono
        Writer.Write(SampleRate);
        Writer.Write(SampleRate*2); // ByteRate
        Writer.Write((short)2); // BlockAlign
        Writer.Write((short)16); // BitsPerSample
        Writer.Write("data"u8);
        Writer.Write(DataBytes);
        foreach(var Sample in MonoPcm){
            var Clamped=Math.Clamp(Sample,-1f,1f);
            var Pcm16=(short)Math.Round(Clamped*32767f);
            Writer.Write(Pcm16);
        }
    }

    public static (float[] MonoPcm,int SampleRate) ReadWavMono16(string FilePath){
        var Bytes=File.ReadAllBytes(FilePath);
        if(Bytes.Length<44||Encoding.ASCII.GetString(Bytes,0,4)!="RIFF"||Encoding.ASCII.GetString(Bytes,8,4)!="WAVE"){
            throw new InvalidDataException("RIFF/WAVE 形式のファイルではありません。");
        }
        var SampleRate=44100;
        var Channels=1;
        var BitsPerSample=16;
        var Offset=12;
        var DataOffset=-1;
        var DataSize=0;
        while(Offset+8<=Bytes.Length){
            var ChunkId=Encoding.ASCII.GetString(Bytes,Offset,4);
            var ChunkSize=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(Offset+4,4));
            Offset+=8;
            if(ChunkSize<0||Offset+ChunkSize>Bytes.Length){break;}
            if(ChunkId=="fmt "&&ChunkSize>=16){
                Channels=BinaryPrimitives.ReadInt16LittleEndian(Bytes.AsSpan(Offset+2,2));
                SampleRate=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(Offset+4,4));
                BitsPerSample=BinaryPrimitives.ReadInt16LittleEndian(Bytes.AsSpan(Offset+14,2));
            }else if(ChunkId=="data"){
                DataOffset=Offset;
                DataSize=ChunkSize;
                break;
            }
            Offset+=ChunkSize+(ChunkSize&1);
        }
        if(DataOffset<0||BitsPerSample!=16||Channels<=0){
            throw new InvalidDataException("16-bit PCM WAV のデータチャンクを読み込めません。");
        }
        var FrameSize=Channels*2;
        var FrameCount=DataSize/FrameSize;
        var Output=new float[FrameCount];
        for(var Index=0;Index<FrameCount;Index++){
            var Sum=0f;
            for(var Ch=0;Ch<Channels;Ch++){
                var Sample=BinaryPrimitives.ReadInt16LittleEndian(Bytes.AsSpan(DataOffset+Index*FrameSize+Ch*2,2));
                Sum+=Sample/32768f;
            }
            Output[Index]=Sum/Channels;
        }
        return (Output,SampleRate);
    }

    public static void WritePngRgba8(string FilePath,int Width,int Height,ReadOnlySpan<byte> Rgba8){
        if(Width<=0||Height<=0||Rgba8.Length<Width*Height*4){
            throw new ArgumentException("Invalid RGBA8 dimensions.");
        }
        var Dir=Path.GetDirectoryName(FilePath);
        if(!string.IsNullOrEmpty(Dir)){Directory.CreateDirectory(Dir);}

        var Raw=new byte[Height*(Width*4+1)];
        var Stride=Width*4;
        for(var Y=0;Y<Height;Y++){
            Raw[Y*(Stride+1)]=0; // Filter None
            Rgba8.Slice(Y*Stride,Stride).CopyTo(Raw.AsSpan(Y*(Stride+1)+1,Stride));
        }

        byte[] Compressed;
        using(var CompMs=new MemoryStream()){
            using(var Zlib=new ZLibStream(CompMs,CompressionLevel.Fastest,leaveOpen:true)){
                Zlib.Write(Raw,0,Raw.Length);
            }
            Compressed=CompMs.ToArray();
        }

        using var Stream=File.Create(FilePath);
        Stream.Write([137,80,78,71,13,10,26,10]); // PNG signature
        var Ihdr=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Ihdr.AsSpan(0,4),Width);
        BinaryPrimitives.WriteInt32BigEndian(Ihdr.AsSpan(4,4),Height);
        Ihdr[8]=8; // Bit depth
        Ihdr[9]=6; // Color type RGBA
        WritePngChunk(Stream,"IHDR"u8,Ihdr);
        WritePngChunk(Stream,"IDAT"u8,Compressed);
        WritePngChunk(Stream,"IEND"u8,[]);
    }

    private static void WritePngChunk(Stream Stream,ReadOnlySpan<byte> Type,ReadOnlySpan<byte> Data){
        Span<byte> LenBuf=stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(LenBuf,Data.Length);
        Stream.Write(LenBuf);
        Stream.Write(Type);
        Stream.Write(Data);
        var Crc=ComputeCrc32(Type,Data);
        Span<byte> CrcBuf=stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(CrcBuf,Crc);
        Stream.Write(CrcBuf);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> Type,ReadOnlySpan<byte> Data){
        uint Crc=0xFFFF_FFFFu;
        Crc=UpdateCrc32(Crc,Type);
        Crc=UpdateCrc32(Crc,Data);
        return Crc^0xFFFF_FFFFu;
    }

    private static uint UpdateCrc32(uint Crc,ReadOnlySpan<byte> Bytes){
        foreach(var B in Bytes){
            Crc^=B;
            for(var Bit=0;Bit<8;Bit++){
                Crc=(Crc&1)!=0?(Crc>>1)^0xEDB8_8320u:(Crc>>1);
            }
        }
        return Crc;
    }

    private static string? TryEncodeMp4WithFfmpeg(string FramesDir,string WavPath,string Mp4Path,int Fps){
        try{
            var Info=new ProcessStartInfo("ffmpeg"){
                RedirectStandardError=true,
                RedirectStandardOutput=true,
                UseShellExecute=false,
                CreateNoWindow=true
            };
            Info.ArgumentList.Add("-y");
            Info.ArgumentList.Add("-framerate");
            Info.ArgumentList.Add(Fps.ToString());
            Info.ArgumentList.Add("-i");
            Info.ArgumentList.Add(Path.Combine(FramesDir,"frame_%04d.png"));
            Info.ArgumentList.Add("-i");
            Info.ArgumentList.Add(WavPath);
            Info.ArgumentList.Add("-c:v");
            Info.ArgumentList.Add("libx264");
            Info.ArgumentList.Add("-pix_fmt");
            Info.ArgumentList.Add("yuv420p");
            Info.ArgumentList.Add("-c:a");
            Info.ArgumentList.Add("aac");
            Info.ArgumentList.Add("-shortest");
            Info.ArgumentList.Add(Mp4Path);
            using var Proc=Process.Start(Info);
            if(Proc is null||!Proc.WaitForExit(15000)||Proc.ExitCode!=0||!File.Exists(Mp4Path)){
                return null;
            }
            return Mp4Path;
        }catch{
            return null;
        }
    }
}

/// <summary>
/// 実写演技のポーズ JSON / 音声 WAV を読み込んで <see cref="DccCapturedPerformance"/> へ変換するローダー。
/// </summary>
public static class DccPerformanceFileLoader {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNameCaseInsensitive=true
    };

    private sealed record PoseSampleDto(
        int FrameIndex,
        float[] Hip,
        float[] LeftFoot,
        float[] RightFoot,
        bool LeftPlanted,
        bool RightPlanted,
        float MouthOpen,
        float Smile,
        float BrowRaise);

    public static DccCapturedPerformance LoadPoseJson(string FilePath,float GroundHeight=0f,int Fps=30){
        var Json=File.ReadAllText(FilePath,Encoding.UTF8);
        var Rows=JsonSerializer.Deserialize<List<PoseSampleDto>>(Json,JsonOptions)
            ??throw new InvalidDataException("実写ポーズ JSON の形式が正しくありません。");
        var Samples=Rows.Select(static R=>new DccVideoPoseSample(
            R.FrameIndex,
            ToVec3(R.Hip),
            ToVec3(R.LeftFoot),
            ToVec3(R.RightFoot),
            R.LeftPlanted,
            R.RightPlanted,
            R.MouthOpen,
            R.Smile,
            R.BrowRaise)).ToList();
        return DccPerformanceCapture.ExtractFromVideo(FilePath,Samples,GroundHeight,Fps);
    }

    public static DccCapturedPerformance LoadVoiceWav(string FilePath,int Fps=30,float BaseFovDegrees=50f){
        var (Pcm,SampleRate)=DccVideoFileWriter.ReadWavMono16(FilePath);
        return DccPerformanceCapture.DirectFromVoice(Pcm,SampleRate,Fps,BaseFovDegrees);
    }

    private static System.Numerics.Vector3 ToVec3(float[]? Values)=>Values is {Length:>=3}
        ?new System.Numerics.Vector3(Values[0],Values[1],Values[2])
        :System.Numerics.Vector3.Zero;
}

/// <summary>
/// 外部生成ゲートウェイ（<see cref="DccExternalGeneratorGateway"/>）をローカル決定論的プレビューで検証・運用するための実装。
/// </summary>
public sealed class DccLocalPreviewGenerator(string Provider="LocalPreviewAI"):IExternalGenerator {
    public string ProviderName=>Provider;

    public byte[] Generate(DccExternalGenerationRequest Request){
        ArgumentNullException.ThrowIfNull(Request);
        var Seed=$"{this.ProviderName}|{Request.ModelName}|{Request.Prompt}|{Request.LicenseTerms}";
        var Hash=SHA256.HashData(Encoding.UTF8.GetBytes(Seed));
        var Payload=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{
            provider=this.ProviderName,
            model=Request.ModelName,
            prompt=Request.Prompt,
            license=Request.LicenseTerms,
            digest=Convert.ToHexStringLower(Hash)
        }));
        return Payload;
    }
}
