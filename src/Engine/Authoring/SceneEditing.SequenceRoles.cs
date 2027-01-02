using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Behaviour;

namespace AIGameEngine.Authoring;

/// <summary>置いた演出での、1 つの役。</summary>
/// <param name="Id">役を書いてある、演出の子の ID。</param>
/// <param name="Target">相手の目印。だれもやらないなら空。</param>
/// <param name="FromStart">始まった時の姿から動かすか。</param>
/// <param name="ActorId">今のシーンでの相手。いなければ null。</param>
public sealed record SceneSequenceRole(string Id,string Role,string Target,bool FromStart,string? ActorId);

/// <summary>置いた演出の下に、役の相手を書く。相手の選び方は、ゲームの <see cref="SequenceRole"/> と同じ。</summary>
public static partial class SceneEditing{
    private const string SequenceRoleType="AIGameEngine.Runtime.Behaviour.SequenceRole";

    /// <summary>置いた演出の下に書いてある役。古い置き方で、役の子がなければ空。</summary>
    public static IReadOnlyList<SceneSequenceRole> SequenceRolesOf(string SceneText,string PlayerId){
        var Root=Parse(new("",SceneText,""))["root"]!.AsObject();
        if(SequencePlayer(Root,PlayerId) is not {} Player){return [];}
        return RolesOf(Root,Player);
    }

    /// <summary>アウトライナーに出す、役の子の ID と「役 → 相手の名前」。</summary>
    public static IReadOnlyDictionary<string,string> SequenceRoleLabels(string SceneText){
        var Root=Parse(new("",SceneText,""))["root"]!.AsObject();
        var Result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Player in Walk(Root).Select(static Entry=>Entry.Node).Where(IsSequencePlayer)){
            foreach(var Node in RoleNodes(Player)){
                var Members=MembersOf(Node,SequenceRoleType)!;
                var Actor=ActorOf(Root,Player,(string?)Members["Target"]??"");
                var Name="（決まっていません）";
                if(Actor!=null){Name=(string?)Actor["name"]??"";}
                Result[(string)Node["id"]!]=$"{(string?)Members["Role"]} → {Name}";
            }
        }
        return Result;
    }

    internal static List<SceneSequenceRole> RolesOf(JsonObject Root,JsonObject Player)=>[..RoleNodes(Player).Select(Node=>{
        var Members=MembersOf(Node,SequenceRoleType)!;
        var Target=(string?)Members["Target"]??"";
        return new SceneSequenceRole((string)Node["id"]!,(string?)Members["Role"]??"",Target,(string?)Members["From"]==nameof(SequenceFrom.Start),(string?)ActorOf(Root,Player,Target)?["id"]);
    })];

    /// <summary>演出を置いた物。ID がないか、演出でなければ null。</summary>
    internal static JsonObject? SequencePlayer(JsonObject Root,string? PlayerId){
        if(PlayerId==null){return null;}
        return Walk(Root).Select(static Entry=>Entry.Node).FirstOrDefault(Node=>(string?)Node["id"]==PlayerId&&IsSequencePlayer(Node));
    }

    /// <summary>その演出での、時間割の名前が指す物。役の子があればその相手、なければ名前で探す。</summary>
    internal static JsonObject? FindSequenceTarget(JsonObject Root,string Name,string? PlayerId)=>FindSequenceTarget(Root,Name,SequencePlayer(Root,PlayerId));

    private static JsonObject? FindSequenceTarget(JsonObject Root,string Name,JsonObject? Player){
        if(Player==null){return FindSequenceTarget(Root,Name);}
        if(RoleNode(Player,Name) is {} Role){return ActorOf(Root,Player,(string?)MembersOf(Role,SequenceRoleType)!["Target"]??"");}
        var Slash=Name.LastIndexOf('/');
        if(Slash>0&&RoleNode(Player,Name[..Slash])!=null){
            if(FindSequenceTarget(Root,Name[..Slash],Player) is not {} Owner){return null;}
            return FindSequencePart(Owner,Name[(Slash+1)..]);
        }
        return FindSequenceTarget(Root,Name);
    }

    internal static bool IsRoleNode(JsonObject Node)=>MembersOf(Node,SequenceRoleType)!=null;
    private static IEnumerable<JsonObject> RoleNodes(JsonObject Player)=>(Player["children"] as JsonArray??[]).OfType<JsonObject>().Where(IsRoleNode);
    private static JsonObject? RoleNode(JsonObject Player,string Role)=>RoleNodes(Player).FirstOrDefault(Node=>(string?)MembersOf(Node,SequenceRoleType)!["Role"]==Role);

    /// <summary>目印の付いた物のうち、演出に一番近い枝にいる物。同じ近さなら、先に書いてある物。</summary>
    private static JsonObject? ActorOf(JsonObject Root,JsonObject Player,string Target){
        if(Target.Length==0){return null;}
        JsonObject? Found=null;
        var Near=int.MaxValue;
        foreach(var (Node,_) in Walk(Root)){
            if(SequenceMarkOf(Node)!=Target){continue;}
            var Steps=StepsTo(Player,Node);
            if(Found==null||Steps<Near){(Found,Near)=(Node,Steps);}
        }
        return Found;
    }

    private static int StepsTo(JsonObject From,JsonObject To){
        var Steps=0;
        for(JsonNode? Above=From;Above!=null;Above=Above.Parent?.Parent,Steps++){
            for(JsonNode? Below=To;Below!=null;Below=Below.Parent?.Parent){
                if(ReferenceEquals(Above,Below)){return Steps;}
            }
        }
        return int.MaxValue;
    }

    /// <summary>演出から見て、その物だけを指せる目印。今の目印で足りればそのまま使い、足りなければ付ける。</summary>
    private static string MarkActor(JsonObject Root,JsonObject Player,JsonObject Node,string Name){
        if(SequenceMarkOf(Node) is {} Old&&ReferenceEquals(ActorOf(Root,Player,Old),Node)){return Old;}
        HashSet<string> Used=[..Walk(Root).Select(static Entry=>SequenceMarkOf(Entry.Node)).OfType<string>()];
        var Free=Name;
        for(var Number=2;Used.Contains(Free);Number++){Free=$"{Name} {Number}";}
        SetMembers(Node,SequenceTargetType,new(){["Name"]=Free},new());
        return Free;
    }

    /// <summary>役の相手を書く。子がなければ足す。</summary>
    /// <param name="FromStart">始まった時の姿から動かすか。null なら今のまま。</param>
    private static void WriteRole(JsonObject Player,string Role,string Target,bool? FromStart=null){
        if(RoleNode(Player,Role) is not {} Node){
            Node=NewNode(Role);
            // 役は場所を持たない。
            Node["components"]=new JsonArray(Component(SequenceRoleType,new(){["Role"]=Role}));
            ChildrenOf(Player).Add((JsonNode)Node);
        }
        var Members=MembersOf(Node,SequenceRoleType)!;
        Members["Target"]=Target;
        if(FromStart==true){Members["From"]=nameof(SequenceFrom.Start);}
        else if(FromStart==false){Members.Remove("From");}
    }

    /// <summary>置いた演出の役を、その物にする。物に目印がなければ付ける。</summary>
    /// <param name="Parts">「役/中の物」の形の役。相手の中の同じ名前の物に替える。</param>
    /// <param name="Lost">相手の中に見つからなかった役。</param>
    internal static string CastSequenceRole(Document Doc,string PlayerId,string Role,string NodeId,bool? FromStart,IReadOnlyList<string> Parts,out IReadOnlyList<string> Lost){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var (Player,Node)=(SequencePlayer(Root,PlayerId)!,Find(Scene,NodeId));
        WriteRole(Player,Role,MarkActor(Root,Player,Node,Role),FromStart);
        var Missing=new List<string>();
        foreach(var Part in Parts){
            var Target="";
            if(FindSequencePart(Node,Part[(Role.Length+1)..]) is {} Inside){Target=MarkActor(Root,Player,Inside,Part);}
            else{Missing.Add(Part);}
            WriteRole(Player,Part,Target);
        }
        Lost=Missing;
        return Format(Scene);
    }

    /// <summary>役の相手を外すか、基準を替える。</summary>
    internal static string ChangeSequenceRole(Document Doc,string PlayerId,string Role,bool Releases,bool? FromStart){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Player=SequencePlayer(Root,PlayerId)??throw new InvalidOperationException("その演出は、開いているシーンにありません。");
        var Target="";
        if(!Releases){
            // 名前で探している古い置き方は、ここで相手を書く。
            var Node=FindSequenceTarget(Root,Role,Player)??throw new InvalidOperationException($"役「{Role}」の相手が決まっていません。先に、アウトライナーから役の行へ物を落としてください。");
            Target=MarkActor(Root,Player,Node,Role);
        }
        WriteRole(Player,Role,Target,FromStart);
        foreach(var Part in RoleNodes(Player).Select(static Node=>(string?)MembersOf(Node,SequenceRoleType)!["Role"]).OfType<string>().Where(Name=>Releases&&Name.StartsWith(Role+"/",StringComparison.Ordinal)).ToArray()){WriteRole(Player,Part,"");}
        return Format(Scene);
    }

    /// <summary>置いた演出の役を、時間割の役とそろえる。相手が書いてある役は変えず、ない役は今まで動いていた物を相手にする。</summary>
    private static void PlaceRoles(JsonObject Root,JsonObject Player,SceneSequencePlan Plan,IReadOnlyCollection<string> Roles,List<string> Notes){
        var WasOld=!RoleNodes(Player).Any();
        var Added=false;
        foreach(var Name in Roles){
            var Moves=Plan.Targets.Contains(Name,StringComparer.Ordinal);
            if(RoleNode(Player,Name) is {} Known){
                var Target=(string?)MembersOf(Known,SequenceRoleType)!["Target"]??"";
                if(!Moves||ActorOf(Root,Player,Target)!=null){continue;}
                if(Target.Length==0){Notes.Add($"「{Name}」の相手が決まっていないため、動きません");}
                else{Notes.Add($"「{Name}」の相手「{Target}」がシーンにないため、動きません");}
                continue;
            }
            if(FindSequenceTarget(Root,Name,Player) is not {} Node){
                if(Moves){Notes.Add($"「{Name}」がシーンにないため、動きません");}
                continue;
            }
            if(Node.ContainsKey("scene")){
                if(Moves){Notes.Add($"「{Name}」は別のシーンを置いた物なので、動きません。そのシーンの中の物に SequenceTarget を付けてください");}
                continue;
            }
            if(Walk(Root).Count(Entry=>SequenceMarkOf(Entry.Node)==Name)>1){
                Notes.Add($"同じ目印「{Name}」の物がいくつもあり、いっしょに動きます。1 つだけにするときは、その物を行に落としてください");
                continue;
            }
            WriteRole(Player,Name,MarkActor(Root,Player,Node,Name));
            Added=true;
        }
        if(WasOld&&Added&&Plan.WasPlaced){Notes.Add("前の形の演出に、役の相手を書き足しました。動きは変わりません");}
        foreach(var (Other,_) in Walk(Root).ToArray()){
            if((string?)MembersOf(Other,SequenceType)?["Asset"]!=Plan.AssetPath){continue;}
            // 名前だけで動かす古い置き方には、手を付けない。
            if(!ReferenceEquals(Other,Player)&&RoleNodes(Other).Any()){
                string[] New=[..Roles.Where(Name=>RoleNode(Other,Name)==null)];
                foreach(var Name in New){WriteRole(Other,Name,"");}
                if(New.Length>0){Notes.Add($"同じ時間割の別の演出「{(string?)Other["name"]}」では、「{string.Join("」「",New)}」の相手がまだ決まっていません");}
            }
            foreach(var Gone in RoleNodes(Other).Where(Node=>!Roles.Contains((string?)MembersOf(Node,SequenceRoleType)!["Role"]??"",StringComparer.Ordinal)).ToArray()){ChildrenOf(Other).Remove(Gone);}
        }
    }

    // ---- 始まりの姿 ----

    /// <summary>シーンに書いてある、親から見た姿。</summary>
    internal static SequencePose SequencePoseOf(JsonObject Node)=>new(
        Exact(ReadSequenceValue(Node,"Position")!),TurnOf(ReadSequenceValue(Node,"Rotation")!),Exact(ReadSequenceValue(Node,"Scale")!));

    internal static Logical.Vector3 Exact(IReadOnlyList<double> Value)=>new(Exact(Value[0]),Exact(Value[1]),Exact(Value[2]));
    private static LogicalScalar Exact(double Value)=>LogicalScalar.ParseInvariant(Math.Round((decimal)Value,9).ToString(CultureInfo.InvariantCulture));

    /// <param name="Degrees">R、U、F の角度。</param>
    internal static LogicalQuaternion TurnOf(IReadOnlyList<double> Degrees){
        if(!SequenceAsset.TryTurn(Exact([..Degrees.Select(static Angle=>Angle/360)]),out var Turn)){throw new InvalidDataException("向きを計算できません。");}
        return Turn;
    }

    /// <returns>R、U、F の角度（度）。</returns>
    internal static double[] DegreesOf(LogicalQuaternion Turn){
        Turn.TryToSingle(out var Single);
        return [..RotationValue.Read(new JsonObject{["R"]=Single.X,["U"]=Single.Y,["F"]=Single.Z,["W"]=Single.W}).Select(static Axis=>double.Parse(Axis,CultureInfo.InvariantCulture)*360).Select(Rounded4)];
    }

    /// <summary>見えている値を、手本の値に戻す。<see cref="FromStart"/> の逆。</summary>
    internal static double[] ToSequenceModel(in SequencePose Start,in SequencePose Model,string Item,double[] Seen){
        if(Item=="Position"&&SequencePlacement.TryMove(Model,Start,Exact(Seen),out var Place)){return Numbers(Place);}
        if(Item=="Rotation"&&SequencePlacement.TryTurn(Model,Start,TurnOf(Seen),out var Turn)){return DegreesOf(Turn);}
        if(Item=="Scale"){return Numbers(SequencePlacement.Shrink(Start.Scale,Model.Scale,Exact(Seen)));}
        return Seen;
    }

    internal static double[] PoseValue(in SequencePose Pose,string Item){
        if(Item=="Position"){return Numbers(Pose.Position);}
        if(Item=="Rotation"){return DegreesOf(Pose.Rotation);}
        return Numbers(Pose.Scale);
    }

    private static double[] Numbers(Logical.Vector3 Value){
        Value.TryToSingle(out var Single);
        return [Rounded4(Single.X),Rounded4(Single.Y),Rounded4(Single.Z)];
    }
    /// <summary>画面に出す桁に丸める。0 を足して、-0 を 0 にする。</summary>
    private static double Rounded4(double Value)=>Math.Round(Value,4)+0.0;

    /// <summary>始まりの姿からの変化に直した値。</summary>
    private static SequenceValue FromStart(SequenceAsset Sequence,string Name,in SequencePose Start,SequenceProperty Property,SequenceValue Value){
        var Model=Sequence.OpeningOf(Name,Start);
        switch(Property){
            case SequenceProperty.Position when SequencePlacement.TryMove(Start,Model,Value.Number,out var Place):return new(Place,null);
            case SequenceProperty.Scale:return new(SequencePlacement.Grow(Start.Scale,Model.Scale,Value.Number),null);
            case SequenceProperty.Rotation when SequenceAsset.TryTurn(Value.Number,out var Turn)&&SequencePlacement.TryTurn(Start,Model,Turn,out Turn):
                return new(Exact([..DegreesOf(Turn).Select(static Angle=>Angle/360)]),null);
            default:return Value;
        }
    }
}
