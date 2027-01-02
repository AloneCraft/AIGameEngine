using System.Globalization;
using System.Numerics;
using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>骨のある形ごとの、剛体を持つ骨の名前（PhysicsAsset）。</summary>
internal sealed class Bodies{
    private readonly SortedDictionary<string,string> Files=new(StringComparer.Ordinal);
    private Dictionary<string,string>? ByMesh;
    internal void Add(string Package,string File_)=>this.Files.Add(Package,File_);
    /// <summary>骨の名前を「|」でつないだ文字。形の素材が無ければ空。</summary>
    internal string Of(string? Mesh){
        if(Mesh is null){return "";}
        this.ByMesh??=this.Read();
        return this.ByMesh.GetValueOrDefault(Source.Package(Mesh),"");
    }
    private Dictionary<string,string> Read(){
        var Result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var File_ in this.Files.Values){
            var Asset=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
            if(UnrealText.Reference(Asset.Get("PreviewSkeletalMesh")) is not {} Mesh){continue;}
            var Names=Asset.Children.Where(static Item=>Item.Get("BoneName") is {Length:>0}).Select(static Item=>UnrealText.Unquote(Item.Get("BoneName")!)).Distinct();
            Result.TryAdd(Source.Package(Mesh),string.Join('|',Names));
        }
        return Result;
    }
    // 揺れる体の節（RigidBody）が使う、剛体と関節の表。長さは m、軸はエンジンの向きに直す。
    private readonly SortedSet<string> Wanted=new(StringComparer.Ordinal);
    internal void Ask(string Package)=>this.Wanted.Add(Package);
    /// <param name="Used">C# が名前で指す素材。途中で差し替える剛体の素材も入れる。</param>
    internal void Write(StringBuilder Text,Source Source,IReadOnlySet<string> Used,Action<string> Miss){
        this.Wanted.UnionWith(this.Files.Keys.Where(Used.Contains));
        Text.Append("using System.Numerics;\ninternal static class 剛体の表{\n    internal static readonly Dictionary<string,揺れる組> 全部=new(StringComparer.Ordinal){\n");
        foreach(var Package in this.Wanted){
            var File_=Source.File(Package,".t3d");
            if(!File.Exists(File_)){
                Miss(T("剛体の素材の書き出しが無い：","No export for the rigid body asset: ","Falta la exportación del recurso de cuerpos rígidos: ","缺少刚体素材的导出：","강체 에셋의 내보내기가 없음: ")+Package);
                continue;
            }
            var Asset=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
            Text.Append("        [").Append(Names.Quote(Package)).Append("]=new([\n");
            foreach(var Item in Asset.Children){
                if(Item.Get("BoneName") is {Length:>0} Bone){Text.Append("            ").Append(Body(UnrealText.Unquote(Bone),Item)).Append(",\n");}
            }
            Text.Append("        ],[\n");
            foreach(var Item in Asset.Children){
                var Row=UnrealText.Struct(Item.Get("DefaultInstance"));
                if(Row.ContainsKey("ConstraintBone1")&&Row.ContainsKey("ConstraintBone2")){Text.Append("            ").Append(Joint(Row)).Append(",\n");}
            }
            Text.Append("        ]),\n");
        }
        Text.Append("    };\n}\n");
    }
    private static double Number(Dictionary<string,string> Row,string Name,double Default)=>UnrealText.Number(Row.GetValueOrDefault(Name),Default);
    private static string Float(double Value)=>Math.Round(Value,6).ToString("0.######",CultureInfo.InvariantCulture)+"f";
    private static string Word(bool Value){
        if(Value){return "true";}
        return "false";
    }
    private static Vector3 Vector(string? Text,double X=0,double Y=0,double Z=0){
        var Row=UnrealText.Struct(Text);
        return new((float)Number(Row,"X",X),(float)Number(Row,"Y",Y),(float)Number(Row,"Z",Z));
    }
    private static Quaternion Turn(string? Text){
        var Row=UnrealText.Struct(Text);
        double Half(string Name)=>Number(Row,Name,0)*Math.PI/360;
        var ((Sp,Cp),(Sy,Cy),(Sr,Cr))=(Math.SinCos(Half("Pitch")),Math.SinCos(Half("Yaw")),Math.SinCos(Half("Roll")));
        return new((float)(Cr*Sp*Sy-Sr*Cp*Cy),(float)(-Cr*Sp*Cy-Sr*Cp*Sy),(float)(Cr*Cp*Sy-Sr*Sp*Cy),(float)(Cr*Cp*Cy+Sr*Sp*Sy));
    }
    /// <summary>UE の軸（前・右・上）から、エンジンの軸（右・上・後ろ）へ。</summary>
    private static Vector3 Axes(Vector3 Value)=>new(Value.X,Value.Z,-Value.Y);
    private static string Point(Vector3 Value){
        var Item=Axes(Value)*0.01f;
        return "new("+Float(Item.X)+","+Float(Item.Y)+","+Float(Item.Z)+")";
    }
    private static string Quat(Quaternion Value)=>"new("+Float(Value.X)+","+Float(Value.Y)+","+Float(Value.Z)+","+Float(Value.W)+")";
    private static string Body(string Bone,UnrealObject Item){
        var Shapes=new List<string>();
        var Volume=0.0;
        void Add(Vector3 A,Vector3 B,double Radius){Shapes.Add("("+Point(A)+","+Point(B)+","+Float(Radius*0.01)+")");}
        var Whole=UnrealText.Struct(Item.Get("AggGeom"));
        foreach(var Row in UnrealText.Struct(Whole.GetValueOrDefault("SphylElems")).Values.Select(UnrealText.Struct)){
            var (Center,Radius,Length)=(Vector(Row.GetValueOrDefault("Center")),Number(Row,"Radius",1),Number(Row,"Length",1));
            var Half=Vector3.Transform(new Vector3(0,0,(float)Length/2),Turn(Row.GetValueOrDefault("Rotation")));
            Add(Center-Half,Center+Half,Radius);
            Volume+=Math.PI*Radius*Radius*(Length+Radius*4/3);
        }
        foreach(var Row in UnrealText.Struct(Whole.GetValueOrDefault("SphereElems")).Values.Select(UnrealText.Struct)){
            var (Center,Radius)=(Vector(Row.GetValueOrDefault("Center")),Number(Row,"Radius",1));
            Add(Center,Center,Radius);
            Volume+=Math.PI*Radius*Radius*Radius*4/3;
        }
        // 箱は、いちばん長い向きに沿った丸い棒で近似する。
        foreach(var Row in UnrealText.Struct(Whole.GetValueOrDefault("BoxElems")).Values.Select(UnrealText.Struct)){
            double[] Size=[Number(Row,"X",1),Number(Row,"Y",1),Number(Row,"Z",1)];
            var Longest=Array.IndexOf(Size,Size.Max());
            var Radius=(Size.Sum()-Size[Longest])/4;
            var Half=Vector3.Zero;
            Half[Longest]=(float)Math.Max(Size[Longest]/2-Radius,0);
            Half=Vector3.Transform(Half,Turn(Row.GetValueOrDefault("Rotation")));
            var Center=Vector(Row.GetValueOrDefault("Center"));
            Add(Center-Half,Center+Half,Radius);
            Volume+=Size[0]*Size[1]*Size[2];
        }
        var Settings=UnrealText.Struct(Item.Get("DefaultInstance"));
        // UE は、密度 1 の体積の重さを 0.75 乗してならす。
        var Mass=Math.Pow(Volume*0.001,0.75);
        if(UnrealText.Bool(Settings.GetValueOrDefault("bOverrideMass"),false)){Mass=Number(Settings,"MassInKgOverride",100);}
        var Moves=UnrealText.Unquote(Item.Get("PhysicsType")??"")!="PhysType_Kinematic";
        return "new("+Names.Quote(Bone)+","+Word(Moves)+","+Float(Math.Max(Mass,0.001))+","+Float(Number(Settings,"LinearDamping",0.01))+","+Float(Number(Settings,"AngularDamping",0))+",["+string.Join(',',Shapes)+"])";
    }
    private static string Joint(Dictionary<string,string> Row){
        string Frame(string Side){
            var X=Vector3.Normalize(Axes(Vector(Row.GetValueOrDefault("PriAxis"+Side),1)));
            var Y=Axes(Vector(Row.GetValueOrDefault("SecAxis"+Side),0,1));
            Y=Vector3.Normalize(Y-X*Vector3.Dot(X,Y));
            var Z=Vector3.Cross(X,Y);
            return Quat(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(X.X,X.Y,X.Z,0,Y.X,Y.Y,Y.Z,0,Z.X,Z.Y,Z.Z,0,0,0,0,1))));
        }
        var Rules=UnrealText.Struct(Row.GetValueOrDefault("ProfileInstance"));
        var (Cone,Twist,Drive)=(UnrealText.Struct(Rules.GetValueOrDefault("ConeLimit")),UnrealText.Struct(Rules.GetValueOrDefault("TwistLimit")),UnrealText.Struct(Rules.GetValueOrDefault("AngularDrive")));
        // 書いていない軸は自由。
        static string Limit(Dictionary<string,string> From,string Name){
            switch(From.GetValueOrDefault(Name+"Motion")){
                case "ACM_Locked":return "0f";
                case "ACM_Limited":return Float(Number(From,Name+"LimitDegrees",45)*Math.PI/180);
                default:return "-1f";
            }
        }
        var Free=UnrealText.Struct(Rules.GetValueOrDefault("LinearLimit")).Values.Any(static Item=>Item=="ACM_Free");
        var Text=new StringBuilder("new(").Append(Names.Quote(UnrealText.Unquote(Row["ConstraintBone1"]))).Append(',').Append(Names.Quote(UnrealText.Unquote(Row["ConstraintBone2"]))).Append(',')
            .Append(Point(Vector(Row.GetValueOrDefault("Pos1")))).Append(',').Append(Frame("1")).Append(',').Append(Point(Vector(Row.GetValueOrDefault("Pos2")))).Append(',').Append(Frame("2")).Append(',')
            .Append(Limit(Cone,"Swing1")).Append(',').Append(Limit(Cone,"Swing2")).Append(',').Append(Limit(Twist,"Twist")).Append(',').Append(Word(!Free)).Append(')');
        // ばねは、入れてある物だけ。まとめて回すばねが無ければ、振りのばねを使う。
        var (Pull,Slow)=(0.0,0.0);
        foreach(var Name in new[]{"SlerpDrive","SwingDrive"}){
            var Spring=UnrealText.Struct(Drive.GetValueOrDefault(Name));
            if(Pull==0&&UnrealText.Bool(Spring.GetValueOrDefault("bEnablePositionDrive"),false)){Pull=Number(Spring,"Stiffness",0);}
            if(Slow==0&&UnrealText.Bool(Spring.GetValueOrDefault("bEnableVelocityDrive"),false)){Slow=Number(Spring,"Damping",0);}
        }
        if(Pull>0||Slow>0){
            // 目当ての向きは、つなぎの軸で書いてあるので、軸を直さない。
            Text.Append("{ ばね=").Append(Float(Pull)).Append(",減り=").Append(Float(Slow)).Append(",目当て=").Append(Quat(Turn(Drive.GetValueOrDefault("OrientationTarget")))).Append(" }");
        }
        return Text.ToString();
    }
    /// <summary>揺れる体の節の設定。世界の向きの重力と、体が動いたときに引かれる割合。</summary>
    internal static string Settings(Dictionary<string,string> Node){
        var Parts=new List<string>();
        void Put(string Name,Vector3 Value,bool Length,bool Sign){
            if(Value==Vector3.Zero){return;}
            var Item=new Vector3(Value.X,Value.Z,Value.Y);
            if(Sign){Item=Axes(Value);}
            if(Length){Item*=0.01f;}
            Parts.Add(Name+"=new("+Float(Item.X)+","+Float(Item.Y)+","+Float(Item.Z)+")");
        }
        if(UnrealText.Bool(Node.GetValueOrDefault("bOverrideWorldGravity"),false)){Put("重力",Vector(Node.GetValueOrDefault("OverrideWorldGravity")),true,true);}
        // 世界の中で解く設定なら、体の動きの引かれ方を全部受ける。
        if(Node.GetValueOrDefault("SimulationSpace")=="WorldSpace"){Parts.Add("加速の割合=System.Numerics.Vector3.One");}else{
            Put("速さの割合",Vector(Node.GetValueOrDefault("ComponentLinearVelScale")),false,false);
            Put("加速の割合",Vector(Node.GetValueOrDefault("ComponentLinearAccScale")),false,false);
            var Most=UnrealText.Struct(Node.GetValueOrDefault("ComponentAppliedLinearAccClamp"));
            Put("加速の上限",new((float)Number(Most,"X",10000),(float)Number(Most,"Y",10000),(float)Number(Most,"Z",10000)),true,false);
        }
        return "{ "+string.Join(',',Parts)+" }";
    }
}
