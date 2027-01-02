using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>UE の部品を、エンジンの部品に直す。</summary>
internal sealed class Convert(Source Source,Materials Materials){
    internal Materials MaterialImport=>Materials;
    private const string Windows="AIGameEngine.Runtime.Windows.";
    private const string Lighting="AIGameEngine.Runtime.Lighting.";
    private readonly Collision Hits=new(Source);
    private readonly Fracture Cuts=new(Source,Materials,new(Source));
    private readonly Landscape Grounds=new(Source,Materials);
    internal Paper Cards{get;}=new(Source);
    private readonly Panels Boards=new(Source,Materials);
    private Placements? Placers;
    internal const string TransformType="AIGameEngine.Entities.Transform";
    private const double Half=0.70710678118654752;
    /// <summary>エディターでだけ見える部品と、場面では何もしない部品。</summary>
    private static double FogAlbedo(Part Part,string Channel)=>Space.Linear(UnrealText.Number(UnrealText.Struct(Part.Value("VolumetricFogAlbedo")).GetValueOrDefault(Channel),255));
    private static readonly HashSet<string> Silent=new(StringComparer.Ordinal){
        "SceneComponent","BillboardComponent","ArrowComponent","DrawFrustumComponent","DrawSphereComponent","BrushComponent","ModelComponent",
        "SkyLightComponent","CapsuleComponent","BoxComponent","SphereComponent","PrimitiveComponent","ChildActorComponent","MaterialBillboardComponent","PhysicsConstraintComponent",
        // 地形の当たりは、見える区画の形が兼ねる。
        "LandscapeHeightfieldCollisionComponent",
        // 場所だけを決める部品。中身の動きは C# の側にある。
        "SpringArmComponent","PhysicsControlComponent","PhysicsControlInitializerComponent","PhysicalAnimationComponent","NavLinkRenderingComponent","ZoneGraphRenderingComponent","EQSRenderingComponent","PhysicsHandleComponent","StateTreeAIComponent",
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
                Result.Add(Windows+"Camera",new(){["Active"]=false,["FovY"]=FovY(Part.Number("FieldOfView",90)),["FarZ"]=20000});
                this.Effects(Part,Result);
                break;
            case "WindDirectionalSourceComponent":
                this.Wind(Part,Result,ref Rotation,ref Scale);
                break;
            case "PhysicsThrusterComponent":
                Result.Add(Source.Root+".UE.UE推進",new(){["力"]=Place_(Part.Number("ThrustStrength",100)),["動く"]=UnrealText.Bool(Part.Value("bAutoActivate"),true)});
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
                if(UnrealText.Reference(Part.Value("TextureTarget")) is{}Target&&UnrealImport.Source.Package(Target) is var Canvas&&Source.CanvasSize(Canvas) is var (Width,Height)){
                    Result.Add(Windows+"SceneCapture",new(){["Name"]=Canvas,["Width"]=Width,["Height"]=Height,["FovY"]=FovY(Part.Number("FOVAngle",90),(double)Height/Width)});
                }
                break;
            case "SpringArmComponent":
                Result.Add(Source.Root+".UE.UE腕",new(){
                    ["長さ"]=Place_(Part.Number("TargetArmLength",300)),["合わせる"]=UnrealText.Bool(Part.Value("bUsePawnControlRotation"),false),["当てる"]=UnrealText.Bool(Part.Value("bDoCollisionTest"),true),
                    ["元のずれ"]=Offset(Part.Value("TargetOffset")),["先のずれ"]=Offset(Part.Value("SocketOffset")),
                });
                break;
            // 空の霧（AtmosphericFog）は、UE5 では大気と同じ部品として動く。
            case "SkyAtmosphereComponent" or "AtmosphericFogComponent":Result.Add(Lighting+"SkyAtmosphere",new(){
                    ["AerialPerspectiveDistanceScale"]=Place_(Part.Number("AerialPespectiveViewDistanceScale",1)),["AerialPerspectiveStartKm"]=Place_(Part.Number("AerialPerspectiveStartDepth",0.1)),
                });
                break;
            case "SkyLightComponent":
                Result.Add(Lighting+"SkyLight",new(){
                    ["Intensity"]=Place_(Part.Number("Intensity",1)),["CaptureDistanceMeters"]=Place_(Math.Max(Part.Number("SkyDistanceThreshold",150000),5)*0.01),
                });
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
            case "GroomComponent":this.Groom(Part,Result);break;
            case "SplineComponent":this.Curve(Part,Result);break;
            case "PCGComponent":(this.Placers??=new(Source,this,Materials)).Write(Part,Result);break;
            case "GeometryCollectionComponent":this.Cuts.Write(Part,Result);break;
            case "AudioComponent":this.Audio(Part,Result);break;
            case "PaperSpriteComponent":this.Cards.Write(Part,Result);break;
            case "WidgetComponent":this.Boards.Write(Part,Result);break;
            case "PaperFlipbookComponent":this.Cards.WriteMoving(Part,Result);break;
            case "LandscapeComponent":
                if(this.Grounds.Write(Part,Key) is{}Ground){
                    Result.Add(Windows+"StaticMesh",new(){["AssetPath"]=Ground.Mesh});
                    if(Ground.Material.Length>0){Result.Add(Windows+"MeshMaterials",new(){["Paths"]=Ground.Material});}
                    Hide(Part,Result);
                    Result.Add("AIGameEngine.Runtime.Physics.StaticMeshCollider",new(){["CollisionMeshPath"]=Ground.Mesh,["Layer"]=new JsonObject{["Value"]=0},["Material"]=this.Hits.Surface(Part)});
                }
                break;
            case "NiagaraComponent" or "ParticleSystemComponent":
                // 粒子の素材は場面 1 つになっている（Niagara）。動かし始めたときに、この物の下に作る。
                Result.Add(Source.Root+".UE.UE粒子",new(){
                    ["素材"]=UnrealImport.Source.Package(UnrealText.Reference(Part.Value("Asset")??Part.Value("Template"))??""),["始める"]=UnrealText.Bool(Part.Value("bAutoActivate"),true),
                    ["値"]=string.Join(';',Niagara.Store(Part.Value("OverrideParameters")).Where(static Pair=>Pair.Key.StartsWith("User.",StringComparison.Ordinal)).Select(static Pair=>Pair.Key[5..]+"="+string.Join(',',Pair.Value.Select(static Item=>Item.ToString("R",CultureInfo.InvariantCulture))))),
                    ["体"]=string.Join(';',Part.Bodies().Select(static Pair=>Pair.Parameter+"="+Pair.Actor)),
                });
                break;
            case "ProceduralMeshComponent":
                // 形は図が作る。材質は、面の組の順に並べる。
                Result.Add(Source.Root+".UE.UE手続きの形");
                Result.Add(Windows+"MeshMaterials",new(){["Paths"]=string.Join('|',Part.Materials.Select(Materials.Import))});
                Hide(Part,Result);
                break;
            default:
                if(Part.Mesh is not null||Part.Instances is not null){
                    this.Mesh(Part,Result,Key);
                }else if(!Silent.Contains(Part.Class)&&Part.Class!="StaticMeshComponent"){
                    Source.Miss(T("部品：","Component: ","Componente: ","组件：","컴포넌트: ")+Part.Class);
                }
                break;
        }
        string? Shown=null;
        if(Part.Mesh is not null&&Part.Class is not("SkeletalMeshComponent" or "SplineMeshComponent")){Shown=this.Model(Part.Mesh);}
        if(Part.Class=="PaperSpriteComponent"){Shown=this.Cards.Find(Part.Value("SourceSprite"))?.Mesh;}
        this.Hits.Write(Part,Result,Shown);
        if(Part.Movement is not null){Walk(Part,Part.Movement,Result);}
        Result.Items.Insert(0,(TransformType,UnrealImport.Place.Transform(Position,Rotation,Scale)));
        this.Mark(Part,Result);
        return Result;
    }
    /// <summary>「,」で区切ったタグ。先の物が勝つ。どこにも書いていなければ null。</summary>
    internal static string? Tags(IEnumerable<UnrealObject?> Layers){
        if(Inherited.Read(Layers,"Tags") is not {} Written){return null;}
        return string.Join(',',UnrealText.Struct(Written).Values.Select(UnrealText.Unquote).Where(static Item=>Item.Length>0));
    }
    private static JsonObject Triple(string A,double X,string B,double Y,string C,double Z)=>new(){[A]=Place_(X),[B]=Place_(Y),[C]=Place_(Z)};
    private static JsonObject Offset(string? Value){
        var Values=UnrealText.Struct(Value);
        return Triple("X",UnrealText.Number(Values.GetValueOrDefault("X"),0),"Y",UnrealText.Number(Values.GetValueOrDefault("Y"),0),"Z",UnrealText.Number(Values.GetValueOrDefault("Z"),0));
    }
    /// <summary>歩く体。値の無い物は、UE の既定。</summary>
    private static void Walk(Part Root,Part Movement,Pieces Result){
        const string Character="AIGameEngine.Runtime.Character.";
        double Meters(string Name,double Fallback)=>Movement.Number(Name,Fallback)*0.01;
        var Size=Root.World;
        if(Size==UnrealImport.Place.Identity){Size=Root.Relative;}
        var Radius=Root.Number("CapsuleRadius",34)*0.01*Math.Min(Math.Abs(Size.Sx),Math.Abs(Size.Sy));
        var Friction=Movement.Number("GroundFriction",8);
        var Stopping=Friction;
        if(UnrealText.Bool(Movement.Value("bUseSeparateBrakingFriction"),false)){Stopping=Movement.Number("BrakingFriction",0);}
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
            ["FaceMovement"]=UnrealText.Bool(Movement.Value("bOrientRotationToMovement"),false),["CollidesWith"]=new JsonObject{["Value"]=Solid},
        });
        Result.Add(Character+"CharacterMotionState");
        Result.Add(Character+"MoveIntent");
        // 行き先を決めたとき、道を探して歩く。
        Result.Add("AIGameEngine.Navigation.NavAgent");
    }
    /// <summary>図から見える、部品の名前と種類。向きや大きさの決まりが UE と違う部品には、UE での置き方も書く。</summary>
    private void Mark(Part Part,Pieces Result){
        var Members=new JsonObject{["名前"]=Part.Name,["種類"]=Part.Class};
        var Tags=string.Join(',',Inherited.Rows(Part.Values,"ComponentTags").Select(UnrealText.Unquote).Where(static Item=>Item.Length>0));
        if(Tags.Length>0){Members["タグ"]=Tags;}
        if(UnrealText.Bool(Part.Value("bUsePawnControlRotation"),false)&&Part.Class!="SpringArmComponent"){Members["目を合わせる"]=true;}
        if(Part.Class is "TextRenderComponent" or "SpotLightComponent" or "RectLightComponent" or "DirectionalLightComponent" or "CameraComponent" or "CineCameraComponent" or "DecalComponent"){
            var Place=Part.Relative;
            var (Pitch,Yaw,Roll)=Code.Names.Degrees(Place.Qx,Place.Qy,Place.Qz,Place.Qw);
            Members["補正"]=true;
            Members["置き方"]=new JsonObject{["Location"]=Triple("X",Place.X,"Y",Place.Y,"Z",Place.Z),["Rotation"]=Triple("Pitch",Pitch,"Yaw",Yaw,"Roll",Roll),["Scale"]=Triple("X",Place.Sx,"Y",Place.Sy,"Z",Place.Sz)};
        }
        if(Part.Class=="DecalComponent"){
            var Size=UnrealText.Struct(Part.Value("DecalSize"));
            Members["大きさ"]=Triple("X",UnrealText.Number(Size.GetValueOrDefault("X"),128),"Y",UnrealText.Number(Size.GetValueOrDefault("Y"),256),"Z",UnrealText.Number(Size.GetValueOrDefault("Z"),256));
        }
        if(Part.Class=="TextRenderComponent"){
            Members["大きさ"]=Triple("X",1,"Y",Part.Number("XScale",1),"Z",Part.Number("YScale",1));
            Members["ずれ"]=Place_(Part.Up);
        }
        if(UnrealText.Reference(Part.Value("PhysicsControlAsset")) is {} Pulling){Members["素材"]=UnrealImport.Source.Package(Pulling);}
        if(Part.CandelaScale!=0){Members["明るさの倍率"]=Place_(Part.CandelaScale);}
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
        if(Path is null){return null;}
        var Package=UnrealImport.Source.Package(Path);
        var From=Source.File(Package,".glb");
        if(!File.Exists(From)){
            Source.Miss(T("形の書き出しが無い：","Missing mesh export: ","Falta la exportación de la malla: ","缺少网格导出：","메시 내보내기가 없음: ")+Package);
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
            if(!File.Exists(From)){continue;}
            File.Delete(To);
            this.CopyModel(true,From,To);
            Count++;
        }
        return Count;
    }
    private readonly HashSet<string> Copied=new(StringComparer.Ordinal);
    private void CopyModel(bool Again,string From,string To){
        if(!this.Copied.Add(To)){return;}
        var Time=File.GetLastWriteTimeUtc(From);
        var Listed=Path.ChangeExtension(From,".morph.json");
        var Morphs="[]";
        if(File.Exists(Listed)){Morphs=File.ReadAllText(Listed);}
        // 差分の名前が後から分かったときも、写し直す。
        if(Morphs.Length>2&&File.GetLastWriteTimeUtc(Listed)>Time){Time=File.GetLastWriteTimeUtc(Listed);}
        var Cloth=Path.ChangeExtension(From,Garments.Extension);
        if(File.Exists(Cloth)&&File.GetLastWriteTimeUtc(Cloth)>Time){Time=File.GetLastWriteTimeUtc(Cloth);}
        var Hidden=Path.ChangeExtension(From,Garments.HiddenExtension);
        if(File.Exists(Hidden)&&File.GetLastWriteTimeUtc(Hidden)>Time){Time=File.GetLastWriteTimeUtc(Hidden);}
        if(!Again&&File.Exists(To)&&File.GetLastWriteTimeUtc(To)==Time){return;}
        var Bytes=File.ReadAllBytes(From);
        // 布になる部分は、布の部品が描く。
        if(File.Exists(Cloth)){Bytes=Garments.Strip(Bytes,File.ReadAllBytes(Cloth));}
        // UE が描かない部分（布の計算だけに使う形など）も外す。
        if(File.Exists(Hidden)){Bytes=Garments.Strip(Bytes,File.ReadAllBytes(Hidden));}
        Bytes=Glb.Tidy(Bytes,Morphs);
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
            if(Slot<0||Slot>=Slots.Length){return "";}
            return Materials.Import(Slots[Slot]);
        }));
        if(Paths.Trim('|').Length>0){Result.Add(Windows+"MeshMaterials",new(){["Paths"]=Paths});}
    }
    /// <summary>間接光に関わる部品か。</summary>
    internal static bool Indirect(Part Part)=>UnrealText.Bool(Part.Value("bAffectDynamicIndirectLighting"),true);
    internal static void Hide(Part Part,Pieces Result){
        Result.Add(Windows+"MeshVisibility",new(){["VisibleToCamera"]=Part.Visible,["CastsShadow"]=Part.Visible&&UnrealText.Bool(Part.Value("CastShadow"),true),["AffectsIndirectLight"]=Indirect(Part)});
    }
    private void Mesh(Part Part,Pieces Result,string Key){
        if(this.Model(Part.Mesh) is not {} Asset){return;}
        if(Part.Class.EndsWith("InstancedStaticMeshComponent",StringComparison.Ordinal)){
            // 図が、あとから並べる形。
            Result.Add(Source.Root+".UE.UE並び",new(){["形"]=Asset});
            if(Part.Instances is not {Length:>0}){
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
        if(Part.Instances is {} Instances){
            if(Instances.Length==0){return;}
            var Path="Assets/置き方/"+UnrealImport.Source.Id(Key)+".cgeplaces";
            this.Write(Path,Part.Spots());
            var Members=new JsonObject{["AssetPath"]=Asset,["PlacementsPath"]=Path};
            if(this.InstanceValues(Part,Instances.Length) is{} Lines){
                var Values="Assets/置き方/"+UnrealImport.Source.Id(Key)+".values.json";
                UnrealImport.Source.Write(Source.AssetFile(Values),new JsonArray([.. Lines.Select(static Line=>(JsonNode)Line)]));
                Members["ValuesPath"]=Values;
            }
            Result.Add(Windows+"PlacedMeshes",Members);
            this.Surfaces(Part,Result);
            Hide(Part,Result);
            return;
        }
        Result.Add(Windows+"StaticMesh",new(){["AssetPath"]=Asset});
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
        var Axis=Part.Value("ForwardAxis") switch{"Y"=>"F","Z"=>"U",_=>"R"};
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
        if(Text.Length==0){Text="0,0,0,100,0,0,100,0,0,CIM_CurveAuto;100,0,0,100,0,0,100,0,0,CIM_CurveAuto";}
        var Members=new JsonObject{["点"]=Text};
        if(UnrealText.Bool(Part.Value("bClosedLoop"),false)||UnrealText.Bool(Position.GetValueOrDefault("bIsLooped"),false)){Members["閉じる"]=true;}
        Result.Add(Source.Root+".UE.UE道",Members);
    }
    /// <summary>並べた物ごとに材質へ渡す値（Per Instance Custom Data と Random）。材質が読まなければ null。</summary>
    private string[]? InstanceValues(Part Part,int Count){
        var Names=Part.Materials.SelectMany(Materials.ValueNames).Where(static Name=>Name.StartsWith("Instance ",StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if(Names.Length==0){return null;}
        var Data=new SortedDictionary<int,double>();
        const string Head="PerInstanceSMCustomData(";
        foreach(var (Name,Value) in Part.Values){
            if(Name.StartsWith(Head,StringComparison.Ordinal)){Data[int.Parse(Name.AsSpan(Head.Length,Name.Length-Head.Length-1),CultureInfo.InvariantCulture)]=UnrealText.Number(Value,0);}
        }
        var Stride=0;
        if(Data.Count>0){Stride=(Data.Keys.Last()+Count)/Count;}
        var Seed=(int)Part.Number("InstancingRandomSeed",0);
        return [.. Enumerable.Range(0,Count).Select(Place=>string.Join(';',Names.Select(Name=>{
            // UE の乱数の並びは分からないので、種と番号から決める。描く回数が増えすぎないよう 16 段階にする。
            if(Name=="Instance Random"){return Name+"="+(((uint)(Seed+Place*40503)*2654435761u>>28)/15.0).ToString("0.###",CultureInfo.InvariantCulture);}
            var Index=int.Parse(Name.AsSpan(Name.LastIndexOf(' ')+1),CultureInfo.InvariantCulture);
            var Size=1;
            if(Name.StartsWith("Instance Data3",StringComparison.Ordinal)){Size=3;}
            if(Index+Size>Stride){return "";}
            return Name+"="+string.Join(',',Enumerable.Range(Index,Size).Select(Slot=>((float)Data.GetValueOrDefault(Place*Stride+Slot)).ToString("R",CultureInfo.InvariantCulture)));
        }).Where(static Item=>Item.Length>0)))];
    }
    private void Write(string Path,Place[] Instances){
        var Bytes=new byte[Instances.Length*40];
        for(var Index=0;Index<Instances.Length;Index++){
            var (Position,Rotation,Scale)=Instances[Index].ToEngine();
            var Slot=0;
            foreach(var Value in (IEnumerable<double>)[.. Position,.. Rotation,.. Scale]){
                BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(Index*40+Slot*4),(float)Value);
                Slot++;
            }
        }
        var File_=Source.AssetFile(Path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File_)!);
        if(!File.Exists(File_)||!File.ReadAllBytes(File_).AsSpan().SequenceEqual(Bytes)){File.WriteAllBytes(File_,Bytes);}
    }
    private void Text(Part Part,Pieces Result,ref double[] Position,ref double[] Rotation,ref double[] Scale){
        var Info=Part.Text!.Value;
        var Text=Info.GetProperty("value").GetString()!.Replace("<br>","\n",StringComparison.Ordinal).Replace("\r","",StringComparison.Ordinal);
        if(string.IsNullOrWhiteSpace(Text)){return;}
        var Size=Info.GetProperty("size").GetDouble()*0.01;
        // UE の大きさは 1 行の高さ、エンジンの大きさは字の枠（em）の高さ。
        const double LineOfEm=1.171875;
        // UE は、空の行だけを、文字の大きさによらず字体の最大の高さ（Roboto は 26 cm）にする。
        const double EmptyLine=0.26;
        var Tall=Part.Number("YScale",1);
        var Lines=Text.Split('\n');
        var Empty=Lines.Count(static Line=>Line.Length==0);
        var Height=Size*(Lines.Length-Empty)+EmptyLine*Empty/Tall;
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
        Scale=[Part.Relative.Sy*Part.Number("XScale",1),Part.Relative.Sz*Tall,1];
        var Alignment=Part.Value("HorizontalAlignment") switch{
            "EHTA_Center"=>"Center",
            "EHTA_Right"=>"Right",
            _=>"Left",
        };
        var Members=new JsonObject{["Text"]=Text,["Size"]=Place_(Size/LineOfEm),["Depth"]=0.004,["EmptyLineHeight"]=Place_(EmptyLine/Tall),["Font"]="Assets/Fonts/Roboto-Bold.cgefont",["Alignment"]=Alignment};
        if(Text.Any(static Character=>Character>0x24F)){Members["Font"]="Assets/Fonts/NotoSansJP.cgefont";}
        Result.Add(Windows+"WorldText",Members);
        var Color=Info.GetProperty("color");
        Result.Add(Windows+"MeshMaterials",new(){["Paths"]=Materials.Plain(Space.Linear(Color[0].GetDouble()),Space.Linear(Color[1].GetDouble()),Space.Linear(Color[2].GetDouble()))});
        Hide(Part,Result);
    }
    private void Light(Part Part,Pieces Result){
        var Info=Part.Light!.Value;
        double Number(string Name,double Fallback){
            if(Info.TryGetProperty(Name,out var Found)&&Found.ValueKind==JsonValueKind.Number){return Found.GetDouble();}
            return Fallback;
        }
        var Intensity=Number("intensity",0);
        var Tint=Info.GetProperty("color");
        var (R,G,B)=(Tint[0].GetDouble(),Tint[1].GetDouble(),Tint[2].GetDouble());
        if(Info.TryGetProperty("use_temperature",out var Use)&&Use.ValueKind==JsonValueKind.True){
            var (Tr,Tg,Tb)=Kelvin(Number("temperature",6500));
            (R,G,B)=(R*Tr,G*Tg,B*Tb);
        }
        var Color=new JsonObject{["R"]=Place_(R),["G"]=Place_(G),["B"]=Place_(B)};
        var Units="";
        if(Info.TryGetProperty("intensity_units",out var Unit)){Units=Unit.GetString()??"";}
        var Outer=Math.Clamp(Number("outer_cone_angle",44),1,80);
        var Inner=Math.Clamp(Number("inner_cone_angle",0),0.5,Outer);
        var (Width,Height)=(Math.Max(Number("source_width",64)*0.01,0.01),Math.Max(Number("source_height",64)*0.01,0.01));
        // UE の明るさの単位は、書き方によって違う。すべて、正面の光度（カンデラ）に直してから、エンジンの単位にする。
        var Solid=4*Math.PI;
        if(Part.Class=="SpotLightComponent"){Solid=2*Math.PI*(1-Math.Cos(Outer*Math.PI/180));}
        if(Part.Class=="RectLightComponent"){Solid=Math.PI;}
        var Candela=Intensity;
        if(Units.Contains("LUMENS",StringComparison.Ordinal)){
            Candela=Intensity/Solid;
        }else if(Units.Contains("UNITLESS",StringComparison.Ordinal)){
            // 「単位なし」の数に現実の意味は無く、UE で見える明るさが作者の決めた意味になる。UE は四角い光だけ 2 倍に出す。
            Candela=Intensity/625;
            if(Part.Class=="RectLightComponent"){Candela*=2;}
        }else if(Units.Contains("EV",StringComparison.Ordinal)){
            Candela=Math.Pow(2,Intensity-3);
        }else if(Units.Contains("NITS",StringComparison.Ordinal)){
            Candela=Intensity*Width*Height;
        }
        // 距離の 2 乗で弱まる決まりを切った灯りは、範囲の端まで (1−(距離/範囲)²) の何乗かで弱まる。明るさの値は、単位によらず、灯りのすぐ近くの照度になる。
        var Falloff=0.0;
        if(Part.Class is "PointLightComponent" or "SpotLightComponent"&&!UnrealText.Bool(Part.Values.GetValueOrDefault("bUseInverseSquaredFalloff"),true)){
            (Falloff,Candela)=(Math.Max(UnrealText.Number(Part.Values.GetValueOrDefault("LightFalloffExponent"),8),0.0001),Intensity);
        }
        var Range=new JsonObject{["Meters"]=Place_(Math.Max(Number("attenuation_radius",1000)*0.01,0.05))};
        JsonNode Metres(string Key)=>Place_(Math.Max(Number(Key,0)*0.01,0));
        var Size=new JsonObject{["RadiusMeters"]=Metres("source_radius"),["SoftRadiusMeters"]=Metres("soft_source_radius"),["LengthMeters"]=Metres("source_length")};
        switch(Part.Class){
            case "DirectionalLightComponent":
                Result.Add(Lighting+"DirectionalLight",new(){["Color"]=Color,["Illuminance"]=new JsonObject{["Lux"]=Place_(Intensity)}});
                break;
            case "PointLightComponent":
                Result.Add(Lighting+"PointLight",new(){["Color"]=Color,["Flux"]=new JsonObject{["Lumens"]=Place_(Candela*4*Math.PI)},["Range"]=Range,["SourceSize"]=Size,["Falloff"]=new JsonObject{["Power"]=Place_(Falloff)}});
                break;
            case "SpotLightComponent":{
                // エンジンは、内側と外側の角度から決めた立体角で割って光度にする。
                var (CosInner,CosOuter)=(Math.Cos(Inner*Math.PI/180),Math.Cos(Outer*Math.PI/180));
                var Lumens=Candela*2*Math.PI*(1-CosInner+(CosInner-CosOuter)/3);
                Result.Add(Lighting+"SpotLight",new(){["Color"]=Color,["Flux"]=new JsonObject{["Lumens"]=Place_(Lumens)},["Range"]=Range,["SourceSize"]=Size,["Falloff"]=new JsonObject{["Power"]=Place_(Falloff)},
                    ["Cone"]=new JsonObject{["InnerFullAngle"]=Place_(Inner/180),["OuterFullAngle"]=Place_(Outer/180)}});
                break;
            }
            default:
                // 一様に光る面の輝度は、正面の光度÷面積。UE は実在の単位（カンデラなど）でも指定の 2 倍を出すが、合わせない。
                Result.Add(Lighting+"RectAreaLight",new(){["Color"]=Color,["Luminance"]=new JsonObject{["Nits"]=Place_(Candela/(Width*Height))},
                    ["Size"]=new JsonObject{["WidthMeters"]=Place_(Width),["HeightMeters"]=Place_(Height)},["Range"]=Range});
                break;
        }
        if(Info.GetProperty("shadows").GetBoolean()){
            var Priority=(int)Math.Clamp(Candela,1,90);
            if(Part.Class=="DirectionalLightComponent"){
                Priority=100;
                // 太陽の影は、UE の既定（仮想の影の地図と、太陽の見かけの大きさによるぼけ）にそろえる。
                var Angle=Math.Clamp(UnrealText.Number(Part.Values.GetValueOrDefault("LightSourceAngle"),0.5357),0,10);
                Result.Add(Lighting+"DirectionalShadowRendering",new(){["Mode"]="Virtual",["SoftShadows"]=Angle>0,["SourceAngularDiameterDegrees"]=Place_(Angle)});
            }
            Result.Add(Lighting+"LightShadow",new(){["Priority"]=Priority});
        }
        if(Intensity!=0){
            Part.CandelaScale=Candela/Intensity;
        }else if(Part.Class=="RectLightComponent"&&Units.Contains("UNITLESS",StringComparison.Ordinal)){
            Part.CandelaScale=2.0/625;
        }else{
        }
        Result.Add(Lighting+"LightVisibility",new(){["Visible"]=Part.Visible});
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
            Source.Miss(T("材質の無い貼り絵","Decals without a material","Calcomanías sin material","没有材质的贴花","머티리얼이 없는 데칼"));
            return;
        }
        var Size=UnrealText.Struct(Part.Value("DecalSize"));
        var (X,Y,Z)=(UnrealText.Number(Size.GetValueOrDefault("X"),128),UnrealText.Number(Size.GetValueOrDefault("Y"),256),UnrealText.Number(Size.GetValueOrDefault("Z"),256));
        // UE は部品の +X へ、エンジンは物の −U へ写す。
        Rotation=Turn(Rotation,[0,0,Half,Half]);
        Scale=[Z*0.02*Part.Relative.Sz,X*0.02*Part.Relative.Sx,Y*0.02*Part.Relative.Sy];
        Result.Add(Windows+"PrimitiveMesh",new(){["Type"]="Box"});
        Result.Add(Windows+"MeshMaterials",new(){["Paths"]=Material});
        Hide(Part,Result);
    }
    /// <summary>C# に直した図。体の動きの図の変数を、体に付けるときに使う。</summary>
    internal Code.Conversion? Figures{get;set;}
    /// <summary>毛筋。体の形と同じ座標で作られているので、頭の肌と同じように動かす。素材の無い部品には、図が後から素材を付ける。</summary>
    private void Groom(Part Part,Pieces Result){
        var (Shape,Asset)=(new Grooms.Shape(0,0.001,0.001,false,""),"");
        if(UnrealText.Reference(Part.Value("GroomAsset")) is {} Path){
            var Package=UnrealImport.Source.Package(Path);
            if(Grooms.Import(Source,Materials,Package) is {} Found){(Shape,Asset)=(Found,UnrealImport.Source.Asset(Package,".cgehair"));}else{Source.Miss(T("毛筋の書き出しが無い：","Missing groom export: ","Falta la exportación del cabello: ","缺少毛发导出：","그룸 내보내기가 없음: ")+Package);}
        }
        var Setup=UnrealText.Struct(UnrealText.Struct(Part.Value("SimulationSettings")).GetValueOrDefault("SimulationSetup"));
        var Joint=UnrealText.Unquote(Setup.GetValueOrDefault("LocalBone",""));
        if(Joint.Length==0){Joint="head";}
        Result.Add("AIGameEngine.Runtime.Animation.JointAttachment",new(){["Joint"]=Joint,["KeepBindPlace"]=true});
        // 素材の形は、もう重さで垂れている。
        Result.Add(Windows+"Hair",new(){["Asset"]=Asset,["Strands"]=Shape.Count,["RootWidth"]=Place_(Shape.RootWidth),["TipWidth"]=Place_(Shape.TipWidth),["Stiffness"]=Place_(Grooms.Stiffness(Shape)),["Gravity"]=0});
        var Paths="";
        if((Part.Materials.FirstOrDefault(static Item=>Item is not null)??Shape.Material) is {Length:>0} Material){Paths=Materials.Import(Material);}
        Result.Add(Windows+"MeshMaterials",new(){["Paths"]=Paths});
        Hide(Part,Result);
    }
    private void Skeletal(Part Part,Pieces Result){
        if(this.Model(Part.Mesh) is not {} Asset){return;}
        Result.Add("AIGameEngine.Runtime.Animation.SkeletalMesh",new(){["AssetPath"]=Asset});
        this.Surfaces(Part,Result);
        Hide(Part,Result);
        this.Garment(Part,Result);
        // 体の骨ごとの剛体。使うまでは止めておく。層は、歩く体を止めない「動く物」。
        var Limp=UnrealText.Bool(UnrealText.Struct(Part.Value("BodyInstance")).GetValueOrDefault("bSimulatePhysics"),false);
        if(Limp||Part.MayLimp){Result.Add("AIGameEngine.Runtime.Animation.Ragdoll",new(){["Active"]=Limp,["Layer"]=new JsonObject{["Value"]=19},["Joints"]=this.Figures?.Bodies.Of(Part.Mesh)??""});}
        var Data=UnrealText.Struct(Part.Value("AnimationData"));
        var Figure=UnrealText.Reference(Part.Value("AnimClass")) is {} Class?UnrealImport.Source.Package(Class):"";
        var Single=Part.Value("AnimationMode") is "AnimationSingleNode"||Figure.Length==0;
        if(Single&&this.Model(UnrealText.Reference(Data.GetValueOrDefault("AnimToPlay"))) is {} Clip){
            Result.Add("AIGameEngine.Runtime.Animation.AnimationPlayer",new(){["Clip"]=Clip,["Loop"]=UnrealText.Bool(Data.GetValueOrDefault("bSavedLooping"),true),
                ["Playing"]=UnrealText.Bool(Data.GetValueOrDefault("bSavedPlaying"),true),["Speed"]=Place_(UnrealText.Number(Data.GetValueOrDefault("SavedPlayRate"),1))});
            return;
        }
        // 図が後から動きを流すことがあるので、動きの無い体にも、止まった部品を付ける。
        Result.Add("AIGameEngine.Runtime.Animation.AnimationPlayer",new(){["Playing"]=false});
        if(Single||Part.Value("AnimationMode") is "AnimationCustomMode"){return;}
        if(this.Figures?.Has(Figure)!=true){
            Source.Miss(T("動きの図が無い体","Characters without an animation graph","Personajes sin grafo de animación","没有动画图的角色","애니메이션 그래프가 없는 캐릭터"));
            return;
        }
        Result.Add(Source.Root+".UE.UE動きの図",new(){["クラス"]=Figure});
        foreach(var (Name,Members) in this.Figures.Components(Figure,[.. this.Figures.Defaults(Figure)],true,true)){Result.Add(Name,Members);}
    }
    /// <summary>歩く者の近道（NavLinkProxy）。1 つの物に何本でも書けるので、1 本ずつ子の物にする。</summary>
    internal static void Passages(UnrealObject Actor,Pieces Result){
        foreach(var (Index,(_,Text)) in Actor.Rows("PointLinks").Index()){
            var Row=UnrealText.Struct(Text);
            JsonObject Point(string Name,double Fallback){
                var Values=UnrealText.Struct(Row.GetValueOrDefault(Name));
                double Number(string Axis,double Otherwise)=>UnrealText.Number(Values.GetValueOrDefault(Axis),Otherwise);
                return UnrealImport.Place.Vector([Number("X",0)*0.01,Number("Z",0)*0.01,-Number("Y",Fallback)*0.01]);
            }
            var (From,To)=(Point("Left",-50),Point("Right",50));
            var Direction=Row.GetValueOrDefault("Direction")??"BothWays";
            if(Direction=="RightToLeft"){(From,To)=(To,From);}
            var Link=new Pieces();
            Link.Add(TransformType);
            Link.Add("AIGameEngine.Navigation.NavLink",new(){["From"]=From,["To"]=To,["BothWays"]=Direction=="BothWays"});
            Result.Under.Add(("近道"+Index,Link));
        }
    }
    /// <summary>風。UE の布が受ける風には乱れが無い。1 点から吹く風は、中心から外へ吹き、縁へ向かって弱くなる。</summary>
    private void Wind(Part Part,Pieces Result,ref double[] Rotation,ref double[] Scale){
        // UE は部品の X の向きへ、エンジンは物の前（F）へ吹く。
        Rotation=Turn(Rotation,[0,Half,0,Half]);
        Scale=[1,1,1];
        var Shape="Everywhere";
        if(UnrealText.Bool(Part.Value("bPointWind"),false)){Shape="Burst";}
        Result.Add("AIGameEngine.Effects.WindSource",new(){["Shape"]=Shape,["Speed"]=Place_(Part.Number("Speed",0.1)),["Radius"]=Place_(Math.Max(Part.Number("Radius",0)*0.01,0.001)),["Gust"]=0});
    }
    /// <summary>体に付いた布。体の子に、布の素材と、その区分の材質を置く。</summary>
    private void Garment(Part Part,Pieces Result){
        foreach(var (Index,(Asset,Slot)) in Garments.Import(Source,UnrealImport.Source.Package(Part.Mesh!)).Index()){
            var Sheet=new Pieces();
            Sheet.Add(TransformType);
            Sheet.Add(Windows+"SkinnedCloth",new(){["Asset"]=Asset,["Simulated"]=!UnrealText.Bool(Part.Value("bDisableClothSimulation"),false)});
            if(Slot<Part.Materials.Length&&Materials.Import(Part.Materials[Slot]) is {Length:>0} Material){Sheet.Add(Windows+"MeshMaterials",new(){["Paths"]=Material});}
            Hide(Part,Sheet);
            Result.Under.Add(("布"+Index,Sheet));
        }
    }
    private void Audio(Part Part,Pieces Result){
        var Path=UnrealText.Reference(Part.Value("Sound"));
        if(Path is null){return;}
        var Package=UnrealImport.Source.Package(Path);
        if(!File.Exists(Source.File(Package,".wav"))){
            if(!Sounds.Is(Source.File(Package,".t3d"))){
                Source.Miss(T("音の素材（読めない物）","Sound assets (unreadable)","Recursos de sonido (ilegibles)","音频资源（无法读取）","사운드 에셋(읽을 수 없음)"));
                return;
            }
            Result.Add(Windows+"AudioSource",new(){["Volume"]=Place_(Part.Number("VolumeMultiplier",1)),["Pitch"]=Place_(Part.Number("PitchMultiplier",1)),["Playing"]=UnrealText.Bool(Part.Value("bAutoActivate"),true)});
            Result.Add(Windows+"SoundProgram",new(){["Name"]=Package});
            return;
        }
        var Asset=UnrealImport.Source.Asset(Package,".wav");
        UnrealImport.Source.Copy(Source.File(Package,".wav"),Source.AssetFile(Asset));
        Result.Add(Windows+"AudioSource",new(){["Sound"]=Asset,["Volume"]=Place_(Part.Number("VolumeMultiplier",1)),["Pitch"]=Place_(Part.Number("PitchMultiplier",1)),
            ["Playing"]=UnrealText.Bool(Part.Value("bAutoActivate"),true)});
    }
    /// <summary>カメラの部品が持つ画面の効果と、映画用カメラの焦点。</summary>
    private void Effects(Part Part,Pieces Result){
        var Members=PostValues(UnrealText.Struct(Part.Value("PostProcessSettings")),Source,Materials);
        // カメラが手動の露出を選んだときだけ、露出の方式を変える。今の見本には無い。
        if(Members["ExposureMethod"]?.GetValue<string>()=="Manual"){Source.Miss(T("カメラの手動の露出","Manual camera exposure","Exposición manual de la cámara","相机手动曝光","카메라 수동 노출"));}
        Members.Remove("ExposureMethod");
        if(Part.Class=="CineCameraComponent"){
            var Focus=UnrealText.Struct(Part.Value("FocusSettings"));
            if(Focus.GetValueOrDefault("FocusMethod") is null or "Manual"){Members["FocusDistanceMeters"]=Place_(UnrealText.Number(Focus.GetValueOrDefault("ManualFocusDistance"),100000)*0.01);}
            Members["ApertureFStop"]=Place_(Part.Number("CurrentAperture",2.8));
            Members["SensorWidthMillimeters"]=Place_(UnrealText.Number(UnrealText.Struct(Part.Value("Filmback")).GetValueOrDefault("SensorWidth"),23.76));
        }
        if(Members.Count==0){return;}
        Result.Add(Source.Root+".UE.UE目の後処理",new(){["濃さ"]=Place_(Part.Number("PostProcessBlendWeight",1)),["値"]=string.Join(';',Members.Select(static Item=>Item.Key+"="+Item.Value!.ToJsonString()))});
    }
    /// <summary>エンジンに同じ働きが無いので、使わない設定。</summary>
    private static readonly HashSet<string> Unread=new(StringComparer.Ordinal){"AutoExposureBiasBackup","MotionBlurPerObjectSize","DynamicGlobalIlluminationMethod","DepthOfFieldScale","DepthOfFieldVignetteSize","AmbientOcclusionBias","AmbientOcclusionMipBlend","AmbientOcclusionMipScale",
        // 携帯機だけの焦点と、Lumen の映り込みを使うと働かない、画面だけの映り込み。
        "DepthOfFieldFocalRegion","DepthOfFieldNearTransitionRegion","DepthOfFieldFarTransitionRegion","ScreenSpaceReflectionQuality",
    };
    /// <summary>後処理の設定。変えると書いた値だけを入れる。UE の手動の露出は、既定のカメラ（F4、1/60 秒、ISO 100）の露出から補正の分だけ明るくする。</summary>
    internal static JsonObject PostValues(Dictionary<string,string> Values,Source Source,Materials? Materials=null){
        const double CameraEv100=9.90689;
        var Members=new JsonObject();
        bool Has(string Name)=>UnrealText.Bool(Values.GetValueOrDefault("bOverride_"+Name),false);
        void Number(string Name,string Member,double Fallback,double Scale=1){
            if(Has(Name)){Members[Member]=Place_(UnrealText.Number(Values.GetValueOrDefault(Name),Fallback)*Scale);}
        }
        if(Has("AutoExposureMethod")&&Values.GetValueOrDefault("AutoExposureMethod")=="AEM_Manual"){
            Members["ExposureMethod"]="Manual";
            var Ev=CameraEv100;
            if(Has("AutoExposureApplyPhysicalCameraExposure")&&!UnrealText.Bool(Values.GetValueOrDefault("AutoExposureApplyPhysicalCameraExposure"),true)){Ev=0;}
            if(!Source.ExtendedLuminance){Ev-=Math.Log2(1.2);}
            Members["MinEv100"]=Place_(Ev);
        }else{
            Members["ExposureMethod"]="AutoHistogram";
            if(Has("AutoExposureMinBrightness")){Members["MinEv100"]=Place_(Source.Ev100(UnrealText.Number(Values.GetValueOrDefault("AutoExposureMinBrightness"),Source.Darkest)));}
            if(Has("AutoExposureMaxBrightness")){Members["MaxEv100"]=Place_(Source.Ev100(UnrealText.Number(Values.GetValueOrDefault("AutoExposureMaxBrightness"),Source.Brightest)));}
            if(Has("HistogramLogMin")){Members["AutoExposureIgnoreBelow"]=Place_(Source.MeterLuminance(UnrealText.Number(Values.GetValueOrDefault("HistogramLogMin"),Source.MeterRange.Low)));}
            if(Has("HistogramLogMax")){Members["AutoExposureClampAbove"]=Place_(Source.MeterLuminance(UnrealText.Number(Values.GetValueOrDefault("HistogramLogMax"),Source.MeterRange.High)));}
        }
        Number("AutoExposureBias","ExposureCompensation",1);
        Number("AutoExposureSpeedUp","AutoExposureSpeedUp",3);
        Number("AutoExposureSpeedDown","AutoExposureSpeedDown",1);
        Number("BloomIntensity","BloomIntensity",0.675);
        Number("BloomThreshold","BloomThreshold",-1);
        Number("BloomSizeScale","BloomSizeScale",4);
        if(Enumerable.Range(1,6).Any(Index=>Has($"Bloom{Index}Size")||Has($"Bloom{Index}Tint"))){
            Members["BloomLayers"]=string.Join('|',BloomLayers.Select((Usual,Row)=>{
                var Size=Usual.Size;
                double[] Tint=[Usual.Tint,Usual.Tint,Usual.Tint];
                if(Has($"Bloom{Row+1}Size")){Size=UnrealText.Number(Values.GetValueOrDefault($"Bloom{Row+1}Size"),Size);}
                if(Has($"Bloom{Row+1}Tint")){
                    var Written=UnrealText.Struct(Values.GetValueOrDefault($"Bloom{Row+1}Tint"));
                    for(var Index=0;Index<3;Index++){Tint[Index]=UnrealText.Number(Written.GetValueOrDefault("RGB"[Index].ToString()),Tint[Index]);}
                }
                return string.Create(CultureInfo.InvariantCulture,$"{Size},{Tint[0]},{Tint[1]},{Tint[2]}");
            }));
        }
        if(Has("BloomMethod")&&Values.GetValueOrDefault("BloomMethod")=="BM_FFT"){
            Members["BloomMethod"]="Convolution";
            var Kernel="";
            if(Has("BloomConvolutionTexture")){Kernel=UnrealImport.Source.Package(UnrealText.Reference(Values.GetValueOrDefault("BloomConvolutionTexture"))??"");}
            if(Kernel.Length==0){Kernel="/Engine/EngineMaterials/DefaultBloomKernel";}
            Members["BloomKernel"]=Source.TextureAsset(Kernel,"");
            Number("BloomConvolutionSize","BloomKernelSize",1);
            // 倍率は 2 つに分かれているが、掛けて使う。
            double Factor(string Name){
                if(!Has(Name)){return 1;}
                return UnrealText.Number(Values.GetValueOrDefault(Name),1);
            }
            Members["BloomKernelScatter"]=Place_(Factor("BloomConvolutionScatterDispersion")*Factor("BloomConvolutionIntensity"));
            Number("BloomConvolutionPreFilterMin","BloomKernelBoostFrom",7);
            Number("BloomConvolutionPreFilterMax","BloomKernelBoostLimit",15000);
            Number("BloomConvolutionPreFilterMult","BloomKernelBoost",15);
        }
        Number("AutoExposureLowPercent","AutoExposureLowPercent",10);
        Number("AutoExposureHighPercent","AutoExposureHighPercent",90);
        void Color(string Name,string Member,double Fallback){
            if(!Has(Name)){return;}
            var Row=UnrealText.Struct(Values.GetValueOrDefault(Name));
            foreach(var Part in "RGB"){Members[Member+Part]=Place_(UnrealText.Number(Row.GetValueOrDefault(Part.ToString()),Fallback));}
        }
        void Picture(string Name,string Member){
            if(Has(Name)&&UnrealText.Reference(Values.GetValueOrDefault(Name)) is{Length:>0}Path){Members[Member]=Source.TextureAsset(UnrealImport.Source.Package(Path),"");}
        }
        // 強さが 0 なら、形や色が書いてあっても働かない。使わない画像は取り込まない。
        if(Has("LensFlareIntensity")&&UnrealText.Number(Values.GetValueOrDefault("LensFlareIntensity"),1)>0){
            // UE は、光の点を 4 つに 1 つしか描かない（まとめて描く数の分だけ、描く三角形の数が足りない）。見た目を合わせるため、同じ割合に弱める。
            Number("LensFlareIntensity","LensFlareIntensity",1,0.25);
            Number("LensFlareBokehSize","LensFlareSize",3);
            Number("LensFlareThreshold","LensFlareThreshold",8);
            Color("LensFlareTint","LensFlareTint",1);
            Picture("LensFlareBokehShape","LensFlareShape");
            if(!Members.ContainsKey("LensFlareShape")){Members["LensFlareShape"]=Source.TextureAsset("/Engine/EngineMaterials/DefaultBokeh","");}
            if(Values.Keys.Any(static Key=>Key.StartsWith("LensFlareTints(",StringComparison.Ordinal))){Source.Miss(T("後処理：レンズの光の 1 つずつの色（LensFlareTints）","Post process: individual lens flare colors (LensFlareTints)","Posprocesado: colores individuales del destello de lente (LensFlareTints)","后期处理：镜头光晕的逐个颜色（LensFlareTints）","후처리: 렌즈 플레어의 개별 색(LensFlareTints)"));}
        }
        if(Has("BloomDirtMaskIntensity")&&UnrealText.Number(Values.GetValueOrDefault("BloomDirtMaskIntensity"),0)>0){
            Number("BloomDirtMaskIntensity","BloomDirtIntensity",0);
            Color("BloomDirtMaskTint","BloomDirtTint",0.5);
            Picture("BloomDirtMask","BloomDirtMask");
        }
        if(Has("AmbientCubemapIntensity")&&UnrealText.Number(Values.GetValueOrDefault("AmbientCubemapIntensity"),1)>0&&UnrealText.Reference(Values.GetValueOrDefault("AmbientCubemap")) is{Length:>0}Scenery){
            // 画像は、変えると書く印を持たない。
            Members["AmbientImage"]=Source.TextureAsset(UnrealImport.Source.Package(Scenery),"");
            Number("AmbientCubemapIntensity","AmbientImageIntensity",1);
            Color("AmbientCubemapTint","AmbientImageTint",1);
            // UE は、露出を掛けた後の色へ、そのまま足す。
            Members["AmbientImageAfterExposure"]=true;
        }
        Picture("ColorGradingLUT","ColorTable");
        Number("ColorGradingIntensity","ColorTableIntensity",1);
        // 画面だけを見る反射（ScreenSpace）は、今の反射がその先まで見るので、同じ方式で代える。
        if(Has("ReflectionMethod")&&Values.GetValueOrDefault("ReflectionMethod")=="None"){Members["ReflectionMethod"]="None";}
        Number("VignetteIntensity","VignetteIntensity",0.4);
        Number("SceneFringeIntensity","ChromaticAberration",0);
        Number("FilmGrainIntensity","FilmGrain",0);
        Number("MotionBlurAmount","MotionBlurAmount",0.5);
        Number("MotionBlurMax","MotionBlurMaximumPercent",5);
        Number("MotionBlurTargetFPS","MotionBlurTargetFrameRate",30);
        Number("DepthOfFieldFocalDistance","FocusDistanceMeters",0,0.01);
        Number("DepthOfFieldFstop","ApertureFStop",4);
        Number("DepthOfFieldSensorWidth","SensorWidthMillimeters",24.576);
        Number("AmbientOcclusionIntensity","AmbientOcclusionIntensity",0.5);
        Number("AmbientOcclusionRadius","AmbientOcclusionRadiusMeters",200,0.01);
        foreach(var Name in new[]{"LumenSceneLightingQuality","LumenSceneDetail","LumenSceneLightingUpdateSpeed","LumenFinalGatherQuality","LumenFinalGatherLightingUpdateSpeed","LumenDiffuseColorBoost","LumenReflectionQuality","LumenSurfaceCacheResolution","LumenAmbientOcclusionIntensity"}){Number(Name,Name,1);}
        Number("LumenSkylightLeaking","LumenSkylightLeaking",0);
        if(Grading(Values,Has) is{Length:>0}Grades){Members["ColorGrading"]=Grades;}
        if(Has("SceneColorTint")||Has("WhiteTemp")||Has("WhiteTint")){
            double[] Tint=[1,1,1];
            if(Has("SceneColorTint")){
                var Row=UnrealText.Struct(Values.GetValueOrDefault("SceneColorTint"));
                for(var Index=0;Index<3;Index++){Tint[Index]*=UnrealText.Number(Row.GetValueOrDefault("RGB"[Index].ToString()),1);}
            }
            if(Has("WhiteTemp")||Has("WhiteTint")){
                var Kelvin=6500.0;
                var Lean=0.0;
                if(Has("WhiteTemp")){Kelvin=UnrealText.Number(Values.GetValueOrDefault("WhiteTemp"),Kelvin);}
                if(Has("WhiteTint")){Lean=UnrealText.Number(Values.GetValueOrDefault("WhiteTint"),Lean);}
                var White=WhiteBalance(Kelvin,Lean);
                for(var Index=0;Index<3;Index++){Tint[Index]*=White[Index];}
            }
            (Members["TintR"],Members["TintG"],Members["TintB"])=(Place_(Tint[0]),Place_(Tint[1]),Place_(Tint[2]));
        }
        if(Materials is not null&&ScreenMaterials(Values.GetValueOrDefault("WeightedBlendables"),Source,Materials) is{Length:>0}Covers){Members["Materials"]=Covers;}
        // 読んだ設定のほかに、効果のある物が残っていれば記録する。値が書いてない項目は、既定のままなので数えない。
        foreach(var Name in Values.Keys.Where(static Key=>Key.StartsWith("bOverride_",StringComparison.Ordinal)).Select(static Key=>Key[10..]).Where(Has)){
            if(Values.ContainsKey(Name)&&!Read.Contains(Name)&&!IsGrading(Name)&&!Unread.Contains(Name)&&!Name.StartsWith("PathTracing",StringComparison.Ordinal)){Source.Miss(T("後処理：","Post process: ","Posprocesado: ","后期处理：","후처리: ")+Name);}
        }
        return Members;
    }
    private static readonly string[] GradeAreas=["","Shadows","Midtones","Highlights"];
    private static readonly string[] GradeKinds=["ColorSaturation","ColorContrast","ColorGamma","ColorGain","ColorOffset"];
    private static readonly (string Name,double Usual)[] GradeLimits=[("ColorCorrectionShadowsMax",0.09),("ColorCorrectionHighlightsMin",0.5),("ColorCorrectionHighlightsMax",1)];
    /// <summary>明るさの場所ごとの色の補正（<c>ColorGrading.Parse</c> の書き方）。どれも変えていなければ空。</summary>
    private static string Grading(Dictionary<string,string> Values,Func<string,bool> Has){
        string Cell(string Name){
            if(!Has(Name)){return "";}
            var Row=UnrealText.Struct(Values.GetValueOrDefault(Name));
            var Adds=Name.StartsWith("ColorOffset",StringComparison.Ordinal);
            var Usual=1.0;
            if(Adds){Usual=0;}
            var All=UnrealText.Number(Row.GetValueOrDefault("W"),Usual);
            // 色ごとの値のほかに、3 色に同じく効く値（W）を持つ。
            return string.Join(',',new[]{"X","Y","Z"}.Select(Part=>{
                var Value=UnrealText.Number(Row.GetValueOrDefault(Part),Usual);
                if(Adds){return Place_(Value+All);}
                return Place_(Value*All);
            }).Select(static Value=>Value.ToJsonString()));
        }
        var Areas=GradeAreas.Select(Area=>string.Join(';',GradeKinds.Select(Kind=>Cell(Kind+Area))).TrimEnd(';')).ToList();
        if(GradeLimits.Any(Limit=>Has(Limit.Name))){
            Areas.Add(string.Join(',',GradeLimits.Select(Limit=>{
                if(!Has(Limit.Name)){return Limit.Usual.ToString(CultureInfo.InvariantCulture);}
                return UnrealText.Number(Values.GetValueOrDefault(Limit.Name),Limit.Usual).ToString(CultureInfo.InvariantCulture);
            })));
        }
        return string.Join('|',Areas).TrimEnd('|');
    }
    /// <summary>画面全体に掛ける材質（WeightedBlendables）を、掛ける順に | で区切った文にする。</summary>
    private static string ScreenMaterials(string? Text,Source Source,Materials Materials){
        var Result=new List<string>();
        if(UnrealText.Struct(Text).GetValueOrDefault("Array") is not{Length:>2}Rows){return "";}
        foreach(var Item in UnrealText.Split(Rows[1..^1])){
            var Row=UnrealText.Struct(Item);
            var Weight=UnrealText.Number(Row.GetValueOrDefault("Weight"),0);
            if(Weight<=0||UnrealText.Reference(Row.GetValueOrDefault("Object")) is not{Length:>0}Path){continue;}
            if(Weight<1){Source.Miss(T("後処理：画面全体の材質の、1 より小さい重み","Post process: full-screen material weight below 1","Posprocesado: peso menor que 1 en un material de pantalla completa","后期处理：全屏材质的权重小于 1","후처리: 전체 화면 머티리얼의 1 미만 가중치"));}
            var Asset=Materials.Import(Path);
            if(Asset.Length>0){Result.Add(Asset);}else{Source.Miss(T("画面全体の材質：","Full-screen material: ","Material de pantalla completa: ","全屏材质：","전체 화면 머티리얼: ")+UnrealImport.Source.Package(Path));}
        }
        return string.Join('|',Result);
    }
    /// <summary>Unreal が既定で重ねる、6 枚のぼけの幅と濃さ。</summary>
    private static readonly (double Size,double Tint)[] BloomLayers=[(0.3,0.3465),(1,0.138),(2,0.1176),(10,0.066),(30,0.066),(64,0.061)];
    private static readonly HashSet<string> Read=new(StringComparer.Ordinal){
        "BloomMethod","BloomThreshold","BloomSizeScale","Bloom1Size","Bloom2Size","Bloom3Size","Bloom4Size","Bloom5Size","Bloom6Size","Bloom1Tint","Bloom2Tint","Bloom3Tint","Bloom4Tint","Bloom5Tint","Bloom6Tint",
        "AutoExposureLowPercent","AutoExposureHighPercent","LensFlareIntensity","LensFlareTints","LensFlareTint","LensFlareThreshold","LensFlareBokehSize","LensFlareBokehShape",
        "BloomDirtMask","BloomDirtMaskIntensity","BloomDirtMaskTint","ColorGradingLUT","ColorGradingIntensity","ReflectionMethod","AmbientCubemapIntensity","AmbientCubemapTint",
        "AutoExposureMethod","AutoExposureApplyPhysicalCameraExposure","AutoExposureMinBrightness","AutoExposureMaxBrightness","HistogramLogMin","HistogramLogMax","AutoExposureBias","AutoExposureSpeedUp","AutoExposureSpeedDown","BloomIntensity",
        "VignetteIntensity","SceneFringeIntensity","FilmGrainIntensity","MotionBlurAmount","MotionBlurMax","MotionBlurTargetFPS","DepthOfFieldFocalDistance","DepthOfFieldFstop","DepthOfFieldSensorWidth","AmbientOcclusionIntensity",
        "AmbientOcclusionRadius","LumenSceneLightingQuality","LumenSceneDetail","LumenSceneLightingUpdateSpeed","LumenFinalGatherQuality","LumenFinalGatherLightingUpdateSpeed","LumenDiffuseColorBoost",
        "LumenReflectionQuality","LumenSurfaceCacheResolution","LumenAmbientOcclusionIntensity","LumenSkylightLeaking","SceneColorTint","WhiteTemp","WhiteTint",
    };
    private static bool IsGrading(string Name)=>GradeLimits.Any(Limit=>Limit.Name==Name)||GradeKinds.Any(Kind=>Name.StartsWith(Kind,StringComparison.Ordinal)&&GradeAreas.Contains(Name[Kind.Length..]));
    /// <summary>この色温度（K）と、緑から紫への寄り（-1～1）の光を白に見せるために、線形の RGB に掛ける数。6500 と 0 で 1 になる。</summary>
    private static double[] WhiteBalance(double Kelvin,double Lean){
        var (From,To)=(Daylight(Kelvin,Lean),Daylight(6500,0));
        var Result=new double[3];
        for(var Index=0;Index<3;Index++){Result[Index]=To[Index]/Math.Max(From[Index],0.01);}
        return Result;
    }
    /// <summary>昼の光の色（CIE の D 系列。4000 K 未満は黒い体の色で近似する）。明るさ 1 の線形の RGB。</summary>
    private static double[] Daylight(double Kelvin,double Lean){
        var T=1000/Math.Clamp(Kelvin,1667,25000);
        double X,Y;
        if(Kelvin>=4000){
            if(Kelvin<=7000){X=0.244063+0.09911*T+2.9678*T*T-4.6070*T*T*T;}else{X=0.237040+0.24748*T+1.9018*T*T-2.0064*T*T*T;}
            Y=-3*X*X+2.87*X-0.275;
        }else{
            X=-0.2661239*T*T*T-0.2343589*T*T+0.8776956*T+0.179910;
            Y=-0.9549476*X*X*X-1.37418593*X*X+2.09137015*X-0.16748867;
        }
        if(Lean!=0){
            // 黒い体の色の線（CIE 1960 の u・v）に直角な向きへ、寄り 1 につき 0.05 だけ動かす。
            var (Here,Next)=(BlackBody(Kelvin),BlackBody(Kelvin+1));
            var (AlongU,AlongV)=(Next.U-Here.U,Next.V-Here.V);
            var Length=Math.Sqrt(AlongU*AlongU+AlongV*AlongV);
            var Under=-2*X+12*Y+3;
            var (U,V)=(4*X/Under+AlongV/Length*Lean*0.05,6*Y/Under-AlongU/Length*Lean*0.05);
            (X,Y)=(3*U/(2*U-8*V+4),2*V/(2*U-8*V+4));
        }
        var (A,C)=(X/Y,(1-X-Y)/Y);
        return [3.2404542*A-1.5371385-0.4985314*C,-0.9692660*A+1.8760108+0.0415560*C,0.0556434*A-0.2040259+1.0572252*C];
    }
    /// <summary>黒い体の光の色（CIE 1960 の u・v）。Krystek の近似式。</summary>
    private static (double U,double V) BlackBody(double T)=>((0.860117757+1.54118254e-4*T+1.28641212e-7*T*T)/(1+8.42420235e-4*T+7.08145163e-7*T*T),
        (0.317398726+4.22806245e-5*T+4.20481691e-8*T*T)/(1-2.89741816e-5*T+1.61456053e-7*T*T));
    /// <summary>後処理の箱 1 つ。<paramref name="Settings"/> は、下に重なる物から順に並べる。上の物は、変えると書いた値だけを置き換える。</summary>
    internal static JsonObject PostProcess(IEnumerable<string?> Settings,bool Unbound,double Priority,double Blend,double[] HalfExtent,Source Source,Materials? Materials=null){
        var Values=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Text in Settings){
            var Row=UnrealText.Struct(Text);
            // 画面全体の材質は、重なる範囲の物を全部掛ける。だから、いちばん上（この範囲）の分だけを書く。
            Values.Remove("WeightedBlendables");
            if(Row.TryGetValue("WeightedBlendables",out var Covers)){Values["WeightedBlendables"]=Covers;}
            // 周りの景色の画像は、変えると書く印を持たない。
            if(Row.TryGetValue("AmbientCubemap",out var Scenery)){Values["AmbientCubemap"]=Scenery;}
            foreach(var Name in Row.Keys.Where(static Key=>Key.StartsWith("bOverride_",StringComparison.Ordinal)).Where(Key=>UnrealText.Bool(Row[Key],false)).Select(static Key=>Key[10..])){
                Values["bOverride_"+Name]="True";
                Values.Remove(Name);
                if(Row.TryGetValue(Name,out var Value)){Values[Name]=Value;}
            }
        }
        // 何も変えていないときの、UE の値。
        var Members=new JsonObject{["Unbound"]=Unbound,["Priority"]=Place_(Priority),["BloomMethod"]="Layers",["MinEv100"]=Place_(Source.Ev100(Source.Darkest)),["MaxEv100"]=Place_(Source.Ev100(Source.Brightest)),["AutoExposureMiddleGrey"]=0.18,["AutoExposureIgnoreBelow"]=Place_(Source.MeterLuminance(Source.MeterRange.Low)),["AutoExposureClampAbove"]=Place_(Source.MeterLuminance(Source.MeterRange.High)),["AutoExposureEqualChannels"]=true,["ExposureCompensation"]=1,["BloomIntensity"]=0.675,["VignetteIntensity"]=0.4,["MotionBlurAmount"]=0.5};
        foreach(var (Name,Value) in PostValues(Values,Source,Materials)){Members[Name]=Value!.DeepClone();}
        if(!Unbound){
            Members["HalfExtent"]=Place.Vector(HalfExtent);
            Members["BlendDistanceMeters"]=Place_(Blend*0.01);
        }
        return Members;
    }
}
