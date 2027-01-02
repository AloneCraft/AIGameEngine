using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Mp4Problem">MP4 を作れなかった理由。作れたか、頼んでいなければ空。</param>
/// <param name="Notes">動画に入らなかった物と理由。</param>
public sealed record DccWrittenVideoResult(
    string OutputDirectory,
    string ManifestPath,
    string AudioWavPath,
    IReadOnlyList<string> FramePngPaths,
    string? Mp4Path,
    string DeterministicHash,
    string Mp4Problem="",
    IReadOnlyList<string>? Notes=null);

/// <summary>
/// 音を 16 ビットの WAV に、絵を PNG に書く。ffmpeg があれば、連番の絵と音から MP4 も作る。
/// </summary>
public static class DccVideoFileWriter {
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
            throw new InvalidDataException(T("RIFF/WAVE 形式のファイルではありません。","This is not a RIFF/WAVE file.","No es un archivo RIFF/WAVE.","不是 RIFF/WAVE 格式的文件。","RIFF/WAVE 형식의 파일이 아닙니다."));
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
            throw new InvalidDataException(T("16-bit PCM WAV のデータチャンクを読み込めません。","Cannot read the 16-bit PCM WAV data chunk.","No se puede leer el bloque de datos WAV PCM de 16 bits.","无法读取 16-bit PCM WAV 的数据块。","16-bit PCM WAV의 데이터 청크를 읽을 수 없습니다."));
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

    /// <summary>コマの絵と音を 1 本の MP4 にする。</summary>
    /// <returns>作った場所と、作れなかったときの理由。</returns>
    internal static (string? Path,string Problem) EncodeMp4(string FramesDir,string WavPath,string Mp4Path,int Fps,int FrameCount,CancellationToken Stop=default,string Program="ffmpeg"){
        // 前に作った物が残っていると、失敗しても成功に見える。
        File.Delete(Mp4Path);
        var Problem=DccFfmpeg.Run([
            "-hide_banner","-loglevel","error","-y",
            "-framerate",Fps.ToString(System.Globalization.CultureInfo.InvariantCulture),"-i",Path.Combine(FramesDir,"frame_%04d.png"),
            "-i",WavPath,
            // この形式は、縦と横が偶数でないと作れない。
            "-vf","pad=ceil(iw/2)*2:ceil(ih/2)*2",
            "-c:v","libx264","-pix_fmt","yuv420p","-c:a","aac","-shortest",Mp4Path
        ],TimeSpan.FromSeconds(60+FrameCount),null,Stop,Program);
        if(Problem!=null){
            File.Delete(Mp4Path);
            return (null,Problem);
        }
        if(!File.Exists(Mp4Path)){return (null,T("ffmpeg は終わりましたが、MP4 がありません","ffmpeg finished, but there is no MP4","ffmpeg terminó, pero no hay MP4","ffmpeg 已结束，但没有 MP4","ffmpeg가 끝났지만 MP4가 없습니다"));}
        return (Mp4Path,"");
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
            ??throw new InvalidDataException(T("実写ポーズ JSON の形式が正しくありません。","The live-action pose JSON format is invalid.","El formato del JSON de poses reales no es válido.","实拍姿势 JSON 的格式不正确。","실사 포즈 JSON의 형식이 올바르지 않습니다."));
        if(Rows.Count==0){throw new InvalidDataException(T("実写ポーズ JSON にコマがありません。","The live-action pose JSON has no frames.","El JSON de poses reales no tiene fotogramas.","实拍姿势 JSON 中没有帧。","실사 포즈 JSON에 프레임이 없습니다."));}
        var Samples=Rows.Select(static R=>new DccVideoPoseSample(
            R.FrameIndex,
            ToVec3(R.Hip,"Hip"),
            ToVec3(R.LeftFoot,"LeftFoot"),
            ToVec3(R.RightFoot,"RightFoot"),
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

    private static System.Numerics.Vector3 ToVec3(float[]? Values,string Name){
        if(Values is not {Length:>=3}){throw new InvalidDataException(T($"実写ポーズ JSON に「{Name}」の位置がありません。",$"The live-action pose JSON has no position for “{Name}”.",$"El JSON de poses reales no tiene la posición de “{Name}”.",$"实拍姿势 JSON 中没有“{Name}”的位置。",$"실사 포즈 JSON에 '{Name}'의 위치가 없습니다."));}
        return new(Values[0],Values[1],Values[2]);
    }
}

/// <summary>
/// 外へ送らずに、承認と記録の流れだけを確かめる。素材は作らない。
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
