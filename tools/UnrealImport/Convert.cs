using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>UE の部品を、エンジンの部品に直す。</summary>
internal sealed class Convert(Source Source,Materials Materials){
    private const string Windows="CSharpGameEngine.Runtime.Windows.";
    private const string Lighting="CSharpGameEngine.Runtime.Lighting.";
    private readonly Collision Hits=new(Source);
    private readonly Fracture Cuts=new(Source,Materials,new(Source));
    private readonly Landscape Grounds=new(Source,Materials);
    internal Paper Cards { get; }=new(Source);
    private readonly Panels Boards=new(Source,Materials);
    private Placements? Placers;
    internal const string TransformType="CSharpGameEngine.Entities.Transform";
    private const double Half=0.70710678118654752;
    /// <summary>エディターでだけ見える部品と、場面では何もしない部品。</summary>
    private static double FogAlbedo(Part Part,string Channel)=>Space.Linear(UnrealText.Number(UnrealText.Struct(Part.Value("VolumetricFogAlbedo")).GetValueOrDefault(Channel),255));
    private static readonly HashSet<string> Silent=new(StringComparer.Ordinal){
        "SceneComponent","BillboardComponent","ArrowComponent","DrawFrustumComponent","DrawSphereComponent","BrushComponent","ModelComponent",
        "SkyLightComponent","CapsuleComponent","BoxComponent","SphereComponent","PrimitiveComponent","ChildActorComponent","MaterialBillboardComponent","PhysicsConstraintComponent",
        // 地形の当たりは、見える区画の形が兼ねる。
        "LandscapeHeightfieldCollisionComponent",
        // 場所だけを決める部品。中身の動きは C# の側にある。
        "SpringArmComponent","PhysicsControlComponent","PhysicsControlInitializerComponent","PhysicalAnimationComponent","NavLinkRenderingComponent","ZoneGraphRenderingComponent","EQSRenderingComponent",
    };
    internal Pieces Of(Part Part,string Key){
        var Result=new Pieces();
        var Place=Part.Relative;
        var (Position,Rotation,Scale)=Place.ToEngine();
        if(Part.Card is not null){
            Result.Add(TransformType,UnrealImport.Place.Transform(Position,Rotation,Scale));
            this.Mark(Part,Result);
            Result.Add(Source.Root+Widgets.Type,Part.Card);
            return Result;
        }
        switch(Part.Class){
            case "TextRenderComponent":this.Text(Part,Result,ref Position,ref Rotation,ref Scale);break;
            case "PointLightComponent":this.Light(Part,Result);break;
            case "SpotLightComponent":
            case "RectLightComponent":
            case "DirectionalLightComponent":
                Rotation=Turn(Rotation,[0,Half,0,Half]);
                Scale=[1,1,1];
                this.Light(Part,Result);
                break;
            case "CameraComponent":
            case "CineCameraComponent":
                Rotation=Turn(Rotation,[0,Half,0,Half]);
                Scale=[1,1,1];
                Result.Add(Windows+"Camera",new(){ ["Active"]=false,["FovY"]=FovY(Part.Number("FieldOfView",90)),["FarZ"]=20000 });
                this.Effects(Part,Result);
                break;
            case "RadialForceComponent":
                Result.Add(Source.Root+".UE.UE放射の力",new(){
                    ["半径"]=Place_(Part.Number("Radius",200)),["力"]=Place_(Part.Number("ForceStrength",10)),["力積"]=Place_(Part.Number("ImpulseStrength",1000)),
                    ["弱まる"]=Part.Value("Falloff")=="RIF_Linear",["速さとして"]=UnrealText.Bool(Part.Value("bImpulseVelChange"),false),["動く"]=UnrealText.Bool(Part.Value("bAutoActivate"),true),
                });
                break;
            case "SceneCaptureComponent2D":
                Rotation=Turn(Rotation,[0,Half,0,Half]);
                Scale=[1,1,1];
                if(UnrealText.Reference(Part.Value("TextureTarget")) is{ }Target&&UnrealImport.Source.Package(Target) is var Canvas&&Source.CanvasSize(Canvas) is var (Width,Height)){
                    Result.Add(Windows+"SceneCapture",new(){ ["Name"]=Canvas,["Width"]=Width,["Height"]=Height,["FovY"]=FovY(Part.Number("FOVAngle",90),(double)Height/Width) });
                }
                break;
            case "SpringArmComponent":
                Result.Add(Source.Root+".UE.UE腕",new(){
                    ["長さ"]=Place_(Part.Number("TargetArmLength",300)),["合わせる"]=UnrealText.Bool(Part.Value("bUsePawnControlRotation"),false),["当てる"]=UnrealText.Bool(Part.Value("bDoCollisionTest"),true),
                    ["元のずれ"]=Offset(Part.Value("TargetOffset")),["先のずれ"]=Offset(Part.Value("SocketOffset")),
                });
                break;
            case "SkyAtmosphereComponent":Result.Add(Lighting+"SkyAtmosphere");break;
            case "SkyLightComponent":
                Result.Add(Lighting+"SkyLight",new(){ ["Intensity"]=Place_(Part.Number("Intensity",1)) });
                break;
            case "ExponentialHeightFogComponent":
                Result.Add(Lighting+"ExponentialHeightFog",new(){
                    ["FogDensity"]=Place_(Part.Number("FogDensity",0.02)),["FogHeightFalloff"]=Place_(Part.Number("FogHeightFalloff",0.2)),
                    ["FogHeight"]=Place_(Part.World.Z*0.01),["Volumetric"]=UnrealText.Bool(Part.Value("bEnableVolumetricFog"),false),
                    // UE の決まり：色は画面用の値（0〜255）で書き、計算は光の量で行う。
                    ["VolumetricAlbedoR"]=Place_(FogAlbedo(Part,"R")),["VolumetricAlbedoG"]=Place_(FogAlbedo(Part,"G")),["VolumetricAlbedoB"]=Place_(FogAlbedo(Part,"B")),
                    ["VolumetricDistanceMeters"]=Place_(Part.Number("VolumetricFogDistance",6000)*0.01),
                    ["VolumetricScatteringDistribution"]=Place_(Part.Number("VolumetricFogScatteringDistribution",0.2)),
                    ["VolumetricExtinctionScale"]=Place_(Part.Number("VolumetricFogExtinctionScale",1)),
                });
                break;
            case "VolumetricCloudComponent":Result.Add(Lighting+"VolumetricCloud");break;
            case "DecalComponent":this.Decal(Part,Result,ref Rotation,ref Scale);break;
            case "SkeletalMeshComponent":this.Skeletal(Part,Result);break;
            case "SplineComponent":Curve(Part,Result);break;
            case "PCGComponent":(this.Placers??=new(Source,this,Materials)).Write(Part,Result);break;
            case "GeometryCollectionComponent":this.Cuts.Write(Part,Result);break;
            case "AudioComponent":this.Audio(Part,Result);break;
            case "PaperSpriteComponent":this.Cards.Write(Part,Result);break;
            case "WidgetComponent":this.Boards.Write(Part,Result);break;
            case "PaperFlipbookComponent":this.Cards.WriteMoving(Part,Result);break;
            case "LandscapeComponent":
                if(this.Grounds.Write(Part,Key) is{ }Ground){
                    Result.Add(Windows+"StaticMesh",new(){ ["AssetPath"]=Ground.Mesh });
                    if(Ground.Material.Length>0){ Result.Add(Windows+"MeshMaterials",new(){ ["Paths"]=Ground.Material }); }
                    Hide(Part,Result);
                    Result.Add("CSharpGameEngine.Runtime.Physics.StaticMeshCollider",new(){ ["CollisionMeshPath"]=Ground.Mesh,["Layer"]=new JsonObject{ ["Value"]=0 },["Material"]=this.Hits.Surface(Part) });
                }
                break;
            case "NiagaraComponent" or "ParticleSystemComponent":
                // 粒子の素材は場面 1 つになっている（Niagara）。動かし始めたときに、この物の下に作る。
                Result.Add(Source.Root+".UE.UE粒子",new(){
                    ["素材"]=UnrealImport.Source.Package(UnrealText.Reference(Part.Value("Asset")??Part.Value("Template"))??""),["始める"]=UnrealText.Bool(Part.Value("bAutoActivate"),true),
                    ["値"]=string.Join(';',Niagara.Store(Part.Value("OverrideParameters")).Where(static Pair=>Pair.Key.StartsWith("User.",StringComparison.Ordinal)).Select(static Pair=>Pair.Key[5..]+"="+string.Join(',',Pair.Value.Select(static Item=>Item.ToString("R",CultureInfo.InvariantCulture))))),
                });
                break;
            case "ProceduralMeshComponent":
                // 形は図が作る。材質は、面の組の順に並べる。
                Result.Add(Source.Root+".UE.UE手続きの形");
                Result.Add(Windows+"MeshMaterials",new(){ ["Paths"]=string.Join('|',Part.Materials.Select(Materials.Import)) });
                Hide(Part,Result);
                break;
            default:
                if(Part.Mesh is not null||Part.Instances is not null){
                    this.Mesh(Part,Result,Key);
                } else if(!Silent.Contains(Part.Class)&&Part.Class!="StaticMeshComponent"){
                    Source.Miss("部品："+Part.Class);
                }
                break;
        }
        string? Shown=null;
        if(Part.Mesh is not null&&Part.Class is not("SkeletalMeshComponent" or "SplineMeshComponent")){ Shown=this.Model(Part.Mesh); }
        if(Part.Class=="PaperSpriteComponent"){ Shown=this.Cards.Find(Part.Value("SourceSprite"))?.Mesh; }
        this.Hits.Write(Part,Result,Shown);
        if(Part.Movement is not null){ Walk(Part,Part.Movement,Result); }
        Result.Items.Insert(0,(TransformType,UnrealImport.Place.Transform(Position,Rotation,Scale)));
        this.Mark(Part,Result);
        return Result;
    }
    /// <summary>「,」で区切ったタグ。先の物が勝つ。どこにも書いていなければ null。</summary>
    internal static string? Tags(IEnumerable<UnrealObject?> Layers){
        if(Inherited.Read(Layers,"Tags") is not { } Written){ return null; }
        return string.Join(',',UnrealText.Struct(Written).Values.Select(UnrealText.Unquote).Where(static Item=>Item.Length>0));
    }
    private static JsonObject Triple(string A,double X,string B,double Y,string C,double Z)=>new(){ [A]=Place_(X),[B]=Place_(Y),[C]=Place_(Z) };
    private static JsonObject Offset(string? Value){
        var Values=UnrealText.Struct(Value);
        return Triple("X",UnrealText.Number(Values.GetValueOrDefault("X"),0),"Y",UnrealText.Number(Values.GetValueOrDefault("Y"),0),"Z",UnrealText.Number(Values.GetValueOrDefault("Z"),0));
    }
    /// <summary>歩く体。値の無い物は、UE の既定。</summary>
    private static void Walk(Part Root,Part Movement,Pieces Result){
        const string Character="CSharpGameEngine.Runtime.Character.";
        double Meters(string Name,double Fallback)=>Movement.Number(Name,Fallback)*0.01;
        var Size=Root.World;
        if(Size==UnrealImport.Place.Identity){ Size=Root.Relative; }
        var Radius=Root.Number("CapsuleRadius",34)*0.01*Math.Min(Math.Abs(Size.Sx),Math.Abs(Size.Sy));
        var Friction=Movement.Number("GroundFriction",8);
        var Stopping=Friction;
        if(UnrealText.Bool(Movement.Value("bUseSeparateBrakingFriction"),false)){ Stopping=Movement.Number("BrakingFriction",0); }
        // 体どうしは当てない（エンジンの歩く計算は、自分の体を除けない）。歩く体を止めない物（16 を足した番号）と、当たりを切った物（63）も除く。
        const ulong Solid=long.MaxValue&~0xFFFF0000UL&~0x0404UL;
        Result.Add(Character+"CharacterMotion",new(){
            ["CapsuleRadius"]=Place_(Radius),["CapsuleHalfHeight"]=Place_(Math.Max(Root.Number("CapsuleHalfHeight",88)*0.01*Math.Abs(Size.Sz),Radius)),
            ["WalkSpeed"]=Place_(Meters("MaxWalkSpeed",600)),["MinAnalogWalkSpeed"]=Place_(Meters("MinAnalogWalkSpeed",0)),["Acceleration"]=Place_(Meters("MaxAcceleration",2048)),
            ["Braking"]=Place_(Meters("BrakingDecelerationWalking",2048)),["AirBraking"]=Place_(Meters("BrakingDecelerationFalling",0)),
            ["GroundFriction"]=Place_(Friction),["BrakingFriction"]=Place_(Stopping*Movement.Number("BrakingFrictionFactor",2)),
            ["JumpSpeed"]=Place_(Meters("JumpZVelocity",420)),["AirControl"]=Place_(Movement.Number("AirControl",0.05)),
            ["AirControlBoostMultiplier"]=Place_(Movement.Number("AirControlBoostMultiplier",2)),["AirControlBoostVelocityThreshold"]=Place_(Meters("AirControlBoostVelocityThreshold",25)),
            ["GravityScale"]=Place_(Movement.Number("GravityScale",1)),["StepHeight"]=Place_(Meters("MaxStepHeight",45)),
            ["MaxSlope"]=Place_(Math.Acos(Math.Clamp(Movement.Number("WalkableFloorZ",0.71),0,1))/(2*Math.PI)),
            ["TurnRate"]=Place_(UnrealText.Number(UnrealText.Struct(Movement.Value("RotationRate")).GetValueOrDefault("Yaw"),360)/360),
            ["FaceMovement"]=UnrealText.Bool(Movement.Value("bOrientRotationToMovement"),false),["CollidesWith"]=new JsonObject{ ["Value"]=Solid },
        });
        Result.Add(Character+"CharacterMotionState");
        Result.Add(Character+"MoveIntent");
        // 行き先を決めたとき、道を探して歩く。
        Result.Add("CSharpGameEngine.Navigation.NavAgent");
    }
    /// <summary>図から見える、部品の名前と種類。向きや大きさの決まりが UE と違う部品には、UE での置き方も書く。</summary>
    private void Mark(Part Part,Pieces Result){
        var Members=new JsonObject{ ["名前"]=Part.Name,["種類"]=Part.Class };
        var Tags=string.Join(',',Inherited.Rows(Part.Values,"ComponentTags").Select(UnrealText.Unquote).Where(static Item=>Item.Length>0));
        if(Tags.Length>0){ Members["タグ"]=Tags; }
        if(UnrealText.Bool(Part.Value("bUsePawnControlRotation"),false)&&Part.Class!="SpringArmComponent"){ Members["目を合わせる"]=true; }
        if(Part.Class is "TextRenderComponent" or "SpotLightComponent" or "RectLightComponent" or "DirectionalLightComponent" or "CameraComponent" or "CineCameraComponent" or "DecalComponent"){
            var Place=Part.Relative;
            var (Pitch,Yaw,Roll)=Code.Names.Degrees(Place.Qx,Place.Qy,Place.Qz,Place.Qw);
            Members["補正"]=true;
            Members["置き方"]=new JsonObject{ ["Location"]=Triple("X",Place.X,"Y",Place.Y,"Z",Place.Z),["Rotation"]=Triple("Pitch",Pitch,"Yaw",Yaw,"Roll",Roll),["Scale"]=Triple("X",Place.Sx,"Y",Place.Sy,"Z",Place.Sz) };
        }
        if(Part.Class=="DecalComponent"){
            var Size=UnrealText.Struct(Part.Value("DecalSize"));
            Members["大きさ"]=Triple("X",UnrealText.Number(Size.GetValueOrDefault("X"),128),"Y",UnrealText.Number(Size.GetValueOrDefault("Y"),256),"Z",UnrealText.Number(Size.GetValueOrDefault("Z"),256));
        }
        if(Part.Class=="TextRenderComponent"){
            Members["大きさ"]=Triple("X",1,"Y",Part.Number("XScale",1),"Z",Part.Number("YScale",1));
            Members["ずれ"]=Place_(Part.Up);
        }
        if(UnrealText.Reference(Part.Value("PhysicsControlAsset")) is { } Pulling){ Members["素材"]=UnrealImport.Source.Package(Pulling); }
        if(Part.CandelaScale!=0){ Members["明るさの倍率"]=Place_(Part.CandelaScale); }
        Result.Add(Source.Root+".UE.UE部品",Members);
    }
    private static JsonNode Place_(double Value)=>UnrealImport.Place.Round(Value);
    /// <summary>UE の画角は横。縦の画角（回転数）に直す。</summary>
    private static JsonNode FovY(double Horizontal,double Shape=9.0/16)=>Place_(2*Math.Atan(Math.Tan(Math.Clamp(Horizontal,5,170)*Math.PI/360)*Shape)/(2*Math.PI));
    internal static double[] Turn(double[] A,double[] B)=>[
        A[3]*B[0]+A[0]*B[3]+A[1]*B[2]-A[2]*B[1],A[3]*B[1]-A[0]*B[2]+A[1]*B[3]+A[2]*B[0],
        A[3]*B[2]+A[0]*B[1]-A[1]*B[0]+A[2]*B[3],A[3]*B[3]-A[0]*B[0]-A[1]*B[1]-A[2]*B[2]];
    /// <summary>形の素材。エンジンが描ける形に書き出せていなければ null。</summary>
    internal string? Model(string? Path){
        if(Path is null){ return null; }
        var Package=UnrealImport.Source.Package(Path);
        var From=Source.File(Package,".glb");
        if(!File.Exists(From)){
            Source.Miss("形の書き出しが無い："+Package);
            return null;
        }
        var Asset=UnrealImport.Source.Asset(Package,".glb");
        this.CopyModel(false,From,Source.AssetFile(Asset));
        return Asset;
    }
    /// <summary>もう取り込んだ形を、全部写し直す。形の整え方を変えたときに使う。</summary>
    internal int CopyModels(){
        var Count=0;
        foreach(var To in Directory.EnumerateFiles(Source.AssetFile("Assets"),"*.glb",SearchOption.AllDirectories).ToArray()){
            var From=Path.Combine(Source.From,Path.GetRelativePath(Source.AssetFile("Assets"),To));
            if(!File.Exists(From)){ continue; }
            File.Delete(To);
            this.CopyModel(true,From,To);
            Count++;
        }
        return Count;
    }
    private readonly HashSet<string> Copied=new(StringComparer.Ordinal);
    private void CopyModel(bool Again,string From,string To){
        if(!this.Copied.Add(To)){ return; }
        var Time=File.GetLastWriteTimeUtc(From);
        var Listed=Path.ChangeExtension(From,".morph.json");
        var Morphs="[]";
        if(File.Exists(Listed)){ Morphs=File.ReadAllText(Listed); }
        // 差分の名前が後から分かったときも、写し直す。
        if(Morphs.Length>2&&File.GetLastWriteTimeUtc(Listed)>Time){ Time=File.GetLastWriteTimeUtc(Listed); }
        if(!Again&&File.Exists(To)&&File.GetLastWriteTimeUtc(To)==Time){ return; }
        var Bytes=Glb.Tidy(File.ReadAllBytes(From),Morphs);
        Glb.Repair(Bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(To)!);
        File.WriteAllBytes(To,Bytes);
        File.SetLastWriteTimeUtc(To,Time);
    }
    /// <summary>UE の材質の番号（スロット）の並びを、形の部分の順に直す。書き出した形は、使う番号の小さい順に部分が並ぶ。</summary>
    private void Surfaces(Part Part,Pieces Result){
        var Sections=Enumerable.Range(0,Part.Materials.Length).ToArray();
        var Slots=Part.Materials;
        var Info=Source.File(UnrealImport.Source.Package(Part.Mesh!),".mesh.json");
        if(File.Exists(Info)){
            using var Document=JsonDocument.Parse(File.ReadAllText(Info));
            Sections=[.. Document.RootElement.GetProperty("sections").EnumerateArray().Select(static Item=>Item.GetInt32()).Distinct().Order()];
        }
        var Paths=string.Join('|',Sections.Select(Slot=>{
            if(Slot<0||Slot>=Slots.Length){ return ""; }
            return Materials.Import(Slots[Slot]);
        }));
        if(Paths.Trim('|').Length>0){ Result.Add(Windows+"MeshMaterials",new(){ ["Paths"]=Paths }); }
    }
    internal static void Hide(Part Part,Pieces Result){
        Result.Add(Windows+"MeshVisibility",new(){ ["VisibleToCamera"]=Part.Visible,["CastsShadow"]=Part.Visible&&UnrealText.Bool(Part.Value("CastShadow"),true) });
    }
    private void Mesh(Part Part,Pieces Result,string Key){
        if(this.Model(Part.Mesh) is not { } Asset){ return; }
        if(Part.Class.EndsWith("InstancedStaticMeshComponent",StringComparison.Ordinal)){
            // 図が、あとから並べる形。
            Result.Add(Source.Root+".UE.UE並び",new(){ ["形"]=Asset });
            if(Part.Instances is not { Length:>0 }){
                this.Surfaces(Part,Result);
                return;
            }
        }
        if(Part.Class=="SplineMeshComponent"){
            Bent(Part,Result,Asset);
            this.Surfaces(Part,Result);
            Hide(Part,Result);
            return;
        }
        if(Part.Instances is { } Instances){
            if(Instances.Length==0){ return; }
            var Path="Assets/置き方/"+UnrealImport.Source.Id(Key)+".cgeplaces";
            this.Write(Path,Instances,Part.World);
            var Members=new JsonObject{ ["AssetPath"]=Asset,["PlacementsPath"]=Path };
            if(this.InstanceValues(Part,Instances.Length) is{ } Lines){
                var Values="Assets/置き方/"+UnrealImport.Source.Id(Key)+".values.json";
                UnrealImport.Source.Write(Source.AssetFile(Values),new JsonArray([.. Lines.Select(static Line=>(JsonNode)Line)]));
                Members["ValuesPath"]=Values;
            }
            Result.Add(Windows+"PlacedMeshes",Members);
            this.Surfaces(Part,Result);
            Hide(Part,Result);
            return;
        }
        Result.Add(Windows+"StaticMesh",new(){ ["AssetPath"]=Asset });
        this.Surfaces(Part,Result);
        Hide(Part,Result);
    }
    /// <summary>曲線に沿って曲げる形。</summary>
    private static void Bent(Part Part,Pieces Result,string Asset){
        var Curve=UnrealText.Struct(Part.Value("SplineParams"));
        JsonObject Vector(string? Text,double Up,double Unit){
            var Value=UnrealText.Struct(Text);
            double Side(string Name,double Fallback)=>UnrealText.Number(Value.GetValueOrDefault(Name),Fallback)*Unit;
            return UnrealImport.Place.Vector([Side("X",0),Side("Z",Up),-Side("Y",0)]);
        }
        JsonObject Point(string Name)=>Vector(Curve.GetValueOrDefault(Name),0,0.01);
        double Size(string Name,string Side)=>UnrealText.Number(UnrealText.Struct(Curve.GetValueOrDefault(Name)).GetValueOrDefault(Side),1);
        double Roll(string Name)=>UnrealText.Number(Curve.GetValueOrDefault(Name),0)/(2*Math.PI);
        var Axis=Part.Value("ForwardAxis") switch{ "Y"=>"F","Z"=>"U",_=>"R" };
        Result.Add(Windows+"BentMesh",new(){
            ["AssetPath"]=Asset,["Axis"]=Axis,["Start"]=Point("StartPos"),["StartTangent"]=Point("StartTangent"),["End"]=Point("EndPos"),["EndTangent"]=Point("EndTangent"),
            ["Up"]=Vector(Part.Value("SplineUpDir"),1,1),["StartWidth"]=Place_(Size("StartScale","X")),["StartHeight"]=Place_(Size("StartScale","Y")),
            ["EndWidth"]=Place_(Size("EndScale","X")),["EndHeight"]=Place_(Size("EndScale","Y")),["StartRoll"]=Place_(Roll("StartRoll")),["EndRoll"]=Place_(Roll("EndRoll")),
        });
    }
    /// <summary>曲がった道。点ごとに、場所・入る向き・出る向き・つなぎ方を書く（UE の単位のまま。図の関数集が読む）。</summary>
    private void Curve(Part Part,Pieces Result){
        var Curves=UnrealText.Struct(Part.Value("SplineCurves"));
        var Position=UnrealText.Struct(Curves.GetValueOrDefault("Position"));
        var Rows=UnrealText.Struct(Position.GetValueOrDefault("Points")).Values.Select(UnrealText.Struct).Select(static Row=>{
            static string Three(string? Text){
                var Value=UnrealText.Struct(Text);
                return string.Join(',',((string[])["X","Y","Z"]).Select(Name=>UnrealText.Number(Value.GetValueOrDefault(Name),0).ToString("0.######",CultureInfo.InvariantCulture)));
            }
            return Three(Row.GetValueOrDefault("OutVal"))+","+Three(Row.GetValueOrDefault("ArriveTangent"))+","+Three(Row.GetValueOrDefault("LeaveTangent"))+","+Row.GetValueOrDefault("InterpMode","CIM_Linear");
        });
        var Text=string.Join(';',Rows);
        // 値を変えていない道は、UE の始めの形（X へ 1m の 2 点）。
        if(Text.Length==0){ Text="0,0,0,100,0,0,100,0,0,CIM_CurveAuto;100,0,0,100,0,0,100,0,0,CIM_CurveAuto"; }
        var Members=new JsonObject{ ["点"]=Text };
        if(UnrealText.Bool(Part.Value("bClosedLoop"),false)||UnrealText.Bool(Position.GetValueOrDefault("bIsLooped"),false)){ Members["閉じる"]=true; }
        Result.Add(Source.Root+".UE.UE道",Members);
    }
    /// <summary>並べた物ごとに材質へ渡す値（Per Instance Custom Data と Random）。材質が読まなければ null。</summary>
    private string[]? InstanceValues(Part Part,int Count){
        var Names=Part.Materials.SelectMany(Materials.ValueNames).Where(static Name=>Name.StartsWith("Instance ",StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if(Names.Length==0){ return null; }
        var Data=new SortedDictionary<int,double>();
        const string Head="PerInstanceSMCustomData(";
        foreach(var (Name,Value) in Part.Values){
            if(Name.StartsWith(Head,StringComparison.Ordinal)){ Data[int.Parse(Name.AsSpan(Head.Length,Name.Length-Head.Length-1),CultureInfo.InvariantCulture)]=UnrealText.Number(Value,0); }
        }
        var Stride=0;
        if(Data.Count>0){ Stride=(Data.Keys.Last()+Count)/Count; }
        var Seed=(int)Part.Number("InstancingRandomSeed",0);
        return [.. Enumerable.Range(0,Count).Select(Place=>string.Join(';',Names.Select(Name=>{
            // UE の乱数の並びは分からないので、種と番号から決める。描く回数が増えすぎないよう 16 段階にする。
            if(Name=="Instance Random"){ return Name+"="+(((uint)(Seed+Place*40503)*2654435761u>>28)/15.0).ToString("0.###",CultureInfo.InvariantCulture); }
            var Index=int.Parse(Name.AsSpan(Name.LastIndexOf(' ')+1),CultureInfo.InvariantCulture);
            var Size=1;
            if(Name.StartsWith("Instance Data3",StringComparison.Ordinal)){ Size=3; }
            if(Index+Size>Stride){ return ""; }
            return Name+"="+string.Join(',',Enumerable.Range(Index,Size).Select(Slot=>((float)Data.GetValueOrDefault(Place*Stride+Slot)).ToString("R",CultureInfo.InvariantCulture)));
        }).Where(static Item=>Item.Length>0)))];
    }
    private void Write(string Path,Place[] Instances,Place World){
        var Bytes=new byte[Instances.Length*40];
        for(var Index=0;Index<Instances.Length;Index++){
            var (Position,Rotation,Scale)=Instances[Index].RelativeTo(World).ToEngine();
            var Slot=0;
            foreach(var Value in (IEnumerable<double>)[.. Position,.. Rotation,.. Scale]){
                BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(Index*40+Slot*4),(float)Value);
                Slot++;
            }
        }
        var File_=Source.AssetFile(Path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File_)!);
        if(!File.Exists(File_)||!File.ReadAllBytes(File_).AsSpan().SequenceEqual(Bytes)){ File.WriteAllBytes(File_,Bytes); }
    }
    private void Text(Part Part,Pieces Result,ref double[] Position,ref double[] Rotation,ref double[] Scale){
        var Info=Part.Text!.Value;
        var Text=Info.GetProperty("value").GetString()!.Replace("<br>","\n",StringComparison.Ordinal).Replace("\r","",StringComparison.Ordinal);
        if(string.IsNullOrWhiteSpace(Text)){ return; }
        var Size=Info.GetProperty("size").GetDouble()*0.01;
        // UE の大きさは 1 行の高さ、エンジンの大きさは字の枠（em）の高さ。
        const double LineOfEm=1.171875;
        var Height=Size*(Text.AsSpan().Count('\n')+1);
        var Up=Part.Value("VerticalAlignment") switch{
            "EVRTA_TextTop"=>-Height/2,
            "EVRTA_QuadTop"=>-Height/2,
            "EVRTA_TextCenter"=>0,
            _=>Height/2,
        };
        // 文字の上の向きは、部品の上（UE の Z）と同じ。
        Part.Up=Up*100;
        var (X,Y,Z)=Part.Relative.Rotate(0,0,Up*Part.Relative.Sz);
        Position=[Position[0]+X,Position[1]+Z,Position[2]-Y];
        Rotation=Turn(Rotation,[0,-Half,0,Half]);
        Scale=[Part.Relative.Sy*Part.Number("XScale",1),Part.Relative.Sz*Part.Number("YScale",1),1];
        var Alignment=Part.Value("HorizontalAlignment") switch{
            "EHTA_Center"=>"Center",
            "EHTA_Right"=>"Right",
            _=>"Left",
        };
        var Members=new JsonObject{ ["Text"]=Text,["Size"]=Place_(Size/LineOfEm),["Depth"]=0.004,["Font"]="Assets/Fonts/Roboto-Bold.cgefont",["Alignment"]=Alignment };
        if(Text.Any(static Character=>Character>0x24F)){ Members["Font"]="Assets/Fonts/NotoSansJP.cgefont"; }
        Result.Add(Windows+"WorldText",Members);
        var Color=Info.GetProperty("color");
        Result.Add(Windows+"MeshMaterials",new(){ ["Paths"]=Materials.Plain(Space.Linear(Color[0].GetDouble()),Space.Linear(Color[1].GetDouble()),Space.Linear(Color[2].GetDouble())) });
        Hide(Part,Result);
    }
    private void Light(Part Part,Pieces Result){
        var Info=Part.Light!.Value;
        double Number(string Name,double Fallback){
            if(Info.TryGetProperty(Name,out var Found)&&Found.ValueKind==JsonValueKind.Number){ return Found.GetDouble(); }
            return Fallback;
        }
        var Intensity=Number("intensity",0);
        var Tint=Info.GetProperty("color");
        var (R,G,B)=(Tint[0].GetDouble(),Tint[1].GetDouble(),Tint[2].GetDouble());
        if(Info.TryGetProperty("use_temperature",out var Use)&&Use.ValueKind==JsonValueKind.True){
            var (Tr,Tg,Tb)=Kelvin(Number("temperature",6500));
            (R,G,B)=(R*Tr,G*Tg,B*Tb);
        }
        var Color=new JsonObject{ ["R"]=Place_(R),["G"]=Place_(G),["B"]=Place_(B) };
        var Units="";
        if(Info.TryGetProperty("intensity_units",out var Unit)){ Units=Unit.GetString()??""; }
        var Outer=Math.Clamp(Number("outer_cone_angle",44),1,80);
        var Inner=Math.Clamp(Number("inner_cone_angle",0),0.5,Outer);
        var (Width,Height)=(Math.Max(Number("source_width",64)*0.01,0.01),Math.Max(Number("source_height",64)*0.01,0.01));
        // UE の明るさの単位は、書き方によって違う。すべて、正面の光度（カンデラ）に直してから、エンジンの単位にする。
        var Solid=4*Math.PI;
        if(Part.Class=="SpotLightComponent"){ Solid=2*Math.PI*(1-Math.Cos(Outer*Math.PI/180)); }
        if(Part.Class=="RectLightComponent"){ Solid=Math.PI; }
        var Candela=Intensity;
        if(Units.Contains("LUMENS",StringComparison.Ordinal)){
            Candela=Intensity/Solid;
        } else if(Units.Contains("UNITLESS",StringComparison.Ordinal)){
            Candela=Intensity/625;
        } else if(Units.Contains("EV",StringComparison.Ordinal)){
            Candela=Math.Pow(2,Intensity-3);
        } else if(Units.Contains("NITS",StringComparison.Ordinal)){
            Candela=Intensity*Width*Height;
        }
        var Range=new JsonObject{ ["Meters"]=Place_(Math.Max(Number("attenuation_radius",1000)*0.01,0.05)) };
        switch(Part.Class){
            case "DirectionalLightComponent":
                Result.Add(Lighting+"DirectionalLight",new(){ ["Color"]=Color,["Illuminance"]=new JsonObject{ ["Lux"]=Place_(Intensity) } });
                break;
            case "PointLightComponent":
                Result.Add(Lighting+"PointLight",new(){ ["Color"]=Color,["Flux"]=new JsonObject{ ["Lumens"]=Place_(Candela*4*Math.PI) },["Range"]=Range });
                break;
            case "SpotLightComponent":{
                // エンジンは、内側と外側の角度から決めた立体角で割って光度にする。
                var (CosInner,CosOuter)=(Math.Cos(Inner*Math.PI/180),Math.Cos(Outer*Math.PI/180));
                var Lumens=Candela*2*Math.PI*(1-CosInner+(CosInner-CosOuter)/3);
                Result.Add(Lighting+"SpotLight",new(){ ["Color"]=Color,["Flux"]=new JsonObject{ ["Lumens"]=Place_(Lumens) },["Range"]=Range,
                    ["Cone"]=new JsonObject{ ["InnerFullAngle"]=Place_(Inner/180),["OuterFullAngle"]=Place_(Outer/180) } });
                break;
            }
            default:
                Result.Add(Lighting+"RectAreaLight",new(){ ["Color"]=Color,["Luminance"]=new JsonObject{ ["Nits"]=Place_(Candela/(Width*Height)) },
                    ["Size"]=new JsonObject{ ["WidthMeters"]=Place_(Width),["HeightMeters"]=Place_(Height) },["Range"]=Range });
                break;
        }
        if(Info.GetProperty("shadows").GetBoolean()){
            var Priority=(int)Math.Clamp(Candela,1,90);
            if(Part.Class=="DirectionalLightComponent"){ Priority=100; }
            Result.Add(Lighting+"LightShadow",new(){ ["Priority"]=Priority });
        }
        if(Intensity!=0){ Part.CandelaScale=Candela/Intensity; }
        Result.Add(Lighting+"LightVisibility",new(){ ["Visible"]=Part.Visible });
    }
    /// <summary>黒体の色温度の色（明るさは 1 にそろえる）。</summary>
    private static (double R,double G,double B) Kelvin(double Temperature){
        var T=Math.Clamp(Temperature,1000,15000);
        var U=(0.860117757+1.54118254e-4*T+1.28641212e-7*T*T)/(1+8.42420235e-4*T+7.08145163e-7*T*T);
        var V=(0.317398726+4.22806245e-5*T+4.20481691e-8*T*T)/(1-2.89741816e-5*T+1.61456053e-7*T*T);
        var X=3*U/(2*U-8*V+4);
        var Y=2*V/(2*U-8*V+4);
        var (Cx,Cz)=(X/Y,(1-X-Y)/Y);
        return (Math.Max(3.2404542*Cx-1.5371385-0.4985314*Cz,0),Math.Max(-0.969266*Cx+1.8760108+0.041556*Cz,0),Math.Max(0.0556434*Cx-0.2040259+1.0572252*Cz,0));
    }
    private void Decal(Part Part,Pieces Result,ref double[] Rotation,ref double[] Scale){
        var Material=Materials.Import(UnrealText.Reference(Part.Value("DecalMaterial")));
        if(Material.Length==0){
            Source.Miss("材質の無い貼り絵");
            return;
        }
        var Size=UnrealText.Struct(Part.Value("DecalSize"));
        var (X,Y,Z)=(UnrealText.Number(Size.GetValueOrDefault("X"),128),UnrealText.Number(Size.GetValueOrDefault("Y"),256),UnrealText.Number(Size.GetValueOrDefault("Z"),256));
        // UE は部品の +X へ、エンジンは物の −U へ写す。
        Rotation=Turn(Rotation,[0,0,Half,Half]);
        Scale=[Z*0.02*Part.Relative.Sz,X*0.02*Part.Relative.Sx,Y*0.02*Part.Relative.Sy];
        Result.Add(Windows+"PrimitiveMesh",new(){ ["Type"]="Box" });
        Result.Add(Windows+"MeshMaterials",new(){ ["Paths"]=Material });
        Hide(Part,Result);
    }
    /// <summary>C# に直した図。体の動きの図の変数を、体に付けるときに使う。</summary>
    internal Code.Conversion? Figures { get; set; }
    private void Skeletal(Part Part,Pieces Result){
        if(this.Model(Part.Mesh) is not { } Asset){ return; }
        Result.Add("CSharpGameEngine.Runtime.Animation.SkeletalMesh",new(){ ["AssetPath"]=Asset });
        this.Surfaces(Part,Result);
        Hide(Part,Result);
        // 体の骨ごとの剛体。使うまでは止めておく。層は、歩く体を止めない「動く物」。
        var Limp=UnrealText.Bool(UnrealText.Struct(Part.Value("BodyInstance")).GetValueOrDefault("bSimulatePhysics"),false);
        if(Limp||Part.MayLimp){ Result.Add("CSharpGameEngine.Runtime.Animation.Ragdoll",new(){ ["Active"]=Limp,["Layer"]=new JsonObject{ ["Value"]=19 },["Joints"]=this.Figures?.Bodies.Of(Part.Mesh)??"" }); }
        var Data=UnrealText.Struct(Part.Value("AnimationData"));
        var Figure=UnrealText.Reference(Part.Value("AnimClass")) is { } Class?UnrealImport.Source.Package(Class):"";
        var Single=Part.Value("AnimationMode") is "AnimationSingleNode"||Figure.Length==0;
        if(Single&&this.Model(UnrealText.Reference(Data.GetValueOrDefault("AnimToPlay"))) is { } Clip){
            Result.Add("CSharpGameEngine.Runtime.Animation.AnimationPlayer",new(){ ["Clip"]=Clip,["Loop"]=UnrealText.Bool(Data.GetValueOrDefault("bSavedLooping"),true),
                ["Playing"]=UnrealText.Bool(Data.GetValueOrDefault("bSavedPlaying"),true),["Speed"]=Place_(UnrealText.Number(Data.GetValueOrDefault("SavedPlayRate"),1)) });
            return;
        }
        // 図が後から動きを流すことがあるので、動きの無い体にも、止まった部品を付ける。
        Result.Add("CSharpGameEngine.Runtime.Animation.AnimationPlayer",new(){ ["Playing"]=false });
        if(Single||Part.Value("AnimationMode") is "AnimationCustomMode"){ return; }
        if(this.Figures?.Has(Figure)!=true){
            Source.Miss("動きの図が無い体");
            return;
        }
        Result.Add(Source.Root+".UE.UE動きの図",new(){ ["クラス"]=Figure });
        foreach(var (Name,Members) in this.Figures.Components(Figure,[.. this.Figures.Defaults(Figure)],true,true)){ Result.Add(Name,Members); }
    }
    private void Audio(Part Part,Pieces Result){
        var Path=UnrealText.Reference(Part.Value("Sound"));
        if(Path is null){ return; }
        var Package=UnrealImport.Source.Package(Path);
        if(!File.Exists(Source.File(Package,".wav"))){
            if(!Sounds.Is(Source.File(Package,".t3d"))){
                Source.Miss("音の素材（読めない物）");
                return;
            }
            Result.Add(Windows+"AudioSource",new(){ ["Volume"]=Place_(Part.Number("VolumeMultiplier",1)),["Pitch"]=Place_(Part.Number("PitchMultiplier",1)),["Playing"]=UnrealText.Bool(Part.Value("bAutoActivate"),true) });
            Result.Add(Windows+"SoundProgram",new(){ ["Name"]=Package });
            return;
        }
        var Asset=UnrealImport.Source.Asset(Package,".wav");
        UnrealImport.Source.Copy(Source.File(Package,".wav"),Source.AssetFile(Asset));
        Result.Add(Windows+"AudioSource",new(){ ["Sound"]=Asset,["Volume"]=Place_(Part.Number("VolumeMultiplier",1)),["Pitch"]=Place_(Part.Number("PitchMultiplier",1)),
            ["Playing"]=UnrealText.Bool(Part.Value("bAutoActivate"),true) });
    }
    /// <summary>カメラの部品が持つ画面の効果と、映画用カメラの焦点。</summary>
    private void Effects(Part Part,Pieces Result){
        var Members=PostValues(UnrealText.Struct(Part.Value("PostProcessSettings")),Source.Miss);
        // カメラが手動の露出を選んだときだけ、露出の方式を変える。今の見本には無い。
        if(Members["ExposureMethod"]?.GetValue<string>()=="Manual"){ Source.Miss("カメラの手動の露出"); }
        Members.Remove("ExposureMethod");
        if(Part.Class=="CineCameraComponent"){
            var Focus=UnrealText.Struct(Part.Value("FocusSettings"));
            if(Focus.GetValueOrDefault("FocusMethod") is null or "Manual"){ Members["FocusDistanceMeters"]=Place_(UnrealText.Number(Focus.GetValueOrDefault("ManualFocusDistance"),100000)*0.01); }
            Members["ApertureFStop"]=Place_(Part.Number("CurrentAperture",2.8));
            Members["SensorWidthMillimeters"]=Place_(UnrealText.Number(UnrealText.Struct(Part.Value("Filmback")).GetValueOrDefault("SensorWidth"),23.76));
        }
        if(Members.Count==0){ return; }
        Result.Add(Source.Root+".UE.UE目の後処理",new(){ ["濃さ"]=Place_(Part.Number("PostProcessBlendWeight",1)),["値"]=string.Join(';',Members.Select(static Item=>Item.Key+"="+Item.Value!.ToJsonString())) });
    }
    /// <summary>エンジンに同じ働きが無いので、使わない設定。</summary>
    private static readonly HashSet<string> Unread=new(StringComparer.Ordinal){ "AutoExposureBiasBackup","ColorGradingIntensity","LensFlareTints","LensFlareTint","LensFlareThreshold","LensFlareBokehSize","LensFlareBokehShape","DynamicGlobalIlluminationMethod","DepthOfFieldScale" };
    /// <summary>後処理の設定。変えると書いた値だけを入れる。UE の手動の露出は、既定のカメラ（F4、1/60 秒、ISO 100）の露出から補正の分だけ明るくする。</summary>
    internal static JsonObject PostValues(Dictionary<string,string> Values,Action<string> Miss){
        const double CameraEv100=9.90689;
        var Members=new JsonObject();
        bool Has(string Name)=>UnrealText.Bool(Values.GetValueOrDefault("bOverride_"+Name),false);
        void Number(string Name,string Member,double Fallback,double Scale=1){
            if(Has(Name)){ Members[Member]=Place_(UnrealText.Number(Values.GetValueOrDefault(Name),Fallback)*Scale); }
        }
        // 色ごとの値と、全部に掛ける値（W）を持つ。
        double[] Four(string Name,double Fallback){
            if(!Has(Name)){ return [Fallback,Fallback,Fallback]; }
            var Row=UnrealText.Struct(Values.GetValueOrDefault(Name));
            var All=UnrealText.Number(Row.GetValueOrDefault("W"),1);
            return [UnrealText.Number(Row.GetValueOrDefault("X"),1)*All,UnrealText.Number(Row.GetValueOrDefault("Y"),1)*All,UnrealText.Number(Row.GetValueOrDefault("Z"),1)*All];
        }
        if(Has("AutoExposureMethod")&&Values.GetValueOrDefault("AutoExposureMethod")=="AEM_Manual"){
            Members["ExposureMethod"]="Manual";
            var Ev=CameraEv100;
            if(Has("AutoExposureApplyPhysicalCameraExposure")&&!UnrealText.Bool(Values.GetValueOrDefault("AutoExposureApplyPhysicalCameraExposure"),true)){ Ev=0; }
            Members["MinEv100"]=Place_(Ev);
        } else {
            Members["ExposureMethod"]="AutoHistogram";
            Number("AutoExposureMinBrightness","MinEv100",-10);
            Number("AutoExposureMaxBrightness","MaxEv100",20);
        }
        Number("AutoExposureBias","ExposureCompensation",1);
        Number("AutoExposureSpeedUp","AutoExposureSpeedUp",3);
        Number("AutoExposureSpeedDown","AutoExposureSpeedDown",1);
        Number("BloomIntensity","BloomIntensity",0.675);
        Number("VignetteIntensity","VignetteIntensity",0.4);
        Number("SceneFringeIntensity","ChromaticAberration",0);
        Number("FilmGrainIntensity","FilmGrain",0);
        Number("MotionBlurAmount","MotionBlurAmount",0.5);
        Number("MotionBlurMax","MotionBlurMaximumPercent",5);
        Number("DepthOfFieldFocalDistance","FocusDistanceMeters",0,0.01);
        Number("DepthOfFieldFstop","ApertureFStop",4);
        Number("DepthOfFieldSensorWidth","SensorWidthMillimeters",24.576);
        Number("AmbientOcclusionIntensity","AmbientOcclusionIntensity",0.5);
        Number("AmbientOcclusionRadius","AmbientOcclusionRadiusMeters",200,0.01);
        foreach(var Name in new[]{ "LumenSceneLightingQuality","LumenSceneDetail","LumenSceneLightingUpdateSpeed","LumenFinalGatherQuality","LumenFinalGatherLightingUpdateSpeed","LumenDiffuseColorBoost","LumenReflectionQuality","LumenSurfaceCacheResolution" }){ Number(Name,Name,1); }
        Number("LumenSkylightLeaking","LumenSkylightLeaking",0);
        if(Has("ColorSaturation")){ Members["Saturation"]=Place_(Four("ColorSaturation",1).Average()); }
        if(Has("ColorContrast")){ Members["Contrast"]=Place_(Four("ColorContrast",1).Average()); }
        if(Has("SceneColorTint")||Has("ColorGain")||Has("WhiteTemp")){
            var Tint=Four("ColorGain",1);
            if(Has("SceneColorTint")){
                var Row=UnrealText.Struct(Values.GetValueOrDefault("SceneColorTint"));
                for(var Index=0;Index<3;Index++){ Tint[Index]*=UnrealText.Number(Row.GetValueOrDefault("RGB"[Index].ToString()),1); }
            }
            if(Has("WhiteTemp")){
                var White=WhiteBalance(UnrealText.Number(Values.GetValueOrDefault("WhiteTemp"),6500));
                for(var Index=0;Index<3;Index++){ Tint[Index]*=White[Index]; }
            }
            (Members["TintR"],Members["TintG"],Members["TintB"])=(Place_(Tint[0]),Place_(Tint[1]),Place_(Tint[2]));
        }
        // 読んだ設定のほかに、効果のある物が残っていれば記録する。
        foreach(var Name in Values.Keys.Where(static Key=>Key.StartsWith("bOverride_",StringComparison.Ordinal)).Select(static Key=>Key[10..]).Where(Has)){
            if(!Read.Contains(Name)&&!Unread.Contains(Name)&&!Name.StartsWith("PathTracing",StringComparison.Ordinal)){ Miss("後処理："+Name); }
        }
        return Members;
    }
    private static readonly HashSet<string> Read=new(StringComparer.Ordinal){
        "AutoExposureMethod","AutoExposureApplyPhysicalCameraExposure","AutoExposureMinBrightness","AutoExposureMaxBrightness","AutoExposureBias","AutoExposureSpeedUp","AutoExposureSpeedDown","BloomIntensity",
        "VignetteIntensity","SceneFringeIntensity","FilmGrainIntensity","MotionBlurAmount","MotionBlurMax","DepthOfFieldFocalDistance","DepthOfFieldFstop","DepthOfFieldSensorWidth","AmbientOcclusionIntensity",
        "AmbientOcclusionRadius","LumenSceneLightingQuality","LumenSceneDetail","LumenSceneLightingUpdateSpeed","LumenFinalGatherQuality","LumenFinalGatherLightingUpdateSpeed","LumenDiffuseColorBoost",
        "LumenReflectionQuality","LumenSurfaceCacheResolution","LumenSkylightLeaking","ColorSaturation","ColorContrast","SceneColorTint","ColorGain","WhiteTemp",
    };
    /// <summary>この色温度（K）の光を白に見せるために、線形の RGB に掛ける数。6500 で 1 になる。</summary>
    private static double[] WhiteBalance(double Kelvin){
        var (From,To)=(Daylight(Kelvin),Daylight(6500));
        var Result=new double[3];
        for(var Index=0;Index<3;Index++){ Result[Index]=To[Index]/Math.Max(From[Index],0.01); }
        return Result;
    }
    /// <summary>昼の光の色（CIE の D 系列。4000 K 未満は黒い体の色で近似する）。明るさ 1 の線形の RGB。</summary>
    private static double[] Daylight(double Kelvin){
        var T=1000/Math.Clamp(Kelvin,1667,25000);
        double X,Y;
        if(Kelvin>=4000){
            if(Kelvin<=7000){ X=0.244063+0.09911*T+2.9678*T*T-4.6070*T*T*T; } else { X=0.237040+0.24748*T+1.9018*T*T-2.0064*T*T*T; }
            Y=-3*X*X+2.87*X-0.275;
        } else {
            X=-0.2661239*T*T*T-0.2343589*T*T+0.8776956*T+0.179910;
            Y=-0.9549476*X*X*X-1.37418593*X*X+2.09137015*X-0.16748867;
        }
        var (A,C)=(X/Y,(1-X-Y)/Y);
        return [3.2404542*A-1.5371385-0.4985314*C,-0.9692660*A+1.8760108+0.0415560*C,0.0556434*A-0.2040259+1.0572252*C];
    }
    /// <summary>後処理の箱 1 つ。<paramref name="Settings"/> は、下に重なる物から順に並べる。上の物は、変えると書いた値だけを置き換える。</summary>
    internal static JsonObject PostProcess(IEnumerable<string?> Settings,bool Unbound,double Priority,double Blend,double[] HalfExtent,Action<string> Miss){
        var Values=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Text in Settings){
            var Row=UnrealText.Struct(Text);
            foreach(var Name in Row.Keys.Where(static Key=>Key.StartsWith("bOverride_",StringComparison.Ordinal)).Where(Key=>UnrealText.Bool(Row[Key],false)).Select(static Key=>Key[10..])){
                Values["bOverride_"+Name]="True";
                Values.Remove(Name);
                if(Row.TryGetValue(Name,out var Value)){ Values[Name]=Value; }
            }
        }
        // 何も変えていないときの、UE の値。
        var Members=new JsonObject{ ["Unbound"]=Unbound,["Priority"]=Place_(Priority),["MinEv100"]=-10,["MaxEv100"]=20,["ExposureCompensation"]=1,["BloomIntensity"]=0.675,["VignetteIntensity"]=0.4,["MotionBlurAmount"]=0.5 };
        foreach(var (Name,Value) in PostValues(Values,Miss)){ Members[Name]=Value!.DeepClone(); }
        if(!Unbound){
            Members["HalfExtent"]=Place.Vector(HalfExtent);
            Members["BlendDistanceMeters"]=Place_(Blend*0.01);
        }
        return Members;
    }
}
