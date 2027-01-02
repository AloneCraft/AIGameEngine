using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAiCommandService{
    public static DccAiMusicResult GenerateMusic(
        GameWorkspace Workspace,
        string GameName,
        string Title,
        int Bpm=120,
        string Mood="bright",
        float Seconds=16f,
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        if(Bpm is <40 or >220){throw new InvalidOperationException(T("曲の速さ（BPM）は 40～220 で指定してください。","Specify tempo (BPM) from 40 to 220.","Indica el tempo (BPM) entre 40 y 220.","曲速（BPM）请在 40～220 之间指定。","곡 빠르기(BPM)는 40～220으로 지정하세요."));}
        if(!(Seconds>0f)||Seconds>180f){throw new InvalidOperationException(T("曲の長さは 180 秒までの、0 より大きい数で指定してください。","Specify a length greater than 0 and up to 180 seconds.","Indica una duración mayor que 0 y de hasta 180 segundos.","曲长请指定大于 0、不超过 180 秒的数。","곡 길이는 0보다 크고 180초 이하인 수로 지정하세요."));}
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeTitle=DccRecipeFiles.FreeName(GameDir,"Assets/Audio",".music.json",DccAssetBridge.SanitizeFileStem(Title,"dcc_music"));
        var (MoodName,Map)=Compose(SafeTitle,Bpm,Mood,Seconds);
        var Rendered=DccMusicRenderer.Render(Map);
        var Saved=DccAssetBridge.SaveMusicAsset(GameDir,Map,Rendered.MonoPcm,Rendered.SampleRate);
        var WavRel=Saved.SidecarRelativePaths[0];
        string? Placed=null;
        if(PlaceInScene){
            DccAssetBridge.WriteSharedSource(GameDir,DccMusicScene.SourcePath,DccMusicScene.SourceCode());
            Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccMusicScene.Place(Doc,SafeTitle,WavRel),OpenScene);
        }
        var Report=Rendered.Report;
        var Verdict=Report.Passed?T("合格","passed","correcto","合格","합격"):T("要調整","needs adjustment","requiere ajuste","需调整","조정 필요");
        var Summary=T($"曲を作りました: {Saved.RelativePath} + {WavRel}（{MoodName}, {Bpm} BPM, {Rendered.BarCount} 小節, {Rendered.Seconds:0.0} 秒, 音符 {Map.Notes.Count}, 音の検査:{Verdict}, {Report.EstimatedLoudnessLufs:0.0} LUFS）",$"Created a song: {Saved.RelativePath} + {WavRel} ({MoodName}, {Bpm} BPM, {Rendered.BarCount} bars, {Rendered.Seconds:0.0} s, {Map.Notes.Count} notes, audio check: {Verdict}, {Report.EstimatedLoudnessLufs:0.0} LUFS)",$"Canción creada: {Saved.RelativePath} + {WavRel} ({MoodName}, {Bpm} BPM, {Rendered.BarCount} compases, {Rendered.Seconds:0.0} s, {Map.Notes.Count} notas, prueba de audio: {Verdict}, {Report.EstimatedLoudnessLufs:0.0} LUFS)",$"已生成乐曲: {Saved.RelativePath} + {WavRel}（{MoodName}, {Bpm} BPM, {Rendered.BarCount} 小节, {Rendered.Seconds:0.0} 秒, 音符 {Map.Notes.Count}, 声音检查:{Verdict}, {Report.EstimatedLoudnessLufs:0.0} LUFS）",$"곡을 만들었습니다: {Saved.RelativePath} + {WavRel} ({MoodName}, {Bpm} BPM, {Rendered.BarCount}마디, {Rendered.Seconds:0.0}초, 음표 {Map.Notes.Count}, 소리 검사: {Verdict}, {Report.EstimatedLoudnessLufs:0.0} LUFS)")+PlacedText(PlaceInScene,Placed);
        return new DccAiMusicResult(Saved.RelativePath,WavRel,SafeTitle,Bpm,Map.Notes.Count,Report.Passed,Report.EstimatedLoudnessLufs,Summary);
    }

    /// <summary>雰囲気ごとの和音の流れに、主旋律と低音を乗せる。同じ題名と雰囲気なら、いつも同じ曲になる。</summary>
    private static (string Mood,DccMusicMap Map) Compose(string Title,int Bpm,string Mood,float Seconds){
        var Name=(Mood??"").Trim().ToLowerInvariant();
        // 和音は、根音と、そこからの半音の数。
        (int[][] Chords,int[] Rhythm,DccWaveKind Wave,float Brightness)=Name switch{
            "bright" or "明るい" or "alegre" or "明亮" or "밝은"=>(new int[][]{[60,64,67],[67,71,74],[57,60,64],[65,69,72]},new[]{2,2,4,2,2,4},DccWaveKind.Triangle,4200f),
            "calm" or "穏やか" or "tranquilo" or "平静" or "차분한"=>(new int[][]{[60,64,67],[57,60,64],[65,69,72],[67,71,74]},new[]{8,4,4},DccWaveKind.Sine,2400f),
            "tense" or "dark" or "緊張" or "tenso" or "紧张" or "긴장"=>(new int[][]{[57,60,64],[58,62,65],[57,60,64],[56,59,62]},new[]{6,2,6,2},DccWaveKind.Saw,1800f),
            "battle" or "戦闘" or "batalla" or "战斗" or "전투"=>(new int[][]{[55,58,62],[51,55,58],[53,57,60],[50,54,57]},new[]{2,1,1,2,2,2,1,1,2,2},DccWaveKind.Square,3600f),
            "epic" or "壮大" or "épico" or "史诗" or "웅장"=>(new int[][]{[57,60,64],[53,57,60],[60,64,67],[55,59,62]},new[]{6,2,4,4},DccWaveKind.Saw,2800f),
            _=>throw new InvalidOperationException(T($"曲の雰囲気「{Mood}」は使えません。bright、calm、tense、dark、battle、epic から選んでください。",$"Mood “{Mood}” is not available. Choose from bright, calm, tense, dark, battle, epic.",$"El ambiente «{Mood}» no está disponible. Elige entre bright, calm, tense, dark, battle, epic.",$"不能使用曲风“{Mood}”。请从 bright、calm、tense、dark、battle、epic 中选择。",$"곡 분위기 ‘{Mood}’은(는) 사용할 수 없습니다. bright, calm, tense, dark, battle, epic 중에서 고르세요."))
        };
        var Bars=Math.Max(1,(int)Math.Ceiling(Seconds/(DccMusicRenderer.SecondsPerSixteenth(Bpm)*16)-0.001));
        var Map=new DccMusicMap{Title=Title,Bpm=Bpm,BarCount=Bars,Wave=Wave,BrightnessHz=Brightness,
            Sections=[new DccMusicSection(Name,0,Bars,["Lead","Bass"])]};
        var Random=new DccRandom((uint)Fnv1aHash64.ComputeString(Title+"/"+Name),41u);
        for(var Bar=0;Bar<Bars;Bar++){
            var Chord=Chords[Bar%Chords.Length];
            var Start=Bar*16;
            Map.Notes.Add(new(Chord[0]-12,Start,8,0.6f));
            Map.Notes.Add(new(Chord[0]-12+7*(Bar%2),Start+8,8,0.5f));
            var Tone=(int)(Random.NextUnit()*Chord.Length);
            foreach(var Length in Rhythm){
                Map.Notes.Add(new(Chord[Tone%Chord.Length]+12,Start,Length,Start%4==0?0.9f:0.7f));
                Tone+=1+(int)(Random.NextUnit()*2);
                Start+=Length;
            }
        }
        return (Name,Map);
    }

    public static DccAiAdaptiveAudioResult GenerateAdaptiveAudio(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="DynamicTheme",
        string State="combat",
        string ReverbSpace="cave",
        int Bpm=124,
        string SourceMusic="",
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        if(Bpm is <40 or >220){throw new InvalidOperationException(T("曲の速さ（BPM）は 40～220 で指定してください。","Specify tempo (BPM) from 40 to 220.","Indica el tempo (BPM) entre 40 y 220.","曲速（BPM）请在 40～220 之间指定。","곡 빠르기(BPM)는 40～220으로 지정하세요."));}
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Audio",".adaptive.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_adaptive"));
        var Recipe=DccAdaptiveAudioRecipe.CreateDefault(SafeName);
        Recipe.Bpm=Bpm;
        Recipe.SourceMusic=SourceMusic;
        Recipe.State=(State??"").Trim().ToLowerInvariant() switch{
            "explore" or "探索" or "exploración" or "탐험"=>DccMusicCombatState.Explore,
            "combat" or "battle" or "戦闘" or "combate" or "战斗" or "전투"=>DccMusicCombatState.Combat,
            "pinch" or "bosspinch" or "ピンチ" or "apuro" or "危机" or "위기"=>DccMusicCombatState.BossPinch,
            _=>throw new InvalidOperationException(T($"場面「{State}」は使えません。explore、combat、pinch から選んでください。",$"Scene state “{State}” is not available. Choose from explore, combat, pinch.",$"La situación «{State}» no está disponible. Elige entre explore, combat, pinch.",$"不能使用场面“{State}”。请从 explore、combat、pinch 中选择。",$"장면 ‘{State}’은(는) 사용할 수 없습니다. explore, combat, pinch 중에서 고르세요."))
        };
        Recipe.ReverbSpace=(ReverbSpace??"").Trim().ToLowerInvariant() switch{
            "field" or "open" or "openfield" or "屋外" or "exterior" or "户外" or "야외"=>DccReverbSpaceKind.OpenField,
            "forest" or "森" or "bosque" or "森林" or "숲"=>DccReverbSpaceKind.Forest,
            "cave" or "洞窟" or "cueva" or "洞穴" or "동굴"=>DccReverbSpaceKind.Cave,
            "cathedral" or "大聖堂" or "catedral" or "大教堂" or "대성당"=>DccReverbSpaceKind.Cathedral,
            _=>throw new InvalidOperationException(T($"響く場所「{ReverbSpace}」は使えません。field、forest、cave、cathedral から選んでください。",$"Reverb space “{ReverbSpace}” is not available. Choose from field, forest, cave, cathedral.",$"El espacio de reverberación «{ReverbSpace}» no está disponible. Elige entre field, forest, cave, cathedral.",$"不能使用混响场所“{ReverbSpace}”。请从 field、forest、cave、cathedral 中选择。",$"울림 장소 ‘{ReverbSpace}’은(는) 사용할 수 없습니다. field, forest, cave, cathedral 중에서 고르세요."))
        };
        var Layers=DccAdaptiveAudioEngine.RenderLayers(Recipe,DccAssetBridge.ReadSourceMusic(GameDir,Recipe));
        var Mixed=DccAdaptiveAudioEngine.Mix(Recipe,Layers);
        var Saved=DccAssetBridge.SaveAdaptiveAudioAsset(GameDir,Recipe,Layers);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccMusicScene.Place(Doc,Recipe,Saved.SidecarRelativePaths),OpenScene);}
        return new DccAiAdaptiveAudioResult(Saved.RelativePath,Saved.SidecarRelativePaths[0],SafeName,Mixed.ActiveLayerCount,Mixed.AiEarReport.Passed,
            T($"場面で変わる曲を作りました: {Saved.RelativePath} · {Mixed.Summary}",$"Created adaptive music: {Saved.RelativePath} · {Mixed.Summary}",$"Música adaptativa creada: {Saved.RelativePath} · {Mixed.Summary}",$"已生成随场面变化的乐曲: {Saved.RelativePath} · {Mixed.Summary}",$"장면에 따라 바뀌는 곡을 만들었습니다: {Saved.RelativePath} · {Mixed.Summary}")+PlacedText(PlaceInScene,Placed));
    }
}
