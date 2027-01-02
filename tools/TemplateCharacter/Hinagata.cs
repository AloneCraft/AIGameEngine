using System.Numerics;
using static AIGameEngine.TemplateCharacter.Shapes;
namespace AIGameEngine.TemplateCharacter;

/// <summary>
/// テンプレートの人形「ヒナガタ」の形。ひな形とひな鳥をかけた、このエンジン独自のデザイン。
/// 位置は骨から決めるので、体つきの少し違う骨にも同じ形を着せられる。+X が左手側、+Z が前。
/// </summary>
internal sealed class Hinagata(Skeleton Skeleton){
    public static readonly Paint[] Paints=[
        new("Shell",new(0.83f,0.76f,0.62f),0,0.38f,Vector3.Zero),
        new("Suit",new(0.045f,0.07f,0.15f),0,0.82f,Vector3.Zero),
        new("Accent",new(0.82f,0.17f,0.09f),0,0.45f,Vector3.Zero),
        new("Cloth",new(0.07f,0.25f,0.28f),0,0.9f,Vector3.Zero),
        new("Face",new(0.012f,0.014f,0.022f),0,0.16f,Vector3.Zero),
        new("Light",new(0.9f,0.62f,0.2f),0,0.4f,new(0.42f,0.22f,0.035f)),
    ];
    private readonly List<Part> parts=[];

    public Vector3 HeadCenter=>this.At("head")+new Vector3(0,0.1f,0.028f);

    public List<Part> Build(){
        this.Head();
        for(var Index=0;Index<this.parts.Count;Index++){
            this.parts[Index]=this.parts[Index] with{Hidden=this.InsideHead()};
        }
        this.Suit();
        this.Chest();
        this.Hips();
        foreach(var Side in new[]{"_l","_r"}){
            this.Arm(Side);
            this.Hand(Side);
            this.Leg(Side);
        }
        return this.parts;
    }

    private Vector3 At(string Name)=>Skeleton.At(Name);

    private BoneSpan Span(string Bone,Vector3 A,Vector3 B,float Radius)=>new(Skeleton.Index(Bone),A,B,Radius);

    private BoneSpan[] Rigid(string Bone)=>[this.Span(Bone,Vector3.Zero,Vector3.UnitY,0)];

    private void Add(string Material,Shape Shape,Vector3 Center,Vector3 Reach,float Cell,BoneSpan[] Bones,float Softness=0.012f,Shape? Hidden=null)=>
        this.parts.Add(new(Material,Shape,Center-Reach,Center+Reach,Cell,Bones,Softness,Hidden));

    private static Vector3 Between(Vector3 A,Vector3 B,float Amount)=>Vector3.Lerp(A,B,Amount);

    private BoneSpan[] Trunk(){
        string[] Names=["pelvis","spine_01","spine_02","spine_03","spine_04","spine_05","neck_01","neck_02","head"];
        var Spans=new List<BoneSpan>();
        for(var Index=0;Index<Names.Length-1;Index++){
            Spans.Add(this.Span(Names[Index],this.At(Names[Index]),this.At(Names[Index+1]),Index<6?0.09f:0.045f));
        }
        return [..Spans];
    }

    private BoneSpan[] ArmSpans(string Side){
        Vector3 Shoulder=this.At("upperarm"+Side),Elbow=this.At("lowerarm"+Side),Wrist=this.At("hand"+Side);
        Vector3 Upper1=this.At("upperarm_twist_01"+Side),Upper2=this.At("upperarm_twist_02"+Side);
        Vector3 Lower2=this.At("lowerarm_twist_02"+Side),Lower1=this.At("lowerarm_twist_01"+Side);
        return [
            this.Span("clavicle"+Side,this.At("clavicle"+Side),Shoulder,0.05f),
            this.Span("upperarm"+Side,Shoulder,Upper1,0.05f),
            this.Span("upperarm_twist_01"+Side,Upper1,Upper2,0.05f),
            this.Span("upperarm_twist_02"+Side,Upper2,Elbow,0.045f),
            this.Span("lowerarm"+Side,Elbow,Lower2,0.045f),
            this.Span("lowerarm_twist_02"+Side,Lower2,Lower1,0.04f),
            this.Span("lowerarm_twist_01"+Side,Lower1,Wrist,0.04f),
        ];
    }

    private BoneSpan[] LegSpans(string Side){
        Vector3 Hip=this.At("thigh"+Side),Knee=this.At("calf"+Side),Ankle=this.At("foot"+Side);
        Vector3 Upper1=this.At("thigh_twist_01"+Side),Upper2=this.At("thigh_twist_02"+Side);
        Vector3 Lower2=this.At("calf_twist_02"+Side),Lower1=this.At("calf_twist_01"+Side);
        return [
            this.Span("thigh"+Side,Hip,Upper1,0.075f),
            this.Span("thigh_twist_01"+Side,Upper1,Upper2,0.07f),
            this.Span("thigh_twist_02"+Side,Upper2,Knee,0.06f),
            this.Span("calf"+Side,Knee,Lower2,0.055f),
            this.Span("calf_twist_02"+Side,Lower2,Lower1,0.05f),
            this.Span("calf_twist_01"+Side,Lower1,Ankle,0.045f),
        ];
    }

    private void Suit(){
        var Waist=this.At("spine_03");
        var Chest=this.At("spine_05");
        var Pelvis=this.At("pelvis");
        var Shapes=new List<Shape>{
            Cone(Pelvis+new Vector3(-0.05f,-0.01f,-0.01f),Pelvis+new Vector3(0.05f,-0.01f,-0.01f),0.1f,0.1f),
            Cone(Waist+new Vector3(-0.045f,0,-0.02f),Waist+new Vector3(0.045f,0,-0.02f),0.088f,0.088f),
            Cone(Pelvis+new Vector3(0,0.05f,-0.01f),Chest+new Vector3(0,-0.06f,0.005f),0.1f,0.104f),
            Cone(Chest+new Vector3(-0.055f,-0.06f,0.005f),Chest+new Vector3(0.055f,-0.06f,0.005f),0.105f,0.105f),
            Cone(this.At("neck_01"),this.At("head")+new Vector3(0,0.04f,0),0.05f,0.046f),
        };
        var Bones=new List<BoneSpan>(this.Trunk());
        foreach(var Side in new[]{"_l","_r"}){
            Vector3 Shoulder=this.At("upperarm"+Side),Elbow=this.At("lowerarm"+Side),Wrist=this.At("hand"+Side);
            Vector3 Hip=this.At("thigh"+Side),Knee=this.At("calf"+Side),Ankle=this.At("foot"+Side);
            Shapes.AddRange([
                Cone(Between(this.At("clavicle"+Side),Shoulder,0.4f),Shoulder,0.055f,0.056f),
                Cone(Shoulder,Elbow,0.054f,0.041f),
                Cone(Elbow,Wrist,0.042f,0.032f),
                Cone(Hip+new Vector3(0,-0.02f,0),Knee,0.086f,0.056f),
                Cone(Knee,Between(Knee,Ankle,0.35f)+new Vector3(0,0,-0.014f),0.055f,0.06f),
                Cone(Between(Knee,Ankle,0.35f)+new Vector3(0,0,-0.014f),Ankle,0.06f,0.042f),
            ]);
            Bones.AddRange(this.ArmSpans(Side));
            Bones.AddRange(this.LegSpans(Side));
        }
        this.Add("Suit",Join(0.035f,[..Shapes]),new(0,0.85f,0.03f),new(0.56f,0.85f,0.22f),0.0102f,[..Bones],Hidden:this.InsideHead());
    }

    /// <summary>横に少し広い、角の丸い頭。下はあごに向けてすぼめる。</summary>
    private Shape Skull()=>Join(0.06f,
        Ellipsoid(this.HeadCenter+new Vector3(0,0.02f,-0.01f),new(0.152f,0.142f,0.15f)),
        Ellipsoid(this.HeadCenter+new Vector3(0,-0.045f,0.012f),new(0.122f,0.095f,0.122f)));

    /// <summary>頭の殻より内側。顔の板は殻から 9 mm 下がるので、それより深い所だけを指す。</summary>
    private Shape InsideHead()=>Grow(this.Skull(),-0.016f);

    private void Head(){
        var Center=this.HeadCenter;
        var Bones=this.Rigid("head");
        var Skull=this.Skull();
        var Window=Box(Center+new Vector3(0,-0.005f,0.15f),new(0.112f,0.073f,0.075f),0.066f,Quaternion.Identity);
        this.Add("Shell",Cut(Skull,Window,0.012f),Center,new(0.17f,0.2f,0.18f),0.0072f,Bones);
        var Plate=Both(Grow(Skull,-0.009f),Grow(Window,0.012f),0.006f);
        this.Add("Face",Plate,Center+new Vector3(0,0,0.08f),new(0.14f,0.1f,0.1f),0.0093f,Bones);
        // 目は縦長の丸。顔の板の表面に沿って少しだけ浮かせる。
        foreach(var X in new[]{-0.05f,0.05f}){
            var Eye=Cone(Center+new Vector3(X,0.005f,0.05f),Center+new Vector3(X,0.017f,0.05f),0.0175f,0.0175f);
            var Column=new Shape(Point=>Eye(Point with{Z=Center.Z+0.05f}));
            this.Add("Light",Both(Grow(Skull,-0.0065f),Both(Column,Below(Center+new Vector3(0,0,0.06f),-Vector3.UnitZ),0),0.002f),Center+new Vector3(X,0,0.1f),new(0.025f,0.04f,0.07f),0.0039f,Bones);
            var Ear=Center+new Vector3(MathF.Sign(X)*0.148f,-0.005f,-0.015f);
            this.Add("Accent",Disc(Ear,Vector3.UnitX,0.045f,0.016f,0.01f),Ear,new(0.03f,0.06f,0.06f),0.0056f,Bones);
            this.Add("Shell",Disc(Ear+new Vector3(MathF.Sign(X)*0.012f,0,0),Vector3.UnitX,0.024f,0.01f,0.006f),Ear,new(0.04f,0.04f,0.04f),0.0049f,Bones);
        }
        // 小さなくちばし。上下に平たく、先を少し下げる。
        var Beak=Center+new Vector3(0,-0.027f,0.128f);
        this.Add("Accent",Ellipsoid(Beak,new(0.024f,0.014f,0.032f)),Beak,new(0.03f,0.02f,0.04f),0.0045f,Bones);
        // ひなの羽の房。後ろへ流して、上から見ても向きが分かるようにする。
        var Crest=Center+new Vector3(0,0.15f,-0.01f);
        this.Add("Accent",Join(0.018f,
            Feather(Crest+new Vector3(0,-0.012f,0.03f),new(0,0.072f,-0.035f),0.021f),
            Feather(Crest+new Vector3(0.008f,-0.014f,-0.005f),new(0.03f,0.07f,-0.07f),0.019f),
            Feather(Crest+new Vector3(-0.008f,-0.014f,-0.005f),new(-0.03f,0.07f,-0.07f),0.019f),
            Feather(Crest+new Vector3(0,-0.022f,-0.04f),new(0,0.045f,-0.085f),0.018f)),Crest+new Vector3(0,0.02f,-0.04f),new(0.08f,0.09f,0.12f),0.0056f,Bones);
    }

    private static Shape Feather(Vector3 Root,Vector3 Reach,float Radius){
        var Bend=Root+Reach*0.55f+new Vector3(0,0.012f,0);
        return Join(0.012f,Cone(Root,Bend,Radius*0.75f,Radius),Cone(Bend,Root+Reach,Radius,Radius*0.35f));
    }

    private void Chest(){
        var Chest=this.At("spine_05");
        var Bones=this.Rigid("spine_05");
        var Body=Join(0.05f,
            Cone(Chest+new Vector3(-0.07f,-0.02f,0),Chest+new Vector3(0.07f,-0.02f,0),0.116f,0.116f),
            Cone(Chest+new Vector3(-0.05f,-0.13f,0.006f),Chest+new Vector3(0.05f,-0.13f,0.006f),0.108f,0.108f));
        // 前は短く後ろは長い、上着のような胸当て。首と腕の通る所を抜く。
        var Hem=Below(Chest+new Vector3(0,-0.205f,0),new(0,-1,0.25f));
        var Vest=Both(Body,Hem,0.025f);
        foreach(var Side in new[]{"_l","_r"}){
            Vector3 Shoulder=this.At("upperarm"+Side),Elbow=this.At("lowerarm"+Side);
            Vest=Cut(Vest,Cone(Shoulder+(Shoulder-Elbow)*0.02f,Elbow,0.07f,0.085f),0.015f);
        }
        Vest=Cut(Vest,Cone(this.At("neck_01")+new Vector3(0,0.005f,0),this.At("head"),0.062f,0.09f),0.012f);
        this.Add("Shell",Vest,Chest+new Vector3(0,-0.03f,0),new(0.2f,0.25f,0.15f),0.0111f,Bones);
        // 首の輪は、巻いた布のように厚くする。
        var Neck=this.At("neck_01")+new Vector3(0,0.036f,0.012f);
        this.Add("Accent",Join(0.02f,Ring(Neck,new(0,1,0.16f),new(0.072f,0.07f),0.027f),Ring(Neck+new Vector3(0,-0.02f,0.004f),new(0,1,0.1f),new(0.086f,0.08f),0.022f)),Neck,new(0.13f,0.08f,0.13f),0.0085f,
            [this.Span("spine_05",Neck-new Vector3(0,0.1f,0),Neck-new Vector3(0,0.03f,0),0),this.Span("neck_01",Neck,Neck+new Vector3(0,0.02f,0),0)],0.03f);
        // 胸の丸い印。
        var Badge=Chest+new Vector3(0,-0.065f,0.118f);
        this.Add("Accent",Ring(Badge,new(0,0.08f,1),new(0.03f,0.03f),0.0075f),Badge,new(0.045f,0.045f,0.03f),0.0042f,Bones);
        this.Add("Light",Disc(Badge,new(0,0.08f,1),0.025f,0.008f,0.005f),Badge,new(0.035f,0.035f,0.03f),0.0049f,Bones);
        // 背中の小さな荷物入れ。
        var Pack=Chest+new Vector3(0,-0.055f,-0.135f);
        var Turn=Quaternion.CreateFromAxisAngle(Vector3.UnitX,0.06f);
        this.Add("Cloth",Box(Pack,new(0.095f,0.105f,0.05f),0.04f,Turn),Pack,new(0.12f,0.13f,0.08f),0.0111f,Bones);
        this.Add("Shell",Box(Pack+new Vector3(0,0.06f,-0.012f),new(0.1f,0.052f,0.053f),0.035f,Turn),Pack+new Vector3(0,0.06f,-0.012f),new(0.12f,0.07f,0.08f),0.0093f,Bones);
        this.Add("Accent",Box(Pack+new Vector3(0,0.008f,-0.06f),new(0.014f,0.024f,0.01f),0.007f,Turn),Pack+new Vector3(0,0.008f,-0.06f),new(0.02f,0.03f,0.02f),0.0042f,Bones);
    }

    private void Hips(){
        var Pelvis=this.At("pelvis");
        var Shapes=new List<Shape>{Cone(Pelvis+new Vector3(-0.055f,0.01f,-0.01f),Pelvis+new Vector3(0.055f,0.01f,-0.01f),0.112f,0.112f),Cone(Pelvis+new Vector3(-0.03f,-0.07f,-0.005f),Pelvis+new Vector3(0.03f,-0.07f,-0.005f),0.098f,0.098f)};
        var Bones=new List<BoneSpan>{this.Span("pelvis",Pelvis+new Vector3(-0.04f,0.02f,0),Pelvis+new Vector3(0.04f,0.02f,0),0.09f)};
        Shape? Ends=null;
        foreach(var Side in new[]{"_l","_r"}){
            Vector3 Hip=this.At("thigh"+Side),Knee=this.At("calf"+Side);
            var Out=new Vector3(MathF.Sign(Hip.X)*0.008f,0,0);
            Shapes.Add(Cone(Hip+Out+new Vector3(0,-0.02f,0),Between(Hip,Knee,0.45f)+Out,0.1f,0.109f));
            Bones.AddRange(this.LegSpans(Side)[..3]);
            // すその切り口。足ごとの面を、その足の側だけに効かせる。
            var Cutoff=Below(Between(Hip,Knee,0.56f),Knee-Hip);
            Ends=Ends==null?Cutoff:Both(Ends,Cutoff,0);
        }
        var Top=Below(Pelvis+new Vector3(0,0.085f,0),Vector3.UnitY);
        this.Add("Cloth",Both(Both(Join(0.03f,[..Shapes]),Ends!,0.02f),Top,0.01f),Pelvis+new Vector3(0,-0.13f,0),new(0.25f,0.25f,0.16f),0.012f,[..Bones],0.016f);
        var Belt=Pelvis+new Vector3(0,0.075f,-0.006f);
        var Flat=Cone(Belt+new Vector3(-0.045f,0,0),Belt+new Vector3(0.045f,0,0),0.113f,0.113f);
        this.Add("Accent",Both(Flat,Box(Belt,new(0.3f,0.019f,0.3f),0.006f,Quaternion.Identity),0.008f),Belt,new(0.18f,0.03f,0.14f),0.0085f,
            [this.Span("pelvis",Belt-new Vector3(0,0.03f,0),Belt-new Vector3(0,0.02f,0),0)]);
        // 片側だけの小物入れ。左右が同じにならないので、向きを見分けやすい。
        var Pouch=Pelvis+new Vector3(0.166f,0.008f,-0.025f);
        this.Add("Shell",Box(Pouch,new(0.028f,0.048f,0.042f),0.016f,Quaternion.Identity),Pouch,new(0.04f,0.06f,0.055f),0.0063f,this.Rigid("pelvis"));
    }

    private void Arm(string Side){
        Vector3 Shoulder=this.At("upperarm"+Side),Elbow=this.At("lowerarm"+Side),Wrist=this.At("hand"+Side);
        var Out=Vector3.Normalize(Elbow-Shoulder);
        var Outward=new Vector3(MathF.Sign(Shoulder.X),0,0);
        var Cap=Shoulder+Out*0.022f+Outward*0.006f;
        // 肩の丸い当て物。
        var Pad=Both(Ellipsoid(Cap,new(0.078f,0.078f,0.078f)),Below(Cap+Out*0.045f,Out),0.02f);
        Pad=Both(Pad,Below(Cap-Outward*0.035f,-Outward),0.02f);
        this.Add("Accent",Pad,Cap,new(0.1f),0.0093f,this.Rigid("upperarm"+Side));
        // 手首へ向けて広がる小手。
        var Forward=Vector3.Normalize(Wrist-Elbow);
        Vector3 Start=Between(Elbow,Wrist,0.38f),End=Between(Elbow,Wrist,0.93f);
        var Cuff=Both(Both(Cone(Start,End,0.046f,0.061f),Below(End-Forward*0.004f,Forward),0.014f),Below(Start+Forward*0.004f,-Forward),0.014f);
        var Bones=this.ArmSpans(Side)[4..];
        this.Add("Shell",Cuff,Between(Start,End,0.5f),new(0.15f),0.0093f,Bones);
        var Band=Between(Elbow,Wrist,0.78f);
        this.Add("Accent",Both(Cone(Start,End,0.0505f,0.0655f),Both(Below(Band+Forward*0.011f,Forward),Below(Band-Forward*0.011f,-Forward),0),0.006f),Band,new(0.08f),0.0042f,Bones);
    }

    private void Hand(string Side){
        var Wrist=this.At("hand"+Side);
        var Palm=new List<Shape>();
        var Bones=new List<BoneSpan>{this.Span("lowerarm_twist_01"+Side,this.At("lowerarm_twist_01"+Side),Wrist,0.03f)};
        foreach(var Finger in new[]{"index","middle","ring","pinky","thumb"}){
            var IsThumb=Finger=="thumb";
            Vector3 A=this.At(Finger+"_01"+Side),B=this.At(Finger+"_02"+Side),C=this.At(Finger+"_03"+Side);
            var Tip=C+Vector3.Normalize(C-B)*(Finger=="pinky"?0.017f:0.021f);
            var Radius=Finger switch{"pinky"=>0.0105f,"thumb"=>0.0145f,_=>0.0122f};
            var Base=IsThumb?A:Between(Wrist,A,0.25f);
            Palm.Add(Cone(Base,A,IsThumb?0.018f:0.0205f,IsThumb?0.016f:0.015f));
            var Bent=Join(0.006f,Cone(A,B,Radius*1.06f,Radius),Cone(B,C,Radius,Radius*0.96f),Cone(C,Tip,Radius*0.96f,Radius*0.85f));
            // 指は1本ずつ別の網にする。狭いすき間を粗い格子でつなぐと、縁が欠けるため。
            var Low=Vector3.Min(Vector3.Min(A,B),Vector3.Min(C,Tip))-new Vector3(0.018f);
            var High=Vector3.Max(Vector3.Max(A,B),Vector3.Max(C,Tip))+new Vector3(0.018f);
            this.Add("Suit",Bent,(Low+High)/2,(High-Low)/2,0.0045f,[
                this.Span(IsThumb?"hand"+Side:Finger+"_metacarpal"+Side,Between(A,B,-0.5f),A,Radius),
                this.Span(Finger+"_01"+Side,A,B,Radius),
                this.Span(Finger+"_02"+Side,B,C,Radius),
                this.Span(Finger+"_03"+Side,C,Tip,Radius),
            ],0.003f);
            Bones.Add(this.Span("hand"+Side,Wrist,IsThumb?A:Between(Wrist,A,0.6f),0.016f));
            if(!IsThumb){
                var Root=this.At(Finger+"_metacarpal"+Side);
                Bones.Add(this.Span(Finger+"_metacarpal"+Side,Between(Root,A,0.4f),A,0.015f));
            }
            Bones.Add(this.Span(Finger+"_01"+Side,A,B,Radius));
        }
        Palm.Add(Cone(Between(Wrist,this.At("lowerarm"+Side),0.12f),Between(Wrist,this.At("middle_01"+Side),0.35f),0.027f,0.023f));
        var Middle=Between(Wrist,this.At("middle_02"+Side),0.55f);
        var Flesh=Join(0.014f,[..Palm]);
        this.Add("Suit",Flesh,Middle,new(0.085f,0.13f,0.115f),0.005f,[..Bones],0.0035f);
        // 手の甲の板。甲の向きは、人差し指と小指の付け根から求める。
        Vector3 Index=this.At("index_01"+Side),Pinky=this.At("pinky_01"+Side);
        var Along=Vector3.Normalize((Index+Pinky)/2-Wrist);
        var Back=Vector3.Normalize(Vector3.Cross(Index-Pinky,Along));
        if(Back.X*Wrist.X<0){
            Back=-Back;
        }
        var Across=Vector3.Cross(Along,Back);
        var Turn=Quaternion.CreateFromRotationMatrix(new(Across.X,Across.Y,Across.Z,0,Along.X,Along.Y,Along.Z,0,Back.X,Back.Y,Back.Z,0,0,0,0,1));
        var Plate=Between(Wrist,(Index+Pinky)/2,0.66f)+Back*0.0165f;
        this.Add("Shell",Both(Grow(Flesh,0.0045f),Box(Plate,new(0.031f,0.026f,0.018f),0.012f,Turn),0.004f),Plate,new(0.05f),0.0049f,this.Rigid("hand"+Side));
    }

    private void Leg(string Side){
        Vector3 Knee=this.At("calf"+Side),Ankle=this.At("foot"+Side),Ball=this.At("ball"+Side);
        // ひざ当て。
        var Cap=Knee+new Vector3(0,0.005f,0.044f);
        this.Add("Shell",Ellipsoid(Cap,new(0.046f,0.056f,0.026f)),Cap,new(0.06f,0.07f,0.04f),0.0076f,
            [this.Span("thigh_twist_02"+Side,Knee+new Vector3(0,0.03f,0),Knee+new Vector3(0,0.06f,0),0),this.Span("calf"+Side,Knee-new Vector3(0,0.06f,0),Knee-new Vector3(0,0.03f,0),0)],0.05f);
        // 丸く大きい長靴。筒はすね、甲は足首、つま先は指の骨に付ける。
        var Top=Between(Knee,Ankle,0.5f);
        var Floor=0.0f;
        var Toe=new Vector3(Ball.X+(Ball.X-Ankle.X)*0.15f,0.05f,Ball.Z+0.022f);
        var Heel=new Vector3(Ankle.X,0.055f,Ankle.Z-0.02f);
        var Boot=Join(0.035f,
            Cone(Top+new Vector3(0,0,-0.008f),Ankle+new Vector3(0,0.02f,0),0.076f,0.056f),
            Cone(Heel,Toe,0.056f,0.06f),
            Cone(Ankle,Toe+new Vector3(0,0.012f,-0.03f),0.056f,0.056f));
        Boot=Both(Boot,Below(Top,Top-Ankle),0.014f);
        var Spans=new List<BoneSpan>(this.LegSpans(Side)[3..]){
            this.Span("foot"+Side,Ankle+new Vector3(0,-0.02f,0),Between(Ankle,Ball,0.75f),0.05f),
            this.Span("ball"+Side,Ball+new Vector3(0,0.03f,0.01f),Ball+new Vector3(0,0.03f,0.08f),0.05f),
        };
        var Middle=new Vector3((Ankle.X+Ball.X)/2,0.16f,0.05f);
        var Reach=new Vector3(0.11f,0.17f,0.19f);
        this.Add("Shell",Both(Boot,Below(new(0,Floor+0.026f,0),-Vector3.UnitY),0.006f),Middle,Reach,0.0111f,[..Spans]);
        // 靴底は甲より少し張り出させる。
        var Sole=Both(Grow(Cone(Heel with{Y=0.03f},Toe with{Y=0.03f},0.056f,0.062f),0.004f),Box(new(0,Floor+0.015f,0),new(1,0.015f,1),0.005f,Quaternion.Identity),0.008f);
        this.Add("Accent",Sole,Middle with{Y=0.02f},Reach with{Y=0.04f},0.0093f,[..Spans]);
        var Rim=Top-new Vector3(0,0.012f,0.008f);
        this.Add("Accent",Ring(Rim,Top-Ankle,new(0.074f,0.074f),0.0095f),Rim,new(0.1f,0.04f,0.1f),0.0063f,this.LegSpans(Side)[3..]);
    }
}
