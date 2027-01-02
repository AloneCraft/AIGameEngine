using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// 時間割（LevelSequence）を表（<c>Assets/時間割の表.json</c>）に直す。時刻は秒、値は UE の単位のまま。
/// 時間割が生み出す物は、始めからマップの直下に置く。名前は「流す物/時間割/番号」。流すまでは、互換の層が隠す。
/// </summary>
internal sealed partial class Sequences(Source Source){
    [GeneratedRegex(@"\(ID=([0-9A-F]{32}),(?:Locator=\(uobj://(\w+)\?payload0=([^)&]*)[^)]*\)|(CustomBinding)=)")]private static partial Regex Bindings();
    [GeneratedRegex(@"^(Inclusive|Exclusive|Open):(-?\d+):(Inclusive|Exclusive|Open):(-?\d+)$")]private static partial Regex Range();
    /// <summary>1 秒の刻みの数。どの時間割も同じ。</summary>
    internal const double Ticks=24000;
    private readonly JsonObject Table=[];
    /// <summary>今読んでいる時間割。</summary>
    private UnrealObject? Asset;
    private readonly Dictionary<string,Dictionary<string,UnrealObject>> Templates=new(StringComparer.Ordinal);
    /// <summary>時間割が使う素材（動き、音、材質）。</summary>
    internal HashSet<string> Used{get;}=new(StringComparer.Ordinal);
    internal int Count=>this.Table.Count;
    internal static string? AssetOf(UnrealObject? Actor){
        if(UnrealText.Reference(Actor?.Get("LevelSequenceAsset")) is not {} Path){return null;}
        return UnrealImport.Source.Package(Path);
    }
    /// <summary>時間割と、その中の時間割が生み出す物。鍵は「時間割の場所の末尾/番号」。</summary>
    internal IEnumerable<(string Key,UnrealObject Template)> Spawned(string Package){
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        var Waiting=new Stack<string>([Package]);
        while(Waiting.TryPop(out var Now)){
            if(!Seen.Add(Now)){continue;}
            this.Read(Now);
            if(!this.Templates.TryGetValue(Now,out var Known)){continue;}
            foreach(var (Id,Template) in Known){yield return (Id,Template);}
            foreach(var Track in (JsonArray)this.Table[Now]!["線"]!){
                if((string)Track!["種"]!!="中の時間割"){continue;}
                foreach(var Section in (JsonArray)Track["区間"]!){
                    if((string?)Section!["素材"] is {} Inner){Waiting.Push(Inner);}
                }
            }
        }
    }
    /// <summary>生み出す物を、マップの物と同じ形の行にする。</summary>
    internal static JsonElement Row(string Name,UnrealObject Template){
        var Components=new JsonArray();
        var RootName=UnrealImport.Sequences.Last(Template.Get("RootComponent"));
        var Root=Template.Children.Find(Child=>Child.Name==RootName);
        var World=PlaceOf(Root);
        foreach(var Child in Template.Children){
            if(!Child.Class.EndsWith("Component",StringComparison.Ordinal)){continue;}
            var Item=new JsonObject{["name"]=Child.Name,["class"]=Child.Class,["world"]=World.DeepClone(),["visible"]=true};
            if(Child.Name!=RootName){Item["parent"]=RootName;}else{Item["parent"]=null;}
            if(UnrealText.Reference(Child.Get("StaticMesh")??Child.Get("SkeletalMesh")) is {} Mesh){
                (Item["mesh"],Item["collision"])=(Mesh,"NO_COLLISION");
                Item["materials"]=new JsonArray([.. Child.Properties.Where(static Property=>Property.Key.StartsWith("OverrideMaterials(",StringComparison.Ordinal)).Select(static Property=>(JsonNode?)UnrealText.Reference(Property.Value))]);
            }
            if(Child.Class.EndsWith("LightComponent",StringComparison.Ordinal)){
                Item["light"]=new JsonObject{["intensity"]=UnrealText.Number(Child.Get("Intensity"),8),["color"]=new JsonArray(1.0,1.0,1.0),["shadows"]=true,["attenuation_radius"]=UnrealText.Number(Child.Get("AttenuationRadius"),1000),
                    ["source_radius"]=0.0,["intensity_units"]="<LightUnits."+(Child.Get("IntensityUnits")??"Unitless").ToUpperInvariant()+">",["temperature"]=6500.0,["use_temperature"]=false};
            }
            if(Child.Class.EndsWith("TextRenderComponent",StringComparison.Ordinal)){
                Item["text"]=new JsonObject{["value"]="0",["size"]=UnrealText.Number(Child.Get("WorldSize"),26),["color"]=new JsonArray(1.0,1.0,1.0,1.0)};
            }
            Components.Add(Item);
        }
        var Result=new JsonObject{["name"]=Name,["label"]=Name,["class"]=Template.Class,["world"]=World,["parent"]=null,["components"]=Components};
        return JsonDocument.Parse(Result.ToJsonString()).RootElement;
    }
    private static JsonObject PlaceOf(UnrealObject? Part){
        var (Location,Rotation,Scale)=(UnrealText.Struct(Part?.Get("RelativeLocation")),UnrealText.Struct(Part?.Get("RelativeRotation")),UnrealText.Struct(Part?.Get("RelativeScale3D")));
        double Half(string Name)=>UnrealText.Number(Rotation.GetValueOrDefault(Name),0)*Math.PI/360;
        var (Sp,Cp)=Math.SinCos(Half("Pitch"));
        var (Sy,Cy)=Math.SinCos(Half("Yaw"));
        var (Sr,Cr)=Math.SinCos(Half("Roll"));
        return new(){
            ["location"]=new JsonArray(UnrealText.Number(Location.GetValueOrDefault("X"),0),UnrealText.Number(Location.GetValueOrDefault("Y"),0),UnrealText.Number(Location.GetValueOrDefault("Z"),0)),
            ["rotation"]=new JsonArray(Cr*Sp*Sy-Sr*Cp*Cy,-Cr*Sp*Cy-Sr*Cp*Sy,Cr*Cp*Sy-Sr*Sp*Cy,Cr*Cp*Cy+Sr*Sp*Sy),
            ["scale"]=new JsonArray(UnrealText.Number(Scale.GetValueOrDefault("X"),1),UnrealText.Number(Scale.GetValueOrDefault("Y"),1),UnrealText.Number(Scale.GetValueOrDefault("Z"),1)),
        };
    }
    internal void Write(IEnumerable<string> Packages){
        foreach(var Package in Packages){
            if(Code.Conversion.ClassOf(Source.File(Package,".t3d")).EndsWith(".LevelSequence",StringComparison.Ordinal)){this.Read(Package);}
        }
        UnrealImport.Source.Write(Source.AssetFile("Assets/時間割の表.json"),this.Table);
    }
    private static string Last(string? Reference){
        var Text=UnrealText.Reference(Reference)??UnrealText.Unquote(Reference??"");
        return Text[(Text.LastIndexOfAny([':','.','/'])+1)..];
    }
    private static UnrealObject? Child(UnrealObject Holder,string? Reference){
        var Name=Last(Reference);
        return Holder.Children.Find(Item=>Item.Name==Name);
    }
    private static IEnumerable<string> List(UnrealObject Item,string Name)=>Item.Properties.Where(Property=>Property.Key.StartsWith(Name+"(",StringComparison.Ordinal)).Select(static Property=>Property.Value);
    private static double Seconds(string? Ticks_)=>Math.Round(UnrealText.Number(Ticks_,0)/Ticks,6);
    private void Read(string Package){
        if(this.Table.ContainsKey(Package)){return;}
        var File_=Source.File(Package,".t3d");
        if(!File.Exists(File_)){return;}
        var Asset=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
        this.Asset=Asset;
        if(Child(Asset,Asset.Get("MovieScene")) is not {} Scene){return;}
        var Result=new JsonObject();
        this.Table[Package]=Result;
        var Span=Limits(Scene.Get("PlaybackRange"));
        (Result["始め"],Result["終わり"])=(Span.From??0,Span.To??0);
        var Rate=UnrealText.Struct(Scene.Get("DisplayRate")??"");
        Result["コマ"]=UnrealText.Number(Rate.GetValueOrDefault("Numerator"),30)/UnrealText.Number(Rate.GetValueOrDefault("Denominator"),1);
        // 相手。
        var Targets=new JsonObject();
        var Parents=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Row in List(Scene,"Possessables").Select(UnrealText.Struct)){
            if(Row.TryGetValue("ParentGuid",out var Parent)){Parents[Row["Guid"]]=Parent;}
        }
        var Templates_=new Dictionary<string,UnrealObject>(StringComparer.Ordinal);
        foreach(var (Index,Match) in Bindings().Matches(Asset.Get("BindingReferences")??"").Index()){
            var Id=Match.Groups[1].Value;
            var Target=new JsonObject();
            var Path=Uri.UnescapeDataString(Match.Groups[3].Value);
            if(Match.Groups[2].Value=="actor"){Target["物"]=Path[(Path.LastIndexOf("PersistentLevel.",StringComparison.Ordinal)+16)..];}else if(Match.Groups[2].Value=="subobj"){Target["部品"]=Path;}else{
                // 生み出す物。型の決まった物でも、マップの物を生み出す設定でも、元の形は同じ所に入っている。
                var Name=Regex.Match((Asset.Get("BindingReferences")??"")[Match.Index..],@"CustomBinding=""[^']*'([^']*)'").Groups[1].Value;
                Name=Name[(Name.LastIndexOf('.')+1)..];
                var Binding=Scene.Children.Find(Item=>Item.Name==Name);
                // 編集画面では代わりの物を見せ、実行中は図が相手を選ぶ設定。
                var Choice=Regex.Match(Binding?.Get("DynamicBinding")??"",@"WeakEndpoint=""[^']*'[^']*\.([^'.]+)\.[^'.]+'").Groups[1].Value;
                if(Choice.Length>0){Target["選ぶ"]=Choice;}
                if(Binding?.Class.StartsWith("/Game/",StringComparison.Ordinal)==true){Target["選ぶ型"]=UnrealImport.Source.Package(Binding.Class);}
                if(Target.Count==0){
                    if(Binding?.Get("PreviewSpawnable") is {} Preview){Binding=Child(Scene,Preview);}
                    if(Binding?.Get("ActorTemplate") is not {} Template||Child(Scene,Template) is not {} Object){
                        Source.Miss(T("時間割：元の形が無い、生み出す物","Sequences: spawnables without a source template","Secuencias: objetos generables sin plantilla de origen","序列：没有原始模板的生成对象","시퀀스: 원본 템플릿이 없는 스폰 대상"));
                        continue;
                    }
                    var Key=Package[(Package.LastIndexOf('/')+1)..]+"/"+Id[..8];
                    Target["生む"]=Key;
                    Templates_[Key]=Object;
                }
            }
            if(Parents.TryGetValue(Id,out var Holder)){Target["親"]=Holder;}
            if(Targets[Id] is JsonObject Before){
                // 1 つの相手に、いくつもの物が付くことがある（MultiBinding）。
                var More=(JsonArray?)Before["ほか"]??[];
                More.Add(Target);
                Before["ほか"]=More;
            }else{Targets[Id]=Target;}
        }
        this.Templates[Package]=Templates_;
        Result["相手"]=Targets;
        // 線。
        var Tracks=new JsonArray();
        Result["線"]=Tracks;
        foreach(var Reference in List(Scene,"Tracks").Append(Scene.Get("CameraCutTrack"))){
            if(Reference is not null&&Child(Scene,Reference) is {} Track){this.Track(Scene,Track,null,Tracks);}
        }
        foreach(var Row in List(Scene,"ObjectBindings").Select(UnrealText.Struct)){
            foreach(var Reference in UnrealText.Struct(Row.GetValueOrDefault("Tracks")).Values){
                if(Child(Scene,Reference) is {} Track){this.Track(Scene,Track,Row["ObjectGuid"],Tracks);}
            }
        }
    }
    internal static (double? From,double? To) Limits(string? Text){
        var Match=Range().Match(Text??"");
        if(!Match.Success){return (null,null);}
        double? Side(int Kind,int Value){
            if(Match.Groups[Kind].Value=="Open"){return null;}
            return Seconds(Match.Groups[Value].Value);
        }
        return (Side(1,2),Side(3,4));
    }
    private void Track(UnrealObject Scene,UnrealObject Track,string? Target,JsonArray Result){
        // エディターで切ってある線は、ゲーム中も働かない。
        if(UnrealText.Bool(Track.Get("bIsEvalDisabled"),false)){return;}
        var Kind=Track.Class[(Track.Class.LastIndexOf('.')+1)..] switch{
            "MovieScene3DTransformTrack"=>"置き方","MovieSceneFloatTrack"=>"数","MovieSceneColorTrack"=>"色","MovieSceneVisibilityTrack"=>"見え","MovieSceneSkeletalAnimationTrack"=>"動き","MovieSceneSpawnTrack"=>"生む",
            "MovieSceneCameraCutTrack"=>"目","MovieSceneSubTrack" or "MovieSceneCinematicShotTrack"=>"中の時間割","MovieSceneComponentMaterialTrack"=>"材質の値","MovieSceneMaterialParameterCollectionTrack"=>"共有の値",
            "MovieScenePrimitiveMaterialTrack"=>"材質","MovieScene3DAttachTrack"=>"付ける","MovieSceneFadeTrack"=>"幕","MovieSceneAudioTrack"=>"音","MovieSceneEventTrack"=>"出来事","MovieSceneNiagaraSystemTrack"=>"粒子","MovieSceneNiagaraCacheTrack"=>"粒子の録画",
            "MovieSceneNiagaraColorParameterTrack"=>"粒子の色","MovieSceneTimeWarpTrack"=>"時の曲げ","MovieSceneBindingLifetimeTrack"=>"生む","MovieSceneControlRigParameterTrack"=>"操り","MovieSceneCameraShakeTrack"=>"揺れ","TemplateSequenceTrack"=>"型の時間割",_=>"",
        };
        if(Kind.Length==0){
            Source.Miss(T("時間割の線：","Sequence track: ","Pista de secuencia: ","序列轨道：","시퀀스 트랙: ")+Track.Class[(Track.Class.LastIndexOf('.')+1)..]);
            return;
        }
        var Row=new JsonObject{["種"]=Kind};
        if(Target is not null){Row["相手"]=Target;}
        if(UnrealText.Struct(Track.Get("PropertyBinding")).GetValueOrDefault("PropertyName") is {} Property){Row["名"]=UnrealText.Unquote(Property);}
        if(Track.Get("MPC") is {} Shared&&UnrealText.Reference(Shared) is {} Path){Row["素材"]=UnrealImport.Source.Package(Path);}
        if(UnrealText.Struct(Track.Get("Parameter")).GetValueOrDefault("Name") is {} Value){Row["名"]=UnrealText.Unquote(Value);}
        if(Kind is "材質の値" or "材質"){Row["番"]=(int)UnrealText.Number(UnrealText.Struct(Track.Get("MaterialInfo")).GetValueOrDefault("MaterialSlotIndex"),0);}
        if(Kind=="操り"&&Child(Track,Track.Get("ControlRig")) is {} Rig){
            (Row["名"],Row["順"])=(Track.Name,(int)UnrealText.Number(Track.Get("PriorityOrder"),100));
            if(UnrealText.Bool(Rig.Get("bIsAdditive"),false)){Row["足す"]=true;}
            var Class=UnrealImport.Source.Package(Rig.Class);
            if(Rig.Class.EndsWith(".FKControlRig",StringComparison.Ordinal)){Row["式"]=Rig.Get("ApplyMode")??"Replace";}else{Row["素材"]=Class;}
        }
        var Sections=new JsonArray();
        foreach(var Name in List(Track,"Sections").Concat(List(Track,"AnimationSections")).Concat(List(Track,"ConstraintSections")).Concat(List(Track,"AudioSections")).Concat(List(Track,"EventSections")).Concat(List(Track,"CameraShakeSections")).Distinct()){
            if(Child(Track,Name) is {} Section&&UnrealText.Bool(Section.Get("bIsActive"),true)){Sections.Add(this.Section(Kind,Section));}
        }
        if(Sections.Count==0&&Kind=="時の曲げ"){
            foreach(var Section in Track.Children){Sections.Add(this.Section(Kind,Section));}
        }
        // 行ごとの条件（見本では図で書いた条件）。
        foreach(Match Match in Regex.Matches(Track.Get("TrackRowMetadata")??"",@"\((\d+), \(ConditionContainer=\(Condition=""([^""']*)'")){
            var Conditions=(JsonObject?)Row["条件"]??[];
            Conditions[Match.Groups[1].Value]=UnrealImport.Source.Package(Match.Groups[2].Value);
            Row["条件"]=Conditions;
        }
        Row["区間"]=Sections;
        Result.Add(Row);
    }
    /// <summary>曲線 1 本。点が無ければ数 1 つ、点があれば <c>[時,値,入る傾き,出る傾き,種類]</c> の列。値が決まっていなければ null。</summary>
    internal static JsonNode? Curve(string? Text){
        if(Text is null){return null;}
        var Row=UnrealText.Struct(Text);
        var Times=UnrealText.Struct(Row.GetValueOrDefault("Times")).Values.Select(static Item=>Seconds(UnrealText.Struct(Item).GetValueOrDefault("Value"))).ToArray();
        var Values=UnrealText.Struct(Row.GetValueOrDefault("Values")).Values.Select(UnrealText.Struct).ToArray();
        if(Times.Length==0){
            if(!UnrealText.Bool(Row.GetValueOrDefault("bHasDefaultValue"),false)){return null;}
            return Place.Round(UnrealText.Number(Row.GetValueOrDefault("DefaultValue"),0));
        }
        var Result=new JsonArray();
        for(var Index=0;Index<Times.Length;Index++){
            var Tangent=UnrealText.Struct(Values[Index].GetValueOrDefault("Tangent"));
            var Kind=Values[Index].GetValueOrDefault("InterpMode") switch{"RCIM_Constant"=>0,"RCIM_Linear"=>1,_=>2};
            Result.Add(new JsonArray(Times[Index],Place.Round(UnrealText.Number(Values[Index].GetValueOrDefault("Value"),0)),
                Place.Round(UnrealText.Number(Tangent.GetValueOrDefault("ArriveTangent"),0)*Ticks),Place.Round(UnrealText.Number(Tangent.GetValueOrDefault("LeaveTangent"),0)*Ticks),Kind));
        }
        return Result;
    }
    /// <summary>ずっと同じ値の曲線は、数 1 つにする。つまみは数百本あり、多くは動かない。</summary>
    private static JsonNode? Flat(JsonNode? Line){
        if(Line is not JsonArray Points){return Line;}
        var First=Plain(Points[0]![1]);
        foreach(var Point in Points){
            if(Plain(Point![1])!=First||(int)Plain(Point[4])==2&&(Plain(Point[2])!=0||Plain(Point[3])!=0)){return Line;}
        }
        return First;
    }
    /// <summary>整数か真偽の、段のように変わる曲線。</summary>
    private static JsonNode? Steps(string? Text){
        double Whole(string? Item){
            if(Item is not null&&UnrealText.Bool(Item,false)){return 1;}
            return UnrealText.Number(Item,0);
        }
        var Row=UnrealText.Struct(Text);
        var Values=UnrealText.Struct(Row.GetValueOrDefault("Values")).Values.ToArray();
        var Points=new JsonArray([.. UnrealText.Struct(Row.GetValueOrDefault("Times")).Values.Select((Item,Index)=>(JsonNode)new JsonArray(Seconds(UnrealText.Struct(Item).GetValueOrDefault("Value")),Whole(Values.ElementAtOrDefault(Index)),0,0,0))]);
        if(Points.Count==0){return Whole(Row.GetValueOrDefault("DefaultValue"));}
        return Flat(Points);
    }
    /// <summary>入り切りの曲線。<c>[[時,真か],…]</c> か、真か偽。</summary>
    private static JsonNode Switch(string? Text,bool Fallback){
        var Row=UnrealText.Struct(Text);
        var Times=UnrealText.Struct(Row.GetValueOrDefault("Times")).Values.Select(static Item=>Seconds(UnrealText.Struct(Item).GetValueOrDefault("Value"))).ToArray();
        if(Times.Length==0){return UnrealText.Bool(Row.GetValueOrDefault("DefaultValue"),Fallback);}
        var Values=UnrealText.Struct(Row.GetValueOrDefault("Values")).Values.ToArray();
        return new JsonArray([.. Times.Select((Time,Index)=>(JsonNode)new JsonArray(Time,UnrealText.Bool(Values.ElementAtOrDefault(Index),false)))]);
    }
    private static double Plain(JsonNode? Value)=>UnrealText.Number(Value?.ToJsonString(),0);
    /// <summary>時間の曲げ方。値も刻みで書いてあるので、秒に直す。</summary>
    private static JsonNode? Warp(UnrealObject? Holder){
        if(Curve(Holder?.Get("Channel")) is not JsonArray Points){return null;}
        foreach(var Point in Points){
            Point![1]=Math.Round(Plain(Point[1])/Ticks,6);
            (Point[2],Point[3])=(Place.Round(Plain(Point[2])/Ticks),Place.Round(Plain(Point[3])/Ticks));
        }
        return Points;
    }
    private void Rate(JsonObject Row,string? Text){
        if(Text is null){return;}
        var Fixed=Regex.Match(Text,@"PlayRate=(-?[\d.]+)");
        if(Fixed.Success){
            Row["速さ"]=Place.Round(UnrealText.Number(Fixed.Groups[1].Value,1));
            return;
        }
        var Named=Regex.Match(Text,@"'([^']*)'");
        if(Named.Success){
            var Name=Last("\"/Script/A.B'"+Named.Groups[1].Value+"'\"");
            if(this.Asset!.All().FirstOrDefault(Item=>Item.Name==Name&&Item.Get("Channel") is not null) is {} Found&&Warp(Found) is {} Points){Row["曲げ"]=Points;}
        }
    }
    private JsonObject Section(string Kind,UnrealObject Section){
        var Row=new JsonObject();
        var (From,To)=Limits(Section.Get("SectionRange"));
        if(From is {} Start){Row["始め"]=Start;}
        if(To is {} End){Row["終わり"]=End;}
        var Easing=UnrealText.Struct(Section.Get("Easing"));
        void Ease(string Name,string Side){
            var Length=UnrealText.Number(Easing.GetValueOrDefault("Auto"+Side+"Duration"),0);
            if(UnrealText.Bool(Easing.GetValueOrDefault("bManual"+Side),false)){Length=UnrealText.Number(Easing.GetValueOrDefault("Manual"+Side+"Duration"),0);}
            if(Length>0){Row[Name]=Math.Round(Length/Ticks,6);}
        }
        Ease("入り","EaseIn");
        Ease("出","EaseOut");
        if(UnrealText.Struct(Section.Get("BlendType")).GetValueOrDefault("BlendType") is {} Blend){Row["混ぜ"]=Blend;}
        if(Section.Get("RowIndex") is {} Index){Row["行"]=(int)UnrealText.Number(Index,0);}
        if(Regex.Match(Section.Get("EvalOptions")??"",@"CompletionMode=(\w+)") is {Success:true} Mode){Row["終わり方"]=Mode.Groups[1].Value;}
        void Put(string Name,JsonNode? Value){if(Value is not null){Row[Name]=Value;}}
        void Use(string? Text){
            if(UnrealText.Reference(Text) is not {} Path){return;}
            var Package=UnrealImport.Source.Package(Path);
            Row["素材"]=Package;
            if(Kind is not ("中の時間割" or "型の時間割")){this.Used.Add(Package);}
        }
        // ほかの物への固定。固定の中身は、区間の子にある。
        void Fix(UnrealObject Holder){
            var Fixed=new JsonArray();
            foreach(var Item in List(Holder,"ConstraintsChannels").Select(UnrealText.Struct)){
                if(Child(Section,Item.GetValueOrDefault("ConstraintCopyToSpawn")) is not {} Rule){continue;}
                var (Way,Above,Below)=(Rule.Class[(Rule.Class.LastIndexOf('.')+1)..],Child(Rule,Rule.Get("ParentTRSHandle")),Child(Rule,Rule.Get("ChildTRSHandle")));
                if(Way is not ("TickableParentConstraint" or "TickableLookAtConstraint")||Above is null||Below is null){
                    Source.Miss(T("時間割の固定：","Sequence constraint: ","Restricción de secuencia: ","序列约束：","시퀀스 컨스트레인트: ")+Way);
                    continue;
                }
                var Rig=UnrealText.Unquote(Above.Get("ControlRig")??"").Split('.');
                var Shift=UnrealText.Struct(Rule.Get("OffsetTransform"));
                JsonArray Numbers(string? Text,string Parts,double Empty){
                    var Values=UnrealText.Struct(Text);
                    return new JsonArray([.. Parts.Select(Part=>(JsonNode)UnrealText.Number(Values.GetValueOrDefault(Part.ToString()),Empty))]);
                }
                var Turn=Numbers(Shift.GetValueOrDefault("Rotation"),"XYZW",0);
                if(!Shift.ContainsKey("Rotation")){Turn[3]=1;}
                Fixed.Add(new JsonObject{
                    ["向く"]=Way=="TickableLookAtConstraint",["段"]=Switch(Item.GetValueOrDefault("ActiveChannel"),true),
                    ["つまみ"]=UnrealText.Unquote(Below.Get("ControlName")??""),
                    ["親"]=UnrealText.Struct(Above.Get("ConstraintBindingID")).GetValueOrDefault("Guid")??"",
                    ["親の線"]=Rig.ElementAtOrDefault(Rig.Length-2)??"",["親のつまみ"]=UnrealText.Unquote(Above.Get("ControlName")??""),
                    ["場所"]=Numbers(Shift.GetValueOrDefault("Translation"),"XYZ",0),["向き"]=Turn,["軸"]=Numbers(Rule.Get("Axis"),"XYZ",0),
                });
            }
            if(Fixed.Count>0){Row["固定"]=Fixed;}
        }
        switch(Kind){
            case "置き方":
                var Mask=(int)UnrealText.Number(UnrealText.Struct(Section.Get("TransformMask")).GetValueOrDefault("Mask"),1023);
                string[] Names=["Translation(0)","Translation(1)","Translation(2)","Rotation(0)","Rotation(1)","Rotation(2)","Scale(0)","Scale(1)","Scale(2)"];
                for(var Number=0;Number<9;Number++){
                    if((Mask>>Number&1)!=0){Put(Number.ToString(System.Globalization.CultureInfo.InvariantCulture),Curve(Section.Get(Names[Number])));}
                }
                Put("重さ",Curve(Section.Get("ManualWeight")));
                if(Child(Section,Section.Get("Constraints")) is {} Holder){Fix(Holder);}
                break;
            case "操り":
                var Hidden=UnrealText.Struct(Section.Get("ControlNameMask")).Values.Select(UnrealText.Unquote).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var Knobs=new JsonObject();
                foreach(var (List_,Keys_) in new(string,string[])[]{
                    ("ScalarParameterNamesAndCurves",["ParameterCurve"]),("BoolParameterNamesAndCurves",["ParameterCurve"]),("EnumParameterNamesAndCurves",["ParameterCurve"]),("IntegerParameterNamesAndCurves",["ParameterCurve"]),
                    ("Vector2DParameterNamesAndCurves",["XCurve","YCurve"]),("VectorParameterNamesAndCurves",["XCurve","YCurve","ZCurve"]),
                    ("TransformParameterNamesAndCurves",["Translation[0]","Translation[1]","Translation[2]","Rotation[0]","Rotation[1]","Rotation[2]","Scale[0]","Scale[1]","Scale[2]"]),
                }){
                    var Whole=List_[0] is 'B' or 'E' or 'I';
                    foreach(var Item in List(Section,List_).Select(UnrealText.Struct)){
                        var Name=UnrealText.Unquote(Item.GetValueOrDefault("ParameterName")??"");
                        if(Hidden.Contains(Name)){continue;}
                        Knobs[Name]=new JsonArray([.. Keys_.Select(Key=>{
                            if(Whole){return Steps(Item.GetValueOrDefault(Key));}
                            return Flat(Curve(Item.GetValueOrDefault(Key)));
                        })]);
                    }
                }
                Row["つまみ"]=Knobs;
                Put("重さ",Curve(Section.Get("Weight")));
                var Spaces=new JsonObject();
                foreach(var Item in List(Section,"SpaceChannels").Select(UnrealText.Struct)){
                    var Space=UnrealText.Struct(Item.GetValueOrDefault("SpaceCurve"));
                    var Moments=UnrealText.Struct(Space.GetValueOrDefault("KeyTimes")).Values.ToArray();
                    Spaces[UnrealText.Unquote(Item.GetValueOrDefault("ControlName")??"")]=new JsonArray([.. UnrealText.Struct(Space.GetValueOrDefault("KeyValues")).Values.Select((Text,Number)=>{
                        var Key=UnrealText.Struct(Text);
                        var Element=UnrealText.Struct(Key.GetValueOrDefault("ControlRigElement"));
                        var Name="";
                        if(Key.GetValueOrDefault("SpaceType")=="ControlRig"){Name=UnrealText.Unquote(Element.GetValueOrDefault("Type")??"Bone")+":"+UnrealText.Unquote(Element.GetValueOrDefault("Name")??"");}
                        return (JsonNode)new JsonArray(Seconds(UnrealText.Struct(Moments.ElementAtOrDefault(Number)).GetValueOrDefault("Value")),Name);
                    })]);
                }
                if(Spaces.Count>0){Row["場"]=Spaces;}
                Fix(Section);
                break;
            case "数" or "幕":Put("値",Curve(Section.Get("FloatCurve")));break;
            case "色" or "粒子の色":
                foreach(var (Name,Key) in new[]{("R","RedCurve"),("G","GreenCurve"),("B","BlueCurve"),("A","AlphaCurve")}){Put(Name,Curve(Section.Get(Key)));}
                break;
            case "見え" or "生む":Row["値"]=Switch(Section.Get("BoolCurve"),true);break;
            case "動き":
                var Params=UnrealText.Struct(Section.Get("Params"));
                Use(Params.GetValueOrDefault("Animation"));
                Put("重さ",Curve(Params.GetValueOrDefault("Weight")));
                foreach(var (Name,Key) in new[]{("飛ばす始め","StartFrameOffset"),("飛ばす終わり","EndFrameOffset"),("初めの所","FirstLoopStartFrameOffset")}){
                    if(Seconds(UnrealText.Struct(Params.GetValueOrDefault(Key)).GetValueOrDefault("Value")) is not 0 and var Offset){Row[Name]=Offset;}
                }
                if(UnrealText.Bool(Params.GetValueOrDefault("bReverse"),false)){Row["逆"]=true;}
                this.Rate(Row,Params.GetValueOrDefault("PlayRate"));
                break;
            case "粒子の録画":
                var Replay=UnrealText.Struct(Section.Get("Params"));
                foreach(var (Name,Key) in new[]{("飛ばす始め","StartFrameOffset"),("飛ばす終わり","EndFrameOffset"),("初めの所","FirstLoopStartFrameOffset")}){
                    if(Seconds(UnrealText.Struct(Replay.GetValueOrDefault(Key)).GetValueOrDefault("Value")) is not 0 and var Offset){Row[Name]=Offset;}
                }
                if(UnrealText.Bool(Replay.GetValueOrDefault("bReverse"),false)){Row["逆"]=true;}
                if(Replay.GetValueOrDefault("SectionStretchMode") is null or "TimeDilate"){Row["伸ばす"]=true;}
                Row["速さ"]=Place.Round(UnrealText.Number(Replay.GetValueOrDefault("PlayRate"),1));
                if(Child(Section,Replay.GetValueOrDefault("SimCache")) is not {} Cache){
                    Source.Miss(T("時間割の、録画の無い粒子","Particles in sequences without a recorded cache","Partículas de secuencias sin caché grabada","序列中没有录制缓存的粒子","녹화 캐시가 없는 시퀀스 파티클"));
                    break;
                }
                (Row["録画の始め"],Row["録画の長さ"])=(Place.Round(UnrealText.Number(Cache.Get("StartSeconds"),0)),Place.Round(UnrealText.Number(Cache.Get("DurationSeconds"),0)));
                break;
            case "揺れ":
                var Shake=UnrealText.Struct(Section.Get("ShakeData"));
                Use(Shake.GetValueOrDefault("ShakeClass"));
                Row["速さ"]=Place.Round(UnrealText.Number(Shake.GetValueOrDefault("PlayScale"),1));
                break;
            case "型の時間割":
                // 中の時間割と違い、中で生み出す物の代わりに、この線の相手を動かす。
                Use(Section.Get("SubSequence"));
                if((string?)Row["素材"] is {} Inner){
                    var Outer=this.Asset;
                    this.Read(Inner);
                    this.Asset=Outer;
                }
                break;
            case "目":
                Row["相手"]=UnrealText.Struct(Section.Get("CameraBindingID")).GetValueOrDefault("Guid")??"";
                break;
            case "中の時間割":
                Use(Section.Get("SubSequence"));
                var Parameters=UnrealText.Struct(Section.Get("Parameters"));
                Row["強さ"]=(int)UnrealText.Number(Parameters.GetValueOrDefault("HierarchicalBias"),100);
                if(Seconds(UnrealText.Struct(Parameters.GetValueOrDefault("StartFrameOffset")).GetValueOrDefault("Value")) is not 0 and var Skip){Row["飛ばす始め"]=Skip;}
                this.Rate(Row,Parameters.GetValueOrDefault("TimeScale"));
                if(Section.Get("OriginOverrideMask") is {} Override){
                    var Bits=(int)UnrealText.Number(UnrealText.Struct(Override).GetValueOrDefault("Mask"),0);
                    string[] Origins=["Translation(0)","Translation(1)","Translation(2)","Rotation(0)","Rotation(1)","Rotation(2)"];
                    for(var Number=0;Number<6;Number++){
                        if((Bits>>Number&1)!=0){Put("元"+Number,Curve(Section.Get(Origins[Number])));}
                    }
                }
                break;
            case "材質の値" or "共有の値":
                var Values=new JsonObject();
                foreach(var Item in List(Section,"ScalarParameterNamesAndCurves").Concat(List(Section,"ScalarParameterInfosAndCurves")).Select(UnrealText.Struct)){
                    var Name=Item.GetValueOrDefault("ParameterName")??UnrealText.Struct(Item.GetValueOrDefault("ParameterInfo")).GetValueOrDefault("Name")??"";
                    if(Curve(Item.GetValueOrDefault("ParameterCurve")) is {} Points){Values[UnrealText.Unquote(Name)]=new JsonArray(Points);}
                }
                foreach(var Item in List(Section,"ColorParameterNamesAndCurves").Concat(List(Section,"ColorParameterInfosAndCurves")).Select(UnrealText.Struct)){
                    var Name=Item.GetValueOrDefault("ParameterName")??UnrealText.Struct(Item.GetValueOrDefault("ParameterInfo")).GetValueOrDefault("Name")??"";
                    Values[UnrealText.Unquote(Name)]=new JsonArray(Curve(Item.GetValueOrDefault("RedCurve")),Curve(Item.GetValueOrDefault("GreenCurve")),Curve(Item.GetValueOrDefault("BlueCurve")),Curve(Item.GetValueOrDefault("AlphaCurve")));
                }
                Row["値"]=Values;
                break;
            case "材質":
                var Channel=UnrealText.Struct(Section.Get("MaterialChannel"));
                string? Pointed(string? Text){
                    if(UnrealText.Reference(UnrealText.Struct(Text).GetValueOrDefault("HardPtr")) is not {} Path){return null;}
                    this.Used.Add(UnrealImport.Source.Package(Path));
                    return UnrealImport.Source.Package(Path);
                }
                var Changes=new JsonArray();
                var Whens=UnrealText.Struct(Channel.GetValueOrDefault("Times")).Values.ToArray();
                var Whats=UnrealText.Struct(Channel.GetValueOrDefault("Values")).Values.ToArray();
                for(var Number=0;Number<Whens.Length;Number++){Changes.Add(new JsonArray(Seconds(UnrealText.Struct(Whens[Number]).GetValueOrDefault("Value")),Pointed(Whats.ElementAtOrDefault(Number))));}
                if(Changes.Count==0&&Pointed(Channel.GetValueOrDefault("DefaultValue")) is {} Only){Changes.Add(new JsonArray(-1e6,Only));}
                Row["値"]=Changes;
                break;
            case "付ける":
                Row["相手"]=UnrealText.Struct(Section.Get("ConstraintBindingID")).GetValueOrDefault("Guid")??"";
                foreach(var (Name,Key) in new[]{("骨","AttachSocketName"),("部品","AttachComponentName"),("場所","AttachmentLocationRule"),("向き","AttachmentRotationRule"),("大きさ","AttachmentScaleRule")}){
                    if(Section.Get(Key) is {} Text){Row[Name]=UnrealText.Unquote(Text);}
                }
                break;
            case "音":
                Use(Section.Get("Sound"));
                if(Seconds(UnrealText.Struct(Section.Get("StartFrameOffset")).GetValueOrDefault("Value")) is not 0 and var Late){Row["飛ばす始め"]=Late;}
                Put("量",Curve(Section.Get("SoundVolume")));
                Put("高さ",Curve(Section.Get("PitchMultiplier")));
                break;
            case "出来事":
                var Events=new JsonArray();
                var Channel_=UnrealText.Struct(Section.Get("EventChannel"));
                var Keys=UnrealText.Struct(Channel_.GetValueOrDefault("KeyTimes")).Values.ToArray();
                var Calls=UnrealText.Struct(Channel_.GetValueOrDefault("KeyValues")).Values.ToArray();
                // 書き出しにあるのは入り口の図の名前。その図は、作った人が書いた出来事を 1 つ呼ぶだけなので、呼ぶ相手を書く。
                string Function(string Text){
                    var Entry=Regex.Match(Text,@"Function=""[^']*'[^:']*:([^']*)'").Groups[1].Value;
                    Entry=Entry[(Entry.LastIndexOf('.')+1)..];
                    var Graph=this.Asset!.Children.Find(static Item=>Item.Class=="/Script/Engine.Blueprint")?.Children.Find(Item=>Item.Name==Entry);
                    if(Graph?.Children.Find(static Item=>Item.Class.EndsWith(".K2Node_CallFunction",StringComparison.Ordinal)) is not {} Call){return Entry;}
                    return UnrealText.Unquote(UnrealText.Struct(Call.Get("FunctionReference")).GetValueOrDefault("MemberName")??Entry);
                }
                for(var Number=0;Number<Keys.Length;Number++){Events.Add(new JsonArray(Seconds(UnrealText.Struct(Keys[Number]).GetValueOrDefault("Value")),Function(Calls.ElementAtOrDefault(Number)??"")));}
                Row["値"]=Events;
                if(Section.Get("Event") is {} Each){Row["毎回"]=Function(Each);}
                break;
            case "時の曲げ":
                this.Rate(Row,Section.Get("TimeWarp"));
                if(Row["曲げ"] is null&&Section.All().Select(static Item=>Warp(Item)).FirstOrDefault(static Item=>Item is not null) is {} Bent){Row["曲げ"]=Bent;}
                break;
        }
        return Row;
    }
}
