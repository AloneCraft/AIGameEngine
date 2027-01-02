using System.Runtime.InteropServices;
using AIGameEngine.Audio.Abstractions;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.XAUDIO2;
using static TerraFX.Interop.Windows.AUDIO_STREAM_CATEGORY;
using static TerraFX.Interop.Windows.WAVE;

namespace AIGameEngine.Audio.XAudio2;

/// <summary>
/// このエンジンが提供する唯一の具象 <see cref="IAudioBackend{TEngine, TVoice}"/> 実装。D3D12 ですでに参照している
/// TerraFX.Interop.Windows 経由の XAudio2 を使い、新しいパッケージは追加しない。インターフェース契約に従う状態なしの <c>readonly struct</c> とし、
/// ネイティブポインターはすべて <see cref="XAudio2EngineHandle"/> / <see cref="XAudio2VoiceHandle"/> 内に保持する。
/// <c>nint</c> から実際の COM ポインター型へ戻すのは、この型のメソッド内だけ。<c>-&gt;</c> 呼び出しや HRESULT 検査用の
/// <see cref="AudioDiagnostics.EnsureSuccess"/> など、
/// <c>AIGameEngine.Graphics.D3D12.GraphicsDevice</c> と同じ COM の用法を使う。
/// </summary>
public readonly unsafe struct XAudio2Backend:IAudioBackend<XAudio2EngineHandle,XAudio2VoiceHandle>{
    public static XAudio2EngineHandle CreateEngine(){
        IXAudio2*Engine;
        AudioDiagnostics.EnsureSuccess(
            XAudio2Create(&Engine,0,(uint)XAUDIO2_DEFAULT_PROCESSOR),
            "XAudio2Create","creating the XAudio2 engine");

        IXAudio2MasteringVoice*MasteringVoice;
        var Hr=Engine->CreateMasteringVoice(
                                            &MasteringVoice,
                                            (uint)XAUDIO2_DEFAULT_CHANNELS,
                                            (uint)XAUDIO2_DEFAULT_SAMPLERATE,
                                            0,
                                            null,
                                            null,
                                            AudioCategory_GameEffects);

        if(Hr.FAILED){
            _=Engine->Release();
            AudioDiagnostics.EnsureSuccess(Hr,"IXAudio2::CreateMasteringVoice","creating the mastering voice");
        }

        //自動で動かすときは、計算を変えずに、出口の音量だけを 0 にする。窓を出さずに何度も動かすので、音だけが鳴り続けてしまう。
        if(global::AIGameEngine.Runtime.Windows.RuntimeAutomation.Requested){
            Hr=MasteringVoice->SetVolume(0f,0);
            if(Hr.FAILED){
                DestroyEngine(new XAudio2EngineHandle((nint)Engine,(nint)MasteringVoice));
                AudioDiagnostics.EnsureSuccess(Hr,"IXAudio2MasteringVoice::SetVolume","silencing an automated run");
            }
        }
        return new XAudio2EngineHandle((nint)Engine,(nint)MasteringVoice);
    }

    public static void DestroyEngine(in XAudio2EngineHandle Engine){
        if(Engine.MasteringVoicePointer!=0){
            ((IXAudio2MasteringVoice*)Engine.MasteringVoicePointer)->DestroyVoice();
        }

        if(Engine.EnginePointer!=0){
            _=((IXAudio2*)Engine.EnginePointer)->Release();
        }
    }

    public static XAudio2VoiceHandle CreateVoice(in XAudio2EngineHandle Engine,int SampleRate,int Channels){
        var PEngine=(IXAudio2*)Engine.EnginePointer;

        var BlockAlign=(ushort)(Channels*(16/8));
        WAVEFORMATEX Format=new(){
            wFormatTag=(ushort)WAVE_FORMAT_PCM,
            nChannels=(ushort)Channels,
            nSamplesPerSec=(uint)SampleRate,
            wBitsPerSample=16,
            nBlockAlign=BlockAlign,
            nAvgBytesPerSec=(uint)SampleRate*BlockAlign,
            cbSize=0,
        };

        IXAudio2SourceVoice*Voice;
        AudioDiagnostics.EnsureSuccess(
            PEngine->CreateSourceVoice(&Voice,&Format,0,XAUDIO2_DEFAULT_FREQ_RATIO,null,null,null),
            "IXAudio2::CreateSourceVoice","creating a source voice");

        return new XAudio2VoiceHandle((nint)Voice,0);
    }

    public static XAudio2VoiceHandle SubmitBuffer(in XAudio2VoiceHandle Voice,ReadOnlySpan<short>Samples,bool Loop){
        var PVoice=(IXAudio2SourceVoice*)Voice.VoicePointer;

        var ByteCount=Samples.Length*sizeof(short);
        var Buffer=NativeMemory.Alloc((nuint)ByteCount);
        Samples.CopyTo(new Span<short>(Buffer,Samples.Length));

        XAUDIO2_BUFFER XaBuffer=new(){
            AudioBytes=(uint)ByteCount,
            pAudioData=(byte*)Buffer,
            LoopCount=(uint)(Loop?XAUDIO2_LOOP_INFINITE:0),
        };

        AudioDiagnostics.EnsureSuccess(
            PVoice->SubmitSourceBuffer(&XaBuffer,null),
            "IXAudio2SourceVoice::SubmitSourceBuffer","submitting the PCM buffer");

        return new XAudio2VoiceHandle(Voice.VoicePointer,(nint)Buffer);
    }

    /// <summary>途中から鳴らせ、高さを <paramref name="MaximumPitch"/> 倍まで変えられるボイスを作り、音を渡す。</summary>
    public static XAudio2VoiceHandle CreateTrack(in XAudio2EngineHandle Engine,PcmClip Clip,bool Loop,int FromFrame,float MaximumPitch){
        var BlockAlign=(ushort)(Clip.Channels*(16/8));
        WAVEFORMATEX Format=new(){
            wFormatTag=(ushort)WAVE_FORMAT_PCM,
            nChannels=(ushort)Clip.Channels,
            nSamplesPerSec=(uint)Clip.SampleRate,
            wBitsPerSample=16,
            nBlockAlign=BlockAlign,
            nAvgBytesPerSec=(uint)Clip.SampleRate*BlockAlign,
            cbSize=0,
        };
        IXAudio2SourceVoice*Voice;
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2*)Engine.EnginePointer)->CreateSourceVoice(&Voice,&Format,0,MaximumPitch,null,null,null),
            "IXAudio2::CreateSourceVoice","creating a track voice");
        var ByteCount=Clip.Samples.Length*sizeof(short);
        var Buffer=NativeMemory.Alloc((nuint)ByteCount);
        Clip.Samples.CopyTo(new Span<short>(Buffer,Clip.Samples.Length));
        var Handle=new XAudio2VoiceHandle((nint)Voice,(nint)Buffer);
        XAUDIO2_BUFFER XaBuffer=new(){
            Flags=(uint)XAUDIO2_END_OF_STREAM,
            AudioBytes=(uint)ByteCount,
            pAudioData=(byte*)Buffer,
            PlayBegin=(uint)FromFrame,
            LoopCount=(uint)(Loop?XAUDIO2_LOOP_INFINITE:0),
        };
        try{
            AudioDiagnostics.EnsureSuccess(
                Voice->SubmitSourceBuffer(&XaBuffer,null),
                "IXAudio2SourceVoice::SubmitSourceBuffer","submitting a track");
        }
        catch(AudioException){
            DestroyVoice(Handle);
            throw;
        }
        return Handle;
    }

    /// <summary>作り続ける音を受け取るボイスを作る。標本は 32 ビットの小数。</summary>
    internal static XAudio2VoiceHandle CreateStream(in XAudio2EngineHandle Engine,int SampleRate,int Channels,int Blocks,int BlockFrames,float MaximumPitch){
        var BlockAlign=(ushort)(Channels*sizeof(float));
        WAVEFORMATEX Format=new(){
            wFormatTag=(ushort)WAVE_FORMAT_IEEE_FLOAT,
            nChannels=(ushort)Channels,
            nSamplesPerSec=(uint)SampleRate,
            wBitsPerSample=32,
            nBlockAlign=BlockAlign,
            nAvgBytesPerSec=(uint)SampleRate*BlockAlign,
            cbSize=0,
        };
        IXAudio2SourceVoice*Voice;
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2*)Engine.EnginePointer)->CreateSourceVoice(&Voice,&Format,0,MaximumPitch,null,null,null),
            "IXAudio2::CreateSourceVoice","creating a stream voice");
        return new XAudio2VoiceHandle((nint)Voice,(nint)NativeMemory.Alloc((nuint)(Blocks*BlockFrames*BlockAlign)));
    }

    /// <summary>ためておき場の <paramref name="Slot"/> 番目へ区切りを写して渡す。鳴り終えていない場所を選んではいけない。</summary>
    internal static void SubmitBlock(in XAudio2VoiceHandle Voice,int Slot,ReadOnlySpan<float>Block){
        var Target=(float*)Voice.BufferDataPointer+(nint)Slot*Block.Length;
        Block.CopyTo(new Span<float>(Target,Block.Length));
        XAUDIO2_BUFFER XaBuffer=new(){
            AudioBytes=(uint)(Block.Length*sizeof(float)),
            pAudioData=(byte*)Target,
        };
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->SubmitSourceBuffer(&XaBuffer,null),
            "IXAudio2SourceVoice::SubmitSourceBuffer","submitting a stream block");
    }

    /// <summary>まだ鳴り終えていないバッファの数。</summary>
    internal static int QueuedBuffers(in XAudio2VoiceHandle Voice){
        XAUDIO2_VOICE_STATE State;
        ((IXAudio2SourceVoice*)Voice.VoicePointer)->GetState(&State,(uint)XAUDIO2_VOICE_NOSAMPLESPLAYED);
        return (int)State.BuffersQueued;
    }

    /// <summary>高さと速さの倍率を変える。</summary>
    public static void SetPitch(in XAudio2VoiceHandle Voice,float Pitch)=>
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->SetFrequencyRatio(Pitch,(uint)XAUDIO2_COMMIT_NOW),
            "IXAudio2SourceVoice::SetFrequencyRatio","setting voice pitch");

    public static void Start(in XAudio2VoiceHandle Voice)=>
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->Start(0,(uint)XAUDIO2_COMMIT_NOW),
            "IXAudio2SourceVoice::Start","starting playback");

    public static void Stop(in XAudio2VoiceHandle Voice)=>
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->Stop(0,(uint)XAUDIO2_COMMIT_NOW),
            "IXAudio2SourceVoice::Stop","stopping playback");

    public static void SetVolume(in XAudio2VoiceHandle Voice,float Volume)=>
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->SetVolume(Volume,(uint)XAUDIO2_COMMIT_NOW),
            "IXAudio2Voice::SetVolume","setting voice volume");

    /// <summary>送信したすべてのバッファをボイスが再生し終えたか。再生済みならワンショットを破棄できる。</summary>
    public static bool IsFinished(in XAudio2VoiceHandle Voice){
        XAUDIO2_VOICE_STATE State;
        ((IXAudio2SourceVoice*)Voice.VoicePointer)->GetState(&State,(uint)XAUDIO2_VOICE_NOSAMPLESPLAYED);
        return State.BuffersQueued==0;
    }

    /// <summary>モノラルボイスをステレオマスターボイスへ等電力で定位する（-1 は左、0 は中央、1 は右）。</summary>
    public static void SetMonoPan(in XAudio2VoiceHandle Voice,float Pan){
        var Angle=(Math.Clamp(Pan,-1f,1f)+1f)*(MathF.PI/4f);
        var Levels=stackalloc float[2];
        Levels[0]=MathF.Cos(Angle);
        Levels[1]=MathF.Sin(Angle);
        AudioDiagnostics.EnsureSuccess(
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->SetOutputMatrix(null,1,2,Levels,(uint)XAUDIO2_COMMIT_NOW),
            "IXAudio2Voice::SetOutputMatrix","panning a voice");
    }

    public static void DestroyVoice(in XAudio2VoiceHandle Voice){
        if(Voice.VoicePointer!=0){
            ((IXAudio2SourceVoice*)Voice.VoicePointer)->DestroyVoice();
        }

        if(Voice.BufferDataPointer!=0){
            NativeMemory.Free((void*)Voice.BufferDataPointer);
        }
    }
}
