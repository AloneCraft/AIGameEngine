using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Runtime.Behaviour;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>演出に出る役。時間割は役の名前で書き、誰がその役かは、置いた演出ごとに <see cref="DccTimelineCast"/> で決める。</summary>
public sealed class DccTimelineRole{
    public required string Name{get;set;}
    /// <summary>位置のキーを打った手本の物の向き（度）。向きのキーがない役を、違う向きの物に合わせるときに使う。なければ null。</summary>
    public double[]? Turn{get;set;}
}

/// <summary>シーンの物を役にした結果。</summary>
/// <param name="Text">目印を付けたシーン。もう目印があれば、元のまま。</param>
/// <param name="Name">役の名前。</param>
/// <param name="Note">知らせること。なければ空。</param>
public sealed record DccRoleAssignment(string Text,string Name,string Note);

/// <summary>タイムラインの 1 行。役の行か、役の下の項目の行か、ゲームで動かせないトラックの行。</summary>
/// <param name="Role">役の名前。ゲームで動かせないトラックなら空。</param>
/// <param name="Item">項目。役の行なら空。</param>
/// <param name="Tracks">この行のキーを持つトラックの番号。軸のある項目は 3 つまで。</param>
/// <param name="Note">役の名前と違う、シーンでの物の名前か、相手がいないという知らせ。</param>
/// <param name="FromStart">始まった時の姿から動かすか。</param>
public sealed record DccTimelineRow(string Role,string Item,string Label,IReadOnlyList<int> Tracks,string Note="",bool FromStart=false);

/// <summary>役を入れる、外す、並べる、その役の今の値をキーにする操作。画面と AI が同じ規則を使う。</summary>
public static class DccTimelineRoles{
    /// <summary>動きのファイルを流す項目。キーは、合図として持つ。</summary>
    public const string ClipItem="Clip";
    private static readonly string[] Pose=["Position","Rotation","Scale"];

    /// <summary>演出に出る役の名前。役の一覧の後に、古いファイルのキーに書いてある名前が続く。</summary>
    public static IReadOnlyList<string> Of(DccTimelineDocument Document){
        ArgumentNullException.ThrowIfNull(Document);
        var Result=new List<string>();
        void Put(string Name){
            if(!Result.Contains(Name,StringComparer.Ordinal)){Result.Add(Name);}
        }
        foreach(var Role in Document.Roles){Put(Role.Name);}
        foreach(var Track in Document.Sequence.ScalarTracks){
            if(Split(Track.TargetPath) is {} Place){Put(Place.Role);}
        }
        foreach(var Notify in Document.Sequence.Notifies){
            if(Notify.Name.StartsWith(DccTimelineRuntime.ClipPrefix,StringComparison.Ordinal)){Put(Notify.Name[DccTimelineRuntime.ClipPrefix.Length..]);}
        }
        return Result;
    }

    /// <returns>新しく入れたら真。もう入っていれば偽。</returns>
    public static bool Add(DccTimelineDocument Document,string Name){
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        var Known=Of(Document);
        if(Known.Contains(Name,StringComparer.Ordinal)){return false;}
        Keep(Document,[..Known,Name]);
        return true;
    }

    /// <summary>役と、その役のキーをすべて外す。</summary>
    /// <returns>消したキーの数。</returns>
    public static int Remove(DccTimelineDocument Document,string Name){
        ArgumentNullException.ThrowIfNull(Document);
        var (Sequence,Count)=(Document.Sequence,0);
        Sequence.ScalarTracks.RemoveAll(Track=>{
            if(Split(Track.TargetPath)?.Role!=Name){return false;}
            Count+=Track.Keys.Count;
            return true;
        });
        Count+=Sequence.Notifies.RemoveAll(Notify=>Notify.Name==DccTimelineRuntime.ClipPrefix+Name);
        Document.Roles.RemoveAll(Role=>Role.Name==Name);
        return Count;
    }

    /// <summary>シーンの物を役にする。目印だけを付け、ほかの値と親子は変えない。演出には、まだ入れない。</summary>
    /// <param name="PlayerId">役を決める、置いた演出。なければ目印だけを付け、名前で動かす。</param>
    public static DccRoleAssignment Assign(Document Scene,DccTimelineDocument Document,string NodeId,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Scene);
        ArgumentNullException.ThrowIfNull(Document);
        var Root=DccTimelineScene.RootOf(Scene.Text);
        var Node=RequireActor(Root,NodeId);
        JsonObject[] Nodes=[..SceneEditing.Walk(Root).Select(static Entry=>Entry.Node).Where(static Entry=>!SceneEditing.IsRoleNode(Entry))];
        var Title=((string?)Node["name"]??"").Trim();
        if(Title.Length==0){Title="物";}
        HashSet<string> Used=[..Of(Document),..Document.CameraCuts.Select(static Cut=>Cut.CameraName)];
        HashSet<string> Marks=[..Nodes.Where(Entry=>!ReferenceEquals(Entry,Node)).Select(SceneEditing.SequenceMarkOf).OfType<string>()];
        string Free(string Name){
            // 「扉 2」が使われていたら「扉 3」にする。
            var Space=Name.LastIndexOf(' ');
            if(Space>0&&int.TryParse(Name.AsSpan(Space+1),NumberStyles.None,CultureInfo.InvariantCulture,out _)){Name=Name[..Space];}
            for(var Number=2;;Number++){
                var Next=$"{Name} {Number}";
                if(!Used.Contains(Next)&&!Marks.Contains(Next)&&!Nodes.Any(Entry=>!ReferenceEquals(Entry,Node)&&(string?)Entry["name"]==Next)){return Next;}
            }
        }
        if(SceneEditing.SequencePlayer(Root,PlayerId) is {} Player){
            var Cast=SceneEditing.RolesOf(Root,Player);
            Used.UnionWith(Cast.Select(static Entry=>Entry.Role));
            if(RoleOf(Root,Player,Document,Node) is {} Mine){
                if(Cast.Any(Entry=>Entry.Role==Mine)){return new(Scene.Text,Mine,"");}
                if(Marks.Contains(Mine)){return new(Scene.Text,Mine,$"同じ目印「{Mine}」の物がほかにもあり、ゲームでは一緒に動きます。この物だけにするときは、「{Mine}」の行の上に落としてください。");}
                return new(SceneEditing.CastSequenceRole(Scene,PlayerId!,Mine,NodeId,null,[],out _),Mine,"");
            }
            string? Chosen=null;
            var Said="";
            foreach(var Name in new[]{SceneEditing.SequenceMarkOf(Node),Title}.OfType<string>()){
                if(!Used.Contains(Name)){Chosen??=Name;}
                else if(SceneEditing.FindSequenceTarget(Root,Name,PlayerId)==null){
                    (Chosen,Said)=(Name,$"相手のいなかった役「{Name}」を、この物にしました。");
                    break;
                }
            }
            Chosen??=Free(Title);
            return new(SceneEditing.CastSequenceRole(Scene,PlayerId!,Chosen,NodeId,null,PartsOf(Document,Chosen),out _),Chosen,Said);
        }
        if(SceneEditing.SequenceMarkOf(Node) is {} Mark){
            if(!Marks.Contains(Mark)){return new(Scene.Text,Mark,"");}
            if(ReferenceEquals(Nodes.First(Entry=>SceneEditing.SequenceMarkOf(Entry)==Mark),Node)){
                return new(Scene.Text,Mark,$"同じ目印「{Mark}」の物がほかにもあり、ゲームでは一緒に動きます。分けるときは、複製した方も落としてください。");
            }
            var Other=Free(Mark);
            return new(SceneEditing.MarkSequenceTarget(Scene,NodeId,Other),Other,$"複製した物と分けるため、別の役「{Other}」にしました。");
        }
        var (Role,Note)=(Title,"");
        if(Marks.Contains(Role)){
            Role=Free(Role);
        }else if(Used.Contains(Role)){
            var Now=SceneEditing.FindSequenceTarget(Root,Role);
            if(Now==null){Note=$"シーンから消えていた役「{Role}」を、この物にしました。";}
            else if(!ReferenceEquals(Now,Node)){Role=Free(Role);}
        }
        return new(SceneEditing.MarkSequenceTarget(Scene,NodeId,Role),Role,Note);
    }

    /// <summary>演出で動かせる物を返す。動かせない物は、理由を添えて断る。</summary>
    internal static JsonObject RequireActor(JsonObject Root,string NodeId){
        var Node=SceneEditing.Walk(Root).Select(static Entry=>Entry.Node).FirstOrDefault(Entry=>(string?)Entry["id"]==NodeId)??throw new InvalidOperationException("その物は、開いているシーンにありません。");
        var Title=(string?)Node["name"]??"";
        if(ReferenceEquals(Node,Root)){throw new InvalidOperationException("シーンの一番上の物は、演出に入れられません。中の物を落としてください。");}
        if(Node.ContainsKey("scene")){throw new InvalidOperationException($"「{Title}」は別のシーンを置いた物なので、演出に入れられません。そのシーンを開いて、中の物を使ってください。");}
        if(SceneEditing.IsSequencePlayer(Node)){throw new InvalidOperationException($"「{Title}」は演出そのものなので、演出に入れられません。動かす物を落としてください。");}
        if(SceneEditing.IsRoleNode(Node)){throw new InvalidOperationException($"「{Title}」は演出の役なので、演出に入れられません。動かす物を落としてください。");}
        if(!SceneEditing.HasTransform(Node)){throw new InvalidOperationException($"「{Title}」には場所（Transform）がないので、演出で動かせません。");}
        return Node;
    }

    /// <summary>その物がやっている役。時間割から外した役の子は数えない。</summary>
    internal static string? RoleOf(JsonObject Root,JsonObject? Player,DccTimelineDocument Document,JsonObject Node)=>
        Of(Document).FirstOrDefault(Role=>ReferenceEquals(SceneEditing.FindSequenceTarget(Root,Role,(string?)Player?["id"]),Node));

    /// <summary>その役の、中の物の役（「賢者/口」など）。</summary>
    internal static string[] PartsOf(DccTimelineDocument Document,string Role)=>[..DccTimelineRuntime.Export(Document).Targets.Where(Name=>Name.StartsWith(Role+"/",StringComparison.Ordinal))];

    /// <summary>シーンのその物が、この演出でやっている役。どの役でもなければ null。</summary>
    public static string? RoleAt(string SceneText,DccTimelineDocument Document,string NodeId,string? PlayerId=null){
        var Root=DccTimelineScene.RootOf(SceneText);
        return Of(Document).FirstOrDefault(Role=>SceneEditing.FindSequenceTarget(Root,Role,PlayerId) is {} Node&&(string?)Node["id"]==NodeId&&!Node.ContainsKey("scene"));
    }

    /// <summary>役をやっている物の ID。シーンになければ null。</summary>
    public static string? NodeIdOf(string SceneText,string Role,string? PlayerId=null)=>(string?)SceneEditing.FindSequenceTarget(DccTimelineScene.RootOf(SceneText),Role,PlayerId)?["id"];

    /// <summary>役の項目に、数のキーがあるか。</summary>
    public static bool HasKeys(DccTimelineDocument Document,string Role,string Item){
        ArgumentNullException.ThrowIfNull(Document);
        return TracksOf(Document,Role,Item).Any();
    }

    /// <param name="SceneText">物の名前と、動かせる項目を調べるシーン。なければ、キーのある行だけを返す。</param>
    /// <param name="IsOpen">キーのない項目も出す役か。</param>
    public static IReadOnlyList<DccTimelineRow> Rows(DccTimelineDocument Document,string? SceneText,Func<string,bool> IsOpen,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(IsOpen);
        JsonObject? Root=null;
        IReadOnlyList<SceneSequenceRole> Cast=[];
        if(SceneText!=null){
            Root=DccTimelineScene.RootOf(SceneText);
            if(SceneEditing.SequencePlayer(Root,PlayerId) is {} Player){Cast=SceneEditing.RolesOf(Root,Player);}
        }
        var Result=new List<DccTimelineRow>();
        foreach(var Role in Of(Document)){
            JsonObject? Node=null;
            if(Root!=null){Node=SceneEditing.FindSequenceTarget(Root,Role,PlayerId);}
            var Known=Cast.FirstOrDefault(Entry=>Entry.Role==Role);
            Result.Add(new(Role,"",Role,[],NoteOf(Root,Node,Role,Known),Known?.FromStart==true));
            foreach(var (Item,Label) in AllItems){
                int[] Tracks=[..TracksOf(Document,Role,Item)];
                var Has=Tracks.Length>0;
                if(Item==ClipItem){Has=Document.Sequence.Notifies.Any(Notify=>Notify.Name==DccTimelineRuntime.ClipPrefix+Role);}
                if(Has||IsOpen(Role)&&Node!=null&&CanMove(Root!,Node,Role,Item,PlayerId)){Result.Add(new(Role,Item,Label,Tracks));}
            }
        }
        for(var Index=0;Index<Document.Sequence.ScalarTracks.Count;Index++){
            var PathName=Document.Sequence.ScalarTracks[Index].TargetPath;
            if(Split(PathName)==null){Result.Add(new("",PathName,PathName,[Index],"ゲームでは動きません"));}
        }
        return Result;
    }

    /// <summary>シーンに書いてある役の今の値を、その時刻のキーにする。</summary>
    /// <param name="PlayerId">相手を読む、置いた演出。</param>
    /// <param name="StartText">時間割の値を書き込む前のシーン。始まった時の姿から動かす役では、見えている姿を時間割の値に直すときに使う。</param>
    /// <returns>最初の軸のトラックとキーの番号。</returns>
    public static (int Track,int Key) KeyNow(DccTimelineDocument Document,string SceneText,string Role,string Item,long Tick,string? PlayerId=null,string? StartText=null){
        var Value=ReadValue(SceneText,Role,Item,PlayerId)??throw new InvalidOperationException($"「{Role}」の{LabelOf(Item)}は、シーンにないためキーにできません。");
        if(StartText==null){return SetKey(Document,Role,Item,Tick,Value);}
        return PutKey(Document,Role,Item,Tick,ToTimeline(Document,StartText,Role,Item,Value,PlayerId),PlayerId,StartText);
    }

    /// <summary>時間割の値を、その時刻のキーにする。始まった時の姿から動かす役なら、始まりがずれないように 0 秒のキーも足す。</summary>
    /// <returns>最初の軸のトラックとキーの番号。</returns>
    public static (int Track,int Key) PutKey(DccTimelineDocument Document,string Role,string Item,long Tick,double[] Value,string? PlayerId,string StartText){
        ArgumentNullException.ThrowIfNull(Document);
        if(StartOf(StartText,Role,Item,PlayerId) is {} Start){
            // 0 秒の値が、始まりの姿になる。後の時刻にだけキーを打つと始まりがずれるので、今の 0 秒の値を残す。
            if(Tick>0&&!TracksOf(Document,Role,Item).Any(Index=>Document.Sequence.ScalarTracks[Index].Keys.Any(static Key=>Key.Tick==0))){
                SetKey(Document,Role,Item,0,OpeningOf(Document,Role,Item,Start));
            }
        }
        return SetKey(Document,Role,Item,Tick,Value);
    }

    /// <summary>見えている値を、時間割に書く値に直す。始まった時の姿から動かす役でなければ、そのまま返す。</summary>
    /// <param name="StartText">時間割の値を書き込む前のシーン。</param>
    public static double[] ToTimeline(DccTimelineDocument Document,string StartText,string Role,string Item,double[] Value,string? PlayerId){
        ArgumentNullException.ThrowIfNull(Document);
        if(StartOf(StartText,Role,Item,PlayerId) is not {} Start){return Value;}
        return ToModel(Document,Role,Item,Start,Value);
    }

    /// <summary>その役の項目を、始まった時の姿からの変化として動かすか。位置、向き、大きさだけが当たる。</summary>
    public static bool IsFromStart(string SceneText,string Role,string Item,string? PlayerId)=>StartOf(SceneText,Role,Item,PlayerId)!=null;

    private static SequencePose? StartOf(string? SceneText,string Role,string Item,string? PlayerId){
        if(SceneText==null||!Pose.Contains(Item)){return null;}
        var Root=DccTimelineScene.RootOf(SceneText);
        if(SceneEditing.SequencePlayer(Root,PlayerId) is not {} Player||SceneEditing.RolesOf(Root,Player).FirstOrDefault(Entry=>Entry.Role==Role)?.FromStart!=true){return null;}
        if(SceneEditing.FindSequenceTarget(Root,Role,PlayerId) is not {} Node){return null;}
        return SceneEditing.SequencePoseOf(Node);
    }

    private static double[] ToModel(DccTimelineDocument Document,string Role,string Item,in SequencePose Start,double[] Seen)=>
        SceneEditing.ToSequenceModel(Start,SequenceAsset.Parse(DccTimelineRuntime.Export(Document).Json).OpeningOf(Role,Start),Item,Seen);

    private static double[] OpeningOf(DccTimelineDocument Document,string Role,string Item,SequencePose Start){
        // 今の 0 秒の値は、最初のキーと同じ。計算し直さず、書いてある数を使う。
        var Now=DccUnifiedSequencer.EvaluateAtTick(Document.Sequence,0).ScalarValues;
        int[] Tracks=[..TracksOf(Document,Role,Item)];
        if(Tracks.Length==3){return [..Tracks.Select(Index=>Now[Document.Sequence.ScalarTracks[Index].TargetPath])];}
        return SceneEditing.PoseValue(SequenceAsset.Parse(DccTimelineRuntime.Export(Document).Json).OpeningOf(Role,Start),Item);
    }

    /// <summary>役の値を、その時刻のキーにする。向きは、今の時間割の値に近い方の周にする。</summary>
    /// <returns>最初の軸のトラックとキーの番号。</returns>
    public static (int Track,int Key) SetKey(DccTimelineDocument Document,string Role,string Item,long Tick,IReadOnlyList<double> Value){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Value);
        if(DccTimelineRuntime.FaceOf(Item)!=null){return DccTimelineEdits.SetKey(Document.Sequence,$"{Role}.{Item}",Tick,Value[0]);}
        if(Item=="Rotation"){
            // シーンの向きは 1 周の中の数でしか書けない。今の時間割の値に近い方の周にして、遠回りさせない。
            double[] Turn=[..Value];
            Value=Turn;
            var Now=DccUnifiedSequencer.EvaluateAtTick(Document.Sequence,Tick).ScalarValues;
            foreach(var Index in TracksOf(Document,Role,Item)){
                var PathName=Document.Sequence.ScalarTracks[Index].TargetPath;
                var Axis=Split(PathName)!.Value.Axis;
                if(Now.TryGetValue(PathName,out var Near)){Turn[Axis]=Math.Round(Turn[Axis]+360*Math.Round((Near-Turn[Axis])/360),4);}
            }
        }
        return DccTimelineScene.SetKey(Document,Role,Item,Tick,Value);
    }

    /// <summary>シーンで選んである動きのファイルを、その時刻から流す。</summary>
    /// <returns>合図の番号。</returns>
    public static int ClipNow(DccTimelineDocument Document,string SceneText,string Role,long Tick,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Document);
        var Clip=DccTimelineScene.ReadClip(SceneText,Role,PlayerId);
        if(string.IsNullOrEmpty(Clip)){throw new InvalidOperationException($"「{Role}」の動きを、シーンで選んでいません。先に AnimationPlayer の Clip を選んでください。");}
        return DccTimelineEdits.AddNotify(Document.Sequence,new(Tick,DccTimelineRuntime.ClipPrefix+Role,Clip));
    }

    /// <summary>シーンに書いてある、役の今の値。角度は度。なければ null。</summary>
    public static double[]? ReadValue(string SceneText,string Role,string Item,string? PlayerId=null){
        if(DccTimelineRuntime.FaceOf(Item) is {} Face){return DccTimelineScene.ReadValue(SceneText,Role+"/"+Face,"Morph",PlayerId);}
        return DccTimelineScene.ReadValue(SceneText,Role,Item,PlayerId);
    }

    /// <summary>役の行でまとめてキーにする項目。もう動かしている項目、なければ位置、回転、大きさ。</summary>
    public static IReadOnlyList<string> PoseItems(DccTimelineDocument Document,string SceneText,string Role,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Document);
        string[] Keyed=[..AllItems.Select(static Entry=>Entry.Item).Where(Item=>TracksOf(Document,Role,Item).Any())];
        if(Keyed.Length>0){return Keyed;}
        return [..Pose.Where(Item=>ReadValue(SceneText,Role,Item,PlayerId)!=null)];
    }

    /// <summary>同じ役の同じ項目で、同じ時刻にあるキー。軸のある項目は、まとめて 1 つのキーとして扱う。</summary>
    public static IReadOnlyList<(int Track,int Key)> Together(DccTimelineDocument Document,int Track,int Key){
        ArgumentNullException.ThrowIfNull(Document);
        var Tracks=Document.Sequence.ScalarTracks;
        if(Split(Tracks[Track].TargetPath) is not {} Place){return [(Track,Key)];}
        var Tick=Tracks[Track].Keys[Key].Tick;
        return [..TracksOf(Document,Place.Role,Place.Item).Select(Index=>(Index,Tracks[Index].Keys.FindIndex(Entry=>Entry.Tick==Tick))).Where(static Found=>Found.Item2>=0)];
    }

    /// <summary>まとめたキーの時刻を変え、並べ直す。その時刻に前からあったキーは置き換える。</summary>
    /// <returns>動かした最初のキーの、新しい番号。</returns>
    public static (int Track,int Key) Move(DccTimelineDocument Document,IReadOnlyList<(int Track,int Key)> Keys,long Tick){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Keys);
        var Tracks=Document.Sequence.ScalarTracks;
        (int,int)? First=null;
        foreach(var (Track,Key) in Keys){
            var Value=Tracks[Track].Keys[Key].Value;
            Tracks[Track].Keys.RemoveAt(Key);
            var Placed=DccTimelineEdits.SetKey(Document.Sequence,Tracks[Track].TargetPath,Tick,Value);
            First??=Placed;
        }
        return First??throw new ArgumentException("動かすキーがありません。",nameof(Keys));
    }

    /// <summary>まとめたキーを消す。キーがなくなっても、役は残す。</summary>
    public static void RemoveKeys(DccTimelineDocument Document,IReadOnlyList<(int Track,int Key)> Keys){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Keys);
        Keep(Document,Of(Document));
        foreach(var (Track,Key) in Keys){Document.Sequence.ScalarTracks[Track].Keys.RemoveAt(Key);}
        Document.Sequence.ScalarTracks.RemoveAll(static Track=>Track.Keys.Count==0);
    }

    /// <summary>1 つの項目のキーをすべて消す。役は残す。</summary>
    /// <returns>消したキーの時刻の数。</returns>
    public static int Clear(DccTimelineDocument Document,string Role,string Item){
        ArgumentNullException.ThrowIfNull(Document);
        Keep(Document,Of(Document));
        if(Item==ClipItem){return Document.Sequence.Notifies.RemoveAll(Notify=>Notify.Name==DccTimelineRuntime.ClipPrefix+Role);}
        DccScalarTrack[] Gone=[..TracksOf(Document,Role,Item).Select(Index=>Document.Sequence.ScalarTracks[Index])];
        foreach(var Track in Gone){Document.Sequence.ScalarTracks.Remove(Track);}
        return Gone.SelectMany(static Track=>Track.Keys.Select(static Key=>Key.Tick)).Distinct().Count();
    }

    public static string LabelOf(string Item){
        var Known=AllItems.FirstOrDefault(Entry=>Entry.Item==Item);
        return Known.Label??Item;
    }

    /// <summary>「扉.Position.U」を、役「扉」、項目「Position」、軸の番号に分ける。顔の項目は、物ではなく役の項目として扱う。</summary>
    private static (string Role,string Item,int Axis)? Split(string TargetPath){
        if(!DccTimelineRuntime.TryParse(TargetPath,out var Node,out var Item,out var Axis)){return null;}
        var Last=TargetPath.LastIndexOf('.');
        if(DccTimelineRuntime.FaceOf(TargetPath[(Last+1)..])!=null){return (TargetPath[..Last],TargetPath[(Last+1)..],0);}
        return (Node,Item,Axis);
    }

    private static IEnumerable<int> TracksOf(DccTimelineDocument Document,string Role,string Item)=>Document.Sequence.ScalarTracks
        .Select(static (Track,Index)=>(Place:Split(Track.TargetPath),Index)).Where(Entry=>Entry.Place is {} Place&&Place.Role==Role&&Place.Item==Item)
        .OrderBy(static Entry=>Entry.Place!.Value.Axis).Select(static Entry=>Entry.Index);

    private static readonly (string Item,string Label)[] AllItems=[
        ..DccTimelineRuntime.Items.Select(static Item=>(Item.Id,Item.Label)),
        ..DccTimelineRuntime.Faces.Select(static Face=>(Face.Item,Face.Target)),
        (ClipItem,"動きのファイル"),
    ];

    private static bool CanMove(JsonObject Root,JsonObject Node,string Role,string Item,string? PlayerId){
        if(Node.ContainsKey("scene")||!SceneEditing.HasTransform(Node)){return false;}
        if(Item==ClipItem){return SceneEditing.ReadSequenceClip(Node)!=null;}
        if(DccTimelineRuntime.FaceOf(Item) is {} Face){return SceneEditing.FindSequenceTarget(Root,Role+"/"+Face,PlayerId) is {} Part&&SceneEditing.ReadSequenceValue(Part,"Morph")!=null;}
        return SceneEditing.ReadSequenceValue(Node,Item)!=null;
    }

    private static string NoteOf(JsonObject? Root,JsonObject? Node,string Role,SceneSequenceRole? Known){
        if(Root==null){return "";}
        if(Known is {Target:""}){return "相手が決まっていません";}
        if(Node==null){return "シーンにありません";}
        if(Node.ContainsKey("scene")){return "別のシーンを置いた物なので、動きません";}
        var Name=(string?)Node["name"]??"";
        if(Name==Role){return "";}
        return Name;
    }

    /// <summary>古いファイルでキーから分かった役も、役の一覧に書き写す。</summary>
    internal static void Keep(DccTimelineDocument Document,IReadOnlyList<string> Names){
        foreach(var Name in Names){
            if(!Document.Roles.Any(Role=>Role.Name==Name)){Document.Roles.Add(new(){Name=Name});}
        }
    }
}
