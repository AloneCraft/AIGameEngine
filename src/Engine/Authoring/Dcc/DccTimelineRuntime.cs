using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>キーを打てる項目。</summary>
/// <param name="Id">トラックの名前の最後に付ける名前。</param>
/// <param name="Axes">軸ごとにトラックを分ける項目の、軸の名前。分けなければ空。</param>
public sealed record DccTimelineItem(string Id,string Label,IReadOnlyList<string> Axes,string Unit);

/// <param name="Targets">シーンの中で動かす物の名前。</param>
/// <param name="Cameras">カットで使うカメラの名前。</param>
/// <param name="Skipped">ゲームでは動かせないため、書き出さなかった物と理由。</param>
public sealed record DccRuntimeSequence(string Json,IReadOnlyList<string> Targets,IReadOnlyList<string> Cameras,IReadOnlyList<string> Skipped);

/// <summary>編集データから、ゲームの再生の部品（<see cref="Runtime.Behaviour.SequenceAsset"/>）が読む時間割を作る。</summary>
public static class DccTimelineRuntime{
    public const string ClipPrefix="Clip:";
    private static readonly string[] SpaceAxes=["R","U","F"];
    private static readonly string[] ColorAxes=["R","G","B"];

    public static IReadOnlyList<DccTimelineItem> Items=>[
        new("Position",T("位置","Position","Posición","位置","위치"),SpaceAxes,"m"),
        new("Rotation",T("回転","Rotation","Rotación","旋转","회전"),SpaceAxes,T("度","deg","grados","度","도")),
        new("Scale",T("大きさ","Scale","Escala","大小","크기"),SpaceAxes,T("倍","×","×","倍","배")),
        new("Color",T("色","Color","Color","颜色","색"),ColorAxes,""),
        new("Emissive",T("光る色","Emissive color","Color emisivo","发光颜色","발광 색"),ColorAxes,""),
        new("Light",T("光の明るさ","Light intensity","Intensidad de luz","光亮度","빛 밝기"),[],"lm"),
        new("Fov",T("画角","Field of view","Campo de visión","视角","화각"),[],T("度","deg","grados","度","도")),
        new("Visible",T("表示（1 で見せる、0 で隠す）","Visibility (1 shows, 0 hides)","Visibilidad (1 muestra, 0 oculta)","显示（1 显示，0 隐藏）","표시(1은 보임, 0은 숨김)"),[],""),
        new("Morph",T("形の変化","Morph","Morfismo","形状变化","형태 변화"),[],""),
        new("Effect",T("効果の時刻","Effect time","Tiempo del efecto","效果时刻","효과 시각"),[],T("秒","s","s","秒","초")),
    ];

    /// <summary>トラックの名前「物の名前.項目」または「物の名前.項目.軸」を分ける。</summary>
    public static bool TryParse(string TargetPath,out string Node,out string Item,out int Axis){
        Node="";
        Item="";
        Axis=0;
        var Last=TargetPath.LastIndexOf('.');
        if(Last<=0){return false;}
        var Tail=TargetPath[(Last+1)..];
        var Plain=Items.FirstOrDefault(Known=>Known.Id==Tail&&Known.Axes.Count==0);
        if(Plain!=null){
            Node=TargetPath[..Last];
            Item=Plain.Id;
            return true;
        }
        var Face=FaceOf(Tail);
        if(Face!=null){
            Node=TargetPath[..Last]+"/"+Face;
            Item="Morph";
            return true;
        }
        var Before=TargetPath.LastIndexOf('.',Last-1);
        if(Before<=0){return false;}
        var Name=TargetPath[(Before+1)..Last];
        var Vector=Items.FirstOrDefault(Known=>Known.Id==Name&&Known.Axes.Count>0);
        if(Vector==null){return false;}
        for(Axis=0;Axis<Vector.Axes.Count;Axis++){
            if(Vector.Axes[Axis]==Tail){
                Node=TargetPath[..Before];
                Item=Vector.Id;
                return true;
            }
        }
        Axis=0;
        return false;
    }

    public static DccRuntimeSequence Export(DccTimelineDocument Document){
        ArgumentNullException.ThrowIfNull(Document);
        var Sequence=Document.Sequence;
        if(Sequence.LengthTicks<1){throw new InvalidOperationException(T("演出の長さは 1 以上にしてください。","The sequence length must be 1 or more.","La duración de la secuencia debe ser 1 o más.","演出长度须为 1 以上。","연출 길이는 1 이상이어야 합니다."));}
        var Tracks=new JsonArray();
        var Targets=new List<string>();
        var Skipped=new List<string>();
        var Groups=new Dictionary<(string Node,string Item),DccScalarTrack?[]>();
        foreach(var Track in Sequence.ScalarTracks){
            if(Track.Keys.Count==0){continue;}
            if(!TryParse(Track.TargetPath,out var Node,out var Item,out var Axis)){
                Skipped.Add(Track.TargetPath+T("：ゲームで動かせる項目ではありません",": not a property the game can animate",": no es una propiedad que el juego pueda animar","：不是游戏中可以运动的项目",": 게임에서 움직일 수 있는 항목이 아닙니다"));
                continue;
            }
            if(!Groups.TryGetValue((Node,Item),out var Parts)){
                Parts=new DccScalarTrack?[Math.Max(1,Items.First(Known=>Known.Id==Item).Axes.Count)];
                Groups.Add((Node,Item),Parts);
            }
            Parts[Axis]=Track;
        }
        foreach(var ((Node,Item),Parts) in Groups){
            if(Parts.Any(static Part=>Part==null)){
                Skipped.Add(T($"{Node}.{Item}：軸の一部にしかキーがありません",$"{Node}.{Item}: only some axes have keys",$"{Node}.{Item}: solo algunos ejes tienen claves",$"{Node}.{Item}：只有部分轴有关键帧",$"{Node}.{Item}: 일부 축에만 키가 있습니다"));
                continue;
            }
            Targets.Add(Node);
            Tracks.Add((JsonNode)new JsonObject{["node"]=Node,["property"]=Item.ToLowerInvariant(),["keys"]=NumberKeys(Item,Parts!)});
        }
        var Cuts=Document.CameraCuts.Where(Cut=>Cut.StartTick<Sequence.LengthTicks).OrderBy(static Cut=>Cut.StartTick).ToList();
        var Cameras=Cuts.Select(static Cut=>Cut.CameraName).Distinct(StringComparer.Ordinal).ToList();
        if(Cuts.Count>0){
            var Keys=new JsonArray();
            foreach(var Cut in Cuts){Keys.Add((JsonNode)new JsonObject{["t"]=Seconds(Cut.StartTick),["text"]=Cut.CameraName});}
            Tracks.Add((JsonNode)new JsonObject{["property"]="camera",["keys"]=Keys});
        }
        foreach(var Camera in Cameras){
            Targets.Add(Camera);
            // カメラに画角のキーがあれば、そちらを使う。なければカットごとの画角にする。
            if(Groups.ContainsKey((Camera,"Fov"))){continue;}
            var Keys=new JsonArray();
            foreach(var Cut in Cuts.Where(Cut=>Cut.CameraName==Camera)){
                Keys.Add((JsonNode)new JsonObject{["t"]=Seconds(Cut.StartTick),["v"]=Number(Cut.FovDegrees/360.0),["ease"]="step"});
            }
            Tracks.Add((JsonNode)new JsonObject{["node"]=Camera,["property"]="fov",["keys"]=Keys});
        }
        WriteNotifies(Sequence,Tracks,Targets);
        var Root=new JsonObject{["length"]=Seconds(Sequence.LengthTicks),["tracks"]=Tracks};
        var Turned=new JsonArray();
        foreach(var Role in Document.Roles){
            if(Role.Turn is {} Turn){Turned.Add((JsonNode)new JsonObject{["name"]=Role.Name,["turn"]=new JsonArray([..Turn.Select(static Angle=>(JsonNode)JsonValue.Create(Number(Angle/360.0)))])});}
        }
        if(Turned.Count>0){Root["roles"]=Turned;}
        return new(Root.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n",
            [..Targets.Distinct(StringComparer.Ordinal)],Cameras,Skipped);
    }

    /// <summary>字幕は画面に描くので、合図には入れない。中身のある合図は「名前=中身」にする。</summary>
    private static void WriteNotifies(DccSequenceAsset Sequence,JsonArray Tracks,List<string> Targets){
        var Ordered=Sequence.Notifies.Where(Notify=>Notify.Tick<=Sequence.LengthTicks&&!Notify.Name.StartsWith(DccTimelineSubtitles.Prefix,StringComparison.Ordinal))
            .OrderBy(static Notify=>Notify.Tick).ToList();
        foreach(var Group in Ordered.Where(static Notify=>Notify.Name.StartsWith(ClipPrefix,StringComparison.Ordinal)&&Notify.Payload.Length>0).GroupBy(static Notify=>Notify.Name[ClipPrefix.Length..])){
            var Keys=new JsonArray();
            foreach(var Notify in Group){Keys.Add((JsonNode)new JsonObject{["t"]=Seconds(Notify.Tick),["text"]=Notify.Payload});}
            Targets.Add(Group.Key);
            Tracks.Add((JsonNode)new JsonObject{["node"]=Group.Key,["property"]="clip",["keys"]=Keys});
        }
        // 1 つのトラックに同じ時刻を 2 度書けないので、重なった合図は次のトラックに送る。
        var Rows=new List<JsonArray>();
        foreach(var Group in Ordered.Where(static Notify=>!Notify.Name.StartsWith(ClipPrefix,StringComparison.Ordinal)).GroupBy(static Notify=>Notify.Tick)){
            var Row=0;
            foreach(var Notify in Group){
                if(Row==Rows.Count){Rows.Add([]);}
                var Text=Notify.Name;
                if(!string.IsNullOrEmpty(Notify.Payload)){Text+="="+Notify.Payload;}
                Rows[Row++].Add((JsonNode)new JsonObject{["t"]=Seconds(Notify.Tick),["text"]=Text});
            }
        }
        foreach(var Row in Rows){Tracks.Add((JsonNode)new JsonObject{["property"]="event",["keys"]=Row});}
    }

    private static JsonArray NumberKeys(string Item,DccScalarTrack[] Parts){
        var Result=new JsonArray();
        var Ordered=Parts.Select(static Part=>Part.Keys.GroupBy(static Key=>Key.Tick).Select(static Same=>Same.Last()).OrderBy(static Key=>Key.Tick).ToArray()).ToArray();
        foreach(var Tick in Ordered.SelectMany(static Keys=>Keys.Select(static Key=>Key.Tick)).Distinct().Order()){
            var Key=new JsonObject{["t"]=Seconds(Tick)};
            if(Item=="Visible"){
                Key["v"]=ValueAt(Ordered[0],Tick)>=0.5;
            }else if(Ordered.Length==1){
                Key["v"]=Number(Convert(Item,ValueAt(Ordered[0],Tick)));
            }else{
                Key["v"]=new JsonArray([..Ordered.Select(Keys=>(JsonNode)JsonValue.Create(Number(Convert(Item,ValueAt(Keys,Tick)))))]);
            }
            Result.Add((JsonNode)Key);
        }
        return Result;
    }

    /// <summary>画面では度で見せる項目を、ゲームで使う回転数に直す。</summary>
    private static double Convert(string Item,double Value){
        if(Item is "Rotation" or "Fov"){return Value/360.0;}
        return Value;
    }

    private static double ValueAt(DccScalarKey[] Keys,long Tick){
        if(Tick<=Keys[0].Tick){return Keys[0].Value;}
        for(var Index=1;Index<Keys.Length;Index++){
            if(Tick<=Keys[Index].Tick){
                var (From,To)=(Keys[Index-1],Keys[Index]);
                return From.Value+(To.Value-From.Value)*(Tick-From.Tick)/(To.Tick-From.Tick);
            }
        }
        return Keys[^1].Value;
    }

    /// <summary>顔の項目と、それが動かす、物の中の形の名前。</summary>
    internal static IReadOnlyList<(string Item,string Target)> Faces{get;}=[("MouthOpen","口"),("Smile","笑顔"),("BrowRaise","眉")];
    internal static string? FaceOf(string Item)=>Faces.FirstOrDefault(Face=>Face.Item==Item).Target;

    /// <summary>指数の書き方にならないよう、桁を決めた十進数にする。</summary>
    private static decimal Number(double Value)=>Math.Round((decimal)Value,9);
    private static decimal Seconds(long Tick)=>Math.Round(Math.Max(0L,Tick)/(decimal)DccTimelineDocument.TickRate,9);
}
