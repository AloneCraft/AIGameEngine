using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <param name="Position">親から見た位置（R、U、F。m）。</param>
/// <param name="Turn">向き（R、U、F。度）。</param>
public sealed record SceneCameraPose(Vector3 Position,Vector3 Turn,float FovDegrees);

/// <summary>シーンに置く演出。</summary>
/// <param name="Name">置く物の名前に使う、演出の名前。</param>
/// <param name="AssetPath">再生する時間割。</param>
/// <param name="Targets">時間割が動かす物の名前。</param>
/// <param name="Cameras">カットで使うカメラの名前と、シーンにないときに作る場所。</param>
/// <param name="SoundPath">曲と声を混ぜた WAV。なければ空。</param>
/// <param name="TextPath">字幕の文の表。なければ空。</param>
/// <param name="Cues">字幕を出す区間。</param>
/// <param name="FontPath">字幕の字体。空なら、エンジンの字体。</param>
/// <param name="HasGameCamera">演出のカメラのほかに、ゲーム中に使うカメラがあるか。</param>
public sealed record SceneSequencePlan(string Name,string AssetPath,IReadOnlyList<string> Targets,IReadOnlyDictionary<string,SceneCameraPose> Cameras,
    string SoundPath,string TextPath,string Cues,string FontPath,bool HasGameCamera){
    /// <summary>時間割の役。キーのない役も入れる。</summary>
    public IReadOnlyList<string> Roles{get;init;}=[];
    /// <summary>直す演出の ID。なければ、同じ時間割を再生する最初の物。別の時間割の演出なら、新しく置いて、役の相手を引き継ぐ。</summary>
    public string? PlayerId{get;init;}
    internal bool WasPlaced{get;init;}
}

/// <param name="Notes">置けなかった物、動かない物と理由。</param>
public sealed record ScenePlacedSequence(string Text,string Id,IReadOnlyList<string> Notes);

public static partial class SceneEditing{
    /// <summary>道具がゲームに書き出す、演出の間だけカメラを切り替える部品。</summary>
    public const string TimelinePlaybackType="GameTimeline.TimelinePlayback";
    /// <summary>道具がゲームに書き出す、演出に合わせて鳴らす部品。</summary>
    public const string TimelineSoundType="GameTimeline.TimelineSound";
    internal const string SequenceType="AIGameEngine.Runtime.Behaviour.Sequence";
    internal const string SequenceTargetType="AIGameEngine.Runtime.Behaviour.SequenceTarget";
    internal const string CameraType="AIGameEngine.Runtime.Windows.Camera";
    private const string MorphWeightType="AIGameEngine.Runtime.Windows.MorphWeight";
    private const string AudioSourceType="AIGameEngine.Runtime.Windows.AudioSource";
    private const string ScreenTextType="AIGameEngine.Runtime.Windows.ScreenText";
    private const string SubtitlesType="AIGameEngine.Runtime.Windows.Subtitles";
    private const string MaterialType="AIGameEngine.Runtime.Windows.PrimitiveMaterial";
    private const string VisibilityType="AIGameEngine.Runtime.Windows.MeshVisibility";
    private const string PlayerType="AIGameEngine.Runtime.Animation.AnimationPlayer";
    private const string EffectClockType="AIGameEngine.Effects.EffectClock";
    private const string PointLightType="AIGameEngine.Runtime.Lighting.PointLight";
    private const string SpotLightType="AIGameEngine.Runtime.Lighting.SpotLight";
    private static readonly Dictionary<string,string[]> FaceShapes=new(StringComparer.Ordinal){
        ["口"]=["jawOpen","MouthOpen","mouthOpen","A","a","あ","口"],
        ["笑顔"]=["mouthSmile","Smile","smile","Joy","joy","笑い","笑顔"],
        ["眉"]=["browInnerUp","BrowRaise","browUp","眉上げ","眉"],
    };

    /// <summary>
    /// 演出を再生する物をシーンに置き、動かす物に目印を付ける。同じ演出を 2 度置いても増えない。前に置いた物の場所と、利用者が変えた値は残す。
    /// </summary>
    public static ScenePlacedSequence PlaceSequence(Document Doc,SceneSequencePlan Plan){
        ArgumentNullException.ThrowIfNull(Plan);
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Siblings=ChildrenOf(Root);
        var Notes=new List<string>();
        var Player=PlayerFor(Root,Plan.AssetPath,Plan.PlayerId);
        Plan=Plan with{WasPlaced=Player!=null};
        Player??=NewPlayer(Root,Siblings,Plan);
        SetMembers(Player,TransformType,new(),new());
        var Initial=new JsonObject();
        // 2 つ同時に流すと、カメラの取り合いになる。
        if(MembersOf(Player,SequenceType)==null&&Walk(Root).Any(static Entry=>MembersOf(Entry.Node,TimelinePlaybackType)!=null&&MembersOf(Entry.Node,SequenceType) is {} Other&&(bool?)Other["Playing"]!=false)){
            Initial["Playing"]=false;
            Notes.Add(T("先に流れる演出があるため、止めて置きました。流すときは Sequence の Playing を true にしてください","A sequence that plays first exists, so it was placed stopped. To play it, set Playing of Sequence to true","Hay otra secuencia que se reproduce antes, así que se colocó detenida. Para reproducirla, ponga Playing de Sequence en true","已有先播放的演出，因此以停止状态放置。要播放请将 Sequence 的 Playing 设为 true","먼저 재생되는 연출이 있어 멈춘 채 놓았습니다. 재생하려면 Sequence의 Playing을 true로 하세요"));
        }
        SetMembers(Player,SequenceType,new(){["Asset"]=Plan.AssetPath},Initial);
        SetMembers(Player,TimelinePlaybackType,new(){["SwitchCamera"]=Plan.Cameras.Count>0},new());
        // 読み込んだときに、使えるカメラがちょうど 1 つになるようにする。
        var NeedsActive=!Plan.HasGameCamera&&!Walk(Root).Any(static Entry=>MembersOf(Entry.Node,CameraType) is {} Camera&&(bool?)Camera["Active"]!=false);
        foreach(var (Name,Pose) in Plan.Cameras){
            // 相手を外したカメラは、作り直さない。
            if(RoleNode(Player,Name) is {} Eye&&string.IsNullOrEmpty((string?)MembersOf(Eye,SequenceRoleType)!["Target"])){continue;}
            var Camera=FindSequenceTarget(Root,Name,Player);
            if(Camera==null){
                Camera=NamedOrNew(Siblings,Name);
                Camera["components"]=new JsonArray(PoseComponent(Pose),
                    Component(CameraType,new(){["Active"]=NeedsActive,["FovY"]=Turns(Pose.FovDegrees),["FarZ"]=1000}));
                NeedsActive=false;
                if(RoleNode(Player,Name)!=null){WriteRole(Player,Name,MarkActor(Root,Player,Camera,Name));}
                Notes.Add(T($"カメラ「{Name}」を新しく置きました。場所はシーンで直せます",$"Placed a new camera “{Name}”. Adjust its position in the scene",$"Se colocó la cámara nueva «{Name}». Puede ajustar su posición en la escena",$"已新放置相机“{Name}”。位置可在场景中调整",$"카메라 ‘{Name}’을(를) 새로 놓았습니다. 위치는 씬에서 고칠 수 있습니다"));
            }else if(MembersOf(Camera,CameraType)==null){
                Notes.Add(T($"「{Name}」はカメラではないため、カットに使えません",$"“{Name}” is not a camera, so it cannot be used for cuts",$"«{Name}» no es una cámara, así que no sirve para cortes",$"“{Name}”不是相机，无法用于镜头切换",$"‘{Name}’은(는) 카메라가 아니라 컷에 쓸 수 없습니다"));
            }
        }
        PlaceRoles(Root,Player,Plan,[..Plan.Roles.Concat(Plan.Targets).Concat(Plan.Cameras.Keys).Distinct(StringComparer.Ordinal)],Notes);
        PlaceSequenceSound(Siblings,Plan);
        return new(Format(Scene),(string)Player["id"]!,Notes);
    }

    /// <summary>物に、時間割が探す目印を付ける。もう目印があれば、名前を替える。</summary>
    internal static string MarkSequenceTarget(Document Doc,string Id,string Name){
        var Scene=Parse(Doc);
        SetMembers(Find(Scene,Id),SequenceTargetType,new(){["Name"]=Name},new());
        return Format(Scene);
    }

    /// <summary>物に付いている目印。なければ null。</summary>
    internal static string? SequenceMarkOf(JsonObject Node){
        if((string?)MembersOf(Node,SequenceTargetType)?["Name"] is {Length:>0} Name){return Name;}
        return null;
    }

    internal static bool IsSequencePlayer(JsonObject Node)=>MembersOf(Node,SequenceType)!=null;

    /// <summary>演出を置いた物が再生する時間割。演出でなければ null。</summary>
    public static string? SequenceAssetOf(string SceneText,string Id){
        var Node=Walk(Parse(new("",SceneText,""))["root"]!.AsObject()).Select(static Entry=>Entry.Node).FirstOrDefault(Entry=>(string?)Entry["id"]==Id);
        if(Node==null||MembersOf(Node,SequenceType) is not {} Player){return null;}
        return (string?)Player["Asset"]??"";
    }

    /// <summary>その時間割を再生する物。なければ null。</summary>
    /// <param name="PlayerId">いくつもあるときに選ぶ物。その時間割の演出でなければ、最初の物にする。</param>
    public static string? SequencePlayerOf(string SceneText,string AssetPath,string? PlayerId=null)=>
        (string?)PlayerFor(Parse(new("",SceneText,""))["root"]!.AsObject(),AssetPath,PlayerId)?["id"];

    private static JsonObject? PlayerFor(JsonObject Root,string AssetPath,string? PlayerId){
        JsonObject[] Players=[..Walk(Root).Select(static Entry=>Entry.Node).Where(Node=>(string?)MembersOf(Node,SequenceType)?["Asset"]==AssetPath)];
        return Players.FirstOrDefault(Node=>(string?)Node["id"]==PlayerId)??Players.FirstOrDefault();
    }

    /// <summary>時間割の名前が指す物。目印、物の名前、「物の名前/中の物の名前」の順に探す。</summary>
    internal static JsonObject? FindSequenceTarget(JsonObject Root,string Name){
        // 役の子は、役と同じ名前なので除く。
        var Nodes=Walk(Root).Select(static Entry=>Entry.Node).Where(static Node=>!IsRoleNode(Node)).ToList();
        var Found=Nodes.FirstOrDefault(Node=>(string?)MembersOf(Node,SequenceTargetType)?["Name"]==Name)??Nodes.FirstOrDefault(Node=>(string?)Node["name"]==Name);
        if(Found!=null){return Found;}
        var Slash=Name.LastIndexOf('/');
        if(Slash<=0||FindSequenceTarget(Root,Name[..Slash]) is not {} Owner){return null;}
        return FindSequencePart(Owner,Name[(Slash+1)..]);
    }

    /// <summary>物の中の、その名前の物。顔の項目なら、その形の変化を持つ物。</summary>
    private static JsonObject? FindSequencePart(JsonObject Owner,string Part){
        var Inside=Walk(Owner).Skip(1).Select(static Entry=>Entry.Node).ToList();
        if(Inside.FirstOrDefault(Node=>(string?)Node["name"]==Part) is {} Child){return Child;}
        if(!FaceShapes.TryGetValue(Part,out var Shapes)){return null;}
        return Inside.FirstOrDefault(Node=>(string?)MembersOf(Node,MorphWeightType)?["Name"] is {} Shape&&Shapes.Contains(Shape,StringComparer.Ordinal));
    }

    /// <summary>時間割での物の名前。目印があればその名前、なければ物の名前。</summary>
    public static string SequenceNameOf(JsonObject Node){
        ArgumentNullException.ThrowIfNull(Node);
        if((string?)MembersOf(Node,SequenceTargetType)?["Name"] is {Length:>0} Name){return Name;}
        return (string?)Node["name"]??"";
    }

    /// <summary>時間割で動かせる項目の、シーンに書いてある今の値。角度は度。その部品がなければ null。</summary>
    public static double[]? ReadSequenceValue(JsonObject Node,string Item){
        ArgumentNullException.ThrowIfNull(Node);
        JsonObject? First(params string[] Types)=>Types.Select(Type=>MembersOf(Node,Type)).FirstOrDefault(static Members=>Members!=null);
        switch(Item){
            case "Position":return Vector(MembersOf(Node,TransformType)?["Position"],0,"R","U","F");
            case "Scale":return Vector(MembersOf(Node,TransformType)?["Scale"],1,"R","U","F");
            case "Rotation":return [..RotationValue.Read(MembersOf(Node,TransformType)?["Rotation"]).Select(static Turn=>Math.Round(double.Parse(Turn,NumberStyles.Float,CultureInfo.InvariantCulture)*360,4))];
            case "Color":
                if(MembersOf(Node,MaterialType) is {} Material){return [Number(Material["ColorR"],0.6),Number(Material["ColorG"],0.6),Number(Material["ColorB"],0.6)];}
                if(First(PointLightType,SpotLightType) is {} Tinted){return Vector(Tinted["Color"],1,"R","G","B");}
                return null;
            case "Emissive":
                if(MembersOf(Node,MaterialType) is {} Glow){return [Number(Glow["EmissiveR"],0),Number(Glow["EmissiveG"],0),Number(Glow["EmissiveB"],0)];}
                return null;
            case "Light":
                if(First(PointLightType,SpotLightType) is {} Light){return [Number(Light["Flux"]?["Lumens"],800)];}
                return null;
            case "Fov":
                if(MembersOf(Node,CameraType) is not {} Camera){return null;}
                if(Camera["FovY"]!=null){return [Math.Round(Number(Camera["FovY"],0.125)*360,4)];}
                return [Math.Round(Number(Camera["FovYRadians"],Math.PI/4)*180/Math.PI,4)];
            case "Visible":
                if(MembersOf(Node,VisibilityType) is not {} Visibility){return null;}
                if((bool?)Visibility["VisibleToCamera"]==false){return [0];}
                return [1];
            case "Morph":
                if(MembersOf(Node,MorphWeightType) is {} Morph){return [Number(Morph["Weight"],0)];}
                return null;
            case "Effect":
                if(MembersOf(Node,EffectClockType) is {} Clock){return [Number(Clock["Time"],0)];}
                return null;
            default:return null;
        }
    }

    internal static bool HasTransform(JsonObject Node)=>MembersOf(Node,TransformType)!=null;

    /// <summary>再生中の動きのファイル。動きの部品がなければ null。</summary>
    public static string? ReadSequenceClip(JsonObject Node){
        ArgumentNullException.ThrowIfNull(Node);
        if(MembersOf(Node,PlayerType) is {} Player){return (string?)Player["Clip"]??"";}
        return null;
    }

    /// <summary>
    /// ゲームと同じ時間割の読み手で、ある時刻の値をシーンに書き込む。元のシーンのファイルには書かない。動画と下見で使う。
    /// </summary>
    /// <param name="PlayerId">役の相手を読む演出。なければ、時間割の名前で探す。</param>
    /// <returns>書き込んだシーンと、その時刻のカメラの名前。カットがなければ名前は null。</returns>
    public static (string Text,string? Camera) ApplySequence(string SceneText,SequenceAsset Sequence,double Seconds,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Sequence);
        var Scene=Parse(new("",SceneText,""));
        var Root=Scene["root"]!.AsObject();
        var Player=SequencePlayer(Root,PlayerId);
        HashSet<string> Starting=[];
        if(Player!=null){Starting=[..RolesOf(Root,Player).Where(static Role=>Role.FromStart).Select(static Role=>Role.Role)];}
        var Found=new Dictionary<string,(JsonObject? Node,SequencePose? Start)>(StringComparer.Ordinal);
        string? Active=null;
        Sequence.Evaluate(Numerics.LogicalScalar.FromSingle((float)Seconds),(Name,Property,Value)=>{
            if(Property==SequenceProperty.Camera){
                Active=Value.Text;
                return;
            }
            if(!Found.TryGetValue(Name,out var Actor)){
                Actor.Node=FindSequenceTarget(Root,Name,Player);
                // 値を書き込む前の姿が、始まりの姿になる。
                if(Actor.Node!=null&&Starting.Contains(Name)){Actor.Start=SequencePoseOf(Actor.Node);}
                Found.Add(Name,Actor);
            }
            if(Actor.Node==null){return;}
            if(Actor.Start is {} Start){Value=FromStart(Sequence,Name,Start,Property,Value);}
            WriteSequenceValue(Actor.Node,Property,Value);
        });
        return (Format(Scene),Active);
    }

    /// <summary>前のコマを使う処理（重ねてならす輪郭と、動きのぶれ）を止めたシーン。動画で、前の時刻の絵を混ぜないために使う。</summary>
    public static string WithoutEarlierFrames(string SceneText){
        var Scene=Parse(new("",SceneText,""));
        foreach(var Entry in Walk(Scene["root"]!.AsObject())){
            if(MembersOf(Entry.Node,PostProcessType) is not {} Members){continue;}
            Members["AntiAliasing"]=nameof(Runtime.Lighting.AntiAliasingMethod.None);
            Members["MotionBlurAmount"]=0;
        }
        return Format(Scene);
    }

    /// <summary>その名前のカメラの、世界での位置と向き（四元数）と縦の画角（度）。なければ null。</summary>
    public static (Vector3 Position,Quaternion Rotation,float FovDegrees)? CameraInWorld(string SceneText,string Name,string? PlayerId=null){
        var Root=Parse(new("",SceneText,""))["root"]!.AsObject();
        if(FindSequenceTarget(Root,Name,PlayerId) is not {} Camera||ReadSequenceValue(Camera,"Fov") is not {} Fov){return null;}
        var (Position,Rotation,_)=WorldOf(Root,Camera);
        return (Position,Rotation,(float)Fov[0]);
    }

    /// <summary>その物の、世界での位置と向き。</summary>
    internal static (Vector3 Position,Quaternion Rotation,Vector3 Scale) WorldOf(JsonObject Root,JsonObject Node){
        var Chain=new List<JsonObject>();
        for(JsonNode? At=Node;At!=null;At=At.Parent?.Parent){
            if(At is JsonObject Part){Chain.Add(Part);}
            if(ReferenceEquals(At,Root)){break;}
        }
        var (Position,Rotation,Scale)=(Vector3.Zero,Quaternion.Identity,Vector3.One);
        for(var Index=Chain.Count-1;Index>=0;Index--){
            var Place=ToVector(ReadSequenceValue(Chain[Index],"Position")!);
            var Turn=ToVector(ReadSequenceValue(Chain[Index],"Rotation")!)*(MathF.PI/180f);
            Position+=Vector3.Transform(Place*Scale,Rotation);
            Rotation*=Quaternion.CreateFromYawPitchRoll(Turn.Y,Turn.X,Turn.Z);
            Scale*=ToVector(ReadSequenceValue(Chain[Index],"Scale")!);
        }
        return (Position,Rotation,Scale);
    }

    private static Vector3 ToVector(double[] Value)=>new((float)Value[0],(float)Value[1],(float)Value[2]);

    private static void PlaceSequenceSound(JsonArray Siblings,SceneSequencePlan Plan){
        var Name=ToolNames.SequenceSound.With(Plan.Name);
        var Old=Siblings.OfType<JsonObject>().FirstOrDefault(Node=>(string?)MembersOf(Node,TimelineSoundType)?["Asset"]==Plan.AssetPath);
        if(Plan.SoundPath.Length==0){
            if(Old!=null){Siblings.Remove(Old);}
            return;
        }
        var Node=Old??NamedOrNew(Siblings,Name);
        SetMembers(Node,TransformType,new(),new());
        SetMembers(Node,TimelineSoundType,new(){["Asset"]=Plan.AssetPath},new());
        SetMembers(Node,AudioSourceType,new(){["Sound"]=Plan.SoundPath},new(){["Playing"]=false});
        if(Plan.TextPath.Length==0){
            RemoveComponent(Node,SubtitlesType);
            RemoveComponent(Node,ScreenTextType);
            return;
        }
        var Text=new JsonObject{["Size"]=40,["Alignment"]="Center",["Anchor"]="BottomCenter",["Pivot"]="BottomCenter",["OffsetY"]=-64,["Visible"]=false};
        if(Plan.FontPath.Length>0){Text["Font"]=Plan.FontPath;}
        SetMembers(Node,ScreenTextType,new(),Text);
        SetMembers(Node,SubtitlesType,new(){["Table"]=Plan.TextPath,["Cues"]=Plan.Cues},new());
    }

    private static void WriteSequenceValue(JsonObject Node,SequenceProperty Property,SequenceValue Value){
        Value.Number.TryToSingle(out Vector3 Number);
        decimal Of(float Part)=>Math.Round((decimal)Part,6);
        JsonObject Axes(string A,string B,string C)=>new(){[A]=Of(Number.X),[B]=Of(Number.Y),[C]=Of(Number.Z)};
        void Write(string Type,string Member,JsonNode New){
            if(MembersOf(Node,Type)!=null){SetMembers(Node,Type,new(){[Member]=New},new());}
        }
        switch(Property){
            case SequenceProperty.Position:Write(TransformType,"Position",Axes("R","U","F"));break;
            case SequenceProperty.Scale:Write(TransformType,"Scale",Axes("R","U","F"));break;
            case SequenceProperty.Rotation:Write(TransformType,"Rotation",new JsonObject{["EulerRuf"]=Axes("R","U","F")});break;
            case SequenceProperty.Color:
                Write(MaterialType,"ColorR",Of(Number.X));
                Write(MaterialType,"ColorG",Of(Number.Y));
                Write(MaterialType,"ColorB",Of(Number.Z));
                Write(PointLightType,"Color",Axes("R","G","B"));
                Write(SpotLightType,"Color",Axes("R","G","B"));
                break;
            case SequenceProperty.Emissive:
                Write(MaterialType,"EmissiveR",Of(Number.X));
                Write(MaterialType,"EmissiveG",Of(Number.Y));
                Write(MaterialType,"EmissiveB",Of(Number.Z));
                break;
            case SequenceProperty.Light:
                Write(PointLightType,"Flux",new JsonObject{["Lumens"]=Of(MathF.Max(0f,Number.X))});
                Write(SpotLightType,"Flux",new JsonObject{["Lumens"]=Of(MathF.Max(0f,Number.X))});
                break;
            case SequenceProperty.Fov:
                if(Number.X is not (>0f and <0.5f)){break;}
                MembersOf(Node,CameraType)?.Remove("FovYRadians");
                Write(CameraType,"FovY",Of(Number.X));
                break;
            case SequenceProperty.Visible:
                Write(VisibilityType,"VisibleToCamera",Number.X!=0f);
                Write(VisibilityType,"CastsShadow",Number.X!=0f);
                break;
            case SequenceProperty.Morph:Write(MorphWeightType,"Weight",Of(Number.X));break;
            case SequenceProperty.Effect:Write(EffectClockType,"Time",Of(Number.X));break;
            case SequenceProperty.Clip:Write(PlayerType,"Clip",Value.Text??"");break;
            default:break;
        }
    }

    private static JsonObject PoseComponent(SceneCameraPose Pose)=>Component(TransformType,new(){
        ["Position"]=new JsonObject{["R"]=Rounded(Pose.Position.X),["U"]=Rounded(Pose.Position.Y),["F"]=Rounded(Pose.Position.Z)},
        ["Rotation"]=new JsonObject{["EulerRuf"]=new JsonObject{["R"]=Turns(Pose.Turn.X),["U"]=Turns(Pose.Turn.Y),["F"]=Turns(Pose.Turn.Z)}}
    });
    private static decimal Rounded(float Value)=>Math.Round((decimal)Value,4);
    private static decimal Turns(float Degrees)=>Math.Round((decimal)Degrees/360m,7);

    /// <summary>演出を再生する物。名前が「演出」で始まらなければ、頭に付ける。同じ名前の別の演出があれば、もう 1 つ作る。</summary>
    /// <summary>新しい演出。別の名前で保存したときは、元の演出の隣に置き、役の相手を引き継ぐ。</summary>
    private static JsonObject NewPlayer(JsonObject Root,JsonArray Siblings,SceneSequencePlan Plan){
        if(SequencePlayer(Root,Plan.PlayerId) is not {} Source){return NewPlayer(Siblings,Plan.Name);}
        // 近い物を相手に選ぶので、同じ枝に置く。
        var Player=NewPlayer(Source.Parent!.AsArray(),Plan.Name);
        foreach(var Role in RolesOf(Root,Source)){WriteRole(Player,Role.Role,Role.Target,Role.FromStart);}
        return Player;
    }

    private static readonly string[] SequencePrefixes=["演出","Sequence","Secuencia","연출"];

    private static JsonObject NewPlayer(JsonArray Siblings,string Name){
        if(!SequencePrefixes.Any(Prefix=>Name.StartsWith(Prefix,StringComparison.Ordinal))){Name=T("演出 ","Sequence ","Secuencia ","演出 ","연출 ")+Name;}
        if(ChildNamed(Siblings,Name) is {} Old&&MembersOf(Old,SequenceType)==null){return Old;}
        var Node=NewNode(Name);
        Siblings.Add((JsonNode)Node);
        return Node;
    }

    private static JsonObject NamedOrNew(JsonArray Siblings,string Name){
        if(ChildNamed(Siblings,Name) is {} Old){return Old;}
        var Node=NewNode(Name);
        Siblings.Add((JsonNode)Node);
        return Node;
    }

    /// <summary>部品の値を変える。部品がなければ、初めの値を付けて足す。ほかの値は残す。</summary>
    private static void SetMembers(JsonObject Node,string Type,JsonObject Values,JsonObject Initial){
        var Members=MembersOf(Node,Type);
        if(Members==null){
            var Parts=(Node["components"]??=new JsonArray()).AsArray();
            Members=Initial.DeepClone().AsObject();
            Parts.Add((JsonNode)Component(Type,Members));
        }
        foreach(var (Name,Value) in Values){Members[Name]=Value?.DeepClone();}
    }

    private static void RemoveComponent(JsonObject Node,string Type){
        if(Node["components"] is not JsonArray Parts){return;}
        foreach(var Part in Parts.OfType<JsonObject>().Where(Part=>(string?)Part["type"]==Type).ToArray()){Parts.Remove(Part);}
    }

    private static double[] Vector(JsonNode? Value,double Default,string A,string B,string C)=>[Number(Value?[A],Default),Number(Value?[B],Default),Number(Value?[C],Default)];

    private static double Number(JsonNode? Value,double Default){
        if(Value!=null&&double.TryParse(Value.ToJsonString().Trim('"'),NumberStyles.Float,CultureInfo.InvariantCulture,out var Result)){return Result;}
        return Default;
    }
}
