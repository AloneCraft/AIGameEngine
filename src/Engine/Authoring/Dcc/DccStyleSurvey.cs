using System.Numerics;
using System.Text.Json;
using AIGameEngine.Runtime.Windows;
using static AIGameEngine.Contracts.UiText;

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
            if(this.Items.Count==0){return T("調べる絵、材質、モデル、音がゲームにありません。未測定です。","The game has no pictures, materials, models or sounds to check. Not measured.","El juego no tiene imágenes, materiales, modelos ni sonidos que revisar. Sin medir.","游戏中没有可检查的图片、材质、模型或声音。未测量。","게임에 확인할 그림, 재질, 모델, 소리가 없습니다. 측정하지 않았습니다.");}
            return T($"基準「{this.GuideName}」で {this.Items.Count} 個を調べました。範囲の中 {this.Count(DccStyleState.InRange)}、外れ {this.Count(DccStyleState.OutOfRange)}、未測定 {this.Count(DccStyleState.NotMeasured)}。",$"Checked {this.Items.Count} items against the guide “{this.GuideName}”. In range {this.Count(DccStyleState.InRange)}, out of range {this.Count(DccStyleState.OutOfRange)}, not measured {this.Count(DccStyleState.NotMeasured)}.",$"{this.Items.Count} elementos revisados con la guía «{this.GuideName}». Dentro {this.Count(DccStyleState.InRange)}, fuera {this.Count(DccStyleState.OutOfRange)}, sin medir {this.Count(DccStyleState.NotMeasured)}.",$"按基准“{this.GuideName}”检查了 {this.Items.Count} 个。范围内 {this.Count(DccStyleState.InRange)}，超出 {this.Count(DccStyleState.OutOfRange)}，未测量 {this.Count(DccStyleState.NotMeasured)}。",$"기준 ‘{this.GuideName}’(으)로 {this.Items.Count}개를 확인했습니다. 범위 안 {this.Count(DccStyleState.InRange)}, 벗어남 {this.Count(DccStyleState.OutOfRange)}, 미측정 {this.Count(DccStyleState.NotMeasured)}.");
        }
    }
}

/// <summary>ゲームの素材を 1 つずつ測り、世界観の基準と比べる。素材は書き換えない。</summary>
public static class DccStyleSurvey{
    private static readonly string[] DataPictureMarks=["normal","roughness","_rough","metallic","metalness","_height","heightmap","_orm","_ao","_mask","法線","粗さ","高さ","法线","粗糙度","高度","법선","거칠기","높이","rugosidad","altura"];

    public static DccStyleSurveyReport Scan(string GameDirectory,DccStyleGuide Guide){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Guide);
        Guide.Validate();
        var Materials=DccAiCommandService.AssetsOf(GameDirectory,".json").Where(static Item=>Item.EndsWith(".material.json",StringComparison.OrdinalIgnoreCase)).ToArray();
        var DataPictures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var Items=new List<DccStyleSurveyItem>();
        foreach(var Item in Materials){Items.Add(Try(Guide,Item,T("材質","Material","Material","材质","재질"),()=>MeasureMaterial(GameDirectory,Item,DataPictures)));}
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,DccPicture.Extensions)){
            // 向きや粗さを色で書いた絵は、見える色ではない
            if(DataPictures.Contains(Item)||DataPictureMarks.Any(Mark=>Path.GetFileNameWithoutExtension(Item).Contains(Mark,StringComparison.OrdinalIgnoreCase))){continue;}
            Items.Add(Try(Guide,Item,PictureKind,()=>MeasurePicture(GameDirectory,Item)));
        }
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,".glb")){Items.Add(Try(Guide,Item,T("モデル","Model","Modelo","模型","모델"),()=>MeasureModel(GameDirectory,Item)));}
        foreach(var Item in DccAiCommandService.AssetsOf(GameDirectory,".wav",".ogg",".mp3")){Items.Add(Try(Guide,Item,SoundKind,()=>MeasureSound(GameDirectory,Item)));}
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
            return new(Item,Kind,DccStyleState.NotMeasured,Empty,[T("読めませんでした。","Could not be read.","No se pudo leer.","无法读取。","읽을 수 없습니다.")+Error.Message]);
        }
    }

    private static (DccAssetStyleMetrics,string?) MeasurePicture(string GameDirectory,string Item){
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Material);
        if(DccPicture.Load(Path.Combine(GameDirectory,Item)).Tone() is not {} Tone){return (Metrics,T("全部が透明です。","It is fully transparent.","Es totalmente transparente.","全部是透明的。","전부 투명합니다."));}
        return (Metrics with{Saturation=Tone.Saturation,Luminance=Tone.Luminance},null);
    }

    private static (DccAssetStyleMetrics,string?) MeasureMaterial(string GameDirectory,string Item,HashSet<string> DataPictures){
        var Look=MeshMaterials.Read(File.ReadAllBytes(Path.Combine(GameDirectory,Item)));
        foreach(var Map in new[]{Look.NormalMap,Look.RoughnessMetallicMap,Look.HeightMap,Look.LayerMap}){
            if(!string.IsNullOrEmpty(Map)){DataPictures.Add(Map.Replace('\\','/'));}
        }
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Material);
        if(Look.OutlineWidth>0f){Metrics=Metrics with{OutlineWidthMm=Look.OutlineWidth*1000.0};}
        if(!string.IsNullOrEmpty(Look.Program)){return (Metrics,T("表面の色を計算で決める材質なので、色は測れません。","The surface color of this material is computed, so the color cannot be measured.","El color de este material se calcula, así que no se puede medir.","此材质的表面颜色由计算决定，无法测量颜色。","표면 색을 계산으로 정하는 재질이라 색을 측정할 수 없습니다."));}
        var Color=new Vector3(Look.ColorR,Look.ColorG,Look.ColorB);
        var Tone=DccPicture.ToneOf(DccColor.FromLinear(Color));
        if(!string.IsNullOrEmpty(Look.ColorMap)){
            var Full=Path.Combine(GameDirectory,Look.ColorMap);
            if(!File.Exists(Full)){return (Metrics,T($"色の絵「{Look.ColorMap}」を読めないため、色は測れません。",$"The color picture “{Look.ColorMap}” cannot be read, so the color cannot be measured.",$"No se puede leer la imagen de color «{Look.ColorMap}», así que no se mide el color.",$"无法读取颜色图“{Look.ColorMap}”，因此无法测量颜色。",$"색 그림 ‘{Look.ColorMap}’을(를) 읽을 수 없어 색을 측정할 수 없습니다."));}
            if(DccPicture.Load(Full).Tone(Color) is not {} Mixed){return (Metrics,T("色の絵の全部が透明です。","The color picture is fully transparent.","La imagen de color es totalmente transparente.","颜色图全部是透明的。","색 그림이 전부 투명합니다."));}
            Tone=Mixed;
        }
        return (Metrics with{Saturation=Tone.Saturation,Luminance=Tone.Luminance},null);
    }

    private static string PictureKind=>T("絵","Picture","Imagen","图片","그림");
    private static string SoundKind=>T("音","Sound","Sonido","声音","소리");

    /// <summary>値を測って、範囲と比べる種類か。</summary>
    public static bool IsMeasured(string Kind)=>Kind==PictureKind||Kind==SoundKind;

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
        if(!(Total>0.0)){return (Metrics,T("色を測れる面がありません。","There is no surface whose color can be measured.","No hay superficies cuyo color se pueda medir.","没有可测量颜色的面。","색을 측정할 수 있는 면이 없습니다."));}
        return (Metrics with{Saturation=Saturation/Total,Luminance=Luminance/Total},null);
    }

    private static (DccAssetStyleMetrics,string?) MeasureSound(string GameDirectory,string Item){
        var Metrics=new DccAssetStyleMetrics(Item,DccDomain.Audio);
        if(!Item.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)){return (Metrics,T("音の大きさを測れるのは WAV だけです。","Loudness can be measured only for WAV.","El volumen solo se puede medir en WAV.","只有 WAV 能测量音量。","음량은 WAV만 측정할 수 있습니다."));}
        var (Channels,SampleRate)=DccTimelineAudio.ReadWav(Path.Combine(GameDirectory,Item));
        if(DccLoudness.Measure(Channels,SampleRate).Lufs is not {} Lufs){return (Metrics,T("無音です。","It is silent.","Está en silencio.","无声。","무음입니다."));}
        return (Metrics with{LoudnessLufs=Lufs},null);
    }
}
