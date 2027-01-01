using System.Numerics;
using System.Text.Json;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Authoring.Dcc;

public enum DccStyleState{
    InRange,
    OutOfRange,
    NotMeasured
}

/// <param name="Kind">絵、材質、モデル、音。</param>
/// <param name="Notes">外れた所か、測れなかった理由。</param>
public sealed record DccStyleSurveyItem(string RelativePath,string Kind,DccStyleState State,DccAssetStyleMetrics Metrics,IReadOnlyList<string> Notes);

public sealed record DccStyleSurveyReport(string GuideName,IReadOnlyList<DccStyleSurveyItem> Items){
    public int Count(DccStyleState State)=>this.Items.Count(Item=>Item.State==State);

    public string Summary{
        get{
            if(this.Items.Count==0){return "調べる絵、材質、モデル、音がゲームにありません。未測定です。";}
            return $"基準「{this.GuideName}」で {this.Items.Count} 個を調べました。範囲の中 {this.Count(DccStyleState.InRange)}、外れ {this.Count(DccStyleState.OutOfRange)}、未測定 {this.Count(DccStyleState.NotMeasured)}。";
        }
    }
}

/// <summary>ゲームの素材を 1 つずつ測り、世界観の基準と比べる。素材は書き換えない。</summary>
public static class DccStyleSurvey{
    private static readonly string[] DataPictureMarks=["normal","roughness","_rough","metallic","metalness","_height","heightmap","_orm","_ao","_mask","法線","粗さ","高さ"];

    public static DccStyleSurveyReport Scan(string GameDirectory,DccStyleGuide Guide){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Guide);
        Guide.Validate();
        var Materials=DccAiCommandService.AssetsOf(GameDirectory,".json").Where(static Item=>Item.EndsWith(".material.json",StringComparison.OrdinalIgnoreCase)).ToArray();
        var DataPictures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var Items=new List<DccStyleSurveyItem>();
        foreach(var Item in Materials){Items.Add(Try(Guide,Item,"材質",()=>MeasureMaterial(GameDirectory,Item,DataPictures)));}
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,DccPicture.Extensions)){
            // 向きや粗さを色で書いた絵は、見える色ではない
            if(DataPictures.Contains(Item)||DataPictureMarks.Any(Mark=>Path.GetFileNameWithoutExtension(Item).Contains(Mark,StringComparison.OrdinalIgnoreCase))){continue;}
            Items.Add(Try(Guide,Item,"絵",()=>MeasurePicture(GameDirectory,Item)));
        }
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,".glb")){Items.Add(Try(Guide,Item,"モデル",()=>MeasureModel(GameDirectory,Item)));}
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,".wav",".ogg",".mp3")){Items.Add(Try(Guide,Item,"音",()=>MeasureSound(GameDirectory,Item)));}
        return new(Guide.Name,Items);
    }

    private static DccStyleSurveyItem Try(DccStyleGuide Guide,string Item,string Kind,Func<(DccAssetStyleMetrics Metrics,string? Problem)> Measure){
        var Empty=new DccAssetStyleMetrics(Item,DccDomain.Material);
        try{
            var (Metrics,Problem)=Measure();
            var Report=DccStyleDirector.Audit(Guide,Metrics);
            List<string> Notes=[..Report.Violations.Select(static Violation=>Violation.Message)];
            var State=DccStyleState.NotMeasured;
            if(Notes.Count>0){State=DccStyleState.OutOfRange;}
            if(Problem!=null){Notes.Add(Problem);}
            if(Notes.Count>0){return new(Item,Kind,State,Metrics,Notes);}
            return new(Item,Kind,DccStyleState.InRange,Metrics,[]);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            return new(Item,Kind,DccStyleState.NotMeasured,Empty,["読めませんでした。"+Error.Message]);
        }
    }

    private static (DccAssetStyleMetrics,string?) MeasurePicture(string GameDirectory,string Item){
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Material);
        if(DccPicture.Load(Path.Combine(GameDirectory,Item)).Tone() is not {} Tone){return (Metrics,"全部が透明です。");}
        return (Metrics with{Saturation=Tone.Saturation,Luminance=Tone.Luminance},null);
    }

    private static (DccAssetStyleMetrics,string?) MeasureMaterial(string GameDirectory,string Item,HashSet<string> DataPictures){
        var Look=MeshMaterials.Read(File.ReadAllBytes(Path.Combine(GameDirectory,Item)));
        foreach(var Map in new[]{Look.NormalMap,Look.RoughnessMetallicMap,Look.HeightMap,Look.LayerMap}){
            if(!string.IsNullOrEmpty(Map)){DataPictures.Add(Map.Replace('\\','/'));}
        }
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Material);
        if(Look.OutlineWidth>0f){Metrics=Metrics with{OutlineWidthMm=Look.OutlineWidth*1000.0};}
        if(!string.IsNullOrEmpty(Look.Program)){return (Metrics,"表面の色を計算で決める材質なので、色は測れません。");}
        var Color=new Vector3(Look.ColorR,Look.ColorG,Look.ColorB);
        var Tone=DccPicture.ToneOf(DccColor.FromLinear(Color));
        if(!string.IsNullOrEmpty(Look.ColorMap)){
            var Full=Path.Combine(GameDirectory,Look.ColorMap);
            if(!File.Exists(Full)){return (Metrics,$"色の絵「{Look.ColorMap}」を読めないため、色は測れません。");}
            if(DccPicture.Load(Full).Tone(Color) is not {} Mixed){return (Metrics,"色の絵の全部が透明です。");}
            Tone=Mixed;
        }
        return (Metrics with{Saturation=Tone.Saturation,Luminance=Tone.Luminance},null);
    }

    /// <summary>モデルの部分ごとの色を、面の広さで平均する。</summary>
    private static (DccAssetStyleMetrics,string?) MeasureModel(string GameDirectory,string Item){
        var (Saturation,Luminance,Total)=(0.0,0.0,0.0);
        foreach(var Part in DccCharacterModel.Load(Path.Combine(GameDirectory,Item)).Parts){
            var Color=new Vector3(Part.Color.X,Part.Color.Y,Part.Color.Z);
            DccPictureTone? Tone=DccPicture.ToneOf(DccColor.FromLinear(Color));
            if(Part.Image is {} Image){Tone=DccPicture.Parse(Image,Item).Tone(Color);}
            if(Tone is not {} Shown){continue;}
            var Area=0.0;
            for(var Corner=0;Corner+2<Part.Indices.Length;Corner+=3){
                var Origin=Part.Positions[Part.Indices[Corner]];
                Area+=Vector3.Cross(Part.Positions[Part.Indices[Corner+1]]-Origin,Part.Positions[Part.Indices[Corner+2]]-Origin).Length();
            }
            (Saturation,Luminance,Total)=(Saturation+Shown.Saturation*Area,Luminance+Shown.Luminance*Area,Total+Area);
        }
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Geometry3D);
        if(!(Total>0.0)){return (Metrics,"色を測れる面がありません。");}
        return (Metrics with{Saturation=Saturation/Total,Luminance=Luminance/Total},null);
    }

    private static (DccAssetStyleMetrics,string?) MeasureSound(string GameDirectory,string Item){
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Audio);
        if(!Item.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)){return (Metrics,"音の大きさを測れるのは WAV だけです。");}
        var (Channels,SampleRate)=DccTimelineAudio.ReadWav(Path.Combine(GameDirectory,Item));
        if(DccLoudness.Measure(Channels,SampleRate).Lufs is not {} Lufs){return (Metrics,"無音です。");}
        return (Metrics with{LoudnessLufs=Lufs},null);
    }
}
