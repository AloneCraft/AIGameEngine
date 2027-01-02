using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>形の素材に付いた、当たりの簡単な形。寸法は m で、物の大きさを掛ける前の値。</summary>
/// <param name="Complex">簡単な形を使わず、見えている面で当てるか。</param>
/// <param name="Primitive">箱・球・カプセルが 1 つだけで、回っていないとき、その部品の値。</param>
/// <param name="Asset">凸の形を書いた素材の場所。</param>
/// <param name="Volume">体積（立方メートル）。重さを決めるときに使う。</param>
internal sealed record SimpleShape(bool Complex,JsonObject? Primitive,string? Asset,double Volume);
/// <summary>UE の当たりを、エンジンの当たりの部品に直す。</summary>
internal sealed class Collision(Source Source){
    private const string Physics="AIGameEngine.Runtime.Physics.";
    private readonly record struct Hull(List<double[]> Vertices,List<int> Indices);
    private readonly Dictionary<string,SimpleShape?> Shapes=new(StringComparer.Ordinal);
    // 当たりの種類の番号。エンジンの Layer にそのまま使う。
    private static readonly string[] Channels=["WorldStatic","WorldDynamic","Pawn","PhysicsBody","Vehicle","Destructible"];
    private const int Everything=0b111111;
    private const int Walkers=0b010100;
    /// <summary>視線（Visibility）を通す設定。</summary>
    private static readonly HashSet<string> Clear=new(StringComparer.Ordinal){"InvisibleWall","InvisibleWallDynamic","OverlapAll","OverlapAllDynamic","Trigger","Pawn","CharacterMesh","Spectator","Ragdoll"};
    /// <summary>部品の当たり方。</summary>
    /// <param name="Sight">視線を止めるか。</param>
    private readonly record struct Meeting(int Type,int Block,int Overlap,bool Sight){
        /// <summary>
        /// エンジンの Layer の番号。線や歩く体は、相手の番号だけを見て当たるかを決めるので、種類のほかに、
        /// 視線を通すなら 8、歩く体を止めないなら 16 を足す。
        /// </summary>
        internal int Layer{
            get{
                var Result=this.Type;
                if(!this.Sight){Result+=8;}
                if((this.Block&4)==0){Result+=16;}
                return Result;
            }
        }
        /// <summary>止め合う（または重なりを知らせる）相手の番号。種類の表に無い番号（エンジンの物）とも当たる。63 番は、当たりを切った物が使う。</summary>
        internal static ulong Mask(int Types)=>long.MaxValue&~((ulong)(Everything&~Types)*0x01010101UL);
    }
    /// <summary>UE に始めからある設定。種類、止め合う相手、重なりを知らせる相手。</summary>
    private static readonly Dictionary<string,(int Type,int Block,int Overlap)> Profiles=new(StringComparer.Ordinal){
        ["BlockAll"]=(0,Everything,0),["BlockAllDynamic"]=(1,Everything,0),["InvisibleWall"]=(0,Everything,0),["InvisibleWallDynamic"]=(1,Everything,0),
        ["OverlapAll"]=(0,0,Everything),["OverlapAllDynamic"]=(1,0,Everything),["Trigger"]=(1,0,Everything),["UI"]=(1,0,Everything),
        ["IgnoreOnlyPawn"]=(1,Everything&~Walkers,0),["OverlapOnlyPawn"]=(1,Everything&~Walkers,Walkers),
        ["Pawn"]=(2,Everything,0),["CharacterMesh"]=(2,Everything&~Walkers,0),["Spectator"]=(2,1,0),
        ["PhysicsActor"]=(3,Everything,0),["Ragdoll"]=(3,Everything&~4,0),["Vehicle"]=(4,Everything,0),["Destructible"]=(5,Everything,0),
    };
    /// <summary>範囲（Brush）の形の、部品から見た小さい角と大きい角。UE の範囲は、どれも箱で作ってある。</summary>
    internal static (double[] Low,double[] High)? BrushBox(Part Part){
        var Setup=Part.Owner?.Children.Find(Item=>Item.Name==Part.Name)?.Children.Find(static Item=>Item.Class.EndsWith(".BodySetup",StringComparison.Ordinal));
        var Corners=Rows(UnrealText.Struct(Setup?.Get("AggGeom")),"ConvexElems").SelectMany(static Row=>UnrealText.Struct(Row.GetValueOrDefault("VertexData")).Values).Select(Point).ToArray();
        if(Corners.Length==0){return null;}
        var (Low,High)=(new double[3],new double[3]);
        for(var Axis=0;Axis<3;Axis++){(Low[Axis],High[Axis])=(Corners.Min(Item=>Item[Axis]),Corners.Max(Item=>Item[Axis]));}
        return (Low,High);
    }
    /// <summary>部品の当たりの設定。当たらない部品では null。</summary>
    private static Meeting? Response(Part Part,Dictionary<string,string> Body){
        if(Part.Collision.Contains("NO_COLLISION",StringComparison.Ordinal)||Body.GetValueOrDefault("CollisionEnabled")=="NoCollision"){return null;}
        var Fallback="BlockAllDynamic";
        if(Part.Class is "BoxComponent" or "SphereComponent" or "CapsuleComponent"){Fallback="OverlapAllDynamic";}
        if(Part.Movement is not null){Fallback="Pawn";}
        if(Part.IsWalkerMesh){Fallback="CharacterMesh";}
        if(Part.Class=="GeometryCollectionComponent"){Fallback="Destructible";}
        if(Part.Class=="BrushComponent"){
            // 範囲だけを決める物（後処理、道探し、光など）は、何にも当たらない。
            Fallback=(Part.Owner?.Class.Split('.')[^1]) switch{
                "BlockingVolume"=>"InvisibleWall","TriggerVolume"=>"Trigger","PhysicsVolume" or "PainCausingVolume" or "KillZVolume" or "LevelStreamingVolume" or "AudioVolume"=>"OverlapAllDynamic",_=>"NoCollision",
            };
        }
        var Profile=UnrealText.Unquote(Body.GetValueOrDefault("CollisionProfileName",Fallback));
        if(Profile=="NoCollision"){return null;}
        if(!Profiles.TryGetValue(Profile,out var Result)){Result=(1,Everything,0);}
        var Type=Array.IndexOf(Channels,Body.GetValueOrDefault("ObjectType","").Replace("ECC_","",StringComparison.Ordinal));
        if(Type>=0){Result.Type=Type;}
        var Sight=!Clear.Contains(Profile);
        foreach(var Row in UnrealText.Struct(UnrealText.Struct(Body.GetValueOrDefault("CollisionResponses")).GetValueOrDefault("ResponseArray")).Values.Select(UnrealText.Struct)){
            var Name=UnrealText.Unquote(Row.GetValueOrDefault("Channel",""));
            if(Name=="Visibility"){Sight=Row.GetValueOrDefault("Response","ECR_Block")=="ECR_Block";}
            var Channel=Array.IndexOf(Channels,Name);
            if(Channel<0){continue;}
            var Bit=1<<Channel;
            Result.Block&=~Bit;
            Result.Overlap&=~Bit;
            switch(Row.GetValueOrDefault("Response","ECR_Block")){
                case "ECR_Ignore":break;
                case "ECR_Overlap":Result.Overlap|=Bit;break;
                default:Result.Block|=Bit;break;
            }
        }
        switch(Body.GetValueOrDefault("CollisionEnabled")){
            // 調べるときだけ当たる物は、物理で動く体を止めない。物理だけの物は、線と歩く体を止めない。
            case "QueryOnly":Result.Block&=~0b101000;break;
            case "PhysicsOnly":
                Sight=false;
                Result.Block&=~4;
                break;
        }
        return new(Result.Type,Result.Block,Result.Overlap,Sight);
    }
    private static JsonObject Of(string Shape,double[] Center,(string,JsonNode)[] Sizes){
        var Result=new JsonObject{["Shape"]=Shape};
        if(Center.Any(static Value=>Math.Abs(Value)>1e-6)){Result["Center"]=Place.Vector(Center);}
        foreach(var (Name,Value) in Sizes){Result[Name]=Value;}
        return Result;
    }
    private static JsonObject Box(double[] Center,double X,double Y,double Z)=>Of("Box",Center,[("HalfExtents",Place.Vector([X,Z,Y]))]);
    private static JsonObject Sphere(double[] Center,double Radius)=>Of("Sphere",Center,[("Radius",Place.Round(Radius))]);
    private static JsonObject Capsule(double[] Center,double Radius,double Half)=>Of("Capsule",Center,[("Radius",Place.Round(Radius)),("HalfHeight",Place.Round(Math.Max(Half,0.001)))]);
    private static double CapsuleVolume(double Radius,double Half)=>Math.PI*Radius*Radius*(2*Half+Radius*4/3);
    /// <summary>当たりと、物理で動く体の部品を足す。</summary>
    internal void Write(Part Part,Pieces Result,string? Model){
        var Body=UnrealText.Struct(Part.Value("BodyInstance"));
        if(Response(Part,Body) is not {} Meets){return;}
        var Size=SizeOf(Part);
        JsonObject? Members=null;
        var Volume=0.0;
        switch(Part.Class){
            case "BoxComponent":{
                var Extent=UnrealText.Struct(Part.Value("BoxExtent"));
                double Side(string Name)=>UnrealText.Number(Extent.GetValueOrDefault(Name),32)*0.01;
                Members=Box([0,0,0],Side("X"),Side("Y"),Side("Z"));
                Volume=8*Side("X")*Side("Y")*Side("Z");
                break;
            }
            case "SphereComponent":{
                var Radius=Part.Number("SphereRadius",32)*0.01;
                Members=Sphere([0,0,0],Radius);
                Volume=4*Math.PI/3*Radius*Radius*Radius;
                break;
            }
            case "CapsuleComponent":{
                // UE の高さの半分は、両端の丸い所を含む。
                var Radius=Part.Number("CapsuleRadius",22)*0.01;
                var Half=Math.Max(Part.Number("CapsuleHalfHeight",44)*0.01-Radius,0.001);
                Members=Capsule([0,0,0],Radius,Half);
                Volume=CapsuleVolume(Radius,Half);
                break;
            }
            case "BrushComponent":{
                if(BrushBox(Part) is not var (Low,High)){
                    Source.Miss(T("範囲の形が書き出しに無い物","Volumes whose shape is not in the export","Volúmenes cuya forma no está en la exportación","导出数据中没有形状的区域","내보내기에 형태가 없는 볼륨"));
                    return;
                }
                double Half(int Axis)=>(High[Axis]-Low[Axis])*0.5;
                Members=Box([(Low[0]+High[0])*0.5,(Low[2]+High[2])*0.5,-(Low[1]+High[1])*0.5],Half(0),Half(1),Half(2));
                Volume=8*Half(0)*Half(1)*Half(2);
                break;
            }
            case "ProceduralMeshComponent":
                // 当たりの形は、図が形を作ったときに決まる。それまでは切っておく。
                if(this.Touch(Part,Result,Meets,Box([0,0,0],0.005,0.005,0.005))){Move(Result,Body,UnrealText.Bool(Body.GetValueOrDefault("bSimulatePhysics"),false),1);}
                return;
            default:
                if((Part.Mesh??UnrealText.Reference(Part.Value("SourceSprite"))) is not{}Shape||Model is null||Part.Instances is {Length:0}){return;}
                if(this.Find(Source.Package(Shape)) is not {} Simple){return;}
                if(Part.Instances is not null){
                    // 並べた形は、1 つずつの当たりを、動かない 1 つの面にまとめる。
                    if(Meets.Block!=0){Result.Add(Physics+"StaticMeshCollider",new(){["CollisionMeshPath"]=Simple.Asset??Model,["Layer"]=new JsonObject{["Value"]=Meets.Layer},["Material"]=this.Surface(Part)});}
                    return;
                }
                if(Simple.Complex){
                    if(Meets.Block!=0){Result.Add(Physics+"StaticMeshCollider",new(){["CollisionMeshPath"]=Model,["Layer"]=new JsonObject{["Value"]=Meets.Layer},["Material"]=this.Surface(Part)});}
                    return;
                }
                Volume=Simple.Volume;
                Members=Simple.Primitive?.DeepClone().AsObject();
                // 球とカプセルは、縦横の違う拡大を表せない。
                var Even=Math.Abs(Size.X-Size.Y)<1e-4&&(Members?["Shape"]?.GetValue<string>()!="Sphere"||Math.Abs(Size.X-Size.Z)<1e-4);
                if(Members is null||!Even&&Members["Shape"]!.GetValue<string>()!="Box"){Members=new(){["Shape"]="ConvexAsset",["Asset"]=Simple.Asset};}
                break;
        }
        if(!this.Touch(Part,Result,Meets,Members)){return;}
        var Simulates=UnrealText.Bool(Body.GetValueOrDefault("bSimulatePhysics"),false);
        if(!Simulates&&!Part.MayMove){return;}
        Move(Result,Body,Simulates,Math.Pow(1000*Volume*Math.Abs(Size.X*Size.Y*Size.Z),0.75));
    }
    private static (double X,double Y,double Z) SizeOf(Part Part){
        if(Part.World==Place.Identity){return (Part.Relative.Sx,Part.Relative.Sy,Part.Relative.Sz);}
        return (Part.World.Sx,Part.World.Sy,Part.World.Sz);
    }
    /// <summary>割ってある物の、当たりと体。UE では、途中で物理を切り替えられるように、いつも体を持つ。</summary>
    /// <param name="Mass">大きさ 1 のときの重さ（kg）。</param>
    /// <returns>当たる物なら true。</returns>
    internal bool WriteCut(Part Part,Pieces Result,string Shape,string Asset,double Mass){
        var Body=UnrealText.Struct(Part.Value("BodyInstance"));
        if(Response(Part,Body) is not {} Meets||!this.Touch(Part,Result,Meets,new(){["Shape"]=Shape,["Asset"]=Asset})){return false;}
        var Size=SizeOf(Part);
        // UE では、はじめから固定にしてあるか、物理を切ってある物は、つなぎが切れるまで動かない。
        var Simulates=UnrealText.Bool(Body.GetValueOrDefault("bSimulatePhysics"),true)&&(Part.Value("ObjectType")??"") is not("Chaos_Object_Kinematic" or "Chaos_Object_Static");
        Move(Result,Body,Simulates,Mass*Math.Abs(Size.X*Size.Y*Size.Z));
        return true;
    }
    private readonly Dictionary<string,(double Friction,double Restitution)> Surfaces=new(StringComparer.Ordinal);
    /// <summary>物の滑りやすさと弾みやすさ（PhysicalMaterial）。書いていない値は UE の既定。</summary>
    internal static (double Friction,double Restitution) SurfaceOf(UnrealObject Asset)=>(UnrealText.Number(Asset.Get("Friction"),0.7),Math.Clamp(UnrealText.Number(Asset.Get("Restitution"),0.3),0,1));
    internal JsonObject Surface(Part Part){
        var Path_=Source.Package(UnrealText.Reference(UnrealText.Struct(Part.Value("BodyInstance")).GetValueOrDefault("PhysMaterialOverride"))??"");
        if(!this.Surfaces.TryGetValue(Path_,out var Value)){
            Value=(0.7,0.3);
            if(Path_.Length>0&&Source.File(Path_,".t3d") is {} File_&&File.Exists(File_)){Value=SurfaceOf(UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0]);}
            this.Surfaces.Add(Path_,Value);
        }
        return new(){["Friction"]=Math.Round(Value.Friction,4),["Restitution"]=Math.Round(Value.Restitution,4)};
    }
    /// <summary>当たりの部品を足す。</summary>
    /// <returns>止め合う当たりなら true。</returns>
    private bool Touch(Part Part,Pieces Result,Meeting Meets,JsonObject Members){
        var Trigger=Meets.Block==0||Part.Class is "BoxComponent" or "SphereComponent" or "CapsuleComponent"&&(Meets.Overlap&Walkers)!=0;
        var Mask=Meets.Block;
        if(Trigger){Mask=Meets.Overlap;Members["IsTrigger"]=true;}
        // 何も止めず、知らせもしない物でも、視線だけには当たることがある（見て押すボタンなど）。
        if(Mask==0&&!Meets.Sight){return false;}
        var With=0UL;
        if(Mask!=0){With=Meeting.Mask(Mask);}
        Members["Layer"]=new JsonObject{["Value"]=Meets.Layer};
        Members["CollidesWith"]=new JsonObject{["Value"]=With};
        Members["Material"]=this.Surface(Part);
        Result.Add(Physics+"Collider",Members);
        return !Trigger;
    }
    /// <summary>物理で動く体の部品を足す。</summary>
    private static void Move(Pieces Result,Dictionary<string,string> Body,bool Simulates,double Mass){
        Mass*=UnrealText.Number(Body.GetValueOrDefault("MassScale"),1);
        if(UnrealText.Bool(Body.GetValueOrDefault("bOverrideMass"),false)){Mass=UnrealText.Number(Body.GetValueOrDefault("MassInKgOverride"),100);}
        var Kind="Kinematic";
        if(Simulates){Kind="Dynamic";}
        var Gravity=1;
        if(!UnrealText.Bool(Body.GetValueOrDefault("bEnableGravity"),true)){Gravity=0;}
        Result.Add(Physics+"RigidBody",new(){
            ["MotionType"]=Kind,["Mass"]=Place.Round(Math.Clamp(Mass,0.001,1e6)),["GravityFactor"]=Gravity,
            ["LinearDamping"]=Place.Round(UnrealText.Number(Body.GetValueOrDefault("LinearDamping"),0.01)),["AngularDamping"]=Place.Round(UnrealText.Number(Body.GetValueOrDefault("AngularDamping"),0)),
        });
        Result.Add(Physics+"PhysicsVelocity");
    }
    /// <summary>形の素材の、当たりの簡単な形。書き出しに無いか、当たりの形を持たなければ null。</summary>
    private SimpleShape? Find(string Package){
        if(this.Shapes.TryGetValue(Package,out var Known)){return Known;}
        SimpleShape? Result=null;
        var File_=Source.File(Package,".collision.json");
        if(File.Exists(File_)){
            using var Document=JsonDocument.Parse(File.ReadAllText(File_));
            var Text=Document.RootElement.GetProperty("text").GetString()!;
            if(Text.Length>0){Result=this.Read(Package,UnrealText.Parse(Text).Children.FirstOrDefault());}
        }else if(File.Exists(Source.File(Package,".t3d"))){
            // 絵の板は、文字の書き出しの中に当たりの形を持つ。
            Result=this.Read(Package,UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d"))).All().FirstOrDefault(static Item=>Item.Class.EndsWith(".BodySetup",StringComparison.Ordinal)));
        }else{
            // 当たりの書き出しが無い形は、見えている面で当てる。
            Source.Miss(T("当たりの書き出しが無い形：","Mesh without exported collision: ","Malla sin colisión exportada: ","没有导出碰撞数据的网格：","충돌 내보내기가 없는 메시: ")+Package);
            Result=new(true,null,null,0);
        }
        this.Shapes.Add(Package,Result);
        return Result;
    }
    private static double[] Point(string? Text){
        var Value=UnrealText.Struct(Text);
        return [UnrealText.Number(Value.GetValueOrDefault("X"),0)*0.01,UnrealText.Number(Value.GetValueOrDefault("Y"),0)*0.01,UnrealText.Number(Value.GetValueOrDefault("Z"),0)*0.01];
    }
    private static Place Turn(string? Text){
        var Value=UnrealText.Struct(Text);
        double Half(string Name)=>UnrealText.Number(Value.GetValueOrDefault(Name),0)*Math.PI/360;
        var (Sp,Cp)=Math.SinCos(Half("Pitch"));
        var (Sy,Cy)=Math.SinCos(Half("Yaw"));
        var (Sr,Cr)=Math.SinCos(Half("Roll"));
        return Place.Identity with{Qx=Cr*Sp*Sy-Sr*Cp*Cy,Qy=-Cr*Sp*Cy-Sr*Cp*Sy,Qz=Cr*Cp*Sy-Sr*Sp*Cy,Qw=Cr*Cp*Cy+Sr*Sp*Sy};
    }
    private static bool Straight(Place Turned)=>Math.Abs(Turned.Qw)>0.99999;
    private static double[] Move(Place Turned,double[] Center,double X,double Y,double Z){
        var (A,B,C)=Turned.Rotate(X,Y,Z);
        return [Center[0]+A,Center[1]+B,Center[2]+C];
    }
    private static double[] ToEngine(double[] Value)=>[Value[0],Value[2],-Value[1]];
    private static IEnumerable<Dictionary<string,string>> Rows(Dictionary<string,string> Shapes,string Name)=>UnrealText.Struct(Shapes.GetValueOrDefault(Name)).Values.Select(UnrealText.Struct);
    private SimpleShape? Read(string Package,UnrealObject? Setup){
        if(Setup is null){return null;}
        if(Setup.Get("CollisionTraceFlag")=="CTF_UseComplexAsSimple"){return new(true,null,null,0);}
        var Shapes=UnrealText.Struct(Setup.Get("AggGeom"));
        var Hulls=new List<Hull>();
        JsonObject? Single=null;
        var Volume=0.0;
        foreach(var Row in Rows(Shapes,"BoxElems")){
            var (Center,Turned)=(Point(Row.GetValueOrDefault("Center")),Turn(Row.GetValueOrDefault("Rotation")));
            double Half(string Name)=>UnrealText.Number(Row.GetValueOrDefault(Name),100)*0.005;
            var (X,Y,Z)=(Half("X"),Half("Y"),Half("Z"));
            if(Straight(Turned)){Single=Box(ToEngine(Center),X,Y,Z);}
            Hulls.Add(new([.. Enumerable.Range(0,8).Select(Corner=>Move(Turned,Center,X*((Corner&1)*2-1),Y*((Corner>>1&1)*2-1),Z*((Corner>>2)*2-1)))],[0,1,3,0,3,2,4,7,5,4,6,7,0,5,1,0,4,5,2,3,7,2,7,6,0,2,6,0,6,4,1,5,7,1,7,3]));
            Volume+=8*X*Y*Z;
        }
        foreach(var Row in Rows(Shapes,"SphereElems")){
            var Center=Point(Row.GetValueOrDefault("Center"));
            var Radius=UnrealText.Number(Row.GetValueOrDefault("Radius"),100)*0.01;
            Single=Sphere(ToEngine(Center),Radius);
            Hulls.Add(Round(Place.Identity,Center,Radius,0));
            Volume+=4*Math.PI/3*Radius*Radius*Radius;
        }
        foreach(var Row in Rows(Shapes,"SphylElems")){
            var (Center,Turned)=(Point(Row.GetValueOrDefault("Center")),Turn(Row.GetValueOrDefault("Rotation")));
            var (Radius,Half)=(UnrealText.Number(Row.GetValueOrDefault("Radius"),100)*0.01,UnrealText.Number(Row.GetValueOrDefault("Length"),100)*0.005);
            if(Straight(Turned)){Single=Capsule(ToEngine(Center),Radius,Half);}
            Hulls.Add(Round(Turned,Center,Radius,Half));
            Volume+=CapsuleVolume(Radius,Half);
        }
        foreach(var Row in Rows(Shapes,"ConvexElems")){
            var Moved=UnrealText.Struct(Row.GetValueOrDefault("Transform"));
            var Rotation=UnrealText.Struct(Moved.GetValueOrDefault("Rotation"));
            var Turned=Place.Identity;
            if(Rotation.Count>0){Turned=Turned with{Qx=UnrealText.Number(Rotation.GetValueOrDefault("X"),0),Qy=UnrealText.Number(Rotation.GetValueOrDefault("Y"),0),Qz=UnrealText.Number(Rotation.GetValueOrDefault("Z"),0),Qw=UnrealText.Number(Rotation.GetValueOrDefault("W"),1)};}
            var Center=Point(Moved.GetValueOrDefault("Translation"));
            var Points=UnrealText.Struct(Row.GetValueOrDefault("VertexData")).Values.Select(Point).Select(Item=>Move(Turned,Center,Item[0],Item[1],Item[2])).ToList();
            var Faces=UnrealText.Struct(Row.GetValueOrDefault("IndexData")).Values.Select(static Item=>(int)UnrealText.Number(Item,0)).ToList();
            if(Points.Count<4){continue;}
            Hulls.Add(new(Points,Faces));
            Volume+=VolumeOf(Points,Faces);
        }
        if(Hulls.Count==0){return null;}
        if(Hulls.Count>1){Single=null;}
        var Asset=UnrealImport.Source.Asset(Package,".collision.json");
        var List_=new JsonArray();
        foreach(var Item in Hulls){
            var One=new JsonObject{["vertices"]=new JsonArray([.. Item.Vertices.SelectMany(ToEngine).Select(Place.Round)])};
            if(Item.Indices.Count>0){One["indices"]=new JsonArray([.. Item.Indices.Select(static Index=>(JsonNode)Index)]);}
            List_.Add((JsonNode)One);
        }
        UnrealImport.Source.Write(Source.AssetFile(Asset),new JsonObject{["convex"]=List_});
        return new(false,Single,Asset,Volume);
    }
    /// <summary>球とカプセルを、平らな面の多い凸の形で表す。</summary>
    private static Hull Round(Place Turned,double[] Center,double Radius,double Half){
        const int Around=12;
        const int Rings=3;
        var Points=new List<double[]>{Move(Turned,Center,0,0,Half+Radius)};
        var Faces=new List<int>();
        // 上の半球の輪、下の半球の輪の順。球では、まん中の輪が重なるので 1 本にする。
        var Heights=new List<(double Z,double R)>();
        for(var Ring=1;Ring<=Rings;Ring++){Heights.Add((Half+Radius*Math.Cos(Ring*Math.PI/(2*Rings)),Radius*Math.Sin(Ring*Math.PI/(2*Rings))));}
        for(var Ring=Rings;Ring>=1;Ring--){
            if(Ring==Rings&&Half<1e-4){continue;}
            Heights.Add((-Half-Radius*Math.Cos(Ring*Math.PI/(2*Rings)),Radius*Math.Sin(Ring*Math.PI/(2*Rings))));
        }
        foreach(var (Z,R) in Heights){
            for(var Step=0;Step<Around;Step++){
                var (Sin,Cos)=Math.SinCos(Step*2*Math.PI/Around);
                Points.Add(Move(Turned,Center,R*Cos,R*Sin,Z));
            }
        }
        Points.Add(Move(Turned,Center,0,0,-Half-Radius));
        int At(int Ring,int Step)=>1+Ring*Around+Step%Around;
        for(var Step=0;Step<Around;Step++){
            Faces.AddRange([0,At(0,Step),At(0,Step+1)]);
            for(var Ring=0;Ring+1<Heights.Count;Ring++){Faces.AddRange([At(Ring,Step),At(Ring+1,Step),At(Ring+1,Step+1),At(Ring,Step),At(Ring+1,Step+1),At(Ring,Step+1)]);}
            Faces.AddRange([Points.Count-1,At(Heights.Count-1,Step+1),At(Heights.Count-1,Step)]);
        }
        return new(Points,Faces);
    }
    private static double VolumeOf(List<double[]> Points,List<int> Faces){
        var Middle=Enumerable.Range(0,3).Select(Axis=>Points.Average(Item=>Item[Axis])).ToArray();
        if(Faces.Count==0){
            // 面が分からないときは、囲む箱の 6 割とみなす。
            return 0.6*Enumerable.Range(0,3).Aggregate(1.0,(Total,Axis)=>Total*(Points.Max(Item=>Item[Axis])-Points.Min(Item=>Item[Axis])));
        }
        var Total=0.0;
        for(var Index=0;Index+2<Faces.Count;Index+=3){
            var Sides=Enumerable.Range(0,3).Select(Corner=>Enumerable.Range(0,3).Select(Axis=>Points[Faces[Index+Corner]][Axis]-Middle[Axis]).ToArray()).ToArray();
            Total+=Math.Abs(Sides[0][0]*(Sides[1][1]*Sides[2][2]-Sides[1][2]*Sides[2][1])-Sides[0][1]*(Sides[1][0]*Sides[2][2]-Sides[1][2]*Sides[2][0])+Sides[0][2]*(Sides[1][0]*Sides[2][1]-Sides[1][1]*Sides[2][0]))/6;
        }
        return Total;
    }
}
