using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>読み込んだ場面。<c>Exposure</c> は、nit に掛けて表示用の変換へ渡す倍率。</summary>
internal sealed record LoadedScene(string Name,string Purpose,Scene Scene,Camera Camera,double Exposure);

/// <summary>
/// エンジンの場面の JSON を読む。位置は 10 進のまま足し引きし、カメラとの差にしてから double にする。原点から遠い場面でも精度は落ちない。
/// 見え方に関わる部品のうち、対応していないものがあれば止める。黙って飛ばすと、違う場面の絵を正しい答えと取り違えるためである。
/// </summary>
internal static class SceneReader{
    /// <summary>経路追跡の結果を変えない部品。間接光の方式の設定と、画面の大きさなど。</summary>
    private static readonly HashSet<string> Ignored=["GlobalDistanceField","GlobalIlluminationVolume","DirectionalShadowRendering","LightShadow","LightVisibility","ProbeCamera","Level","AppHost"];
    private sealed record Entry(string Name,string Purpose,string File,string Mode="",decimal? CameraRight=null);
    private readonly record struct Place(decimal R,decimal U,decimal F);
    private sealed record Node(Place Position,Matrix Axes,Dictionary<string,JsonObject> Parts);

    /// <summary>道具が知っている場面の名前。</summary>
    internal static string[] Names=>[..Entries().Select(static Item=>Item.Name)];

    internal static LoadedScene Load(string Name){
        var Found=Entries().FirstOrDefault(Item=>Item.Name==Name)??throw new ArgumentException($"場面 {Name} はありません。使える名前: {string.Join("、",Names)}");
        return Load(Found,Path.Combine(Repository.Root,Found.File));
    }

    private static Entry[] Entries()=>JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(Path.Combine(Repository.Root,"tests","Engine.Tests","GiReferenceRunner","Scenes","list.json")),JsonSerializerOptions.Web)!;

    /// <summary>一覧に無い場面の JSON を読む。</summary>
    internal static LoadedScene LoadFile(string FullPath,string Mode="",decimal? CameraRight=null)=>Load(new(Path.GetFileNameWithoutExtension(FullPath),"",FullPath,Mode,CameraRight),FullPath);

    private static LoadedScene Load(Entry Entry,string FullPath){
        var Nodes=new List<Node>();
        Collect(JsonNode.Parse(File.ReadAllText(FullPath))!["root"]!.AsObject(),new(default,Matrix.Identity,[]),Entry.Mode,Nodes);
        var Eyes=Nodes.Where(static Item=>Item.Parts.TryGetValue("Camera",out var Part)&&Flag(Part,"Active",true)).ToArray();
        if(Eyes is not [var Eye]){throw new InvalidDataException($"{FullPath}: 使うカメラは 1 つだけにしてください（今は {Eyes.Length} 個）。");}
        var Lens=Eye.Parts["Camera"];
        if(Word(Lens,"Projection","Perspective")!="Perspective"){throw new InvalidDataException(FullPath+": 透視のカメラだけを使えます。");}
        var Origin=Eye.Position with{R=Entry.CameraRight??Eye.Position.R};
        Vector Relative(Place At)=>new((double)(At.R-Origin.R),(double)(At.U-Origin.U),(double)(At.F-Origin.F));
        var Shapes=new List<Shape>();
        var Lights=new List<Light>();
        var Sky=Vector.Zero;
        double? Exposure=null;
        var Unknown=new SortedSet<string>();
        foreach(var Item in Nodes){
            var At=Relative(Item.Position);
            var Hidden=Item.Parts.TryGetValue("LightVisibility",out var Visibility)&&!Flag(Visibility,"Visible",true);
            var Shadow=Item.Parts.ContainsKey("LightShadow");
            foreach(var (Kind,Part) in Item.Parts){
                switch(Kind){
                    case "Transform" or "Camera" or "PrimitiveMaterial" or "ProbePart":break;
                    case "PrimitiveMesh":Shapes.Add(Primitive(Word(Part,"Type","Box"),At,Item.Axes,MaterialOf(Item)));break;
                    case "SkeletalMesh":Shapes.AddRange(GlbReader.Read(Path.Combine(ContentRoot(FullPath),Word(Part,"AssetPath","")),At,Item.Axes));break;
                    case "PointLight":
                        if(!Hidden){Lights.Add(new PointLight(At,LightColor(Part)*(Inner(Part,"Flux","Lumens",800)/(4*Math.PI)),Inner(Part,"Range","Meters",10),Shadow));}
                        break;
                    case "SpotLight":
                        if(!Hidden){Lights.Add(Spot(Part,At,Item.Axes.C.Normalized,Shadow));}
                        break;
                    case "DirectionalLight":
                        if(!Hidden){Lights.Add(new ParallelLight(Item.Axes.C,LightColor(Part)*Inner(Part,"Illuminance","Lux",100_000),Shadow));}
                        break;
                    case "RectAreaLight":
                        if(!Hidden){Lights.Add(new PanelLight(At,Item.Axes.C.Normalized,Item.Axes.B.Normalized,Inner(Part,"Size","WidthMeters",1),Inner(Part,"Size","HeightMeters",1),LightColor(Part)*Inner(Part,"Luminance","Nits",100),Inner(Part,"Range","Meters",10),Shadow));}
                        break;
                    // エンジンの環境光は、面の色 × この値を足す。どの向きも同じ輝度の空が、さえぎられずに照らすときと同じになる。
                    case "AmbientLight":Sky+=new Vector(Number(Part,"ColorR",1),Number(Part,"ColorG",1),Number(Part,"ColorB",1))*Number(Part,"Intensity",1);break;
                    case "PostProcessVolume":
                        if(Word(Part,"ExposureMethod","Manual")!="Manual"||Word(Part,"ToneMapper","UnrealFilmic")!="Legacy"){throw new InvalidDataException(FullPath+": 露出を Manual、表示用の変換を Legacy に固定した場面だけを比べられます。");}
                        Exposure=DisplayCurve.Exposure(Number(Part,"MinEv100",0),Number(Part,"ExposureCompensation",1));
                        break;
                    default:
                        if(!Ignored.Contains(Kind)){Unknown.Add(Kind);}
                        break;
                }
            }
        }
        if(Unknown.Count>0){throw new InvalidDataException($"{FullPath}: 対応していない部品があるので、正しい答えを出せません: {string.Join("、",Unknown)}");}
        return new(Entry.Name,Entry.Purpose,new(Shapes,Lights,Sky),new(Vector.Zero,Eye.Axes,Number(Lens,"FovYRadians",Math.PI/4)),Exposure??throw new InvalidDataException(FullPath+": 露出を固定する PostProcessVolume がありません。"));
    }

    private static void Collect(JsonObject Source,Node Parent,string Mode,List<Node> Result){
        var Parts=new Dictionary<string,JsonObject>();
        foreach(var Item in Source["components"]?.AsArray()??[]){
            Parts.Add(((string)Item!["type"]!).Split('.')[^1],Item["members"]?.AsObject()??[]);
        }
        var (Position,Axes)=(Parent.Position,Parent.Axes);
        if(Parts.TryGetValue("Transform",out var Transform)){
            var Local=Transform["Position"]as JsonObject??[];
            // 親が回転も拡大もしていなければ、10 進のまま足すので誤差は出ない。
            if(Axes.Equals(Matrix.Identity)){
                Position=new(Position.R+Exact(Local,"R"),Position.U+Exact(Local,"U"),Position.F+Exact(Local,"F"));
            }else{
                var Moved=Axes*new Vector(Number(Local,"R",0),Number(Local,"U",0),Number(Local,"F",0));
                Position=new(Position.R+(decimal)Moved.X,Position.U+(decimal)Moved.Y,Position.F+(decimal)Moved.Z);
            }
            var Size=Transform["Scale"]as JsonObject??[];
            Axes=Axes*Rotation(Transform["Rotation"]as JsonObject)*Matrix.Scale(new(Number(Size,"R",1),Number(Size,"U",1),Number(Size,"F",1)));
        }
        // 検査用のゲームと同じく、選んだ調べ方で使わない物は置かない。
        if(!Parts.TryGetValue("ProbePart",out var Probe)||Word(Probe,"Modes","").Split(' ').Any(Item=>Mode.StartsWith(Item,StringComparison.Ordinal))){Result.Add(new(Position,Axes,Parts));}
        foreach(var Child in Source["children"]?.AsArray()??[]){Collect(Child!.AsObject(),new(Position,Axes,[]),Mode,Result);}
    }

    private static Matrix Rotation(JsonObject?Source){
        if(Source is null){return Matrix.Identity;}
        if(Source["EulerRuf"]is JsonObject Turns){return Matrix.EulerTurns(new(Number(Turns,"R",0),Number(Turns,"U",0),Number(Turns,"F",0)));}
        var (R,U,F,W)=(Number(Source,"R",0),Number(Source,"U",0),Number(Source,"F",0),Number(Source,"W",1));
        var Length=Math.Sqrt(R*R+U*U+F*F+W*W);
        return Matrix.Rotation(R/Length,U/Length,F/Length,W/Length);
    }

    private static Shape Primitive(string Type,Vector At,Matrix Axes,Material Material){
        switch(Type){
            case "Box":return new Box(At,Axes,Material);
            // エンジンの球は平らな面をつないだ形で、輪郭がわずかに違う。ここでは本当の球で計算する。
            case "Sphere":return new Ball(At,Axes,Material);
            case "Plane":return new Patch(At-(Axes.A+Axes.C)/2,Axes.C,Axes.A,false,Material);
            default:throw new InvalidDataException("対応していない形です: "+Type);
        }
    }

    private static Material MaterialOf(Node Item){
        if(!Item.Parts.TryGetValue("PrimitiveMaterial",out var Part)){Part=[];}
        double Ratio(string Name,double Fallback)=>Math.Clamp(Number(Part,Name,Fallback),0,1);
        return new(new(Ratio("ColorR",0.6),Ratio("ColorG",0.6),Ratio("ColorB",0.6)),Ratio("Roughness",1),Ratio("Metallic",0),new(Number(Part,"EmissiveR",0),Number(Part,"EmissiveG",0),Number(Part,"EmissiveB",0)));
    }

    /// <summary>光束から光度への換算は、縁へ向けて余弦の 2 乗で弱まる円すいの立体角で割る。</summary>
    private static PointLight Spot(JsonObject Part,Vector At,Vector Forward,bool Shadow){
        double HalfCosine(string Name,double Fallback)=>Math.Cos(Inner(Part,"Cone",Name,Fallback)*Math.PI/360);
        var (Full,Edge)=(HalfCosine("InnerFullAngleDegrees",30),HalfCosine("OuterFullAngleDegrees",45));
        var Angle=2*Math.PI*(1-Full+(Full-Edge)/3);
        return new(At,LightColor(Part)*(Inner(Part,"Flux","Lumens",800)/Angle),Inner(Part,"Range","Meters",10),Shadow,Forward,Full,Edge);
    }

    private static Vector LightColor(JsonObject Part){
        var Color=Part["Color"]as JsonObject??[];
        return new(Number(Color,"R",1),Number(Color,"G",1),Number(Color,"B",1));
    }

    private static decimal Exact(JsonObject Part,string Name){
        if(Part[Name]is not {} Value){return 0;}
        return Value.GetValue<decimal>();
    }
    private static double Number(JsonObject Part,string Name,double Fallback)=>(double?)Part[Name]??Fallback;
    private static double Inner(JsonObject Part,string Name,string Unit,double Fallback)=>Number(Part[Name]as JsonObject??[],Unit,Fallback);
    private static bool Flag(JsonObject Part,string Name,bool Fallback)=>(bool?)Part[Name]??Fallback;
    private static string Word(JsonObject Part,string Name,string Fallback)=>(string?)Part[Name]??Fallback;

    private static string ContentRoot(string ScenePath)=>Path.GetDirectoryName(Path.GetDirectoryName(ScenePath))!;
}

/// <summary>リポジトリの場所。</summary>
internal static class Repository{
    internal static string Root{get;}=Find();
    private static string Find(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
