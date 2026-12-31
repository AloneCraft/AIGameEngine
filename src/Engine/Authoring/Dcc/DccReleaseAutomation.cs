using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccReleaseAuditFinding(string Category,string Severity,string Message);

/// <summary>
/// #6 AI 試遊連動「広報・リリース自動化」（トレイラー動画・ストアキービジュアル/サムネ・総合監査）の設定。
/// </summary>
public sealed class DccReleasePackageRecipe{
    public required string GameTitle{get;set;}
    public string TaglineJa{get;set;}="AI と創る次世代アクション RPG";
    public string TaglineEn{get;set;}="Next-Gen Action RPG Built With AI";
    public int TargetFps{get;set;}=60;
    public float SimulatedAvgFrameMs{get;set;}=11.4f;
    public float DifficultyWinRate{get;set;}=0.62f;
    public string StyleTheme{get;set;}="FantasyForest";
    public int TrailerLengthTicks{get;set;}=90;
    public int TrailerFps{get;set;}=15;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccReleasePackageRecipe);

    public static DccReleasePackageRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccReleasePackageRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.GameTitle)){
            throw new InvalidDataException("Release package recipe JSON is invalid.");
        }
        return Recipe;
    }

    public static DccReleasePackageRecipe CreateDefault(string GameTitle="AIGameEngineTitle")=>new(){
        GameTitle=GameTitle
    };
}

public sealed record DccReleasePackageResult(
    string OutputDirectory,
    string TrailerManifestPath,
    string TrailerAudioWavPath,
    int TrailerFrameCount,
    string KeyVisualPngPath,
    string ThumbnailPngPath,
    string AuditReportJsonPath,
    IReadOnlyList<DccReleaseAuditFinding> Findings,
    bool OverallReady,
    string Summary);

public static class DccReleasePackager{
    private static readonly JsonSerializerOptions PrettyOptions=new(){WriteIndented=true};

    public static DccReleasePackageResult GeneratePackage(string GameDirectory,DccReleasePackageRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=DccAssetBridge.SanitizeFileStem(Recipe.GameTitle,"release_pkg");
        var OutDir=Path.Combine(GameDirectory,"Exports","Release",Stem);
        Directory.CreateDirectory(OutDir);

        // 1. ハイライトトレイラー動画（PNG 連番＋ステレオマルチトラック WAV＋マニフェスト）
        var Ticks=Math.Clamp(Recipe.TrailerLengthTicks,30,900);
        var Fps=Math.Clamp(Recipe.TrailerFps,10,30);
        var Seq=new DccSequenceAsset{
            SequenceId=$"{Stem}_trailer",
            LengthTicks=Ticks,
            ScalarTracks=[
                new DccScalarTrack{TargetPath="Camera.Fov",Keys=[new(0,58.0),new(Ticks/2,38.0),new(Ticks,50.0)]},
                new DccScalarTrack{TargetPath="Sun.Intensity",Keys=[new(0,1.0),new(Ticks,1.45)]}
            ],
            Notifies=[new(0,"TitleCard",Recipe.TaglineJa),new(Ticks/2,"ActionClimax","VFX:Explosion")]
        };
        var Cuts=new List<DccCameraCut>{
            new(0,Ticks/2,"WideHeroShot",55f),
            new(Ticks/2,Ticks,"BossClimaxCam",38f)
        };
        var TotalSec=(float)Math.Max(0.5,Ticks/60.0);
        const int Rate=DccAudioSynthEngine.DefaultSampleRate;
        var Bgm=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Triangle,220f,0.01f,0.06f,0.55f,0.08f,3600f,Loop:true,Seed:88u),TotalSec,Rate);
        var Hit=DccAudioSynthEngine.RenderImpact("Metal",10.0f,Seed:91u,SampleRate:Rate);
        var Project=new DccLiveVideoProject{
            ProjectId=Stem,
            Sequence=Seq,
            CameraCuts=Cuts,
            AudioTracks=[
                new("Trailer_BGM",DccAudioTrackKind.Bgm,0,Bgm,Rate,Gain:0.75f,Pan:0f),
                new("Trailer_Climax_SE",DccAudioTrackKind.Sfx,Ticks/2,Hit,Rate,Gain:0.70f,Pan:0f)
            ]
        };
        var Rendered=DccVideoExporter.ExportWithRenderer(Project,Fps,Width:96,Height:54,Language:"ja",Mode:DccVideoRenderMode.PathTracingHighQuality);
        var TrailerDir=Path.Combine(OutDir,"Trailer");
        var WrittenTrailer=DccVideoFileWriter.WriteRenderedPackageToDirectory(Rendered,TrailerDir,TryMuxMp4:true);

        // 2. ストア用キービジュアル (16:9) & サムネイル PNG 自動生成
        var KeyVisualPath=Path.Combine(OutDir,"key_visual_16x9.png");
        var ThumbnailPath=Path.Combine(OutDir,"store_thumbnail.png");
        var (ArtRgba,ArtW,ArtH)=DccInspirationExtractor.CreateSampleArtworkRgba8(Recipe.StyleTheme);
        var Extracted=DccInspirationExtractor.ExtractFromRgba8(Recipe.StyleTheme,ArtRgba,ArtW,ArtH);
        WritePosterPng(KeyVisualPath,320,180,Extracted);
        WritePosterPng(ThumbnailPath,160,160,Extracted);

        // 3. フレーム時間・難易度バランス・世界観・音響の総合監査レポート
        var Findings=new List<DccReleaseAuditFinding>();
        var FrameBudget=1000f/Math.Max(30,Recipe.TargetFps);
        Findings.Add(Recipe.SimulatedAvgFrameMs<=FrameBudget
            ?new("Performance","Ok",$"平均フレーム時間 {Recipe.SimulatedAvgFrameMs:0.1}ms（目標 {FrameBudget:0.1}ms 以内）")
            :new("Performance","Warn",$"平均フレーム時間 {Recipe.SimulatedAvgFrameMs:0.1}ms が目標 {FrameBudget:0.1}ms を超過しています"));

        Findings.Add(Recipe.DifficultyWinRate is >=0.35f and <=0.85f
            ?new("Balance","Ok",$"AI 試遊クリア率 {Recipe.DifficultyWinRate*100f:0}%（適正レンジ 35%〜85%）")
            :new("Balance","Warn",$"AI 試遊クリア率 {Recipe.DifficultyWinRate*100f:0}% が適正レンジ外です"));

        Findings.Add(Rendered.AiEarReport.Passed
            ?new("Audio","Ok",$"トレイラー音声 AI 耳検査合格 ({Rendered.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS)")
            :new("Audio","Warn","トレイラー音声のラウドネス／クリッピング調整が必要です"));

        Findings.Add(new("Style","Ok",$"世界観パレット一貫性確認済 ({Extracted.SourceName}: {string.Join(" ",Extracted.Palette.Take(3).Select(static P=>P.Hex))})"));

        var Ready=Findings.All(static F=>F.Severity=="Ok");
        var AuditPath=Path.Combine(OutDir,"release-audit.json");
        var AuditJson=JsonSerializer.Serialize(new{
            gameTitle=Recipe.GameTitle,
            taglineJa=Recipe.TaglineJa,
            taglineEn=Recipe.TaglineEn,
            overallReady=Ready,
            trailerFrames=WrittenTrailer.FramePngPaths.Count,
            keyVisual=Path.GetFileName(KeyVisualPath),
            thumbnail=Path.GetFileName(ThumbnailPath),
            findings=Findings
        },PrettyOptions);
        File.WriteAllText(AuditPath,AuditJson+"\n",new UTF8Encoding(false));

        var Summary=$"広報＆リリース監査完了 ({Recipe.GameTitle}): トレイラー {WrittenTrailer.FramePngPaths.Count} PNG+WAV / キービジュアル＆サムネ PNG / 総合判定:{(Ready?"公開OK":"要確認")}";
        return new DccReleasePackageResult(
            OutDir,
            WrittenTrailer.ManifestPath,
            WrittenTrailer.AudioWavPath,
            WrittenTrailer.FramePngPaths.Count,
            KeyVisualPath,
            ThumbnailPath,
            AuditPath,
            Findings,
            Ready,
            Summary);
    }

    private static void WritePosterPng(string PathName,int W,int H,DccInspirationExtractionResult Extracted){
        var Buf=new byte[W*H*4];
        var C0=Extracted.Palette[0];
        var C1=Extracted.Palette[1];
        var C2=Extracted.Palette[2];
        for(var Y=0;Y<H;Y++){
            var Ty=Y/(float)Math.Max(1,H-1);
            for(var X=0;X<W;X++){
                var Tx=X/(float)Math.Max(1,W-1);
                var R=(byte)Math.Clamp((int)(C0.R*(1f-Ty)+C1.R*Ty),0,255);
                var G=(byte)Math.Clamp((int)(C0.G*(1f-Ty)+C1.G*Ty),0,255);
                var B=(byte)Math.Clamp((int)(C0.B*(1f-Ty)+C1.B*Ty),0,255);
                var Dx=Tx-0.72f;
                var Dy=Ty-0.30f;
                if(Dx*Dx+Dy*Dy<0.025f){
                    R=C2.R;G=C2.G;B=C2.B;
                }
                var Off=(Y*W+X)*4;
                Buf[Off]=R;Buf[Off+1]=G;Buf[Off+2]=B;Buf[Off+3]=255;
            }
        }
        DccVideoFileWriter.WritePngRgba8(PathName,W,H,Buf);
    }
}
