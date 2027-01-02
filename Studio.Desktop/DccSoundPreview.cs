using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>道具で作った音を、保存せずに鳴らす。次の音を鳴らすと、前の音は止まる。</summary>
internal static class DccSoundPreview{
    private const int HeaderBytes=44;
    private static GCHandle Playing;

    [DllImport("winmm.dll",EntryPoint="PlaySoundW")]
    private static extern bool PlaySound(nint Data,nint Module,uint Flags);

    internal static void Play(float[] Mono,int SampleRate){
        ArgumentNullException.ThrowIfNull(Mono);
        var Wave=WaveOf(Mono,SampleRate);
        if(OperatingSystem.IsWindows()){
            // 鳴っている間は、渡した場所を動かせない。前の音を止めてから手放す。
            PlaySound(0,0,0);
            if(Playing.IsAllocated){Playing.Free();}
            Playing=GCHandle.Alloc(Wave,GCHandleType.Pinned);
            // すぐに戻る（1）、代わりの音を鳴らさない（2）、メモリーの音（4）。
            if(!PlaySound(Playing.AddrOfPinnedObject(),0,1|2|4)){throw new InvalidOperationException(T("音を鳴らせません。音の出る機器を確かめてください。","Can't play sound. Check your audio output device.","No se puede reproducir. Revise el dispositivo de salida.","无法播放声音。请检查输出设备。","소리를 낼 수 없습니다. 출력 장치를 확인하세요."));}
            return;
        }
        var Player=StudioAudio.FindPlayer();
        if(Player.Length==0){throw new InvalidOperationException(T("音を鳴らす道具（paplay か aplay）がありません。","No sound player (paplay or aplay) found.","No hay reproductor de sonido (paplay o aplay).","没有播放声音的工具（paplay 或 aplay）。","소리를 내는 도구(paplay 또는 aplay)가 없습니다."));}
        var PathName=Path.Combine(Path.GetTempPath(),"aige-sound-preview.wav");
        File.WriteAllBytes(PathName,Wave);
        var Info=new ProcessStartInfo(Player){UseShellExecute=false,CreateNoWindow=true};
        Info.ArgumentList.Add(PathName);
        try{Process.Start(Info)?.Dispose();}
        catch(Win32Exception Error){throw new InvalidOperationException(T("音を鳴らせません。","Can't play sound. ","No se puede reproducir. ","无法播放声音。","소리를 낼 수 없습니다. ")+Error.Message,Error);}
    }

    /// <summary>16 ビット、1 チャンネルの WAV にする。</summary>
    private static byte[] WaveOf(float[] Mono,int SampleRate){
        var Wave=new byte[HeaderBytes+Mono.Length*2];
        var Head=Wave.AsSpan();
        "RIFF"u8.CopyTo(Head);
        BinaryPrimitives.WriteInt32LittleEndian(Head[4..],Wave.Length-8);
        "WAVEfmt "u8.CopyTo(Head[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(Head[16..],16);
        BinaryPrimitives.WriteInt16LittleEndian(Head[20..],1);
        BinaryPrimitives.WriteInt16LittleEndian(Head[22..],1);
        BinaryPrimitives.WriteInt32LittleEndian(Head[24..],SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(Head[28..],SampleRate*2);
        BinaryPrimitives.WriteInt16LittleEndian(Head[32..],2);
        BinaryPrimitives.WriteInt16LittleEndian(Head[34..],16);
        "data"u8.CopyTo(Head[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(Head[40..],Mono.Length*2);
        for(var Index=0;Index<Mono.Length;Index++){
            BinaryPrimitives.WriteInt16LittleEndian(Head[(HeaderBytes+Index*2)..],(short)(Math.Clamp(Mono[Index],-1f,1f)*short.MaxValue));
        }
        return Wave;
    }
}
