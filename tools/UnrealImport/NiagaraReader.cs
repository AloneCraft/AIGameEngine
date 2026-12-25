using System.Globalization;
namespace AIGameEngine.UnrealImport;
/// <summary>放出元（NiagaraEmitter）の図を読み、部品の値を求める。</summary>
internal sealed class Reader{
    private sealed record Pin(string Name,bool Output,string Default,List<(string Node,string Id)> Links,string Id);
    private sealed class Node{
        internal required string Name { get; init; }
        internal required string Kind { get; init; }
        internal required UnrealObject Values { get; init; }
        internal List<Pin> Pins { get; }=[];
        /// <summary>図の中での名前と、もとの部品の名前。</summary>
        internal string Title=>UnrealText.Unquote(this.Values.Get("FunctionDisplayName")??"");
        internal string Script{
            get{
                var Path=UnrealText.Reference(this.Values.Get("FunctionScript"))??"";
                return Path[(Path.LastIndexOfAny(['.',':'])+1)..];
            }
        }
    }
    private readonly Source Source;
    private readonly Dictionary<string,Node> Items=new(StringComparer.Ordinal);
    /// <summary>「部品.入力」から、上書きの線へ。</summary>
    private readonly Dictionary<string,Pin> Written=new(StringComparer.Ordinal);
    private readonly Dictionary<string,double[]> Constants=new(StringComparer.Ordinal);
    private readonly Dictionary<string,double[]> Users;
    private readonly List<Node> Modules=[];
    internal Dictionary<string,double[]> Known=>this.Users;
    internal UnrealObject Object { get; }
    /// <summary>行を受け取る通り道の場所。受け取らない素材なら空。</summary>
    private readonly string Channel;
    /// <summary>素材の名前。</summary>
    private readonly string Whole;
    /// <summary>値を求める間に通った、利用者の値。</summary>
    private readonly HashSet<string> Touched=new(StringComparer.Ordinal);
    internal Reader(Source Source,UnrealObject System_,UnrealObject Object,string Title,Dictionary<string,double[]> Users){
        (this.Source,this.Object,this.Users,this.Whole)=(Source,Object,Users,System_.Name);
        this.Channel=UnrealImport.Source.Package(System_.All().Where(static Item=>Item.Class.EndsWith("DataChannelRead",StringComparison.Ordinal)).Select(static Item=>UnrealText.Reference(Item.Get("Channel"))).FirstOrDefault(static Item=>Item is not null)??"");
        foreach(var Script in System_.All().Where(static Item=>Item.Class.EndsWith(".NiagaraScript",StringComparison.Ordinal))){
            foreach(var (Name,Value) in Niagara.Store(Script.Get("RapidIterationParameters"))){
                foreach(var Head in new[]{ "Constants."+Title+".","Constants." }){
                    if(Name.StartsWith(Head,StringComparison.Ordinal)){
                        this.Constants.TryAdd(Name[Head.Length..],Value);
                        break;
                    }
                }
            }
        }
        foreach(var Graph in Object.Children.Where(static Item=>Item.Class.EndsWith(".NiagaraScriptSource",StringComparison.Ordinal)).SelectMany(static Item=>Item.Children).Where(static Item=>Item.Class.EndsWith(".NiagaraGraph",StringComparison.Ordinal))){
            foreach(var Item in Graph.Children.Where(static Item=>Item.Class.Contains(".NiagaraNode",StringComparison.Ordinal))){ this.Add(Item); }
        }
        this.Follow();
    }
    private void Add(UnrealObject Item){
        var Node=new Node{ Name=Item.Name,Kind=Item.Class[(Item.Class.LastIndexOf('.')+1)..],Values=Item };
        foreach(var Line in Item.Lines.Where(static Line=>Line.StartsWith("CustomProperties Pin (",StringComparison.Ordinal))){
            var Values=UnrealText.Struct(Line["CustomProperties Pin ".Length..].Replace(",)",")",StringComparison.Ordinal));
            List<(string,string)> Links=[];
            foreach(var Link in UnrealText.Split(Values.GetValueOrDefault("LinkedTo","()").Trim('(',')'))){
                var Space=Link.LastIndexOf(' ');
                if(Space>0){ Links.Add((Link[..Space],Link[(Space+1)..])); }
            }
            Node.Pins.Add(new(UnrealText.Unquote(Values.GetValueOrDefault("PinName","")),Values.GetValueOrDefault("Direction")=="\"EGPD_Output\"",UnrealText.Unquote(Values.GetValueOrDefault("DefaultValue","")),Links,Values.GetValueOrDefault("PinId","")));
        }
        this.Items[Node.Name]=Node;
    }
    /// <summary>終わりの節から線をさかのぼり、使われている部品だけを集める。止めてある部品（Disabled）は数えない。</summary>
    private void Follow(){
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var End in this.Items.Values.Where(static Item=>Item.Kind=="NiagaraNodeOutput")){
            var Waiting=new Stack<Node>([End]);
            while(Waiting.TryPop(out var Node)){
                if(!Seen.Add(Node.Name)){ continue; }
                if(Node.Kind=="NiagaraNodeFunctionCall"&&Node.Pins.Exists(static Item=>Item.Output&&Item.Name=="OutputMap")&&Node.Values.Get("EnabledState")!="Disabled"){ this.Modules.Add(Node); }
                if(Node.Kind=="NiagaraNodeParameterMapSet"){
                    foreach(var Pin in Node.Pins.Where(static Item=>!Item.Output&&Item.Name is not("Source" or "Add"))){ this.Written.TryAdd(Pin.Name,Pin); }
                }
                foreach(var (Name,_) in Node.Pins.Where(static Item=>!Item.Output).SelectMany(static Item=>Item.Links)){
                    if(this.Items.TryGetValue(Name,out var Next)){ Waiting.Push(Next); }
                }
            }
        }
    }
    internal IEnumerable<UnrealObject> Renderers()=>this.Object.Children.Where(static Item=>Item.Class.EndsWith("RendererProperties",StringComparison.Ordinal));
    /// <summary>部品の入力の値。書いていなければ null。</summary>
    private Niagara.Value? Input(string Title,string Name){
        var Key=Title+"."+Name;
        if(this.Written.TryGetValue(Key,out var Pin)){
            foreach(var (Target,Id) in Pin.Links){
                if(this.Items.TryGetValue(Target,out var Node)){ return this.Of(Node,Id); }
            }
            if(Parse(Pin.Default) is { } Written){ return (_,_)=>Written; }
        }
        if(this.Constants.TryGetValue(Key,out var Value)){ return (_,_)=>Value; }
        return null;
    }
    private static double[]? Parse(string Text){
        if(Text.Length==0){ return null; }
        if(Text is "true" or "True"){ return [1]; }
        if(Text is "false" or "False"){ return [0]; }
        var Values=new List<double>();
        foreach(var Part in Text.Trim('(',')').Split(',')){
            if(!double.TryParse(Part[(Part.IndexOf('=')+1)..],NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)){ return null; }
            Values.Add(Number);
        }
        return [.. Values];
    }
    /// <summary>成分の数が違う値は、短いほうの最後を繰り返す。</summary>
    private static double[] Both(double[] A,double[] B,Func<double,double,double> Of)=>[.. Enumerable.Range(0,Math.Max(A.Length,B.Length)).Select(Index=>Of(A[Math.Min(Index,A.Length-1)],B[Math.Min(Index,B.Length-1)]))];
    private Niagara.Value? Of(Node Node,string PinId){
        if(Node.Kind=="NiagaraNodeParameterMapGet"){
            var Name=Node.Pins.Find(Item=>Item.Id==PinId)?.Name??"";
            if(this.Users.TryGetValue(Name,out var User)){
                this.Touched.Add(Name[5..]);
                return (_,_)=>User;
            }
            if(Name.EndsWith("NormalizedAge",StringComparison.Ordinal)||Name.EndsWith("NormalizedLoopAge",StringComparison.Ordinal)){ return static (T,_)=>[T]; }
            if(Name.EndsWith("NormalizedExecIndex",StringComparison.Ordinal)){ return static (_,R)=>[R]; }
            return null;
        }
        if(Node.Kind=="NiagaraNodeInput"){
            var Curve=Node.Values.Children.Find(static Item=>Item.Class.Contains("Curve",StringComparison.Ordinal));
            if(Curve is null){ return null; }
            return Curves(Curve);
        }
        if(Node.Kind!="NiagaraNodeFunctionCall"){ return null; }
        var D=Node.Title;
        Niagara.Value? In(params string[] Names){
            foreach(var Name in Names){
                if(this.Input(D,Name) is { } Found){ return Found; }
            }
            return null;
        }
        Niagara.Value? Two(string A,string B,Func<double,double,double> Calculate){
            var (First,Second)=(In(A),In(B));
            if(First is null){ return Second; }
            if(Second is null){ return First; }
            return (T,R)=>Both(First(T,R),Second(T,R),Calculate);
        }
        Niagara.Value? Mix(string A,string B,string At){
            var (First,Second,Alpha)=(In(A),In(B),In(At,"Interpolation","Alpha","Lerp"));
            if(First is null||Second is null){ return First??Second; }
            return (T,R)=>{
                var Rate=0.5;
                if(Alpha is not null){ Rate=Alpha(T,R)[0]; }
                return Both(First(T,R),Second(T,R),(X,Y)=>X+(Y-X)*Rate);
            };
        }
        switch(Node.Script){
            case "RandomRangeFloat" or "UniformRangedFloat" or "RandomRangeVector" or "UniformRangedVector" or "RandomRangeVector2D" or "RandomRangeLinearColor" or "RandomRangeInt" or "UniformRangedLinearColor" or "UniformRangedVector2D" or "UniformRangedInt":{
                var (Low,High)=(In("Minimum"),In("Maximum"));
                if(Low is null||High is null){ return Low??High; }
                return (T,R)=>Both(Low(T,R),High(T,R),(X,Y)=>X+(Y-X)*R);
            }
            case "RandomVector":{
                var Size=In("Vector Scale");
                return (T,R)=>{
                    var Wide=1.0;
                    if(Size is not null){ Wide=Size(T,R)[0]; }
                    return [(R*2-1)*Wide,(R*2-1)*Wide,(R*2-1)*Wide];
                };
            }
            case "FloatFromCurve" or "VectorFromCurve" or "Vector2DFromCurve" or "ColorFromCurve" or "LinearColorFromCurve" or "Vector4FromCurve":{
                var Curve=In("FloatCurve","VectorCurve","Vector2DCurve","ColorCurve","Curve","LinearColorCurve","Vector4Curve");
                var (Size,At)=(In("Scale Curve","ScaleCurve"),In("CurveIndex","Curve Index"));
                if(Curve is null){ return null; }
                return (T,R)=>{
                    var Place=T;
                    if(At is not null){ Place=At(T,R)[0]; }
                    var Found=Curve(Place,R);
                    if(Size is null){ return Found; }
                    return Both(Found,Size(T,R),static (X,Y)=>X*Y);
                };
            }
            case "Multiply_Float" or "Multiply_Vector" or "Multiply_LinearColor" or "Multiply_Vector2D" or "Multiply_Integer":return Two("A","B",static (X,Y)=>X*Y);
            case "Multiply_VectorByFloat":return Two("Vector","Float",static (X,Y)=>X*Y);
            case "Multiply_LinearColorByFloat":return Two("Linear Color","Float",static (X,Y)=>X*Y);
            case "Add_Float" or "Add_Vector" or "Add_Integer" or "Add_LinearColor" or "Add_Vector2D":return Two("A","B",static (X,Y)=>X+Y);
            case "Subtract_Float" or "Subtract_Vector" or "Subtract_Position":return Two("A","B",static (X,Y)=>X-Y);
            case "Divide_Float" or "Divide_Vector":return Two("A","B",static (X,Y)=>{
                if(Y==0){ return X; }
                return X/Y;
            });
            case "Max_Float" or "Max_Integer":return Two("A","B",Math.Max);
            case "Min_Float" or "Min_Integer":return Two("A","B",Math.Min);
            case "Lerp_Float" or "Lerp_Vector" or "Lerp_Vector2D":return Mix("A","B","Alpha");
            case "LerpLinearColors":return Mix("StartColor","EndColor","LerpFactor");
            case "Sine" or "Cosine":{
                // 時刻で揺れる値は、揺れの幅の中を不規則に取る。
                var (Wide,Middle)=(In("Scale"),In("Bias"));
                return (T,R)=>{
                    var (Size,Base)=(1.0,0.0);
                    if(Wide is not null){ Size=Wide(T,R)[0]; }
                    if(Middle is not null){ Base=Middle(T,R)[0]; }
                    return [Base+(R*2-1)*Size];
                };
            }
            case "ClampFloat":return In("Float","Value","Input");
            case "HueShiftLinearColor":return In("LinearColor","Color","Linear Color","Input Color");
            case "MakeVectorFromLinearColorRGB":return In("Color");
            case "VectorFromFloat" or "Vector2DFromFloat" or "MakeVectorFromFloat" or "MakeVector2DFromFloat" or "MakeLinearColorFromFloat" or "MakeFloatFromInt" or "MakeIntFromFloat":return In("Float","Value","Int","Input");
            case "ConvertPositionToVector" or "ConvertVectorToPosition":return In("Position","Vector");
            case "MakeVector":{
                var (X,Y,Z)=(In("X"),In("Y"),In("Z"));
                double One(Niagara.Value? Item,double T,double R){
                    if(Item is null){ return 0; }
                    return Item(T,R)[0];
                }
                return (T,R)=>[One(X,T,R),One(Y,T,R),One(Z,T,R)];
            }
            case "MakeCustomFloatFromBool" or "MakeCustomLinearColorFromBool" or "MakeCustomPositionFromBool":return In("False Float","False Linear Color","False Position");
        }
        this.Source.Miss("粒子の計算："+Node.Script);
        return null;
    }
    /// <summary>曲線の素材。色は 4 本、向きは 3 本の線を持つ。書いていない線は、点の無い線（いつも 0、色の濃さだけは 1）。</summary>
    private static Niagara.Value Curves(UnrealObject Curve){
        string[] Names=["Curve"];
        if(Curve.Class.Contains("ColorCurve",StringComparison.Ordinal)){ Names=["RedCurve","GreenCurve","BlueCurve","AlphaCurve"]; } else if(Curve.Class.EndsWith("Curve2",StringComparison.Ordinal)||Curve.Class.Contains("Vector2D",StringComparison.Ordinal)){ Names=["XCurve","YCurve"]; } else if(Curve.Class.Contains("Vector4",StringComparison.Ordinal)){ Names=["XCurve","YCurve","ZCurve","WCurve"]; } else if(Curve.Class.Contains("Vector",StringComparison.Ordinal)){ Names=["XCurve","YCurve","ZCurve"]; }
        var Lines=Names.Select(Name=>Keys(UnrealText.Struct(Curve.Get(Name)).GetValueOrDefault("Keys"))).ToArray();
        return (T,_)=>[.. Lines.Select((Line,Index)=>{
            var None=0.0;
            if(Names[Index]=="AlphaCurve"){ None=1; }
            return At(Line,T,None);
        })];
    }
    /// <summary>曲線の点 1 つ。<c>Mode</c> は、次の点までの結び方。<c>Arrive</c> と <c>Leave</c> は、点の前と後ろの傾き。</summary>
    internal readonly record struct CurveKey(double Time,double Value,string Mode="RCIM_Linear",double Arrive=0,double Leave=0);
    internal static CurveKey[] Keys(string? Text){
        if(Text is null||Text.Length<3){ return []; }
        return [.. UnrealText.Split(Text[1..^1]).Select(static Item=>{
            var Key=UnrealText.Struct(Item);
            double Of(string Name)=>UnrealText.Number(Key.GetValueOrDefault(Name),0);
            return new CurveKey(Of("Time"),Of("Value"),Key.GetValueOrDefault("InterpMode","RCIM_Linear"),Of("ArriveTangent"),Of("LeaveTangent"));
        })];
    }
    internal static double At(CurveKey[] Line,double T,double None){
        if(Line.Length==0){ return None; }
        if(T<=Line[0].Time){ return Line[0].Value; }
        for(var Index=1;Index<Line.Length;Index++){
            var (Before,After)=(Line[Index-1],Line[Index]);
            if(T<After.Time||T==After.Time&&Index==Line.Length-1){ return Between(Before,After,T); }
        }
        return Line[^1].Value;
    }
    /// <summary>UE の <c>FRichCurve</c> と同じ結び方。重み付きの傾きは、重みを使わずに読む。</summary>
    private static double Between(CurveKey Before,CurveKey After,double T){
        var Wide=After.Time-Before.Time;
        if(Wide<=0){ return After.Value; }
        if(Before.Mode=="RCIM_Constant"){
            if(T<After.Time){ return Before.Value; }
            return After.Value;
        }
        var Part=(T-Before.Time)/Wide;
        if(Before.Mode!="RCIM_Cubic"){ return Before.Value+(After.Value-Before.Value)*Part; }
        var (First,Second)=(Before.Value+Before.Leave*Wide/3,After.Value-After.Arrive*Wide/3);
        var Left=1-Part;
        return Left*Left*Left*Before.Value+3*Left*Left*Part*First+3*Left*Part*Part*Second+Part*Part*Part*After.Value;
    }
    /// <summary>図には出てくるが、見た目への影響が無いか、エンジンがいつもしている部品。</summary>
    private static readonly HashSet<string> Quiet=new(StringComparer.Ordinal){
        "SystemState","EmitterState","ParticleState","SolveForcesAndVelocity","CalculateSizeAndRotationalInertiaByMass","CalculateMassAndRotationalInertiaByVolume","CalculateAccurateVelocity","FindKineticAndPotentialEnergy","CalculateParticleRadius",
    };
    /// <summary>項目 1 つを決める。使った利用者の値は、実行中に変えられるように控える。</summary>
    private Niagara.Value? Take(Niagara.Plan Plan,string Use,string Title,params string[] Names){
        this.Touched.Clear();
        foreach(var Name in Names){
            if(this.Input(Title,Name) is not { } Found){ continue; }
            if(Use.Length>0){
                foreach(var User in this.Touched){ Plan.Uses.TryAdd(User,Use); }
            }
            return Found;
        }
        return null;
    }
    private double Number(Niagara.Plan Plan,string Use,string Title,string Name,double Fallback){
        if(this.Take(Plan,Use,Title,Name) is not { } Found){ return Fallback; }
        return Found(0.5,0.5)[0];
    }
    /// <summary>「名前 Min」と「名前 Max」があれば乱数の幅、無ければ「名前」。</summary>
    private Niagara.Value? Range(Niagara.Plan Plan,string Use,string Title,string Name){
        var (Low,High)=(this.Take(Plan,Use,Title,Name+" Min",Name+" Minimum"),this.Take(Plan,Use,Title,Name+" Max",Name+" Maximum"));
        if(Low is null||High is null){ return this.Take(Plan,Use,Title,Name)??Low??High; }
        return (T,R)=>Both(Low(T,R),High(T,R),(X,Y)=>X+(Y-X)*R);
    }
    private static double[] Three(double[] Value)=>[Value[0],Value[Math.Min(1,Value.Length-1)],Value[Math.Min(2,Value.Length-1)]];
    private static double[] Four(double[] Value){
        if(Value.Length>3){ return [.. Value[..4]]; }
        return [.. Three(Value),1];
    }
    private static string Switch(Node Node,string Name)=>Node.Pins.Find(Item=>!Item.Output&&Item.Name==Name)?.Default??"";
    internal void Read(Niagara.Plan Plan){
        // 流体の箱は、粒子ではなく格子で計算する。
        if(this.Modules.Exists(static Item=>Item.Script.Contains("Grid3D_Gas",StringComparison.Ordinal)||Item.Script.Contains("Grid2D_Gas",StringComparison.Ordinal))){
            var Size=this.Constants.Where(static Item=>Item.Key.EndsWith("World Grid Extents",StringComparison.Ordinal)||Item.Key.EndsWith("WorldGridExtents",StringComparison.Ordinal)||Item.Key.EndsWith("World Space Size",StringComparison.Ordinal)).Select(static Item=>Item.Value).FirstOrDefault(static Item=>Item.Length>=2&&Item[0]>1);
            Size??=[300,300,400];
            if(Size.Length==2){ Size=[Size[0],Size[0]*0.25,Size[1]]; }
            Plan.Gas=[.. Size.Select(static Item=>Math.Clamp(Item,50,3000))];
            if(this.Modules.Exists(static Item=>Item.Script.Contains("Fire",StringComparison.OrdinalIgnoreCase))||new[]{ "Fire","Explosion","Torch" }.Any(Name=>this.Whole.Contains(Name,StringComparison.OrdinalIgnoreCase))){ (Plan.Fire,Plan.Heat)=(30000,6); }
            return;
        }
        var Duration=5.0;
        foreach(var Item in this.Modules){
            var D=Item.Title;
            switch(Item.Script){
                case "EmitterState":
                    Duration=this.Number(Plan,"",D,"Loop Duration",Duration);
                    Plan.Delay=this.Number(Plan,"",D,"Loop Delay",0);
                    // 0 はずっと繰り返す、1 は一度だけ。
                    Plan.Once|=Switch(Item,"Loop Behavior")=="NewEnumerator1";
                    break;
                case "ParticleState":
                    if(Switch(Item,"Kill Particles When Lifetime Has Elapsed")=="false"){ Plan.Life_(100000,100000); }
                    break;
                case "SpawnRate":Plan.Rate+=Math.Max(this.Number(Plan,"出す数",D,"SpawnRate",0),0);break;
                case "SpawnBurst_Instantaneous":
                    Plan.Burst+=(int)Math.Max(this.Number(Plan,"",D,"Spawn Count",0),0);
                    Plan.Delay+=Math.Max(this.Number(Plan,"",D,"Spawn Time",0),0);
                    break;
                case "SpawnParticlesInGrid":
                    Plan.Burst+=(int)(Math.Max(this.Number(Plan,"",D,"X Count",1),1)*Math.Max(this.Number(Plan,"",D,"Y Count",1),1)*Math.Max(this.Number(Plan,"",D,"Z Count",1),1));
                    break;
                case "GridLocation":
                    if(this.Take(Plan,"",D,"XYZ Dimensions") is { } Wide){ Plan.Half=[.. Three(Wide(0.5,0.5)).Select(static Value=>Value/2)]; }
                    this.Move(Plan,D,"Offset");
                    break;
                case "InitializeParticle":this.Begin(Plan,D);break;
                case "ShapeLocation":this.Shape(Plan,D);break;
                case "SphereLocation":
                    Plan.Round=true;
                    Plan.Half=Cube(this.Number(Plan,"",D,"Sphere Radius",100));
                    this.Move(Plan,D,"Offset");
                    break;
                case "BoxLocation":
                    if(this.Take(Plan,"",D,"Box Size") is { } Box){ Plan.Half=[.. Three(Box(0.5,0.5)).Select(static Value=>Value/2)]; }
                    this.Move(Plan,D,"Box Offset");
                    break;
                case "AddVelocity":this.Push(Plan,D);break;
                case "AddVelocityInCone":
                    if(this.Take(Plan,"",D,"Velocity Strength","Velocity") is { } Strong){ Plan.Cone(this.Axis(Plan,D,"Cone Axis"),this.Number(Plan,"",D,"Cone Angle",45),Strong(0,0)[0],Strong(0,1)[0]); }
                    break;
                case "ApplyInitialForces":break;
                case "GravityForce":
                    if(this.Take(Plan,"",D,"Gravity") is { } Fall){ Plan.Gravity-=Three(Fall(0.5,0.5))[2]*0.01; } else { Plan.Gravity+=9.8; }
                    break;
                case "AccelerationForce":
                    if(this.Take(Plan,"",D,"Acceleration") is { } Pull){ Plan.Gravity-=Three(Pull(0.5,0.5))[2]*0.01; }
                    break;
                case "Drag":Plan.Drag+=Math.Max(this.Number(Plan,"",D,"Drag",1),0);break;
                case "CurlNoiseForce":
                    Plan.Turbulence+=this.Number(Plan,"",D,"Noise Strength",50)*0.01;
                    Plan.TurbulenceDetail=Math.Clamp(this.Number(Plan,"",D,"Noise Frequency",50)*0.02,0.05,8);
                    break;
                case "PointAttractionForce":Plan.Attraction+=this.Number(Plan,"",D,"Attraction Strength",this.Number(Plan,"",D,"AttractionStrength",100))*0.01;break;
                case "VortexForce" or "VortexVelocity":Plan.Vortex+=this.Number(Plan,"",D,"Vortex Force Amount",this.Number(Plan,"",D,"Velocity Amount",100))*0.01;break;
                case "Collision":
                    Plan.Collides=true;
                    Plan.Bounce=Math.Clamp(this.Number(Plan,"",D,"Restitution",0.4),0,1);
                    break;
                case "ScaleColor":this.Tint(Plan,this.Take(Plan,"色",D,"Scale RGB"),this.Take(Plan,"",D,"Scale Alpha"),this.Take(Plan,"色",D,"Scale RGBA","Scale Color"));break;
                case "Color":
                    if(this.Take(Plan,"色",D,"Color") is { } Paint){ Plan.Tint=(T,R)=>Four(Paint(T,R)); }
                    this.Tint(Plan,this.Take(Plan,"色",D,"Scale Color"),this.Take(Plan,"",D,"Scale Alpha"),null);
                    break;
                case "ScaleSpriteSize" or "SpriteSizeScale":
                    if(this.Take(Plan,"",D,"Uniform Curve Sprite Scale","Uniform Scale Factor","Scale Factor") is { } Grow&&Enumerable.Range(0,11).Any(Step=>Math.Abs(Grow(Step/10.0,0.5)[0])>1e-4)){
                        var (Old,Size)=(Plan.SpriteSize,this.Take(Plan,"",D,"Uniform Curve Scale"));
                        Plan.SpriteSize=(T,R)=>{
                            var Now=Both(Old(T,R),Grow(T,R),static (X,Y)=>X*Y);
                            if(Size is null){ return Now; }
                            return Both(Now,Size(T,R),static (X,Y)=>X*Y);
                        };
                    }
                    break;
                case "ScaleMeshSize":
                    if(this.Take(Plan,"",D,"Scale Factor","Uniform Scale Factor") is { } Swell){
                        var Old=Plan.Scale;
                        Plan.Scale=(T,R)=>Both(Old(T,R),Swell(T,R),static (X,Y)=>X*Y);
                    }
                    break;
                default:
                    if(D.StartsWith("Spawn_From_NDC",StringComparison.Ordinal)||D.StartsWith("SpawnFromDataChannel",StringComparison.Ordinal)){
                        // 通り道に届いた 1 行ごとに出る。数は、少ない方と多い方の真ん中。
                        var Least=this.Number(Plan,"",D,"Min Count",this.Number(Plan,"",D,"Spawn Count Min",this.Number(Plan,"",D,"Min Spawn Count",1)));
                        var Most=this.Number(Plan,"",D,"Max Count",this.Number(Plan,"",D,"Spawn Count Max",this.Number(Plan,"",D,"Max Spawn Count",1)));
                        Plan.Burst+=(int)Math.Max(Math.Ceiling((Least+Most)/2),1);
                        Plan.Channel=this.Channel;
                        break;
                    }
                    if(D.StartsWith("Init_Particle_From_NDC",StringComparison.Ordinal)||D.StartsWith("Init_data_channel",StringComparison.Ordinal)||Item.Script=="CompleteIfUnused"){ break; }
                    if(!Quiet.Contains(Item.Script)){ this.Source.Miss("粒子の部品："+Item.Script); }
                    break;
            }
        }
        if(Plan.Burst>0&&!Plan.Once){ Plan.Period=Math.Max(Duration,0.05); }
        // 乱れは、空気の流れとして効く。抵抗が無いと何も起きないので、力と同じ強さになるように直す。
        if(Plan.Turbulence>0){
            Plan.Drag=Math.Max(Plan.Drag,0.2);
            Plan.Turbulence/=Plan.Drag;
        }
    }
    private static double[] Cube(double Radius)=>[Radius,Radius,Radius];
    private void Move(Niagara.Plan Plan,string D,string Name){
        if(this.Take(Plan,"",D,Name) is { } Moved){ Plan.Offset=Both(Plan.Offset,Three(Moved(0.5,0.5)),static (X,Y)=>X+Y); }
    }
    private double[] Axis(Niagara.Plan Plan,string D,string Name){
        if(this.Take(Plan,"",D,Name) is { } Found){ return Three(Found(0.5,0.5)); }
        return [0,0,1];
    }
    private void Begin(Niagara.Plan Plan,string D){
        if(this.Range(Plan,"寿命",D,"Lifetime") is { } Life&&Plan.Life<10000){
            var (A,B)=(Life(0,0)[0],Life(0,1)[0]);
            Plan.Life_(Math.Min(A,B),Math.Max(A,B));
        }
        if(this.Range(Plan,"色",D,"Color") is { } Color){ Plan.Tint=(T,R)=>Four(Color(T,R)); }
        if((this.Range(Plan,"大きさ",D,"Uniform Sprite Size")??this.Range(Plan,"大きさ",D,"Sprite Size")) is { } Size){ Plan.SpriteSize=Size; }
        if((this.Range(Plan,"",D,"Mesh Uniform Scale")??this.Range(Plan,"",D,"Mesh Scale")) is { } Scale){ Plan.Scale=Scale; }
        this.Move(Plan,D,"Position Offset");
    }
    private void Shape(Niagara.Plan Plan,string D){
        bool Has(string Name)=>this.Constants.ContainsKey(D+"."+Name)||this.Written.ContainsKey(D+"."+Name);
        double N(string Name,double Fallback)=>this.Number(Plan,"",D,Name,Fallback);
        // 使う形に要る入力だけが書いてある。
        if(Has("Box Size")){
            if(this.Take(Plan,"",D,"Box Size") is { } Box){ Plan.Half=[.. Three(Box(0.5,0.5)).Select(static Value=>Value/2)]; }
        } else if(Has("Large Radius")){
            var (Large,Small)=(N("Large Radius",100),N("Handle Radius",25));
            (Plan.Round,Plan.Half)=(true,[Large+Small,Large+Small,Small]);
        } else if(Has("Ring Radius")){
            var Ring=N("Ring Radius",100);
            (Plan.Round,Plan.Half)=(true,[Ring,Ring,0]);
        } else if(Has("Cylinder Radius")||Has("Cylinder Height")){
            var (Wide,Tall)=(N("Cylinder Radius",100),N("Cylinder Height",100));
            (Plan.Round,Plan.Half)=(true,[Wide,Wide,Tall/2]);
        } else if(Has("Cone Length")){
            var Long=N("Cone Length",100);
            var Wide=Long*Math.Tan(Math.Min(N("Cone Angle",45)/2,80)*Math.PI/180);
            (Plan.Round,Plan.Half)=(true,[Wide,Wide,Long/2]);
        } else { (Plan.Round,Plan.Half)=(true,Cube(N("Sphere Radius",100))); }
        if(this.Take(Plan,"",D,"Non Uniform Scale") is { } Scale){ Plan.Half=Both(Plan.Half,Three(Scale(0.5,0.5)),static (X,Y)=>X*Y); }
        this.Move(Plan,D,"Offset");
    }
    private void Push(Niagara.Plan Plan,string D){
        var Size=this.Number(Plan,"",D,"Velocity Speed Scale",1);
        if(this.Constants.ContainsKey(D+".Cone Angle")){
            if((this.Range(Plan,"速さ",D,"Velocity Speed")??this.Range(Plan,"速さ",D,"Velocity Strength")) is { } Strong){ Plan.Cone(this.Axis(Plan,D,"Cone Axis"),this.Number(Plan,"",D,"Cone Angle",45),Strong(0,0)[0]*Size,Strong(0,1)[0]*Size); }
        } else if(this.Constants.ContainsKey(D+".Velocity Origin")||this.Constants.ContainsKey(D+".Origin Offset")){
            if((this.Range(Plan,"速さ",D,"Velocity Speed")??this.Range(Plan,"速さ",D,"Velocity Strength")) is { } Out){ Plan.Burst_(Out(0,0)[0]*Size,Out(0,1)[0]*Size); }
        } else if(this.Range(Plan,"",D,"Velocity") is { } Straight){
            Plan.Push([.. Three(Straight(0,0)).Select(Item=>Item*Size)],[.. Three(Straight(0,1)).Select(Item=>Item*Size)]);
        }
    }
    private void Tint(Niagara.Plan Plan,Niagara.Value? Colors,Niagara.Value? Alpha,Niagara.Value? All){
        var Old=Plan.Tint;
        Plan.Tint=(T,R)=>{
            var Now=Four(Old(T,R));
            if(All is not null){ Now=Both(Now,Four(All(T,R)),static (X,Y)=>X*Y); }
            if(Colors is not null){
                var By=Three(Colors(T,R));
                Now=[Now[0]*By[0],Now[1]*By[1],Now[2]*By[2],Now[3]];
            }
            if(Alpha is not null){ Now[3]*=Alpha(T,R)[0]; }
            return Now;
        };
    }
}
/// <summary>軽い放出元（NiagaraStatelessEmitter）を読む。部品の種類は決まっていて、図は無い。</summary>
internal static class Stateless{
    private static double[] Channels(string? Text){
        if(Text is null){ return []; }
        if(Text[0]!='('){ return [UnrealText.Number(Text,0)]; }
        var Values=UnrealText.Struct(Text);
        foreach(var Names in new[]{ "R,G,B,A","X,Y,Z,W" }){
            if(!Names.Split(',').Any(Values.ContainsKey)){ continue; }
            return [.. Names.Split(',').Where((Name,Index)=>Index<3||Values.ContainsKey(Name)).Select(Name=>UnrealText.Number(Values.GetValueOrDefault(Name),0))];
        }
        return [];
    }
    /// <summary>値の決め方（決まった値、乱数の幅、曲線、利用者の値）。</summary>
    private static Niagara.Value? Of(string? Text,Reader Reader,Niagara.Plan Plan,string Use,Dictionary<string,double[]> Users,double[] Fallback){
        var Values=UnrealText.Struct(Text);
        var Mode=Values.GetValueOrDefault("Mode","");
        if(Mode=="Binding"){
            var Name=UnrealText.Unquote(UnrealText.Struct(Values.GetValueOrDefault("ParameterBinding")).GetValueOrDefault("Name",""));
            if(!Users.TryGetValue(Name,out var User)){ return null; }
            if(Use.Length>0){ Plan.Uses.TryAdd(Name[(Name.IndexOf('.')+1)..],Use); }
            return (_,_)=>User;
        }
        if(Mode.EndsWith("Curve",StringComparison.Ordinal)&&Values.TryGetValue("ChannelCurves",out var Curves)){
            var Lines=UnrealText.Split(Curves[1..^1]).Select(static Item=>Reader.Keys(UnrealText.Struct(Item).GetValueOrDefault("Keys"))).ToArray();
            return (T,_)=>[.. Lines.Select(Line=>Reader.At(Line,T,1))];
        }
        var (Low,High)=(Channels(Values.GetValueOrDefault("Min")),Channels(Values.GetValueOrDefault("Max")));
        if(Low.Length==0&&High.Length==0){
            if(Fallback.Length==0){ return null; }
            return (_,_)=>Fallback;
        }
        if(Low.Length==0){ Low=[.. High.Select((_,Index)=>Fallback.ElementAtOrDefault(Index))]; }
        if(High.Length==0){ High=Low; }
        return (_,R)=>[.. Low.Select((Item,Index)=>Item+(High[Math.Min(Index,High.Length-1)]-Item)*R)];
    }
    internal static void Read(Reader Reader,Niagara.Plan Plan){
        var Object=Reader.Object;
        var Users=Reader.Known;
        foreach(var (Name,Text) in Object.Properties.Where(static Pair=>Pair.Key.StartsWith("SpawnInfos(",StringComparison.Ordinal))){
            var Info=UnrealText.Struct(Text);
            if(!UnrealText.Bool(Info.GetValueOrDefault("bEnabled"),true)){ continue; }
            if(Info.GetValueOrDefault("Type")=="Rate"){ Plan.Rate+=(Of(Info.GetValueOrDefault("Rate"),Reader,Plan,"出す数",Users,[60])??(static (_,_)=>[60]))(0.5,0.5)[0]; } else {
                Plan.Burst+=(int)(Of(Info.GetValueOrDefault("Amount"),Reader,Plan,"",Users,[1])??(static (_,_)=>[1]))(0.5,0.5)[0];
            }
        }
        var State=UnrealText.Struct(Object.Get("EmitterState"));
        Plan.Once=State.GetValueOrDefault("LoopBehavior")=="Once";
        if(Plan.Burst>0&&!Plan.Once){ Plan.Period=(Of(State.GetValueOrDefault("LoopDuration"),Reader,Plan,"",Users,[1])??(static (_,_)=>[1]))(0.5,0.5)[0]; }
        foreach(var Module in Object.Children.Where(static Item=>Item.Class.Contains(".NiagaraStatelessModule_",StringComparison.Ordinal)&&UnrealText.Bool(Item.Get("bModuleEnabled"),true))){
            Niagara.Value? V(string Name,string Use,params double[] Fallback)=>Of(Module.Get(Name),Reader,Plan,Use,Users,Fallback);
            switch(Module.Class[(Module.Class.LastIndexOf('_')+1)..]){
                case "InitializeParticle":
                    if(V("LifetimeDistribution","寿命",1) is { } Life){ Plan.Life_(Life(0,0)[0],Life(0,1)[0]); }
                    if(V("ColorDistribution","色") is { } Color){ Plan.Tint=(T,R)=>[.. Color(T,R),.. new double[]{ 1,1,1,1 }.Skip(Color(T,R).Length)]; }
                    if(V("SpriteSizeDistribution","大きさ",10) is { } Size){ Plan.SpriteSize=Size; }
                    if(V("MeshScaleDistribution","",1) is { } Scale){ Plan.Scale=Scale; }
                    break;
                case "AddVelocity":
                    switch(Module.Get("VelocityType")){
                        case "InCone":
                            if(V("ConeVelocityDistribution","速さ",500) is { } Cone){ Plan.Cone([0,0,1],UnrealText.Number(Module.Get("ConeAngle"),45),Cone(0,0)[0],Cone(0,1)[0]); }
                            break;
                        case "FromPoint":
                            if(V("PointVelocityDistribution","速さ",500) is { } Out){ Plan.Burst_(Out(0,0)[0],Out(0,1)[0]); }
                            break;
                        default:
                            if(V("LinearVelocityDistribution","",0,0,100) is { } Straight){ Plan.Push([.. Straight(0,0)],[.. Straight(0,1)]); }
                            break;
                    }
                    break;
                case "GravityForce":Plan.Gravity-=(V("GravityDistribution","",0,0,-980)??(static (_,_)=>[0,0,-980]))(0.5,0.5)[^1]*0.01;break;
                case "AccelerationForce":Plan.Gravity-=(V("AccelerationDistribution","",0,0,0)??(static (_,_)=>[0,0,0]))(0.5,0.5)[^1]*0.01;break;
                case "Drag":Plan.Drag+=(V("DragDistribution","",1)??(static (_,_)=>[1]))(0.5,0.5)[0];break;
                case "CurlNoiseForce":
                    Plan.Drag=Math.Max(Plan.Drag,0.2);
                    Plan.Turbulence=UnrealText.Number(Module.Get("NoiseStrength"),100)*0.01/Plan.Drag;
                    break;
                case "ShapeLocation":Shape(Module,V,Plan);break;
                case "ScaleColor":
                    if(V("ScaleDistribution","") is { } By){
                        var Old=Plan.Tint;
                        Plan.Tint=(T,R)=>[.. Old(T,R).Zip(By(T,R).Concat([1,1,1,1]),static (X,Y)=>X*Y)];
                    }
                    break;
                case "ScaleSpriteSize":
                    if(V("ScaleDistribution","") is { } Grow){
                        var Old=Plan.SpriteSize;
                        Plan.SpriteSize=(T,R)=>[.. Old(T,R).Select(Item=>Item*Grow(T,R)[0])];
                    }
                    break;
                case "ScaleMeshSize":
                    if(V("ScaleDistribution","") is { } Swell){
                        var Old=Plan.Scale;
                        Plan.Scale=(T,R)=>[.. Old(T,R).Select(Item=>Item*Swell(T,R)[0])];
                    }
                    break;
            }
        }
    }
    private static void Shape(UnrealObject Module,Func<string,string,double[],Niagara.Value?> V,Niagara.Plan Plan){
        double N(string Name,double Fallback)=>(V(Name,"",[Fallback])??((_,_)=>[Fallback]))(0.5,1)[0];
        switch(Module.Get("ShapePrimitive")){
            case "Box" or "Plane":
                var Box=(V("BoxSize","",[100,100,100])??(static (_,_)=>[100,100,100]))(0.5,1);
                Plan.Half=[Box[0]/2,Box[Math.Min(1,Box.Length-1)]/2,Box[Math.Min(2,Box.Length-1)]/2];
                if(Module.Get("ShapePrimitive")=="Plane"){ Plan.Half[2]=0; }
                break;
            case "Cylinder":(Plan.Round,Plan.Half)=(true,[N("CylinderRadius",100),N("CylinderRadius",100),N("CylinderHeight",100)/2]);break;
            case "Ring":(Plan.Round,Plan.Half)=(true,[N("RingRadius",100),N("RingRadius",100),0]);break;
            default:(Plan.Round,Plan.Half)=(true,[N("SphereRadius",100),N("SphereRadius",100),N("SphereRadius",100)]);break;
        }
    }
}
