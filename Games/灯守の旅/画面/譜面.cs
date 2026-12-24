using CSharpGameEngine.Audio;
using CSharpGameEngine.Runtime.Windows;
namespace 灯守の旅;
/// <summary>曲と効果音は、このゲームのために書いた音の並び。<see cref="SynthSource"/> が鳴らす。</summary>
internal static class 譜面 {
    public static (string 並び,float 長さ)曲の譜(曲 何)=>何 switch{
        曲.村=>("C4 E4 G4 E4 A4 _ G4 _ F4 A4 G4 E4 D4 _ _ - C4 E4 G4 C5 B4 _ G4 _ A4 F4 D4 E4 C4 _ _ -",0.24f),
        曲.野=>("G3 C4 D4 E4 _ G4 E4 _ D4 C4 D4 E4 C4 _ A3 _ G3 C4 E4 G4 _ A4 G4 _ E4 D4 E4 F4 D4 _ G3 _",0.2f),
        曲.洞=>("A2 _ E3 _ F3 _ E3 _ A2 _ C3 _ B2 _ _ - D3 _ A3 _ G#3 _ E3 _ F3 _ D3 _ E3 _ _ -",0.34f),
        曲.戦い=>("E3 E4 E3 D4 E3 C4 E3 B3 F3 F4 F3 E4 F3 D4 G3 B3 E3 E4 G3 G4 A3 A4 G3 G4 F3 D4 B2 B3 E3 _ - -",0.11f),
        曲.主=>("C3 C3 - C3 F#3 _ F3 _ C3 C3 - C3 G#3 _ G3 _ A#2 A#2 - A#2 E3 _ D#3 _ B2 B2 D3 F3 G#3 B3 D4 F4",0.13f),
        _=>("C4 E4 G4 C5 _ E5 D5 C5 G4 _ A4 B4 C5 _ _ _ F4 A4 C5 F5 _ E5 D5 E5 C5+E4+G4 _ _ _ _ _ - -",0.22f),
    };
    public static (string 並び,float 長さ,SynthWave 波)効果の譜(効果音 何)=>何 switch{
        効果音.決定=>("E5 A5",0.05f,SynthWave.Square),
        効果音.取消=>("A4 E4",0.05f,SynthWave.Square),
        効果音.打つ=>("A2 E2 A1",0.04f,SynthWave.Saw),
        効果音.術=>("C5 F#5 C6 F#6 C7",0.05f,SynthWave.Triangle),
        効果音.回復=>("C5 E5 G5 C6 _",0.07f,SynthWave.Sine),
        効果音.宝=>("G4 C5 E5 G5 _ _",0.08f,SynthWave.Square),
        効果音.階段=>("C4 G3 C3",0.08f,SynthWave.Triangle),
        _=>("E4 D#4 D4 C#4 C4 _",0.09f,SynthWave.Saw),
    };
}
