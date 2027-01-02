using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport.Surfaces;
/// <summary>式の種類ごとの直し方。UE が文字に書かないのは既定と同じ値なので、既定値はここに持つ。</summary>
internal sealed partial class SurfaceCompiler{
    /// <summary>値をそのまま先へ渡すだけの式なら、その先。線がつながっていなければ Link は null。</summary>
    private (Scope Scope,Link? Link)? Through(Scope Scope,UnrealObject Node,int Output){
        Link? In(string Name)=>Link.Read(Node.Get(Name));
        Link? First(params string[] Names)=>Names.Select(In).FirstOrDefault(static Item=>Item is not null);
        switch(MaterialFile.ShortClass(Node.Class)["MaterialExpression".Length..]){
            case "Reroute" or "NamedRerouteDeclaration":return (Scope,In("Input"));
            case "NamedRerouteUsage":{
                if(Link.Name(Node.Get("Declaration")) is{}Name&&Scope.File.Find(Name) is not null){return (Scope,new(Name,0,""));}
                var Id=Node.Get("DeclarationGuid");
                return (Scope,Scope.File.All("MaterialExpressionNamedRerouteDeclaration").Where(Item=>Item.Get("VariableGuid")==Id).Select(static Item=>new Link(Item.Name,0,"")).FirstOrDefault());
            }
            case "StaticSwitch":{
                var On=UnrealText.Bool(Node.Get("DefaultValue"),false);
                if(this.Evaluate(Scope,In("Value")) is{Kind:ValueKind.Switch}Switch){On=Switch.Code=="true";}
                return (Scope,In(On?"A":"B"));
            }
            case "StaticSwitchParameter":return (Scope,In(this.Switch(Scope,Node)?"A":"B"));
            // 高い画質の側を選ぶ。
            case "FeatureLevelSwitch":return (Scope,First("Inputs(4)","Inputs(3)","Default"));
            case "QualitySwitch":return (Scope,First("Inputs(3)","Inputs(1)","Default"));
            case "ShadingPathSwitch":return (Scope,First("Inputs(0)","Default"));
            case "RayTracingQualitySwitch" or "PathTracingQualitySwitch":return (Scope,In("Normal"));
            case "GIReplace" or "NaniteReplace":return (Scope,In("Default"));
            case "PreviousFrameSwitch":return (Scope,In("CurrentFrame"));
            case "GetMaterialAttributes" when Output==0:return (Scope,In("MaterialAttributes"));
            case "Composite":{
                if(Link.Name(Node.Get("OutputExpressions")) is{}Name){return (Scope,new(Name,Output,""));}
                return (Scope,null);
            }
            case "PinBase":return (Scope,Link.Read(Node.Get($"ReroutePins({Output})")));
            case "FunctionOutput":return (Scope,In("A"));
            case "FunctionInput":{
                if(Scope.Parent is{}Caller&&(Scope.Inputs.GetValueOrDefault(Node.Get("Id")??"")??Scope.Inputs.GetValueOrDefault(UnrealText.Unquote(Node.Get("InputName")??"In"))) is{}Given){return (Caller,Given);}
                return (Scope,In("Preview"));
            }
            case "MaterialFunctionCall":return this.Call(Scope,Node,Output);
        }
        return null;
    }
    private bool Switch(Scope Scope,UnrealObject Node){
        var Name=UnrealText.Unquote(Node.Get("ParameterName")??"Param");
        if(this.Root.Overrides.Switches.TryGetValue(Name,out var Changed)||Scope.Overrides.Switches.TryGetValue(Name,out Changed)){return Changed;}
        return UnrealText.Bool(Node.Get("DefaultValue"),false);
    }
    private readonly Dictionary<string,Scope?> Calls=new(StringComparer.Ordinal);
    private (Scope Scope,Link? Link)? Call(Scope Scope,UnrealObject Node,int Output){
        var Key=Scope.Key+"/"+Node.Name;
        if(!this.Calls.TryGetValue(Key,out var Inner)){
            var Reference=UnrealText.Reference(Node.Get("MaterialFunction"));
            var File=Files.Load(Reference);
            var Overrides=Scope.Overrides;
            if(File?.Class.EndsWith("Instance",StringComparison.Ordinal)==true){
                Overrides=new();
                var Chain=new List<MaterialFile>();
                for(;File?.Class.EndsWith("Instance",StringComparison.Ordinal)==true&&Chain.Count<20;File=Files.Load(UnrealText.Reference(File.Main.Get("Parent")))){Chain.Insert(0,File);}
                foreach(var Item in Chain){Overrides.Take(Item.Main);}
            }
            if(File is null){
                this.Missing.Add(Contracts.UiText.T("材質の関数：","Material function: ","Función de material: ","材质函数：","머티리얼 함수: ")+Reference);
            }else{
                Inner=new(File,Key,Scope,Overrides);
                foreach(var (Index,Text) in Node.Rows("FunctionInputs")){
                    var Row=UnrealText.Struct(Text);
                    var Given=Link.Read(Row.GetValueOrDefault("Input"));
                    if(Row.TryGetValue("ExpressionInputId",out var Id)){Inner.Inputs[Id]=Given;}
                    if(UnrealText.Struct(Row.GetValueOrDefault("Input")).TryGetValue("InputName",out var Name)){Inner.Inputs.TryAdd(UnrealText.Unquote(Name),Given);}
                }
            }
            this.Calls.Add(Key,Inner);
        }
        if(Inner is null){return (Scope,null);}
        var Wanted=UnrealText.Struct(Node.Get($"FunctionOutputs({Output})")).GetValueOrDefault("ExpressionOutputId");
        var Outputs=Inner.File.All("MaterialExpressionFunctionOutput").ToArray();
        var Found=Outputs.FirstOrDefault(Item=>Item.Get("Id")==Wanted);
        if(Found is null&&Outputs.Length==1){Found=Outputs[0];}
        if(Found is null){return (Scope,null);}
        return (Inner,new(Found.Name,0,""));
    }
    private Value Node(Scope Scope,UnrealObject Node,int Output){
        var Class=MaterialFile.ShortClass(Node.Class)["MaterialExpression".Length..];
        if(this.Through(Scope,Node,Output) is{}Next){
            var Passed=this.Evaluate(Next.Scope,Next.Link);
            if(Class!="FunctionInput"){return Passed??Value.Constant(0);}
            var Type=Node.Get("InputType")??"FunctionInput_Vector3";
            var Size=Type switch{"FunctionInput_Scalar"=>1,"FunctionInput_Vector2"=>2,"FunctionInput_Vector3"=>3,"FunctionInput_Vector4"=>4,_=>0};
            if(Passed is null){
                if(Type=="FunctionInput_StaticBool"){return new(ValueKind.Switch,Numbers.Vector(Node.Get("PreviewValue"),"X")[0]!=0?"true":"false",0);}
                if(Type.StartsWith("FunctionInput_Texture",StringComparison.Ordinal)){return this.Texture(null,"",null);}
                if(Size==0){return this.Lack(Contracts.UiText.T("関数の入口に値が無い：","Function input has no value: ","La entrada de la función no tiene valor: ","函数输入没有值：","함수 입력에 값이 없음: ")+Type);}
                return this.Vector(Numbers.Vector(Node.Get("PreviewValue"),"XYZW"[..Size]));
            }
            if(Size>0){return Passed.Cast(Size);}
            return Passed;
        }
        Value In(string Name,double Fallback=0)=>this.Input(Scope,Node,Name,Fallback);
        Value? Linked(string Name)=>this.Evaluate(Scope,Link.Read(Node.Get(Name)));
        double Number(string Name,double Fallback)=>UnrealText.Number(Node.Get(Name),Fallback);
        Value One(string Function,string Name="Input"){
            var X=In(Name);
            return this.Keep($"{Function}({X.Code})",X.Size);
        }
        Value Two(string A,string B,double ConstA,double ConstB,Func<string,string,string> Write,string NameA="ConstA",string NameB="ConstB")=>
            this.Join(this.Input(Scope,Node,A,NameA,ConstA),this.Input(Scope,Node,B,NameB,ConstB),Write);
        string Name(string Fallback)=>UnrealText.Unquote(Node.Get("ParameterName")??Fallback);
        Value Masked(Value Full,params string[] Outputs)=>Full.Pick(Output<Outputs.Length?Outputs[Output]:"");
        string[] Color=["rgb","r","g","b","a","rgba"];
        switch(Class){
            case "Constant":return Value.Constant(Number("R",0));
            case "Constant2Vector":return Masked(this.Vector([Number("R",0),Number("G",0)]),"rg","r","g");
            case "Constant3Vector":return Masked(this.Vector(Numbers.Vector(Node.Get("Constant"),"RGB")),"rgb","r","g","b");
            case "Constant4Vector":return Masked(this.Vector(Numbers.Vector(Node.Get("Constant"))),"rgba","r","g","b","a","rgb");
            case "ScalarParameter":return this.Parameter(Name("Param"),[this.Changed(Scope,Name("Param")) is{}Fixed?UnrealText.Number(Fixed,0):Number("DefaultValue",0)]).Pick("r");
            case "VectorParameter":return Masked(this.Parameter(Name("Param"),Numbers.Vector(this.Changed(Scope,Name("Param"))??Node.Get("DefaultValue"))),Color);
            case "CollectionParameter":return this.Collection(Node);
            case "StaticBool":return new(ValueKind.Switch,UnrealText.Bool(Node.Get("Value"),false)?"true":"false",0);
            case "StaticBoolParameter":return new(ValueKind.Switch,this.Switch(Scope,Node)?"true":"false",0);
            case "DynamicParameter":{
                var Index=(int)Number("ParameterIndex",0);
                var Default=Node.Get("DefaultValue") is{}Start?Numbers.Vector(Start):[1,1,1,1];
                var Given="UePieceValues";
                var Label="Dynamic Parameter";
                if(Index>0){
                    this.PieceValues=Math.Max(this.PieceValues,Index+1);
                    Given+=Index;
                    Label+=" "+Index;
                }
                return Masked(Value.Number($"{Given}(p, {this.Parameter(Label,Default).Code})",4),"r","g","b","a","rgb","rgba");
            }
            // 粒子の値。1 個ごとの値があればそれを、無ければ材質の値を使う。
            case "ParticleColor":return Masked(Value.Number($"UePieceColor(p, {this.Parameter("Particle Color",[1,1,1,1]).Code})",4),Color);
            case "ParticleRandom":return Value.Number($"UePieceRandom(p, {this.Parameter("Particle Random",[0.5]).Pick("r").Code})",1);
            // 粒の年齢（0～1）は、1 個ごとの値の 4 組目で受け取る（渡す側は Particles/Looks.cs）。
            case "ParticleRelativeTime":
                if(Scope.File.All("MaterialExpressionDynamicParameter").Any(static Item=>Item.Get("ParameterIndex")=="3")){this.Missing.Add(Contracts.UiText.T("粒の年齢と、4 組目の値を両方読む材質：","Material that reads both particle age and the 4th dynamic parameter set: ","Material que lee la edad de la partícula y el cuarto grupo de parámetros dinámicos: ","同时读取粒子年龄和第 4 组动态参数的材质：","파티클 나이와 4번째 값 묶음을 모두 읽는 머티리얼: ")+this.Material.Package);}
                this.PieceValues=4;
                return Value.Number($"UePieceValues3(p, {this.Parameter("Particle Relative Time",[0,0,0,0]).Code}).x",1);
            case "ParticleSpeed":return this.Parameter("Particle Speed",[0]).Pick("r");
            case "ParticleRadius":return this.Parameter("Particle Radius",[50]).Pick("r");
            case "ParticleSize":return this.Parameter("Particle Size",[100,100,0,0]).Pick("rg");
            case "ParticleDirection":return this.Parameter("Particle Direction",[0,0,1,0]).Pick("rgb");
            case "PerInstanceCustomData":return this.Parameter("Instance Data "+(int)Number("DataIndex",0),[Number("ConstDefaultValue",0)]).Pick("r");
            case "PerInstanceCustomData3Vector":return this.Parameter("Instance Data3 "+(int)Number("DataIndex",0),Node.Get("ConstDefaultValue") is{}White?Numbers.Vector(White):[1,1,1,1]).Pick("rgb");
            case "PerInstanceRandom":return Value.Number($"UePieceRandom(p, {this.Parameter("Instance Random",[0.5]).Pick("r").Code})",1);
            case "Time":{
                var Period=Number("Period",0);
                if(UnrealText.Bool(Node.Get("bOverride_Period"),false)&&Period>0){return this.Keep($"fmod(p.Time, {Numbers.Text(Period)})",1);}
                return Value.Number("p.Time",1);
            }
            case "TextureCoordinate":return this.Coordinate((int)Number("CoordinateIndex",0),Number("UTiling",1),Number("VTiling",1));
            case "Add":return Two("A","B",0,1,static (A,B)=>$"{A} + {B}");
            case "Subtract":return Two("A","B",1,1,static (A,B)=>$"{A} - {B}");
            case "Multiply":return Two("A","B",0,1,static (A,B)=>$"{A} * {B}");
            case "Divide":return Two("A","B",1,2,static (A,B)=>$"{A} / {B}");
            case "Min":return Two("A","B",0,1,static (A,B)=>$"min({A}, {B})");
            case "Max":return Two("A","B",0,1,static (A,B)=>$"max({A}, {B})");
            case "Fmod":return Two("A","B",0,1,static (A,B)=>$"fmod({A}, {B})");
            case "Power":return Two("Base","Exponent",0,2,static (A,B)=>$"UePow({A}, {B})","","ConstExponent");
            case "Step":return Two("Y","X",0,1,static (A,B)=>$"step({A}, {B})","ConstY","ConstX");
            case "Arctangent2":return Two("Y","X",0,1,static (A,B)=>$"atan2({A}, {B})","","");
            case "DotProduct" or "Distance":{
                var (A,B)=this.Same(In("A"),In("B"));
                return this.Keep($"{(Class=="Distance"?"distance":"dot")}({A.Code}, {B.Code})",1);
            }
            case "CrossProduct":return this.Keep($"cross({In("A").Cast(3).Code}, {In("B").Cast(3).Code})",3);
            case "Length":return this.Keep($"length({In("Input").Code})",1);
            case "Normalize":return One("UeNormalize","VectorInput");
            case "Abs":return One("abs");
            case "Frac":return One("frac");
            case "Floor":return One("floor");
            case "Ceil":return One("ceil");
            case "Round":return One("round");
            case "Truncate":return One("trunc");
            case "Sign":return One("sign");
            case "Saturate":return One("saturate");
            case "Logarithm":return One("log");
            case "Logarithm2":return One("log2");
            case "Exponential":return One("exp");
            case "Tangent":return One("tan");
            case "Arctangent" or "ArctangentFast":return One("atan");
            case "Arcsine" or "ArcsineFast":return One("asin");
            case "Arccosine" or "ArccosineFast":return One("acos");
            case "SquareRoot":{
                var X=In("Input");
                return this.Keep($"sqrt(max({X.Code}, 0.0))",X.Size);
            }
            case "OneMinus":{
                var X=In("Input");
                return this.Keep($"1.0 - {X.Code}",X.Size);
            }
            case "Sine" or "Cosine":{
                var X=In("Input");
                var Period=Number("Period",1);
                return this.Keep($"{(Class=="Sine"?"sin":"cos")}({X.Code}{(Period>0?" * "+Numbers.Text(2*Math.PI/Period):"")})",X.Size);
            }
            case "ConstantBiasScale":{
                var X=In("Input");
                return this.Keep($"({X.Code} + {Numbers.Text(Number("Bias",1))}) * {Numbers.Text(Number("Scale",0.5))}",X.Size);
            }
            case "Clamp":{
                var X=In("Input");
                var Mode=Node.Get("ClampMode")??"";
                var (Low,High)=(this.Input(Scope,Node,"Min","MinDefault",0).Cast(X.Size).Code,this.Input(Scope,Node,"Max","MaxDefault",1).Cast(X.Size).Code);
                return this.Keep(Mode switch{"CMODE_ClampMin"=>$"max({X.Code}, {Low})","CMODE_ClampMax"=>$"min({X.Code}, {High})",_=>$"min(max({X.Code}, {Low}), {High})"},X.Size);
            }
            case "LinearInterpolate":{
                var (A,B)=this.Same(this.Input(Scope,Node,"A","ConstA",0),this.Input(Scope,Node,"B","ConstB",1));
                var T=this.Input(Scope,Node,"Alpha","ConstAlpha",0.5);
                if(A.Size==1&&T.Size>1){(A,B)=(A.Cast(T.Size),B.Cast(T.Size));}
                if(T.Size!=1){T=T.Cast(A.Size);}
                return this.Keep($"lerp({A.Code}, {B.Code}, {T.Code})",A.Size);
            }
            case "InverseLinearInterpolate":{
                var (A,B)=this.Same(this.Input(Scope,Node,"A","ConstA",0),this.Input(Scope,Node,"B","ConstB",1));
                var X=this.Input(Scope,Node,"Value","ConstValue",0);
                if(A.Size==1){(A,B)=(A.Cast(X.Size),B.Cast(X.Size));}
                var Code=$"({X.Cast(A.Size).Code} - {A.Code}) / ({B.Code} - {A.Code})";
                if(UnrealText.Bool(Node.Get("bClampResult"),false)){Code=$"saturate({Code})";}
                return this.Keep(Code,A.Size);
            }
            case "SmoothStep":{
                var X=this.Input(Scope,Node,"Value","ConstValue",0);
                return this.Keep($"smoothstep({this.Input(Scope,Node,"Min","ConstMin",0).Cast(X.Size).Code}, {this.Input(Scope,Node,"Max","ConstMax",1).Cast(X.Size).Code}, {X.Code})",X.Size);
            }
            case "If":{
                var (A,B)=(In("A").Cast(1).Code,this.Input(Scope,Node,"B","ConstB",0).Cast(1).Code);
                var (Greater,Less)=(In("AGreaterThanB"),In("ALessThanB"));
                var Equal=Linked("AEqualsB");
                var Size=Math.Max(Greater.Size,Math.Max(Less.Size,Equal?.Size??1));
                var Code=$"({A} >= {B} ? {Greater.Cast(Size).Code} : {Less.Cast(Size).Code})";
                if(Equal is not null){Code=$"(abs({A} - {B}) > {Numbers.Text(Number("EqualsThreshold",0.00001))} ? {Code} : {Equal.Cast(Size).Code})";}
                return this.Keep(Code,Size);
            }
            case "ComponentMask":return In("Input").Pick(string.Concat("RGBA".Where(Channel=>UnrealText.Bool(Node.Get(Channel.ToString()),false))).ToLowerInvariant());
            case "StaticComponentMaskParameter":{
                var Channels=string.Concat("RGBA".Where(Channel=>UnrealText.Bool(Node.Get("Default"+Channel),false))).ToLowerInvariant();
                if(this.Root.Overrides.Masks.TryGetValue(Name("Param"),out var Set)){Channels=Set;}
                return In("Input").Pick(Channels);
            }
            case "AppendVector":{
                var (A,B)=(In("A"),In("B"));
                var Size=Math.Min(4,A.Size+B.Size);
                return this.Keep($"{Value.Type(Size)}({A.Code}, {B.Cast(Size-A.Size).Code})",Size);
            }
            case "Convert":{
                // いくつかの入力の成分を、決めた出口の成分へつなぎ替える。既定のままの行（どれも 0 番）は書き出されない。
                var Size=(UnrealText.Struct(Node.Get($"ConvertOutputs({Output})")).GetValueOrDefault("Type")??"") switch{"Vector2"=>2,"Vector3"=>3,"Vector4"=>4,_=>1};
                var Parts=Enumerable.Repeat("0.0",Size).ToArray();
                var Written=Node.Rows("ConvertMappings").Select(static Row=>(Row.Index,Values:UnrealText.Struct(Row.Text))).ToList();
                if(!Written.Any(static Row=>Row.Index==0)){Written.Insert(0,(0,[]));}
                foreach(var (_,Row) in Written){
                    int At(string Key)=>(int)UnrealText.Number(Row.GetValueOrDefault(Key),0);
                    if(At("OutputIndex")!=Output||At("OutputComponentIndex")>=Size){continue;}
                    var Given=UnrealText.Struct(Node.Get($"ConvertInputs({At("InputIndex")})"));
                    var From=this.Evaluate(Scope,Link.Read(Given.GetValueOrDefault("ExpressionInput")))??this.Vector(Numbers.Vector(Given.GetValueOrDefault("DefaultValue")));
                    var Part=Math.Clamp(At("InputComponentIndex"),0,3);
                    if(Part<Math.Max(From.Size,1)){Parts[At("OutputComponentIndex")]=From.Pick("rgba"[Part].ToString()).Code;}
                }
                return this.Keep($"{Value.Type(Size)}({string.Join(", ",Parts)})",Size);
            }
            // エンジンが、どの描き方の段にも渡す共通の行。影の段でも、画面のカメラの写し方を返す（UE と同じ）。
            case "IsOrthographic":return Value.Number("ProgramRows[3].w",1);
            case "DeriveNormalZ":{
                var X=In("InXY").Cast(2).Code;
                return this.Keep($"float3({X}, sqrt(saturate(1.0 - dot({X}, {X}))))",3);
            }
            case "Desaturation":{
                var X=In("Input").Cast(3).Code;
                var Factors=this.Vector(Node.Get("LuminanceFactors") is{}Weights?Numbers.Vector(Weights,"RGB"):[0.3,0.59,0.11]);
                return this.Keep($"lerp({X}, (float3)dot({X}, {Factors.Code}), {(Linked("Fraction")??Value.Constant(1)).Cast(1).Code})",3);
            }
            case "RgbToHsv":return this.Keep($"UeRgbToHsv({In("Input").Cast(3).Code})",3);
            case "HsvToRgb":return this.Keep($"UeHsvToRgb({In("Input").Cast(3).Code})",3);
            case "BlackBody":return this.Keep($"UeBlackBody({In("Temp").Cast(1).Code})",3);
            case "HairColor":return this.Keep($"UeHairColor({In("Melanin").Cast(1).Code}, {In("Redness").Cast(1).Code}, {In("DyeColor",1).Cast(3).Code})",3);
            case "SphereMask":{
                var (A,B)=this.Same(In("A"),In("B"));
                var Hard=Linked("Hardness")??Value.Constant(Number("HardnessPercent",100)*0.01);
                return this.Keep($"saturate((1.0 - distance({A.Code}, {B.Code}) / max({this.Input(Scope,Node,"Radius","AttenuationRadius",256).Cast(1).Code}, 0.00001)) / max(1.0 - {Hard.Cast(1).Code}, 0.00001))",1);
            }
            case "Fresnel":return this.Keep($"UeFresnel({(Linked("Normal")??Value.Number("p.WorldNormal",3)).Cast(3).Code}, p.CameraVector, {this.Input(Scope,Node,"ExponentIn","Exponent",5).Cast(1).Code}, {this.Input(Scope,Node,"BaseReflectFractionIn","BaseReflectFraction",0.04).Cast(1).Code})",1);
            case "Panner":{
                var Speed=Linked("Speed")??this.Vector([Number("SpeedX",0),Number("SpeedY",0)]);
                var Move=$"{(Linked("Time")??Value.Number("p.Time",1)).Cast(1).Code} * {Speed.Cast(2).Code}";
                if(UnrealText.Bool(Node.Get("bFractionalPart"),false)){Move=$"frac({Move})";}
                return this.Keep($"{this.CoordinateOf(Scope,Node,"Coordinate").Cast(2).Code} + {Move}",2);
            }
            case "Rotator":{
                var At=this.CoordinateOf(Scope,Node,"Coordinate");
                var Turned=this.Keep($"UeRotate({At.Cast(2).Code}, {this.Vector([Number("CenterX",0.5),Number("CenterY",0.5)]).Code}, {(Linked("Time")??Value.Number("p.Time",1)).Cast(1).Code} * {Numbers.Text(Number("Speed",0.25))})",2);
                if(At.Size==3){return Value.Number($"float3({Turned.Code}, {At.Pick("b").Code})",3);}
                return Turned;
            }
            case "BumpOffset":return this.Keep($"UeBumpUv(p, {this.CoordinateOf(Scope,Node,"Coordinate").Cast(2).Code}, {In("Height").Cast(1).Code}, {this.Input(Scope,Node,"HeightRatioInput","HeightRatio",0.05).Cast(1).Code}, {Numbers.Text(Number("ReferencePlane",0.5))}).xy",2);
            case "RotateAboutAxis":return this.Keep($"UeRotateAboutAxis({In("NormalizedRotationAxis").Cast(3).Code}, {In("RotationAngle").Cast(1).Code} * {Numbers.Text(2*Math.PI/Number("Period",1))}, {In("PivotPoint").Cast(3).Code}, {In("Position").Cast(3).Code})",3);
            // 頂点で計算して、面の中をなめらかにつなぐ。
            case "VertexInterpolator":return this.Interpolate($"{Scope.Key}/{Node.Name}",()=>this.Evaluate(Scope,Link.Read(Node.Get("Input"))))??Value.Constant(0);
            case "DDX" or "DDY":{
                var X=In("Value");
                if(this.AtVertex){return Value.Number("0.0",1).Cast(X.Size);}
                return this.Keep($"{Class.ToLowerInvariant()}({X.Code})",X.Size);
            }
            case "WorldPosition":return Masked(Value.Number((Node.Get("WorldPositionShaderOffset")??"").Contains("CameraRelative",StringComparison.Ordinal)?"(p.WorldPosition - p.CameraPosition)":"p.WorldPosition",3),"rgb","rg","b");
            case "LocalPosition" or "PreSkinnedPosition":return Value.Number("p.LocalPosition",3);
            case "CameraPositionWS":return Value.Number("p.CameraPosition",3);
            case "ParticlePositionWS":return Value.Number("UePiecePosition(p)",3);
            case "ObjectPositionWS":
                if(this.AtVertex){return Value.Number("p.LocalOrigin",3);}
                return Value.Number("p.ObjectPosition",3);
            case "ActorPositionWS":return Value.Number("p.ObjectPosition",3);
            case "CameraVectorWS":return Value.Number("p.CameraVector",3);
            // 影の材質が無い向きの光は、まだ計算へ渡していない。上からの光とみなす。
            case "LightVector" or "SkyAtmosphereLightDirection" or "AtmosphericLightVector":return Value.Number("float3(0.0, 0.0, 1.0)",3);
            case "VertexNormalWS":return Value.Number("p.VertexNormal",3);
            case "PixelNormalWS":return Value.Number("p.WorldNormal",3);
            case "VertexTangentWS":return Value.Number("p.Tangent",3);
            case "TwoSidedSign":return Value.Number("p.TwoSidedSign",1);
            case "VertexColor":return Masked(Value.Number("p.VertexColor",4),Color);
            case "ReflectionVectorWS":return this.Keep($"reflect(-p.CameraVector, {(Linked("CustomWorldNormal")??Value.Number("p.WorldNormal",3)).Cast(3).Code})",3);
            case "ScreenPosition":return Output==1?Value.Number("p.SvPosition.xy",2):Value.Number("p.Input.ScreenUv",2);
            case "PixelDepth":return Value.Number("p.PixelDepth",1);
            case "SceneDepth":return Value.Number("UeSceneDepth(p)",1);
            case "DepthFade":return this.Keep($"{this.Input(Scope,Node,"InOpacity","OpacityDefault",1).Cast(1).Code} * saturate((UeSceneDepth(p) - p.PixelDepth) / max({this.Input(Scope,Node,"FadeDistance","FadeDistanceDefault",100).Cast(1).Code}, 0.00001))",1);
            case "ViewSize":return Value.Number("View.ViewSizeAndInvSize.xy",2);
            case "SceneTexelSize":return Value.Number("View.ViewSizeAndInvSize.zw",2);
            case "ViewProperty":{
                if((Node.Get("Property")??"").Contains("FieldOfView",StringComparison.Ordinal)){return Value.Number(Output==0?"(2.0 * atan(1.0 / View.CotanHalfFieldOfView))":"(0.5 / atan(1.0 / View.CotanHalfFieldOfView))",2);}
                return Value.Number(Output==0?"View.ViewSizeAndInvSize.xy":"View.ViewSizeAndInvSize.zw",2);
            }
            case "SceneColor":{
                this.ReadsScene=true;
                var At="p.Input.ScreenUv";
                if(Linked("Input") is{}Place){At=Node.Get("InputMode")=="OffsetFraction"?$"(p.Input.ScreenUv + {Place.Cast(2).Code})":Place.Cast(2).Code;}
                return Output==1?Value.Constant(1):this.Keep($"UeSceneColor(p, {At})",3);
            }
            case "SceneTexture":{
                if(Output==1){return Value.Number("View.ViewSizeAndInvSize.xy",2);}
                if(Output==2){return Value.Number("View.ViewSizeAndInvSize.zw",2);}
                var Kind=Node.Get("SceneTextureId")??"PPI_SceneColor";
                if(Kind is "PPI_SceneDepth"){
                    if(Linked("Coordinates") is{}Where){return this.Keep($"((float4)UeSceneDepthAt(p, {Where.Cast(2).Code}))",4);}
                    return Value.Number("((float4)UeSceneDepth(p))",4);
                }
                if(Kind is not("PPI_SceneColor" or "PPI_PostProcessInput0")){return this.Lack(Contracts.UiText.T("画面の途中の絵：","Intermediate screen texture: ","Textura intermedia de pantalla: ","画面中间纹理：","화면 중간 텍스처: ")+Kind,4);}
                this.ReadsScene=true;
                return this.Keep($"float4(UeSceneColor(p, {(Linked("Coordinates")??Value.Number("p.Input.ScreenUv",2)).Cast(2).Code}), 1.0)",4);
            }
            case "EyeAdaptation":return Value.Number("UeExposure()",1);
            case "EyeAdaptationInverse":{
                var X=In("LightValueInput",1).Cast(3).Code;
                return this.Keep($"{X} * lerp(1.0, 1.0 / UeExposure(), {In("AlphaInput",1).Cast(1).Code})",3);
            }
            case "ObjectRadius":return Value.Number("GetPrimitiveData(p).ObjectRadius",1);
            case "ObjectBounds":return Value.Number("GetPrimitiveData(p).ObjectBounds",3);
            case "ObjectLocalBounds" or "Bounds" or "PreSkinnedLocalBounds":return Value.Number(Output switch{
                0=>"((GetPrimitiveData(p).LocalObjectBoundsMax - GetPrimitiveData(p).LocalObjectBoundsMin) * 0.5)",1=>"(GetPrimitiveData(p).LocalObjectBoundsMax - GetPrimitiveData(p).LocalObjectBoundsMin)",
                2=>"GetPrimitiveData(p).LocalObjectBoundsMin",_=>"GetPrimitiveData(p).LocalObjectBoundsMax"},3);
            case "DistanceFieldApproxAO":return Value.Constant(1);
            case "DistanceToNearestSurface" or "DistanceFieldGradient":{
                this.ReadsDistance=true;
                var Spot=(Linked("Position")??Value.Number("p.WorldPosition",3)).Cast(3).Code;
                if(Node.Class.EndsWith("DistanceFieldGradient",StringComparison.Ordinal)){return this.Keep($"UeNearestDirection(p, {Spot})",3);}
                return this.Keep($"UeNearestDistance(p, {Spot})",1);
            }
            case "SkyLightEnvMapSample":return this.Keep($"UeSkyLight({(Linked("Direction")??Value.Number("p.WorldNormal",3)).Cast(3).Code})",3);
            case "Transform":return this.Transform(In("Input").Cast(3),Node.Get("TransformSourceType")??"TRANSFORMSOURCE_Tangent",Node.Get("TransformType")??"TRANSFORM_World");
            case "TransformPosition":return this.TransformPosition(In("Input").Cast(3),Node.Get("TransformSourceType")??"TRANSFORMPOSSOURCE_Local",Node.Get("TransformType")??"TRANSFORMPOSSOURCE_Local");
            case "Noise":{
                var Kind=(Node.Get("NoiseFunction")??"") switch{var Value_ when Value_.Contains("Value",StringComparison.Ordinal)=>1,var Cell when Cell.Contains("Voronoi",StringComparison.Ordinal)=>2,_=>0};
                return this.Keep($"UeNoise({(Linked("Position")??Value.Number("p.WorldPosition",3)).Cast(3).Code}, {Numbers.Text(Number("Scale",1))}, {Kind}, {(UnrealText.Bool(Node.Get("bTurbulence"),true)?"true":"false")}, {(int)Number("Levels",6)}, {Numbers.Text(Number("OutputMin",-1))}, {Numbers.Text(Number("OutputMax",1))}, {Numbers.Text(Number("LevelScale",2))})",1);
            }
            case "VectorNoise":{
                var At=(Linked("Position")??Value.Number("p.WorldPosition",3)).Cast(3).Code;
                return (Node.Get("NoiseFunction")??"VNF_CellnoiseALU") switch{
                    "VNF_CellnoiseALU"=>this.Keep($"UeRandom3(int3(floor({At})))",3),
                    "VNF_VoronoiALU"=>this.Keep($"UeVoronoi({At})",4),
                    _=>this.Keep($"float3(UeGradientNoise({At}), UeGradientNoise({At} + 31.7), UeGradientNoise({At} + 71.3))",3),
                };
            }
            case "TextureObject":return this.Texture(Node.Get("Texture"),Node.Get("SamplerType")??"",null);
            case "TextureObjectParameter":return this.TextureParameter(Scope,Node);
            case "TextureSample" or "TextureSampleParameter2D" or "TextureSampleParameterSubUV" or "ParticleSubUV" or "AntialiasedTextureMask" or "TextureSampleParameterCube" or "TextureSampleParameterVolume":
                return this.Sample(Scope,Node,Class,Output);
            case "TextureProperty":{
                if(Linked("TextureObject") is not{Kind:ValueKind.Texture}Image){return this.Lack(Contracts.UiText.T("画像の大きさ","Texture size","Tamaño de la textura","贴图大小","텍스처 크기"),2);}
                var Id="w"+this.Count++;
                this.Body.Append($"    uint {Id}x, {Id}y;\n    {Image.Code}.GetDimensions({Id}x, {Id}y);\n");
                return this.Keep((Node.Get("Property")??"").Contains("Texel",StringComparison.Ordinal)?$"1.0 / float2({Id}x, {Id}y)":$"float2({Id}x, {Id}y)",2);
            }
            case "CurveAtlasRowParameter":return Masked(this.Curve(Node.Get("Curve"),In("InputTime").Cast(1)),Color);
            case "LandscapeLayerCoords":return this.Keep($"p.Input.Uv0 * {Numbers.Text(1/Math.Max(Number("MappingScale",1),0.0001))}",2);
            case "LandscapeLayerBlend":return this.LandscapeBlend(Scope,Node);
            case "LandscapeLayerSample" or "LandscapeLayerWeight":return this.LayerWeight(Node.Get("ParameterName"));
            case "LandscapeVisibilityMask":return Value.Constant(1);
            case "FontSampleParameter" or "FontSample":return this.Lack(Contracts.UiText.T("文字の画像","Font texture","Textura de fuente","字体贴图","폰트 텍스처"),4);
            case "FontSignedDistance":return Value.Constant(1);
            case "HairAttributes":return Output switch{0=>Value.Number("p.Input.Uv0.y",1),1=>Value.Number("p.Input.Uv0.x",1),4=>Value.Constant(0.5),5=>Value.Number("p.Tangent",3),6=>Value.Number("p.Input.Uv0",2),7=>Value.Number("float3(1.0, 1.0, 1.0)",3),_=>Value.Constant(1)};
            case "ShadingModel":{
                var Model=Node.Get("ShadingModel")??"MSM_DefaultLit";
                this.ShadingModels.Add(Model);
                return Value.Constant(0);
            }
            case "GetMaterialAttributes":{
                var Id=Node.Get($"AttributeGetTypes({Output-1})")??"";
                return this.Member(Scope,Node,PropertyIds.GetValueOrDefault(Id)??"BaseColor");
            }
            case "BreakMaterialAttributes":return this.Member(Scope,Node,Output<Properties.Length?Properties[Output].Name:"BaseColor");
            case "Custom":return this.Custom(Scope,Node,Output);
        }
        if(Class.StartsWith("Substrate",StringComparison.Ordinal)){return this.Substrate(Scope,Node,Class,Output);}
        return this.Lack(Contracts.UiText.T("材質の式：","Material expression: ","Expresión de material: ","材质表达式：","머티리얼 표현식: ")+Class);
    }
    private string? Changed(Scope Scope,string Name)=>Scope.Overrides==this.Root.Overrides?null:Scope.Overrides.Numbers.GetValueOrDefault(Name);
    private Value Member(Scope Scope,UnrealObject Node,string Property){
        var Size=Properties.First(Item=>Item.Name==Property).Size;
        return (this.Attribute(Scope,Link.Read(Node.Get("MaterialAttributes")),Property)??Value.Number(Unset(Property),Size)).Cast(Size);
    }
    /// <summary>まとめた出力のうち、誰も設定していない物を読んだときの値。</summary>
    private static string Unset(string Property){
        if(Property=="ShadingModel"){return "0.0";}
        if(Property.StartsWith("CustomizedUV",StringComparison.Ordinal)){return "p.Input.Uv"+Math.Min(Property[^1]-'0',3);}
        return "UeDefaults(p)."+Property;
    }
    /// <summary>成分の数をそろえる。UE と同じく、1 個の値はどの数とも計算できる。</summary>
    private (Value A,Value B) Same(Value A,Value B){
        if(A.Size==B.Size){return (A,B);}
        if(A.Size==1){return (A.Cast(B.Size),B);}
        if(B.Size==1){return (A,B.Cast(A.Size));}
        var Size=Math.Min(A.Size,B.Size);
        return (A.Cast(Size),B.Cast(Size));
    }
    private Value Join(Value A,Value B,Func<string,string,string> Write){
        if(A.Kind!=ValueKind.Number||B.Kind!=ValueKind.Number){return this.Lack(Contracts.UiText.T("数でない値の計算","Arithmetic on non-numeric values","Cálculo con valores no numéricos","对非数值进行运算","숫자가 아닌 값의 계산"));}
        (A,B)=this.Same(A,B);
        return this.Keep(Write(A.Code,B.Code),A.Size);
    }
    private Value Coordinate(int Index,double U,double V){
        var Code="p.Input.Uv"+Math.Min(Index,3);
        // 頂点ごとに作り直す貼り位置（Customized UV）。頂点の計算の中では、形が持つ貼り位置のまま。
        if(!this.AtVertex&&Index<4&&this.Interpolate("CustomizedUV"+Index,()=>this.Output("CustomizedUV"+Index)?.Cast(2)) is{}Custom){Code=Custom.Code;}
        if(U==1&&V==1){return Value.Number(Code,2);}
        return this.Keep($"{Code} * float2({Numbers.Text(U)}, {Numbers.Text(V)})",2);
    }
    private Value CoordinateOf(Scope Scope,UnrealObject Node,string Name)=>this.Evaluate(Scope,Link.Read(Node.Get(Name)))??this.Coordinate((int)UnrealText.Number(Node.Get("ConstCoordinate"),0),1,1);
    private Value TextureParameter(Scope Scope,UnrealObject Node){
        var Name=UnrealText.Unquote(Node.Get("ParameterName")??"Param");
        var Path=Node.Get("Texture");
        if(Scope.Overrides!=this.Root.Overrides&&Scope.Overrides.Textures.TryGetValue(Name,out var Changed)){Path=Changed;}
        return this.Texture(Path,Node.Get("SamplerType")??"",Name);
    }
    private Value Sample(Scope Scope,UnrealObject Node,string Class,int Output){
        var Sampler=Node.Get("SamplerType")??"";
        var Image=this.Evaluate(Scope,Link.Read(Node.Get("TextureObject")));
        if(Image is not{Kind:ValueKind.Texture}){
            Image=Node.Get("ParameterName") is not null||Class.Contains("Parameter",StringComparison.Ordinal)?this.TextureParameter(Scope,Node):this.Texture(Node.Get("Texture"),Sampler,null);
        }
        // 同じ式の別の出力でも、読むのは 1 回にする。
        var Key=$"{Scope.Key}/{Node.Name}#";
        if(!this.Known.TryGetValue(Key,out var Full)){
            var At=this.CoordinateOf(Scope,Node,"Coordinates");
            var Uv=Class=="TextureSampleParameterCube"||File.Exists(this.Source.File(this.Packages[Image.Code],".hdr"))?$"UeCubeUv({At.Cast(3).Code})":At.Cast(2).Code;
            if((Node.Get("SamplerSource")??"").Contains("Clamp",StringComparison.Ordinal)){Uv=$"saturate({Uv})";}
            var Frames=Class is "ParticleSubUV" or "TextureSampleParameterSubUV";
            if(Frames){
                // 板の粒は、頂点の UV がもう今のこまを指している。ほかでは、材質の値（1 / 横の数、1 / 縦の数、ずれ）でこまを選ぶ。
                var Frame=this.Parameter("Particle SubUV",[1,1,0,0]).Code;
                Uv=this.Keep($"UePieceFrame(p, {Uv} * {Frame}.xy + {Frame}.zw)",2).Code;
            }
            var Mode=Node.Get("MipValueMode")??"TMVM_None";
            Value Mip()=>(this.Evaluate(Scope,Link.Read(Node.Get("MipValue")))??Value.Constant(Math.Max(UnrealText.Number(Node.Get("ConstMipValue"),0),0))).Cast(1);
            var Slices=1;
            if(this.Source.File(this.Packages[Image.Code],".dds") is var Raw&&File.Exists(Raw)){Slices=FloatImage.Size(Raw).Depth;}
            string Read(string Uv){
                if(Mode=="TMVM_MipLevel"){return $"{Image.Code}.SampleLevel(LinearSampler, {Uv}, {Mip().Code})";}
                if(this.AtVertex){return $"{Image.Code}.SampleLevel(LinearSampler, {Uv}, 0.0)";}
                if(Mode=="TMVM_MipBias"){return $"{Image.Code}.SampleBias(LinearSampler, {Uv}, {Mip().Code})";}
                if(Mode=="TMVM_Derivative"&&this.Evaluate(Scope,Link.Read(Node.Get("CoordinatesDX"))) is{}Dx&&this.Evaluate(Scope,Link.Read(Node.Get("CoordinatesDY"))) is{}Dy){
                    return $"{Image.Code}.SampleGrad(LinearSampler, {Uv}, {Dx.Cast(2).Code}, {Dy.Cast(2).Code})";
                }
                return $"{Image.Code}.Sample(LinearSampler, {Uv})";
            }
            var Code=Read(Uv);
            if(this.Volumes.ContainsKey(Image.Code)&&Slices==1){
                Code=$"{this.Volume(Image.Code)}.SampleLevel(LinearSampler, {At.Cast(3).Code}, 0.0)";
            }else if(Slices>1){
                var Across=FloatImage.Columns(Slices);
                Code=$"UeVolume({Image.Code}, {At.Cast(3).Code}, float2({Across}.0, {(Slices+Across-1)/Across}.0), {Slices}.0)";
            }else if(Frames){
                Code=$"lerp({Code}, {Read($"UePieceNextFrame(p, {Uv})")}, UePieceFrameBlend(p))";
            }
            if(Sampler=="SAMPLERTYPE_Normal"||Sampler=="SAMPLERTYPE_VirtualNormal"){Code=$"UeNormalSample({Code})";}
            if(Sampler is "SAMPLERTYPE_Alpha" or "SAMPLERTYPE_VirtualAlpha" or "SAMPLERTYPE_DistanceFieldFont"){Code+=".rrrr";}
            Full=this.Keep(Code,4);
            this.Known.Add(Key,Full);
        }
        if(Class=="AntialiasedTextureMask"){return Full.Pick((Node.Get("Channel")??"TCC_Alpha") switch{"TCC_Red"=>"r","TCC_Green"=>"g","TCC_Blue"=>"b",_=>"a"});}
        return Full.Pick(Output switch{0=>"rgb",1=>"r",2=>"g",3=>"b",4=>"a",_=>""});
    }
    private Value Collection(UnrealObject Node){
        var Name=UnrealText.Unquote(Node.Get("ParameterName")??"");
        var Id=Node.Get("ParameterId");
        if(Files.Load(UnrealText.Reference(Node.Get("Collection"))) is not{}Found){return this.Lack(Contracts.UiText.T("共通の値の集まり","Material parameter collection","Colección de parámetros de material","材质参数集合","머티리얼 파라미터 컬렉션"));}
        foreach(var (Key,Text) in Found.Main.Properties){
            var Scalar=Key.StartsWith("ScalarParameters(",StringComparison.Ordinal);
            if(!Scalar&&!Key.StartsWith("VectorParameters(",StringComparison.Ordinal)){continue;}
            var Row=UnrealText.Struct(Text);
            if(Row.GetValueOrDefault("Id")!=Id&&UnrealText.Unquote(Row.GetValueOrDefault("ParameterName")??"")!=Name){continue;}
            var Label=Found.Package[(Found.Package.LastIndexOf('/')+1)..]+"."+UnrealText.Unquote(Row.GetValueOrDefault("ParameterName")??Name);
            if(Scalar){return this.Parameter(Label,[UnrealText.Number(Row.GetValueOrDefault("DefaultValue"),0)]).Pick("r");}
            return this.Parameter(Label,Numbers.Vector(Row.GetValueOrDefault("DefaultValue")));
        }
        return this.Lack(Contracts.UiText.T("共通の値の集まりに無い名前","Name not in the material parameter collection","Nombre que no está en la colección de parámetros de material","材质参数集合中不存在的名称","머티리얼 파라미터 컬렉션에 없는 이름"));
    }
    /// <summary>地形の層の濃さ。取り込みの道具が、頂点の色に入れてある。</summary>
    private Value LayerWeight(string? Name){
        var Index=this.Material.Layers().IndexOf(UnrealText.Unquote(Name??""));
        if(Index is <0 or >3){return this.Lack(Contracts.UiText.T("地形の 5 つ目より後の層","Landscape layers beyond the fourth","Capas del terreno a partir de la quinta","第 5 层及之后的地形层","지형의 5번째 이후 레이어"));}
        return Value.Number("p.VertexColor."+"rgba"[Index],1);
    }
    private Value LandscapeBlend(Scope Scope,UnrealObject Node)=>this.LandscapeBlend(Scope,Node,[.. Node.Rows("Layers").Select(Item=>{
        var Row=UnrealText.Struct(Item.Text);
        return this.Evaluate(Scope,Link.Read(Row.GetValueOrDefault("LayerInput")))??this.Vector(Numbers.Vector(Row.GetValueOrDefault("ConstLayerInput"),"XYZ"));
    })]);
    /// <summary>濃さで混ぜる層は、合計が 1 になるように直してから足す。高さで混ぜる層は、高さの分だけ濃さを変える。重ねる層は、その後で上に塗る。</summary>
    private Value LandscapeBlend(Scope Scope,UnrealObject Node,Value[] Colors){
        var Rows=Node.Rows("Layers").Select(static Item=>UnrealText.Struct(Item.Text)).ToArray();
        var Weights=Rows.Select(Row=>{
            var Weight=this.LayerWeight(Row.GetValueOrDefault("LayerName"));
            if(Row.GetValueOrDefault("BlendType")!="LB_HeightBlend"){return Weight;}
            var Height=(this.Evaluate(Scope,Link.Read(Row.GetValueOrDefault("HeightInput")))??Value.Constant(UnrealText.Number(Row.GetValueOrDefault("ConstHeightInput"),0))).Cast(1);
            return this.Keep($"clamp({Weight.Code} * 2.0 - 1.0 + {Height.Code}, 0.0001, 1.0)",1);
        }).ToArray();
        bool Over(int Index)=>Rows[Index].GetValueOrDefault("BlendType")=="LB_AlphaBlend";
        var Mixed=Enumerable.Range(0,Rows.Length).Where(Index=>!Over(Index)).ToArray();
        Value? Sum=null;
        if(Mixed.Length>0){
            var Total=this.Keep($"max({string.Join(" + ",Mixed.Select(Index=>Weights[Index].Code))}, 0.0001)",1);
            foreach(var Index in Mixed){
                var Part=this.Join(Colors[Index],Value.Number($"({Weights[Index].Code} / {Total.Code})",1),static (A,B)=>$"{A} * {B}");
                Sum=Sum is null?Part:this.Join(Sum,Part,static (A,B)=>$"{A} + {B}");
            }
        }
        for(var Index=0;Index<Rows.Length;Index++){
            if(!Over(Index)){continue;}
            var Weight=Weights[Index].Code;
            Sum=this.Join(Sum??Value.Constant(0),Colors[Index],(A,B)=>$"lerp({A}, {B}, {Weight})");
        }
        return Sum??Value.Constant(0);
    }
    private Value Transform(Value X,string From,string To){
        var Code=X.Code;
        var (Start,End)=(From[(From.IndexOf('_')+1)..],To[(To.IndexOf('_')+1)..]);
        if(Start==End){return X;}
        // いったん世界の向きに直してから、行き先へ直す。まとめて描く形の Local は、頂点の計算では 1 個の向き、画素の計算では全体の向きになる。
        (Start,End)=(this.Space(Start),this.Space(End));
        Code=Start switch{"Tangent"=>$"UeTangentToWorld(p, {Code})","Local"=>$"UeObjectToWorld(p, {Code})","Instance"=>$"UeLocalToWorld(p, {Code})","View" or "Camera"=>$"UeViewToWorld({Code})",_=>Code};
        Code=End switch{"Tangent"=>$"UeWorldToTangent(p, {Code})","Local"=>$"UeWorldToObject(p, {Code})","Instance"=>$"UeWorldToLocal(p, {Code})","View" or "Camera"=>$"UeWorldToView({Code})",_=>Code};
        return this.Keep(Code,3);
    }
    private string Space(string Name){
        if(Name=="Local"&&this.AtVertex){return "Instance";}
        return Name;
    }
    private Value TransformPosition(Value X,string From,string To){
        var Code=X.Code;
        var (Start,End)=(From[(From.IndexOf('_')+1)..],To[(To.IndexOf('_')+1)..]);
        if(Start==End){return X;}
        Code=Start switch{"Local"=>$"(UeObjectToWorld(p, {Code}) + p.ObjectPosition)","Instance"=>$"(UeLocalToWorld(p, {Code}) + p.LocalOrigin)","View" or "Camera"=>$"(UeViewToWorld({Code}) + p.CameraPosition)","TranslatedWorld"=>$"({Code} + p.CameraPosition)",_=>Code};
        Code=End switch{"Local"=>$"UeWorldToObject(p, {Code} - p.ObjectPosition)","Instance"=>$"UeWorldToLocal(p, {Code} - p.LocalOrigin)","View" or "Camera"=>$"UeWorldToView({Code} - p.CameraPosition)","TranslatedWorld"=>$"({Code} - p.CameraPosition)",_=>Code};
        return this.Keep(Code,3);
    }
    /// <summary>色の曲線。等間隔に 33 点を取って、間を直線でつなぐ。</summary>
    private Value Curve(string? Path,Value Time){
        if(Files.Load(UnrealText.Reference(Path)) is not{}File){return this.Lack(Contracts.UiText.T("色の曲線","Color curve","Curva de color","颜色曲线","색상 커브"),4);}
        const int Points=33;
        var Channels=Enumerable.Range(0,4).Select(Index=>Surfaces.Curve.Read(File.Main.Get($"FloatCurves({Index})"),Index==3?1:0)).ToArray();
        var Rows=Enumerable.Range(0,Points).Select(Index=>$"float4({string.Join(", ",Channels.Select(Channel=>Numbers.Text(Channel.At(Index/(Points-1.0)))))})");
        var Name=this.Declare("curve"+File.Package,Id=>$"static const float4 {Id}Points[{Points}] = {{ {string.Join(", ",Rows)} }};\nfloat4 {Id}(float t)\n{{\n    t = saturate(t) * {Points-1}.0;\n    int i = min((int)t, {Points-2});\n    return lerp({Id}Points[i], {Id}Points[i + 1], t - i);\n}}\n");
        return this.Keep($"{Name}({Time.Code})",4);
    }
    /// <summary>同じ中身の関数は 1 つだけ書く。</summary>
    private string Declare(string Key,Func<string,string> Write){
        if(!this.FunctionNames.TryGetValue(Key,out var Name)){
            Name="F"+this.FunctionNames.Count;
            this.FunctionNames.Add(Key,Name);
            this.Functions.Append(Write(Name));
        }
        return Name;
    }
    [GeneratedRegex("\\breturn\\b")]private static partial Regex Return();
    /// <summary>UE の計算の文に出てくる名前のうち、共通の関数で求め直す物。</summary>
    private static readonly (string Name,string Function)[] CustomNames=[
        ("Parameters.ScreenPosition","UeScreenPosition(Parameters)"),("ResolvedView.ScreenToWorld","UeScreenToWorld(Parameters)"),("View.ScreenToWorld","UeScreenToWorld(Parameters)"),
        ("View.TemporalAAParams","float4(0.0, 0.0, 0.0, 0.0)"),
    ];
    /// <summary>図の中に HLSL で書いてある式。関数として写し、読む値だけを渡す。</summary>
    private Value Custom(Scope Scope,UnrealObject Node,int Output){
        static int SizeOf(string? Type)=>Type switch{"CMOT_Float1"=>1,"CMOT_Float2"=>2,"CMOT_Float4"=>4,_=>3};
        var Key=$"{Scope.Key}/{Node.Name}#";
        var Size=SizeOf(Node.Get("OutputType"));
        var Extras=new List<(string Name,int Size)>();
        foreach(var (Index,Text) in Node.Rows("AdditionalOutputs")){
            var Row=UnrealText.Struct(Text);
            if(UnrealText.Unquote(Row.GetValueOrDefault("OutputName")??"") is{Length:>0}Name){Extras.Add((Name,SizeOf(Row.GetValueOrDefault("OutputType")??"CMOT_Float1")));}
        }
        if(!this.Known.TryGetValue(Key,out var Result)){
            var Takes=new List<string>{"UeParameters Parameters"};
            var Gives=new List<string>{"p"};
            foreach(var (Index,Text) in Node.Rows("Inputs")){
                var Row=UnrealText.Struct(Text);
                var Name=UnrealText.Unquote(Row.GetValueOrDefault("InputName")??"");
                if(Name.Length==0||this.Evaluate(Scope,Link.Read(Row.GetValueOrDefault("Input"))) is not{}Given){continue;}
                if(Given.Kind==ValueKind.Texture){
                    if(this.Volumes.ContainsKey(Given.Code)){
                        Takes.Add($"UeVolumeTexture {Name}, SamplerState {Name}Sampler");
                        Gives.Add(this.Volume(Given.Code)+", LinearSampler");
                    }else{
                        Takes.Add($"Texture2D<float4> {Name}, SamplerState {Name}Sampler");
                        Gives.Add(Given.Code+", LinearSampler");
                    }
                }else{
                    Takes.Add($"{Value.Type(Math.Max(Given.Size,1))} {Name}");
                    Gives.Add(Given.Code);
                }
            }
            var Id="c"+this.Count++;
            foreach(var (Name,Extra) in Extras){
                Takes.Add($"inout {Value.Type(Extra)} {Name}");
                Gives.Add(Id+Name);
                this.Body.Append($"    {Value.Type(Extra)} {Id}{Name} = 0.0;\n");
            }
            var Code=UnrealText.Unquote(Node.Get("Code")??"0.0").Replace("\r","",StringComparison.Ordinal);
            foreach(var (Name,Function_) in CustomNames){
                if(!Code.Contains(Name,StringComparison.Ordinal)){continue;}
                Code=Code.Replace(Name,Function_,StringComparison.Ordinal);
                this.UsesCustom=true;
            }
            this.UsesCustom|=Code.Contains("DFHackToFloat",StringComparison.Ordinal);
            if(!Return().IsMatch(Code)){Code="return "+Code.Trim().TrimEnd(';')+";";}
            var Signature=$"({string.Join(", ",Takes)})\n{{\n{Code}\n}}\n";
            var Function=this.Declare(Value.Type(Size)+Signature,Made=>Value.Type(Size)+" "+Made+Signature);
            Result=this.Keep($"{Function}({string.Join(", ",Gives)})",Size);
            this.Known.Add(Key,Result);
            this.Known.Add(Key+"id",Value.Number(Id,1));
        }
        if(Output==0||Output>Extras.Count){return Result;}
        return Value.Number(this.Known[Key+"id"].Code+Extras[Output-1].Name,Extras[Output-1].Size);
    }
    /// <summary>層で作る材質（Substrate）。光る量と色が近い、1 層の材質に直す。</summary>
    private Value Substrate(Scope Scope,UnrealObject Node,string Class,int Output){
        Value? Linked(string Name)=>this.Evaluate(Scope,Link.Read(Node.Get(Name)));
        string Three(string Name,double Fallback)=>(Linked(Name)??Value.Constant(Fallback)).Cast(3).Code;
        string One(string Name,double Fallback)=>(Linked(Name)??Value.Constant(Fallback)).Cast(1).Code;
        string Up(string Name="Normal")=>Linked(Name)?.Cast(3).Code??"float3(0.0, 0.0, 1.0)";
        Value Layer(string Name){
            if(Linked(Name) is{Kind:ValueKind.Surface}Found){return Found;}
            return this.KeepSurface("UeDefaults(p)");
        }
        void Set(Value Surface,string Property,string Code)=>this.Body.Append($"    {Surface.Code}.{Property} = {Code};\n");
        switch(Class){
            case "SubstrateSlabBSDF":{
                var Made=this.KeepSurface($"UeSlab(p, {Three("DiffuseAlbedo",0.18)}, {Three("F0",0.04)}, {Three("F90",1)}, {One("Roughness",0.5)}, {Up()}, {Three("EmissiveColor",0)}, {Three("SSSMFP",0)}, {One("SecondRoughness",0)}, {One("SecondRoughnessWeight",0)}, {One("FuzzAmount",0)}, {Three("FuzzColor",0)})");
                // 光が通り抜ける長さ（cm）が決まっている層は、厚さ 0.01cm の標準の層としての透け方を、濃さに直す。
                if(Linked("SSSMFP") is{}Free){Set(Made,"Opacity",$"1.0 - saturate(dot(exp(-0.01 / max({Free.Cast(3).Code}, 1e-6)), 1.0 / 3.0))");}
                if(Node.Get("SubsurfaceProfile") is not null){this.ShadingModels.Add("MSM_SubsurfaceProfile");}
                return Made;
            }
            case "SubstrateSimpleClearCoatBSDF":{
                var Made=this.KeepSurface($"UeSlab(p, {Three("DiffuseAlbedo",0.18)}, {Three("F0",0.04)}, 1.0, {One("Roughness",0.5)}, {Up()}, {Three("EmissiveColor",0)}, 0.0, 0.0, 0.0, 0.0, 0.0)");
                Set(Made,"ClearCoat",One("ClearCoatCoverage",1));
                Set(Made,"ClearCoatRoughness",One("ClearCoatRoughness",0.1));
                return Made;
            }
            case "SubstrateShadingModels":{
                var Made=this.KeepSurface("UeDefaults(p)");
                foreach(var (Name,Size) in Properties){
                    var Key=Name=="SubsurfaceColor"?"SubSurfaceColor":Name;
                    if(Node.Get(Key) is not null&&Linked(Key) is{}Found&&Name!="ShadingModel"){Set(Made,Name,Found.Cast(Size).Code);}
                }
                this.Evaluate(Scope,Link.Read(Node.Get("ShadingModel")));
                var Model=Node.Get("ShadingModelOverride")??"MSM_DefaultLit";
                this.ShadingModels.Add(Model);
                if(Model!="MSM_ClearCoat"&&!this.ShadingModels.Contains("MSM_ClearCoat")){Set(Made,"ClearCoat","0.0");}
                return Made;
            }
            case "SubstrateUnlitBSDF":{
                this.ShadingModels.Add("MSM_Unlit");
                var Made=this.KeepSurface("UeDefaults(p)");
                Set(Made,"EmissiveColor",Three("EmissiveColor",0));
                if(Linked("TransmittanceColor") is{}Through){Set(Made,"Opacity",$"1.0 - dot({Through.Cast(3).Code}, 1.0 / 3.0)");}
                return Made;
            }
            case "SubstratePostProcess":{
                var Made=this.KeepSurface("UeDefaults(p)");
                Set(Made,"EmissiveColor",Three("Color",0));
                Set(Made,"Opacity",One("Opacity",1));
                return Made;
            }
            case "SubstrateVolumetricFogCloudBSDF":{
                var Made=this.KeepSurface("UeDefaults(p)");
                Set(Made,"BaseColor",Three("Albedo",0));
                Set(Made,"SubsurfaceColor",Three("Extinction",0));
                Set(Made,"EmissiveColor",Three("EmissiveColor",0));
                return Made;
            }
            case "SubstrateHairBSDF":{
                this.ShadingModels.Add("MSM_Hair");
                return this.KeepSurface($"UeSlab(p, {Three("BaseColor",0)}, 0.046, 1.0, {One("Roughness",0.5)}, float3(0.0, 0.0, 1.0), {Three("EmissiveColor",0)}, 0.0, 0.0, 0.0, 0.0, 0.0)");
            }
            case "SubstrateEyeBSDF":{
                this.ShadingModels.Add("MSM_Eye");
                return this.KeepSurface($"UeSlab(p, {Three("DiffuseColor",0)}, 0.03, 1.0, {One("Roughness",0.5)}, {Up("CorneaNormal")}, {Three("EmissiveColor",0)}, 0.0, 0.0, 0.0, 0.0, 0.0)");
            }
            case "SubstrateSingleLayerWaterBSDF":{
                var Made=this.KeepSurface($"UeSlab(p, {Three("WaterAlbedo",0)}, 0.02, 1.0, {One("Roughness",0.1)}, {Up()}, {Three("EmissiveColor",0)}, 0.0, 0.0, 0.0, 0.0, 0.0)");
                Set(Made,"Opacity",$"1.0 - exp(-dot({Three("WaterExtinction",0)}, 1.0 / 3.0) * 100.0)");
                return Made;
            }
            case "SubstrateHorizontalMixing":return this.KeepSurface($"UeBlend({Layer("Background").Code}, {Layer("Foreground").Code}, saturate({One("Mix",0.5)}))");
            case "SubstrateVerticalLayering":return this.KeepSurface($"UeSlabVertical({Layer("Top").Code}, {Layer("Base").Code})");
            case "SubstrateAdd":return this.KeepSurface($"UeSlabAdd({Layer("A").Code}, {Layer("B").Code})");
            case "SubstrateWeight":{
                var Made=this.KeepSurface(Layer("A").Code);
                Set(Made,"Opacity",$"{Made.Code}.Opacity * saturate({One("Weight",1)})");
                Set(Made,"EmissiveColor",$"{Made.Code}.EmissiveColor * saturate({One("Weight",1)})");
                return Made;
            }
            case "SubstrateConvertToDecal":{
                var Made=this.KeepSurface(Layer("DecalMaterial").Code);
                Set(Made,"Opacity",$"{Made.Code}.Opacity * saturate({One("Coverage",1)})");
                return Made;
            }
            case "SubstrateMetalnessToDiffuseAlbedoF0":{
                var (Color,Metal)=(Three("BaseColor",0.18),One("Metallic",0));
                if(Output==0){return this.Keep($"{Color} * (1.0 - saturate({Metal}))",3);}
                return this.Keep($"lerp((float3)(0.08 * {One("Specular",0.5)}), {Color}, saturate({Metal}))",3);
            }
            case "SubstrateTransmittanceToMFP":{
                var Thick=One("Thickness",0.01);
                if(Output==1){return Value.Number(Thick,1);}
                return this.Keep($"{Thick} / max(-log(clamp({Three("TransmittanceColor",0.5)}, 1e-5, 0.99999)), 1e-6)",3);
            }
            case "SubstrateHazinessToSecondaryRoughness":{
                var (Rough,Haze)=(One("BaseRoughness",0.1),One("Haziness",0.5));
                if(Output==1){return this.Keep($"saturate({Haze}) * 0.5",1);}
                return this.Keep($"saturate({Rough} + (1.0 - {Rough}) * 0.6 * saturate({Haze}))",1);
            }
            case "SubstrateThinFilm":{
                // 膜の厚さで色が変わる干渉。向きによる光の道のりの差から、赤・緑・青の強さを求める。
                var F0=Three("F0",0.04);
                var Film=this.Keep($"0.5 + 0.5 * cos(4.0 * PI * {One("IOR",1.44)} * (100.0 + 900.0 * saturate({One("Thickness",1)})) * sqrt(saturate(1.0 - (1.0 - pow(saturate(dot(p.WorldNormal, p.CameraVector)), 2.0)) / ({One("IOR",1.44)} * {One("IOR",1.44)}))) / float3(630.0, 532.0, 465.0) + PI)",3);
                if(Output==1){return this.Keep($"saturate({Three("F90",1)} * (0.5 + {Film.Code}))",3);}
                return this.Keep($"saturate({F0} * (0.25 + 1.75 * {Film.Code}))",3);
            }
        }
        return this.Lack(Contracts.UiText.T("材質の式：","Material expression: ","Expresión de material: ","材质表达式：","머티리얼 표현식: ")+Class);
    }
}
/// <summary>時間と値の点をつないだ曲線の 1 成分。</summary>
internal sealed class Curve(List<(double Time,double Value,double Arrive,double Leave,string Mode)> Keys,double Fallback){
    internal static Curve Read(string? Text,double Fallback){
        var Keys=new List<(double,double,double,double,string)>();
        foreach(var Item in UnrealText.Struct(UnrealText.Struct(Text).GetValueOrDefault("Keys")).Values){
            var Row=UnrealText.Struct(Item);
            double Of(string Name)=>UnrealText.Number(Row.GetValueOrDefault(Name),0);
            Keys.Add((Of("Time"),Of("Value"),Of("ArriveTangent"),Of("LeaveTangent"),Row.GetValueOrDefault("InterpMode")??"RCIM_Linear"));
        }
        return new(Keys,Fallback);
    }
    internal double At(double Time){
        if(Keys.Count==0){return Fallback;}
        if(Time<=Keys[0].Time){return Keys[0].Value;}
        for(var Index=1;Index<Keys.Count;Index++){
            var (A,B)=(Keys[Index-1],Keys[Index]);
            if(Time>B.Time){continue;}
            var Span=B.Time-A.Time;
            if(A.Mode=="RCIM_Constant"||Span<=0){return A.Value;}
            var T=(Time-A.Time)/Span;
            if(A.Mode!="RCIM_Cubic"){return A.Value+(B.Value-A.Value)*T;}
            var (Square,Cube)=(T*T,T*T*T);
            return (2*Cube-3*Square+1)*A.Value+(Cube-2*Square+T)*Span*A.Leave+(3*Square-2*Cube)*B.Value+(Cube-Square)*Span*B.Arrive;
        }
        return Keys[^1].Value;
    }
}
