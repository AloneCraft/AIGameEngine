using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="RelativePath">寄せた写し。元の素材は変えない。</param>
/// <param name="InRange">写しを測り直して、基準の中に入ったか。</param>
public sealed record DccHarmonizedCopy(string RelativePath,DccAssetStyleMetrics Before,DccAssetStyleMetrics After,bool InRange);

public static partial class DccAssetBridge{
    /// <summary>世界観の基準と、その色で作った材質を保存する。</summary>
    /// <returns>基準のファイル。付属の先頭が、ゲームで使う材質。色の一覧が空なら、材質は作らない。</returns>
    public static DccSavedAssetResult SaveStyle(string GameDirectory,DccStyleRecipe Style){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Style);
        Style.Guide.Validate();
        var Full=DccRecipeFiles.Target(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix,Style.Name);
        List<string> Outputs=[];
        if(Style.Palette.Count>0){
            var Material=SaveSuggestedMaterial(GameDirectory,DccInspirationExtractor.SuggestMaterial(Style));
            Outputs.AddRange([Material.RelativePath,..Material.SidecarRelativePaths]);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Style.ToJson()+"\n",new UTF8Encoding(false));
        return new($"{DccStyleRecipe.Folder}/{Path.GetFileName(Full)}",Full,Outputs);
    }

    /// <summary>絵か WAV を、基準の範囲へ寄せた写しを、別の名前で作る。</summary>
    public static DccHarmonizedCopy SaveHarmonizedCopy(string GameDirectory,string RelativePath,DccStyleGuide Guide){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(RelativePath);
        ArgumentNullException.ThrowIfNull(Guide);
        Guide.Validate();
        if(Path.GetExtension(RelativePath).Equals(".wav",StringComparison.OrdinalIgnoreCase)){return HarmonizeSound(GameDirectory,RelativePath,Guide);}
        if(DccPicture.Extensions.Contains(Path.GetExtension(RelativePath),StringComparer.OrdinalIgnoreCase)){return HarmonizePicture(GameDirectory,RelativePath,Guide);}
        throw new InvalidOperationException(T("寄せた写しを作れるのは、絵と WAV だけです。材質は、材質の画面で直してください。","Matched copies can be made only for pictures and WAV files. Edit materials on the material screen.","Solo se pueden crear copias adaptadas de imágenes y WAV. Corrige los materiales en la pantalla de materiales.","只能为图片和 WAV 制作贴合风格的副本。材质请在材质界面中修改。","맞춤 사본은 그림과 WAV만 만들 수 있습니다. 머티리얼은 머티리얼 화면에서 수정하세요."));
    }

    private static string CopyPath(string GameDirectory,string RelativePath,string Extension){
        var Stem=RelativePath[..^Path.GetExtension(RelativePath).Length]+"_"+T("世界観","style","estilo","世界观","세계관");
        var Free=Stem+Extension;
        for(var Number=2;File.Exists(Path.Combine(GameDirectory,Free));Number++){Free=$"{Stem}{Number}{Extension}";}
        return Free;
    }

    private static DccHarmonizedCopy HarmonizePicture(string GameDirectory,string RelativePath,DccStyleGuide Guide){
        var Picture=DccPicture.Load(Path.Combine(GameDirectory,RelativePath));
        var First=Picture.Tone()??throw new InvalidOperationException(T("この絵は全部が透明です。","This picture is fully transparent.","Esta imagen es totalmente transparente.","这张图片完全透明。","이 그림은 전체가 투명합니다."));
        // 測り直した時に端から外れないように、少し内側をねらう
        var Saturation=Inside(First.Saturation,Guide.MinSaturation,Guide.MaxSaturation);
        var Luminance=Inside(First.Luminance,Guide.MinLuminance,Guide.MaxLuminance);
        var (Vivid,Bright)=(1.0,1.0);
        var Result=Picture;
        var Tone=First;
        for(var Round=0;Round<12;Round++){
            if(Math.Abs(Tone.Saturation-Saturation)<0.004&&Math.Abs(Tone.Luminance-Luminance)<0.004){break;}
            Vivid=Math.Clamp(Vivid*Saturation/Math.Max(Tone.Saturation,0.001),0.0,8.0);
            Bright=Math.Clamp(Bright*Luminance/Math.Max(Tone.Luminance,0.001),0.05,8.0);
            Result=Adjust(Picture,Vivid,Bright);
            Tone=Result.Tone()!.Value;
        }
        var Copy=CopyPath(GameDirectory,RelativePath,".png");
        DccVideoFileWriter.WritePngRgba8(Path.Combine(GameDirectory,Copy),Result.Width,Result.Height,Result.Rgba8);
        var After=new DccAssetStyleMetrics(Copy,DccDomain.Material,Tone.Saturation,Tone.Luminance);
        return new(Copy,new(RelativePath,DccDomain.Material,First.Saturation,First.Luminance),After,DccStyleDirector.Audit(Guide,After).Passed);
    }

    private static double Inside(double Value,double Min,double Max){
        var Margin=Math.Min(0.01,(Max-Min)*0.25);
        return Math.Clamp(Value,Min+Margin,Max-Margin);
    }

    private static DccPicture Adjust(DccPicture Picture,double Vivid,double Bright){
        var Pixels=(byte[])Picture.Rgba8.Clone();
        for(var At=0;At<Pixels.Length;At+=4){
            var Grey=0.2126*Pixels[At]+0.7152*Pixels[At+1]+0.0722*Pixels[At+2];
            for(var Axis=0;Axis<3;Axis++){Pixels[At+Axis]=(byte)Math.Clamp(Math.Round((Grey+(Pixels[At+Axis]-Grey)*Vivid)*Bright),0.0,255.0);}
        }
        return Picture with{Rgba8=Pixels};
    }

    private static DccHarmonizedCopy HarmonizeSound(string GameDirectory,string RelativePath,DccStyleGuide Guide){
        var (Channels,SampleRate)=DccTimelineAudio.ReadWav(Path.Combine(GameDirectory,RelativePath));
        if(Channels.Length>2){throw new InvalidOperationException(T("左右 2 つより多い音には対応していません。","Audio with more than two channels is not supported.","No se admite audio con más de dos canales.","不支持超过左右两个声道的声音。","좌우 2채널보다 많은 소리는 지원하지 않습니다."));}
        var First=DccLoudness.Measure(Channels,SampleRate);
        if(First.Lufs is not {} Before){throw new InvalidOperationException(T("無音なので、大きさを変えられません。","The audio is silent, so its volume cannot be changed.","El audio está en silencio, así que no se puede cambiar su volumen.","声音为静音，无法改变音量。","무음이므로 음량을 바꿀 수 없습니다."));}
        var Gain=Math.Pow(10.0,(Inside(Before,Guide.MinLoudnessLufs,Guide.MaxLoudnessLufs)-Before)/20.0);
        // 波の頭がつぶれて音が割れない所で止める
        Gain=Math.Min(Gain,Math.Max(1.0,0.98/Math.Max(First.Peak,0.0001f)));
        foreach(var Samples in Channels){
            for(var Index=0;Index<Samples.Length;Index++){Samples[Index]=(float)(Samples[Index]*Gain);}
        }
        var Copy=CopyPath(GameDirectory,RelativePath,".wav");
        var Full=Path.Combine(GameDirectory,Copy);
        if(Channels.Length==1){DccVideoFileWriter.WriteWavMono16(Full,Channels[0],SampleRate);}
        else{
            var Both=new float[Channels[0].Length*2];
            for(var Index=0;Index<Channels[0].Length;Index++){(Both[Index*2],Both[Index*2+1])=(Channels[0][Index],Channels[1][Index]);}
            DccVideoFileWriter.WriteWavStereo16(Full,Both,SampleRate);
        }
        var After=new DccAssetStyleMetrics(Copy,DccDomain.Audio,LoudnessLufs:DccLoudness.Measure(Channels,SampleRate).Lufs);
        return new(Copy,new(RelativePath,DccDomain.Audio,LoudnessLufs:Before),After,DccStyleDirector.Audit(Guide,After).Passed);
    }
}
