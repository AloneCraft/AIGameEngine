using System.Globalization;
using System.Numerics;
using AIGameEngine.Rendering;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>体の形から測った、頭・背中・腰の大きさ。座標はエンジンの向きで、休みの姿勢の値。</summary>
public sealed class DccBodyMeasure{
    public required DccCharacterSkeleton Skeleton{get;init;}
    public required float Height{get;init;}
    public required Vector3 HeadCenter{get;init;}
    /// <summary>頭の半分の大きさ。</summary>
    public required Vector3 HeadSize{get;init;}
    public required float Back{get;init;}
    public required Vector2 Waist{get;init;}

    public Vector3 JointAt(string Name)=>this.Skeleton.RestModel()[this.Skeleton.IndexOf(Name)].Translation;

    public static DccBodyMeasure Of(DccCharacterModel Model){
        ArgumentNullException.ThrowIfNull(Model);
        if(!DccCharacterPoser.Fits(Model.Skeleton)){throw new InvalidDataException(T("このモデルの骨の名前には対応していません。「自動リグ」で骨を付けたモデルを選んでください。","This model’s bone names are not supported. Choose a model rigged with Auto Rig.","No se admiten los nombres de huesos de este modelo. Elige un modelo con huesos creados por el rig automático.","不支持此模型的骨骼名称。请选择用“自动绑定”添加了骨骼的模型。","이 모델의 뼈 이름은 지원하지 않습니다. '자동 리그'로 뼈를 붙인 모델을 선택하세요."));}
        var Skeleton=Model.Skeleton!;
        var Rest=Skeleton.RestModel();
        (Vector3 Low,Vector3 High) Bounds(string Bone,Vector3 Otherwise){
            var Wanted=Skeleton.IndexOf(Bone);
            var (Low,High)=(new Vector3(float.MaxValue),new Vector3(float.MinValue));
            foreach(var Part in Model.Parts){
                for(var Vertex=0;Vertex<Part.Positions.Length&&Part.Weights.Length>0;Vertex++){
                    var Held=0f;
                    for(var Slot=Vertex*4;Slot<Vertex*4+4;Slot++){
                        if(Part.Joints[Slot]==Wanted){Held+=Part.Weights[Slot];}
                    }
                    if(Held<0.5f){continue;}
                    Low=Vector3.Min(Low,Part.Positions[Vertex]);
                    High=Vector3.Max(High,Part.Positions[Vertex]);
                }
            }
            if(Low.X>High.X){
                var Joint=Rest[Wanted].Translation;
                return (Joint-Otherwise*Model.Height,Joint+Otherwise*Model.Height);
            }
            return (Low,High);
        }
        var Head=Bounds("Head",new(0.055f,0.07f,0.06f));
        var Chest=Bounds("Chest",new(0.1f,0.08f,0.06f));
        var Hips=Bounds("Hips",new(0.09f,0.05f,0.055f));
        return new(){
            Skeleton=Skeleton,Height=Model.Height,HeadCenter=(Head.Low+Head.High)/2f,HeadSize=(Head.High-Head.Low)/2f,Back=Chest.Low.Z,
            Waist=new(Math.Min((Hips.High.X-Hips.Low.X)/2f,Model.Height*0.12f),Math.Min((Hips.High.Z-Hips.Low.Z)/2f,Model.Height*0.1f))
        };
    }
}

/// <summary>衣装の帽子・武器・マント・腰布・髪を、体の大きさに合わせて作る。</summary>
public static class DccOutfitShapes{
    public static readonly string[] Headgears=["None","Circlet","PointedHat","Hood"];
    public static readonly string[] Weapons=["None","LightBlade","CrystalStaff","Longbow"];
    private static readonly Vector3 Steel=new(0.62f,0.65f,0.7f),Wood=new(0.16f,0.08f,0.035f);

    /// <summary>「#RRGGBB」を、リニアの色にする。</summary>
    public static Vector3 ReadColor(string Hex){
        if(Hex is not {Length:7}||Hex[0]!='#'||!int.TryParse(Hex.AsSpan(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var Value)){throw new InvalidDataException(T($"色「{Hex}」は読めません。「#5A72E0」の形で書いてください。",$"Cannot read the color “{Hex}”. Write it like “#5A72E0”.",$"No se puede leer el color “{Hex}”. Escríbelo como “#5A72E0”.",$"无法读取颜色“{Hex}”。请按“#5A72E0”的格式填写。",$"색 '{Hex}'을(를) 읽을 수 없습니다. '#5A72E0' 형식으로 적으세요."));}
        static float Linear(int Byte)=>Byte<=10?Byte/255f/12.92f:MathF.Pow((Byte/255f+0.055f)/1.055f,2.4f);
        return new(Linear(Value>>16&255),Linear(Value>>8&255),Linear(Value&255));
    }

    /// <summary>髪をよける、頭の飾りの形。自分のモデルを使うときは分からないので、よけない。</summary>
    internal static string HeadgearShape(DccOutfitPreset Outfit)=>Outfit.HeadgearModel.Length>0?"None":Outfit.Headgear;

    /// <summary>頭の関節から見た帽子。無しなら空。</summary>
    public static IReadOnlyList<DccMeshPart> Headgear(DccOutfitPreset Outfit,DccBodyMeasure Body){
        ArgumentNullException.ThrowIfNull(Outfit);
        ArgumentNullException.ThrowIfNull(Body);
        var (Primary,Accent)=(ReadColor(Outfit.PrimaryHex),ReadColor(Outfit.AccentHex));
        var Center=Body.HeadCenter-Body.JointAt("Head");
        var Size=Body.HeadSize;
        var (Main,Trim)=(new DccShapeBuilder(),new DccShapeBuilder());
        switch(Outfit.Headgear){
            case "None":
                return [];
            case "Circlet":{
                var At=Center+new Vector3(0f,Size.Y*0.45f,0f);
                Main.Tube([At,At+new Vector3(0f,Size.Y*0.12f,0f)],_=>new(Size.X*0.96f,Size.Z*0.96f),1,32);
                Trim.Box(At+new Vector3(-Size.X*0.1f,-Size.Y*0.05f,Size.Z*0.92f),At+new Vector3(Size.X*0.1f,Size.Y*0.18f,Size.Z*1.02f));
                return [Main.ToGlbPart("Circlet",Accent,0.25f),Trim.ToGlbPart("Gem",Primary,0.1f)];
            }
            case "PointedHat":{
                var At=Center+new Vector3(0f,Size.Y*0.5f,0f);
                Main.Tube([At,At+new Vector3(0f,Size.Y*0.05f,0f)],_=>new(Size.X*2.1f,Size.Z*1.9f),1,32);
                Main.Tube([At+new Vector3(0f,Size.Y*0.05f,0f),At+new Vector3(0f,Size.Y*1.3f,-Size.Z*0.1f),At+new Vector3(0f,Size.Y*2.2f,-Size.Z*0.8f)],
                    Along=>new Vector2(Size.X,Size.Z)*float.Lerp(1.02f,0.03f,Along),14,28);
                Trim.Tube([At+new Vector3(0f,Size.Y*0.05f,0f),At+new Vector3(0f,Size.Y*0.24f,0f)],_=>new(Size.X*1.04f,Size.Z*1.04f),1,28);
                return [Main.ToGlbPart("Hat",Primary,0.9f),Trim.ToGlbPart("Band",Accent,0.5f)];
            }
            case "Hood":{
                // 前を開けて、頭の上から首まで覆う。
                Main.Sheet((Across,Down,Inner)=>{
                    var Wide=1f;
                    if(Inner){Wide=0.96f;}
                    var Turn=float.Lerp(0.75f,MathF.Tau-0.75f,Across);
                    var Tilt=float.Lerp(0.02f,2.35f,Down);
                    return Center+new Vector3(MathF.Sin(Turn)*MathF.Sin(Tilt)*Size.X*1.34f,MathF.Cos(Tilt)*Size.Y*1.2f,MathF.Cos(Turn)*MathF.Sin(Tilt)*Size.Z*1.34f)*Wide-new Vector3(0f,0f,Size.Z*0.12f);
                },30,18);
                return [Main.ToGlbPart("Hood",Primary,0.95f)];
            }
            default:
                throw new InvalidDataException(T($"頭の飾り「{Outfit.Headgear}」は使えません。{string.Join(T("、",", ",", ","、",", "),Headgears)} から選んでください。",$"The headgear “{Outfit.Headgear}” cannot be used. Choose from {string.Join(T("、",", ",", ","、",", "),Headgears)}.",$"No se puede usar el adorno de cabeza “{Outfit.Headgear}”. Elige entre {string.Join(T("、",", ",", ","、",", "),Headgears)}.",$"头饰“{Outfit.Headgear}”无法使用。请从 {string.Join(T("、",", ",", ","、",", "),Headgears)} 中选择。",$"머리 장식 '{Outfit.Headgear}'은(는) 사용할 수 없습니다. {string.Join(T("、",", ",", ","、",", "),Headgears)} 중에서 선택하세요."));
        }
    }

    /// <summary>右手の関節から見た武器。</summary>
    public static IReadOnlyList<DccMeshPart> Weapon(DccOutfitPreset Outfit,DccBodyMeasure Body){
        ArgumentNullException.ThrowIfNull(Outfit);
        ArgumentNullException.ThrowIfNull(Body);
        var (Primary,Accent)=(ReadColor(Outfit.PrimaryHex),ReadColor(Outfit.AccentHex));
        var Scale=Body.Height/1.7f;
        // 手のひらの真ん中。手首から、前腕の向きに少し進んだ所。
        var Palm=Vector3.Normalize(Body.JointAt("RightHand")-Body.JointAt("RightLowerArm"))*0.07f*Scale;
        Vector3 P(float X,float Y,float Z)=>Palm+new Vector3(X,Y,Z)*Scale;
        Func<float,Vector2> Round(float From,float To)=>Along=>new Vector2(float.Lerp(From,To,Along))*Scale;
        var (Main,Grip,Trim)=(new DccShapeBuilder(),new DccShapeBuilder(),new DccShapeBuilder());
        switch(Outfit.Weapon){
            case "None":
                return [];
            case "LightBlade" or "IronSword":
                Main.Tube([P(0f,0f,0.08f),P(0f,0f,0.84f)],Along=>new Vector2(0.026f,0.006f)*Scale*(Along<0.85f?1f:Math.Max(0.02f,(1f-Along)/0.15f)),16,8);
                Trim.Box(P(-0.014f,-0.085f,0.06f),P(0.014f,0.085f,0.085f));
                Grip.Tube([P(0f,0f,-0.09f),P(0f,0f,0.06f)],Round(0.014f,0.014f),2,10);
                return [Main.ToGlbPart("Blade",Steel,0.2f),Trim.ToGlbPart("Guard",Accent,0.3f),Grip.ToGlbPart("Grip",Wood,0.8f)];
            case "CrystalStaff":
                Grip.Tube([P(0f,-0.4f,-0.4f),P(0f,0.5f,0.5f)],Round(0.014f,0.016f),4,10);
                Main.Tube([P(0f,0.5f,0.5f),P(0f,0.56f,0.56f),P(0f,0.66f,0.66f)],Along=>new Vector2(Along<0.5f?float.Lerp(0.012f,0.045f,Along*2f):float.Lerp(0.045f,0.002f,Along*2f-1f))*Scale,6,6);
                Trim.Tube([P(0f,0.47f,0.47f),P(0f,0.51f,0.51f)],Round(0.03f,0.03f),1,12);
                return [Grip.ToGlbPart("Staff",Wood,0.8f),Main.ToGlbPart("Crystal",Accent,0.05f),Trim.ToGlbPart("Ring",Primary,0.4f)];
            case "Longbow":{
                Vector3[] Arc=[..Enumerable.Range(0,13).Select(Step=>{
                    var Way=Step/6f-1f;
                    return P(0f,Way*0.68f,0.02f-Way*Way*0.24f);
                })];
                Main.Tube(Arc,Along=>new Vector2(0.015f,0.011f)*Scale*(1.1f-MathF.Abs(Along*2f-1f)*0.6f),24,8);
                Trim.Tube([Arc[0],Arc[^1]],Round(0.0022f,0.0022f),1,5);
                Grip.Tube([P(0f,-0.07f,0.02f),P(0f,0.07f,0.02f)],Round(0.021f,0.021f),2,10);
                return [Main.ToGlbPart("Bow",Wood,0.6f),Trim.ToGlbPart("String",Accent,0.8f),Grip.ToGlbPart("Grip",Primary,0.9f)];
            }
            default:
                throw new InvalidDataException(T($"武器「{Outfit.Weapon}」は使えません。{string.Join(T("、",", ",", ","、",", "),Weapons)} から選んでください。",$"The weapon “{Outfit.Weapon}” cannot be used. Choose from {string.Join(T("、",", ",", ","、",", "),Weapons)}.",$"No se puede usar el arma “{Outfit.Weapon}”. Elige entre {string.Join(T("、",", ",", ","、",", "),Weapons)}.",$"武器“{Outfit.Weapon}”无法使用。请从 {string.Join(T("、",", ",", ","、",", "),Weapons)} 中选择。",$"무기 '{Outfit.Weapon}'은(는) 사용할 수 없습니다. {string.Join(T("、",", ",", ","、",", "),Weapons)} 중에서 선택하세요."));
        }
    }

    /// <summary>背中のマント。肩に留め、体と脚に当たる。</summary>
    public static ClothGarment Cape(DccSpringBoneChain Chain,DccBodyMeasure Body){
        ArgumentNullException.ThrowIfNull(Chain);
        ArgumentNullException.ThrowIfNull(Body);
        const int Columns=12;
        var Shoulder=Body.JointAt("LeftUpperArm");
        var Top=Shoulder.Y+Body.Height*0.012f;
        var Half=MathF.Abs(Shoulder.X)*1.05f;
        var Long=Math.Min(Chain.SegmentCount*0.165f*Body.Height/1.7f,Top-Body.Height*0.06f);
        return Weave(Chain,Body,Columns,Chain.SegmentCount*4,"Chest",Closed:false,(Across,Down)=>{
            var Way=Across*2f-1f;
            return new(Way*Half*float.Lerp(1f,1.55f,Down),Top-Down*Long,Body.Back-Body.Height*0.014f-Down*Body.Height*0.05f+Way*Way*Body.Height*0.03f*(1f-Down));
        },static (Across,_)=>-Vector3.UnitZ);
    }

    /// <summary>腰を囲む布。腰に留め、脚に当たる。</summary>
    public static ClothGarment Skirt(DccSpringBoneChain Chain,DccBodyMeasure Body){
        ArgumentNullException.ThrowIfNull(Chain);
        ArgumentNullException.ThrowIfNull(Body);
        var Hips=Body.JointAt("Hips");
        var Top=Hips.Y+Body.Height*0.045f;
        var Long=Math.Min(Chain.SegmentCount*0.115f*Body.Height/1.7f,Top-Body.Height*0.06f);
        return Weave(Chain,Body,28,Chain.SegmentCount*3,"Hips",Closed:true,(Across,Down)=>{
            var (Sin,Cos)=MathF.SinCos(Across*MathF.Tau);
            var Wide=float.Lerp(1.06f,1.9f,Down);
            return new(Hips.X+Sin*Body.Waist.X*Wide,Top-Down*Long,Hips.Z+Cos*Body.Waist.Y*Wide*1.08f);
        },static (Across,_)=>new(MathF.Sin(Across*MathF.Tau),0f,MathF.Cos(Across*MathF.Tau)),
            // 走ると、前の布が脚の間を抜けて後ろへ回る。体の真ん中までの 1 割より内側へは入れない。
            Place=>new Vector2(Place.X-Hips.X,Place.Z-Hips.Z).Length()*0.1f,
            // 1 か所へ寄り集まって折れ重なると表が 2 つになり、上に重ねた布が外側を通れない。
            SelfThickness:0.012f*Body.Height,Swing:0.3f,
            // 腰だけに付けると、動いてよい範囲が腰に残り、上がったひざが布を突き抜ける。下ほど、近い側のももに付ける。
            OnLegs:Place=>(MathF.Pow((Top-Place.Y)/Long,0.35f),Math.Clamp(0.5f+(Place.X-Hips.X)/(2f*(Body.JointAt("LeftUpperLeg").X-Hips.X)),0f,1f)));
    }

    /// <param name="Inward">点の場所から、体の内側へ入ってよい深さ。無ければ限らない。</param>
    /// <param name="SelfThickness">この布どうしが近づける距離。0 なら当たらない。</param>
    /// <param name="Swing">元の場所から、留めた端までの長さの何倍まで離れてよいか。</param>
    /// <param name="OnLegs">点の場所から、ももに付いて動く割合と、そのうち左の割合。無ければ、脚には付かない。</param>
    private static ClothGarment Weave(DccSpringBoneChain Chain,DccBodyMeasure Body,int Columns,int Rows,string Anchor,bool Closed,Func<float,float,Vector3> Place,Func<float,float,Vector3> Outward,Func<Vector3,float>? Inward=null,float SelfThickness=0f,float Swing=1000f,Func<Vector3,(float Share,float Left)>? OnLegs=null){
        var Skeleton=Body.Skeleton;
        var Wide=Closed?Columns:Columns+1;
        var Places=new Vector3[Wide*(Rows+1)];
        var Normals=new Vector3[Places.Length];
        for(var Row=0;Row<=Rows;Row++){
            for(var Column=0;Column<Wide;Column++){
                Places[Row*Wide+Column]=Place(Column/(float)Columns,Row/(float)Rows);
                Normals[Row*Wide+Column]=Outward(Column/(float)Columns,Row/(float)Rows);
            }
        }
        var Triangles=new List<int>();
        for(var Row=0;Row<Rows;Row++){
            for(var Column=0;Column<Columns;Column++){
                var (A,B)=(Row*Wide+Column,Row*Wide+(Column+1)%Wide);
                var (C,D)=(A+Wide,B+Wide);
                // 織り目の向きが片寄らないよう、斜めの向きを交互にする。
                Triangles.AddRange((Row+Column)%2==0?[A,B,C,B,D,C]:[A,B,D,A,D,C]);
            }
        }
        // 表から見た向きにそろえる。
        for(var Corner=0;Corner<Triangles.Count;Corner+=3){
            var (A,B,C)=(Triangles[Corner],Triangles[Corner+1],Triangles[Corner+2]);
            if(Vector3.Dot(Vector3.Cross(Places[B]-Places[A],Places[C]-Places[A]),Normals[A])<0f){(Triangles[Corner+1],Triangles[Corner+2])=(C,B);}
        }
        var Smooth=new Vector3[Places.Length];
        int[] Faces=[..Triangles];
        ClothGarment.Smooth(Places,Faces,1f,Smooth);
        var (Chest,Spine,Hips)=(Skeleton.IndexOf("Chest"),Skeleton.IndexOf("Spine"),Skeleton.IndexOf("Hips"));
        var (ChestY,SpineY)=(Body.JointAt("Chest").Y,Body.JointAt("Spine").Y);
        var Pinned=Skeleton.IndexOf(Anchor);
        var Points=new GarmentPoint[Places.Length];
        for(var Index=0;Index<Points.Length;Index++){
            var Held=Places[Index].Y>=ChestY?Chest:Places[Index].Y>=SpineY?Spine:Hips;
            if(Index<Wide||Anchor=="Hips"){Held=Pinned;}
            var (Room,Guard)=(0f,0f);
            if(Inward!=null){(Room,Guard)=(Inward(Places[Index]),Body.Height*0.3f);}
            var (Joints,Weights)=((Held,0,0,0),Vector4.UnitX);
            if(OnLegs!=null&&Index>=Wide){
                var (Share,Left)=OnLegs(Places[Index]);
                (Joints,Weights)=((Held,Skeleton.IndexOf("LeftUpperLeg"),Skeleton.IndexOf("RightUpperLeg"),0),new(1f-Share,Share*Left,Share*(1f-Left),0f));
            }
            Points[Index]=new(Places[Index],Smooth[Index],Joints,Weights,Index<Wide?0f:0.4f/Places.Length,Math.Min(10f,Vector3.Distance(Places[Index],Places[Index%Wide])*Swing),Room,Guard,0f);
        }
        var Owner=new int[Places.Length];
        Array.Fill(Owner,-1);
        for(var Corner=0;Corner<Faces.Length;Corner++){
            if(Owner[Faces[Corner]]<0){Owner[Faces[Corner]]=Corner/3;}
        }
        var Vertices=new List<GarmentVertex>();
        var Indices=new List<uint>();
        foreach(var Side in new[]{1f,-1f}){
            var First=(uint)Vertices.Count;
            for(var Index=0;Index<Places.Length;Index++){
                var Face=Owner[Index];
                var (A,B,C)=(Faces[Face*3],Faces[Face*3+1],Faces[Face*3+2]);
                Vector3 On(Vector3 Point)=>ClothGarment.On(Point,Places[A],Places[B],Places[C],Smooth[A],Smooth[B],Smooth[C]);
                var Along=Vector3.Normalize(Vector3.Cross(Smooth[Index],Vector3.UnitY)+new Vector3(1e-5f,0f,0f));
                var Column=Index%Wide;
                Vertices.Add(new(Face,On(Places[Index]+Smooth[Index]*Side*0.003f),On(Places[Index]+Smooth[Index]*Side*0.053f),On(Places[Index]+Smooth[Index]*Side*0.003f+Along*0.02f),Side,new(Column/(float)Columns,Index/Wide/(float)Rows)));
            }
            for(var Corner=0;Corner<Faces.Length;Corner+=3){
                var (B,C)=Side>0f?(Faces[Corner+1],Faces[Corner+2]):(Faces[Corner+2],Faces[Corner+1]);
                Indices.AddRange([First+(uint)Faces[Corner],First+(uint)B,First+(uint)C]);
            }
        }
        var Result=new ClothGarment{
            Joints=Skeleton.Names,Reference=Pinned,Points=Points,Triangles=Faces,Vertices=[..Vertices],Indices=[..Indices],Colliders=Colliders(Chain,Body),
            Settings=new(){
                Bend=Math.Clamp(Chain.Stiffness/40f,0f,1f),PullScale=Chain.GravityScale,Damping=Math.Clamp((1f-Chain.Damping)*0.1f,0f,1f),
                LocalDamping=Math.Clamp((1f-Chain.Damping)*0.2f,0f,1f),Thickness=0.012f,SelfThickness=SelfThickness,Iterations=3
            }
        };
        if(Result.Problem() is {} Problem){throw new InvalidOperationException(T("布を作れませんでした: ","Could not create the cloth: ","No se pudo crear la tela: ","无法生成布料：","천을 만들지 못했습니다: ")+Problem);}
        return Result;
    }

    /// <summary>布が当たる胴と脚。胴の太さは設定の値、脚は身長から決める。</summary>
    private static GarmentCollider[] Colliders(DccSpringBoneChain Chain,DccBodyMeasure Body){
        var Trunk=Chain.ColliderRadiusMeters*0.55f*Body.Height/1.7f;
        GarmentCollider Limb(string Name,string End,float Start,float Finish)=>new(Body.Skeleton.IndexOf(Name),Body.JointAt(Name),Body.JointAt(End),Start,Finish,Vector3.Zero,Quaternion.Identity);
        return [
            Limb("Hips","Spine",Trunk,Trunk),Limb("Spine","Chest",Trunk,Trunk),Limb("Chest","Neck",Trunk,Trunk*0.7f),
            Limb("LeftUpperLeg","LeftLowerLeg",Body.Height*0.052f,Body.Height*0.038f),Limb("RightUpperLeg","RightLowerLeg",Body.Height*0.052f,Body.Height*0.038f),
            Limb("LeftLowerLeg","LeftFoot",Body.Height*0.038f,Body.Height*0.03f),Limb("RightLowerLeg","RightFoot",Body.Height*0.038f,Body.Height*0.03f)
        ];
    }
}
