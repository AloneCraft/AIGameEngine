using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>キーを打てる物。</summary>
/// <param name="Name">時間割での名前。</param>
/// <param name="Items">その物で動かせる項目。</param>
public sealed record DccTimelineTarget(string Name,IReadOnlyList<DccTimelineItem> Items,bool IsCamera);

/// <summary>演出とシーンの橋渡し。動かせる物を調べ、今の値を読み、再生の部品を置く。</summary>
public static class DccTimelineScene{
    private const string ListenerType="AIGameEngine.Runtime.Windows.AudioListener";
    private const string SpeakerCamera="Shot_";

    /// <summary>シーンの中で、時間割から動かせる物と項目。</summary>
    /// <param name="PlayerId">開いている演出。あれば、物の名前ではなく、その演出での役の名前にする。</param>
    public static IReadOnlyList<DccTimelineTarget> Targets(string SceneText,string? PlayerId=null){
        var Result=new List<DccTimelineTarget>();
        IReadOnlyList<SceneSequenceRole> Cast=[];
        if(PlayerId!=null){Cast=SceneEditing.SequenceRolesOf(SceneText,PlayerId);}
        var Names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var (Node,Parent) in SceneEditing.Walk(RootOf(SceneText))){
            if(Parent==null||SceneEditing.IsRoleNode(Node)){continue;}
            var Name=Cast.FirstOrDefault(Role=>Role.ActorId==(string?)Node["id"])?.Role;
            if(Name==null){
                Name=SceneEditing.SequenceNameOf(Node);
                // ほかの物がやっている役の名前では選べない。落とすと、別の名前の役になる。
                if(Cast.Any(Role=>Role.Role==Name)){continue;}
            }
            if(Name.Length==0||!Names.Add(Name)){continue;}
            DccTimelineItem[] Items=[..DccTimelineRuntime.Items.Where(Item=>SceneEditing.HasTransform(Node)&&SceneEditing.ReadSequenceValue(Node,Item.Id)!=null)];
            if(Items.Length>0){Result.Add(new(Name,Items,Items.Any(static Item=>Item.Id=="Fov")));}
        }
        return Result;
    }

    /// <summary>シーンに書いてある今の値。角度は度。その物か部品がなければ null。</summary>
    public static double[]? ReadValue(string SceneText,string Name,string Item,string? PlayerId=null){
        if(SceneEditing.FindSequenceTarget(RootOf(SceneText),Name,PlayerId) is not {} Node){return null;}
        return SceneEditing.ReadSequenceValue(Node,Item);
    }

    /// <summary>シーンで選んである動き。動きの部品がなければ null。</summary>
    public static string? ReadClip(string SceneText,string Name,string? PlayerId=null){
        if(SceneEditing.FindSequenceTarget(RootOf(SceneText),Name,PlayerId) is not {} Node){return null;}
        return SceneEditing.ReadSequenceClip(Node);
    }

    /// <summary>今の値を、その時刻のキーにする。軸のある項目は、全部の軸にまとめて打つ。</summary>
    /// <returns>最初の軸のトラックとキーの番号。</returns>
    public static (int Track,int Key) SetKey(DccTimelineDocument Document,string Name,string Item,long Tick,IReadOnlyList<double> Value){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Value);
        var Known=DccTimelineRuntime.Items.FirstOrDefault(Entry=>Entry.Id==Item)??throw new InvalidOperationException(T($"「{Item}」はゲームで動かせる項目ではありません。",$"“{Item}” is not a property the game can animate.",$"«{Item}» no es una propiedad que el juego pueda animar.",$"“{Item}”不是游戏中可以运动的项目。",$"‘{Item}’은(는) 게임에서 움직일 수 있는 항목이 아닙니다."));
        if(Value.Count!=Math.Max(1,Known.Axes.Count)){throw new InvalidOperationException(T($"{Known.Label}には {Math.Max(1,Known.Axes.Count)} 個の数が要ります。",$"{Known.Label} needs {Math.Max(1,Known.Axes.Count)} numbers.",$"{Known.Label} necesita {Math.Max(1,Known.Axes.Count)} números.",$"{Known.Label}需要 {Math.Max(1,Known.Axes.Count)} 个数值。",$"{Known.Label}에는 {Math.Max(1,Known.Axes.Count)}개의 숫자가 필요합니다."));}
        if(Known.Axes.Count==0){return DccTimelineEdits.SetKey(Document.Sequence,$"{Name}.{Item}",Tick,Value[0]);}
        (int,int)? First=null;
        for(var Axis=0;Axis<Known.Axes.Count;Axis++){
            var Made=DccTimelineEdits.SetKey(Document.Sequence,$"{Name}.{Item}.{Known.Axes[Axis]}",Tick,Value[Axis]);
            First??=Made;
        }
        return First!.Value;
    }

    /// <summary>
    /// 保存した演出を再生する物をシーンに置き、再生に使う C# をゲームに書く。
    /// </summary>
    /// <param name="PlayerId">直す演出。なければ、同じ時間割の最初の演出。どれもなければ、新しく置く。</param>
    /// <param name="View">新しいカメラを置く場所。話者が見つかるカメラは、話者の前に置く。</param>
    public static ScenePlacedSequence Place(Document Doc,string GameDirectory,DccTimelineDocument Document,DccSavedTimeline Saved,SceneCameraPose? View=null,string? EngineRoot=null,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Saved);
        var Notes=new List<string>();
        var Root=RootOf(Doc.Text);
        var Whole=RootOf(SceneComposition.Expand(Doc.Text,GameDirectory));
        var Others=OtherScenes(GameDirectory,Doc.Path);
        var Cameras=new Dictionary<string,SceneCameraPose>(StringComparer.Ordinal);
        foreach(var Name in Saved.Runtime.Cameras){
            var Fov=Document.CameraCuts.First(Cut=>Cut.CameraName==Name).FovDegrees;
            Cameras.Add(Name,(SpeakerView(Root,Name)??View??new(new(0f,1.6f,-5f),Vector3.Zero,Fov)) with{FovDegrees=Fov});
        }
        HashSet<string> CutMarks=[..Cameras.Keys];
        if(SceneEditing.SequencePlayerOf(Doc.Text,Saved.RuntimePath,PlayerId) is {} Known){
            CutMarks.UnionWith(SceneEditing.SequenceRolesOf(Doc.Text,Known).Where(Role=>Cameras.ContainsKey(Role.Role)).Select(static Role=>Role.Target));
        }
        var HasGameCamera=Others.Prepend(Whole).Any(Scene=>HasActiveCamera(Scene,CutMarks));
        var Font="";
        if(Saved.TextPath.Length>0){
            Font=DccUiHudFiles.PrepareFont(GameDirectory,EngineRoot,string.Concat(DccTimelineSubtitles.Read(Document.Sequence).Select(static Entry=>$"{Entry.Speaker}：{Entry.TextJa}{Entry.TextEn}")),out var FontNote);
            if(FontNote.Length>0){Notes.Add(FontNote);}
        }
        if(Saved.SoundPath.Length>0&&!Others.Prepend(Whole).Any(static Scene=>SceneEditing.Walk(Scene).Any(static Entry=>HasComponent(Entry.Node,ListenerType)))){
            Notes.Add(T("音を聞く部品（AudioListener）がどのシーンにもないため、音は聞こえません","No scene has a listening component (AudioListener), so there will be no sound","Ninguna escena tiene un componente de escucha (AudioListener), así que no se oirá sonido","所有场景都没有听音组件（AudioListener），因此听不到声音","소리를 듣는 부품(AudioListener)이 어느 씬에도 없어 소리가 들리지 않습니다"));
        }
        var Placed=SceneEditing.PlaceSequence(Doc,new(Document.Sequence.SequenceId,Saved.RuntimePath,Saved.Runtime.Targets,Cameras,Saved.SoundPath,Saved.TextPath,Saved.Cues,Font,HasGameCamera){
            Roles=DccTimelineRoles.Of(Document),PlayerId=PlayerId});
        if(DccTimelinePlaybackSource.Write(GameDirectory)){Notes.Add(T($"「{DccTimelinePlaybackSource.Path}」は手で直してあるため、そのまま使います",$"“{DccTimelinePlaybackSource.Path}” was edited by hand, so it is used as is",$"«{DccTimelinePlaybackSource.Path}» se ha editado a mano, así que se usa tal cual",$"“{DccTimelinePlaybackSource.Path}”已手动修改，将原样使用",$"‘{DccTimelinePlaybackSource.Path}’은(는) 손으로 고쳐져 있어 그대로 사용합니다"));}
        return Placed with{Notes=[..Saved.Notes,..Placed.Notes,..Notes]};
    }

    /// <summary>
    /// ゲームと同じ計算で、ある時刻のシーンを作る。動画と下見で使う。ファイルには書かない。
    /// </summary>
    public static (string Text,(Vector3 Position,Quaternion Rotation,float FovDegrees)? Camera) ApplyAt(string SceneText,DccTimelineDocument Document,long Tick,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Document);
        var Sequence=SequenceAsset.Parse(DccTimelineRuntime.Export(Document).Json);
        var (Text,Name)=SceneEditing.ApplySequence(SceneText,Sequence,Tick/(double)DccTimelineDocument.TickRate,PlayerId);
        if(Name==null){return (Text,null);}
        return (Text,SceneEditing.CameraInWorld(Text,Name,PlayerId));
    }

    /// <summary>その物の、シーンでの位置と向き（度）。なければ null。</summary>
    public static (Vector3 Position,Vector3 TurnDegrees)? PlaceOf(string SceneText,string Name,string? PlayerId=null){
        var Root=RootOf(SceneText);
        if(SceneEditing.FindSequenceTarget(Root,Name,PlayerId) is not {} Node){return null;}
        var (Position,Rotation,_)=SceneEditing.WorldOf(Root,Node);
        return (Position,TurnOf(Rotation));
    }

    /// <summary><paramref name="From"/> から <paramref name="To"/> を見る向き（R、U、F。度）。</summary>
    public static Vector3 LookTurn(Vector3 From,Vector3 To){
        var Way=To-From;
        if(Way.LengthSquared()<1e-8f){return Vector3.Zero;}
        Way=Vector3.Normalize(Way);
        return new(-MathF.Asin(Math.Clamp(Way.Y,-1f,1f))*180f/MathF.PI,MathF.Atan2(Way.X,Way.Z)*180f/MathF.PI,0f);
    }

    internal static Vector3 TurnOf(Quaternion Rotation){
        var Turns=RotationValue.Read(new JsonObject{["R"]=Rotation.X,["U"]=Rotation.Y,["F"]=Rotation.Z,["W"]=Rotation.W});
        float Degrees(int Axis)=>float.Parse(Turns[Axis],System.Globalization.CultureInfo.InvariantCulture)*360f;
        return new(Degrees(0),Degrees(1),Degrees(2));
    }

    internal static JsonObject RootOf(string SceneText)=>JsonNode.Parse(SceneText)?["root"] as JsonObject??throw new InvalidDataException(T("シーンに root がありません。","The scene has no root.","La escena no tiene root.","场景没有 root。","씬에 root가 없습니다."));

    /// <summary>会話のカメラ（Shot_L_話者 など）は、話者がシーンにいれば、その前の左か右に置く。</summary>
    private static SceneCameraPose? SpeakerView(JsonObject Root,string Camera){
        if(!Camera.StartsWith(SpeakerCamera,StringComparison.Ordinal)||Camera.Length<8){return null;}
        if(SceneEditing.FindSequenceTarget(Root,Camera[7..]) is not {} Speaker){return null;}
        var (Position,Rotation,_)=SceneEditing.WorldOf(Root,Speaker);
        var Side=0.7f;
        if(Camera[6]!='_'||Camera[5]=='L'){Side=-0.7f;}
        var Eye=Position+new Vector3(0f,1.55f,0f)+Vector3.Transform(new(Side,0f,2f),Rotation);
        return new(Eye,LookTurn(Eye,Position+new Vector3(0f,1.5f,0f)),45f);
    }

    private static bool HasActiveCamera(JsonObject Scene,HashSet<string> CutMarks)=>SceneEditing.Walk(Scene).Any(Entry=>
        HasComponent(Entry.Node,SceneEditing.CameraType)&&!CutMarks.Contains(SceneEditing.SequenceNameOf(Entry.Node))
        &&(bool?)Component(Entry.Node,SceneEditing.CameraType)?["members"]?["Active"]!=false);

    private static List<JsonObject> OtherScenes(string GameDirectory,string Path_){
        var Result=new List<JsonObject>();
        var Folder=Path.Combine(GameDirectory,"Scenes");
        if(!Directory.Exists(Folder)){return Result;}
        var Mine=Path.GetFullPath(Path.Combine(GameDirectory,Path_));
        foreach(var File_ in Directory.EnumerateFiles(Folder,"*.json",SearchOption.AllDirectories)){
            if(string.Equals(Path.GetFullPath(File_),Mine,StringComparison.OrdinalIgnoreCase)){continue;}
            try{
                if(JsonNode.Parse(File.ReadAllText(File_))?["root"] is JsonObject Root){Result.Add(Root);}
            }catch(Exception Error)when(Error is JsonException or IOException or UnauthorizedAccessException){
                // 壊れたシーンは、ここで調べる相手にしない。開くときに知らせる。
            }
        }
        return Result;
    }

    private static JsonObject? Component(JsonObject Node,string Type)=>(Node["components"] as JsonArray??[]).OfType<JsonObject>().FirstOrDefault(Part=>(string?)Part["type"]==Type);
    private static bool HasComponent(JsonObject Node,string Type)=>Component(Node,Type)!=null;
}
