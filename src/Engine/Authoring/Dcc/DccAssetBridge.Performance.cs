using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>演技の編集データの保存先。</summary>
    public const string PerformanceFolder="Assets/Performances";

    /// <summary>取り込んだ演技を保存する。いっしょに録った声があれば、隣に WAV で書く。</summary>
    public static DccSavedAssetResult SavePerformanceAsset(string GameDirectory,string Name,DccCapturedPerformance Performance){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Performance);
        var Target=DccRecipeFiles.Target(GameDirectory,PerformanceFolder,DccCapturedPerformance.Suffix,Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        List<string> Sidecars=[];
        if(Performance.VoicePcm.Length>0){
            var Stem=Path.GetFileName(Target)[..^DccCapturedPerformance.Suffix.Length];
            var Voice=$"{PerformanceFolder}/{Stem}.wav";
            var Stereo=new float[Performance.VoicePcm.Length*2];
            for(var Index=0;Index<Performance.VoicePcm.Length;Index++){Stereo[Index*2]=Stereo[Index*2+1]=Performance.VoicePcm[Index];}
            DccVideoFileWriter.WriteWavStereo16(Path.Combine(GameDirectory,Voice),Stereo,Performance.VoiceSampleRate);
            Performance.VoiceWavPath=Voice;
            Sidecars.Add(Voice);
        }
        File.WriteAllText(Target,Performance.ToJson()+"\n",new UTF8Encoding(false));
        return new(Path.GetRelativePath(GameDirectory,Target).Replace('\\','/'),Target,Sidecars);
    }
}
