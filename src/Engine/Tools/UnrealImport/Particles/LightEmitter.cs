using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>計算の文を持たない放出元（UE の Stateless Emitter）を、軽い放出元 の初期化の文にする。</summary>
internal sealed class LightEmitter(JsonNode Item,ICollection<string> Missing){
    /// <summary>書いてある部品のうち、使うと決めた物だけを順に並べる。</summary>
    internal string Write(string Look){
        var Light=Item["light"]!;
        var State=Light["emitterState"]!;
        var Modules=List(Item["modules"]).Where(static One=>One["values"]?["bModuleEnabled"]?.GetValue<bool>()!=false).ToList();
        var Start=Modules.Find(static One=>Kind(One)=="InitializeParticle")?["values"];
        var Parts=new List<string>{
            $"名=\"{Word(Item["name"])}\"",$"別名=\"{Word(Light["uniqueEmitterName"])}\"","持ち主の座標=true",
            $"寿命={Value(Start?["lifetimeDistribution"],Constant(1f),1)}",$"様子={this.State(State)}",
            $"指図=[{string.Join(',',List(Light["spawnInfos"]).Where(static One=>Flag(One,"bEnabled")).Select(this.Spawn))}]",
            $"部品=[{string.Join(',',Modules.Select(this.Module).Where(static One=>One.Length>0))}]",
        };
        if(Light["randomSeed"]?.GetValue<int>() is{} Seed and not 0){Parts.Add($"RandomSeed={Seed}");}
        if(Look.Length>0){Parts.Add(Look);}
        return $"new 軽い放出元{{ {string.Join(',',Parts)} }}";
    }
    private static string Kind(JsonNode Module)=>Word(Module["class"]).Replace("NiagaraStatelessModule_","",StringComparison.Ordinal);
    private string State(JsonNode State){
        var Made=$"new({Value(State["loopDuration"],Constant(1f),1)}";
        var Behaviour=Word(State["loopBehavior"]);
        if(Behaviour=="Once"){Made+=",一度だけ:true";}
        if(Behaviour=="Multiple"){Made+=$",回数:{State["loopCount"]!.GetValue<int>()}";}
        if(Behaviour=="Once"&&Word(State["loopDurationMode"])=="Infinite"){Made+=",終わりなし:true";}
        if(Flag(State,"bLoopDelayEnabled")){Made+=$",待つ:{Value(State["loopDelay"],Constant(0f),1)}";}
        foreach(var (Name,Word_) in ((string,string)[])[("bRecalculateDurationEachLoop","長さを決め直す"),("bRecalculateDelayEachLoop","待ちを決め直す"),("bDelayFirstLoopOnly","始めだけ待つ")]){
            if(Flag(State,Name)){Made+=$",{Word_}:true";}
        }
        foreach(var Name in (string[])["bEnableDistanceCulling","bEnableVisibilityCulling"]){
            if(Flag(State,Name)){Missing.Add(T($"軽い放出元「{Word(Item["name"])}」の {Name}",$"Lightweight emitter \"{Word(Item["name"])}\": {Name}",$"Emisor ligero «{Word(Item["name"])}»: {Name}",$"轻量发射器“{Word(Item["name"])}”的 {Name}",$"경량 이미터 '{Word(Item["name"])}'의 {Name}"));}
        }
        return Made+")";
    }
    private string Spawn(JsonNode One){
        var Rate=Word(One["type"])=="Rate";
        string Made;
        if(Rate){Made=$"new(true,{Value(One["rate"],Constant(60f),1)}";}else{Made=$"new(false,{Value(One["amount"],Constant(1f),1)},時:{Number(One["spawnTime"])}";}
        if(Flag(One,"bSpawnProbabilityEnabled")){Made+=$",出る割合:{Value(One["spawnProbability"],Constant(1f),1)}";}
        if(!Rate&&Flag(One,"bLoopCountLimitEnabled")){Made+=$",回数の上限:{Value(One["loopCountLimit"],Constant(1f),1)}";}
        return Made+")";
    }
    private string Module(JsonNode One){
        var Values=One["values"]!;
        string Of(string Name,int Count,float Default=0f)=>Value(Values[Name],Constant(Default),Count);
        string Maybe(bool Used,string Name,int Count){
            if(Used){return Of(Name,Count);}
            return "null";
        }
        switch(Kind(One)){
            case "InitializeParticle":
                string Width;
                if(Flag(Values,"bWriteRibbonWidth")){Width=Of("ribbonWidthDistribution",1,10f);}else{Width=Constant(10f);}
                return $"new 軽い始め({Of("colorDistribution",4,1f)},{Of("spriteSizeDistribution",2,10f)},{Of("spriteRotationDistribution",1)},{Of("meshScaleDistribution",3,1f)},{Width},{Of("initialPositionDistribution",3)})";
            case "AddVelocity":
                this.Space(Values);
                if(Word(Values["velocityType"])=="Linear"){return $"new 軽い速さ({Of("linearVelocityDistribution",3)},{Of("linearVelocityScale",1,1f)})";}
                if(Word(Values["velocityType"])!="InCone"){break;}
                var Turn=Word(Values["coneRotationType"])=="Rotation";
                var Falloff="0f";
                if(Flag(Values,"bSpeedFalloffFromConeAxisEnabled")){Falloff=Number(Values["speedFalloffFromConeAxis"]);}
                return $"new 軽い円すいの速さ({Of("coneVelocityDistribution",1)},{Of("coneVelocityScale",1,1f)},{Maybe(Turn,"coneRotation",3)},{Maybe(!Turn,"coneDirection",3)},{Number(Values["coneAngle"])},{Number(Values["innerCone"])},{Falloff})";
            case "ShapeLocation":
                this.Space(Values);
                var Place=$"{Of("shapeRotation",3)},{Of("shapeScale",3,1f)},{Of("transformOffset",3)},{Of("transformOffsetScale",3,1f)}";
                switch(Word(Values["shapePrimitive"])){
                    case "Sphere":return $"new 軽い球の中({Of("sphereRadius",1)},{Place})";
                    case "Box":
                        var Thick=First(Values["boxSurfaceThickness"]);
                        return $"new 軽い箱の中({Of("boxSize",3)},{Word(Values["bBoxSurfaceOnly"])},{Real(Thick*Side(Values["boxSurfaceExpansion"],-0.5f,0f,0.5f))},{Real(Thick)},{Place})";
                    case "Cylinder":
                        var Wall=First(Values["cylinderSurfaceThickness"]);
                        return $"new 軽い筒の中({Of("cylinderHeight",1)},{Of("cylinderRadius",1)},{Of("cylinderHeightMidpoint",1)},{Word(Values["bCylinderSurfaceOnly"])},{Word(Values["bCylinderSurfaceOnlyIncludeEndCaps"])},{Real(Wall)},{Real(Wall*Side(Values["cylinderSurfaceExpansion"],-1f,-0.5f,0f))},{Place})";
                }
                break;
            case "Drag":return $"new 軽い空気の抵抗({Of("dragDistribution",1)})";
            case "GravityForce":return $"new 軽い重力({Of("gravityDistribution",3)})";
            case "CurlNoiseForce":return $"new 軽い渦({Number(Values["noiseStrength"])},{Number(Values["noiseFrequency"])},{Maybe(Flag(Values,"bBiasNoiseFieldEnabled"),"biasNoiseField",3)})";
            case "SolveVelocitiesAndForces":return "new 軽い動き()";
            case "ScaleColor":return $"new 軽い色の倍({Of("scaleDistribution",4,1f)})";
            case "ScaleSpriteSize":return $"new 軽い板の倍({Of("scaleDistribution",2,1f)})";
            case "ScaleMeshSize":return $"new 軽い形の倍({Of("scaleDistribution",3,1f)})";
            case "InitialMeshOrientation":
                var Mode=Word(Values["meshOrientationMode"]);
                return $"new 軽い形の向き({Of("rotation",3)},{Maybe(Mode=="OrientToAxis","orientationVector",3)},{Maybe(Mode=="OrientToAxis","meshAxisToOrient",3)},{(Mode=="Random"?"true":"false")})";
            case "MeshRotationRate":return $"new 軽い形の回り({Of("rotationRateDistribution",3)},{Maybe(Flag(Values,"bUseRateScale"),"rateScaleDistribution",3)})";
            case "DynamicMaterialParameters":
                foreach(var Name in (string[])["bParameter1Enabled","bParameter2Enabled","bParameter3Enabled"]){
                    if(Flag(Values,Name)){Missing.Add(T($"軽い放出元「{Word(Item["name"])}」の材質の値 {Name}",$"Lightweight emitter \"{Word(Item["name"])}\": material parameter {Name}",$"Emisor ligero «{Word(Item["name"])}»: parámetro de material {Name}",$"轻量发射器“{Word(Item["name"])}”的材质参数 {Name}",$"경량 이미터 '{Word(Item["name"])}'의 머티리얼 값 {Name}"));}
                }
                if(!Flag(Values,"bParameter0Enabled")){return "";}
                var Set=Values["parameter0"]!;
                return $"new 軽い材質の値([{string.Join(',',"XYZW".Select(Letter=>Flag(Set,$"b{Letter}ChannelEnabled")?Value(Set[$"{char.ToLowerInvariant(Letter)}ChannelDistribution"],Constant(1f),1):"null"))}])";
        }
        Missing.Add(T($"軽い放出元「{Word(Item["name"])}」の部品 {Kind(One)}",$"Lightweight emitter \"{Word(Item["name"])}\": module {Kind(One)}",$"Emisor ligero «{Word(Item["name"])}»: módulo {Kind(One)}",$"轻量发射器“{Word(Item["name"])}”的模块 {Kind(One)}",$"경량 이미터 '{Word(Item["name"])}'의 모듈 {Kind(One)}"));
        return "";
    }
    // 粒はいつも持ち主から見た座標で動く。世界の向きで決める指定だけが、別の扱いになる。
    private void Space(JsonNode Values){
        if(Word(Values["coordinateSpace"])=="World"){Missing.Add(T($"軽い放出元「{Word(Item["name"])}」の世界の向きの指定",$"Lightweight emitter \"{Word(Item["name"])}\": world-space orientation setting",$"Emisor ligero «{Word(Item["name"])}»: orientación en espacio de mundo",$"轻量发射器“{Word(Item["name"])}”的世界空间朝向设置",$"경량 이미터 '{Word(Item["name"])}'의 월드 방향 지정"));}
    }
    private static float Side(JsonNode? Item,float Inner,float Middle,float Outer)=>Word(Item) switch{"Inner"=>Inner,"Outside"=>Outer,_=>Middle};
    private static float First(JsonNode? Item){
        if(Item?["min"] is{} Least){return Least.GetValue<float>();}
        return 0f;
    }
    private static bool Flag(JsonNode? Item,string Name)=>Item?[Name]?.GetValue<bool>()==true;
    private static IEnumerable<JsonNode> List(JsonNode? Item){
        if(Item is JsonArray All){return All.OfType<JsonNode>();}
        return [];
    }
    private static string Word(JsonNode? Item){
        if(Item?.GetValueKind()==JsonValueKind.String){return Item.GetValue<string>();}
        return Item?.ToJsonString()??"";
    }
    private static string Real(float Number)=>Number.ToString("R",CultureInfo.InvariantCulture)+"f";
    private static string Number(JsonNode? Item)=>Real(Item?.GetValue<float>()??0f);
    private static string Constant(float Number)=>$"new(軽い決め方.定まり,true,[new({Real(Number)})])";
    /// <summary>成分の並び。1 つしか無い値は、全部の成分へ広げる。</summary>
    private static string Entry(JsonNode Item){
        if(Item is not JsonObject Parts){return $"new({Number(Item)})";}
        var Made=Parts.Select(static One=>Number(One.Value)).ToList();
        while(Made.Count<4){Made.Add("0f");}
        return $"new({string.Join(',',Made)})";
    }
    private static string Value(JsonNode? Item,string Default,int Count){
        if(Item is null){return Default;}
        var Mode=Word(Item["mode"]);
        JsonNode[] Entries=[.. List(Item["values"])];
        if(Item["values"] is not JsonArray){Entries=[.. ((JsonNode?[])[Item["min"],Item["max"]]).OfType<JsonNode>()];}
        if(Entries.Length==0){return Default;}
        var Same=Mode.StartsWith("Uniform",StringComparison.Ordinal)||Count==1;
        var Even="false";
        if(Same){Even="true";}
        if(Mode=="Binding"){
            var Name=Word(Item["parameterBinding"]?["name"]);
            string Known;
            if(Name.StartsWith("User.",StringComparison.Ordinal)){Known=Name["User.".Length..];}else{Known=Name;}
            return $"new(軽い決め方.結び,{Even},[{Entry(Entries[0])}],名:\"{Known}\")";
        }
        if(Mode.EndsWith("Range",StringComparison.Ordinal)){return $"new(軽い決め方.幅,{Even},[{Entry(Entries[0])},{Entry(Entries[^1])}])";}
        if(!Mode.EndsWith("Curve",StringComparison.Ordinal)){return $"new(軽い決め方.定まり,{Even},[{Entry(Entries[0])}])";}
        var Span=Item["valuesTimeRange"];
        return $"new(軽い決め方.曲線,{Even},[{string.Join(',',Entries.Select(Entry))}],{Number(Span?["x"])},{Number(Span?["y"])})";
    }
}
