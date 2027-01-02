using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Studio;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Editor;

/// <summary>
/// 選んだ物の移動・回転・拡縮。つかむ場所の判定と、ドラッグの結果の計算だけを行い、描画は呼び出し側に任せる。
/// 移動は親の向き、回転と拡縮は物自身の向きの軸で行う。保存する値がその向きで決まるため、見た目と値が一致する。
/// Axis: 0..2 = 単軸 R/U/F、3..5 = 2 軸平面 RF/FU/UR、6 = 全方向（拡縮）または視点平面（Shift+Ctrl 移動）、
/// 7 = 視点左右、8 = 視点上下、9 = 視点奥行軸回転。
/// </summary>
internal sealed class SceneGizmo{
    private sealed record Handle(string Id,string Path,string Name,JsonObject Members,Matrix4x4 Parent,Matrix4x4 World);
    private static readonly string[] Keys=["R","U","F"];
    private static readonly Vector3[] Units=[Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ];
    /// <summary>2 軸平面ハンドル（3=RF, 4=FU, 5=UR）の構成軸と法線軸。</summary>
    internal static readonly (int A,int B,int Normal)[] Planes=[(0,2,1),(2,1,0),(1,0,2)];
    internal static string[] AxisNames=>["R","U","F","RF","FU","UR",T("全方向","All directions","Todas direcciones","全方向","전방향"),T("視点左右","View left/right","Vista izq./der.","视点左右","시점 좌우"),T("視点上下","View up/down","Vista arriba/abajo","视点上下","시점 상하"),T("視点奥行","View depth","Vista profundidad","视点纵深","시점 앞뒤")];
    /// <summary>2 軸平面プレートの最小・最大位置（長さに対する割合）。</summary>
    internal const float PlaneMin=.24f,PlaneMax=.46f;
    /// <summary>2 軸回転コーナーハンドルの各軸方向オフセット（長さに対する割合）。</summary>
    internal const float RotateCorner=.50f;
    /// <summary>軸の長さ。表示の高さに対する割合で、遠くても近くても同じ大きさに見える。</summary>
    private const float ScreenLength=.13f;

    private readonly List<Handle> Handles=[];
    private RenderPreviewCamera Camera;
    private Size Size;
    private Handle? Selected;
    private int Axis=-1;
    private Point Start;
    private float StartAlong;
    private Vector3 StartPlaneHit;
    private Vector3 WorldShift;
    private double? LastAngle;
    /// <summary>ドラッグの量。移動は世界の長さ、回転はラジアン、拡縮は倍率 − 1。</summary>
    private double Amount;
    /// <summary>2 軸移動・2 軸回転の 2 つ目の成分。</summary>
    private double Amount2;
    private bool Dragged;

    internal string Mode="Position";
    /// <summary>Shift+Ctrl 押下中の視点基準モード。</summary>
    internal bool ViewSpace{get;set;}
    internal string? Selection=>this.Selected?.Id;
    internal string SelectionName=>this.Selected?.Name??"";
    /// <summary>ポインターが重なっている軸。なければ -1。</summary>
    internal int Hover{get;private set;}=-1;
    /// <summary>ドラッグ中の軸。なければ -1。</summary>
    internal int Active=>this.Axis;
    /// <summary>ドラッグを始めた、輪の上の角度。</summary>
    internal float TurnFrom{get;private set;}
    /// <summary>始めてから回した角度。1 周を超えても続けて数える。</summary>
    internal bool Turning=>this.Axis>=0&&this.Mode=="Rotation";
    internal float Turned=>this.Axis>=0&&this.Mode=="Rotation"?(float)this.Amount:0;
    internal float Turned2=>this.Axis is >=3 and <=5&&this.Mode=="Rotation"?(float)this.Amount2:0;
    internal bool IsViewAxis=>this.Axis is >=6 and <=9&&this.ViewSpace;

    internal SceneGizmo(Document Doc,Size Size,RenderPreviewCamera Camera){
        this.Camera=Camera;
        this.Size=Size;
        this.Visit(JsonNode.Parse(Doc.Text)!["root"]!.AsObject(),"(root)",Matrix4x4.Identity);
    }

    // ---- シーンの値 ----

    private static Vector3 Vector(JsonNode? Value,Vector3 Default)=>
        Value is JsonObject Obj?new((float?)Obj["R"]??Default.X,(float?)Obj["U"]??Default.Y,(float?)Obj["F"]??Default.Z):Default;
    private static Quaternion Rotation(JsonNode? Value){
        if(Value is not JsonObject Obj){return Quaternion.Identity;}
        if(Obj["EulerRuf"] is {} Euler){
            var Turns=Vector(Euler,Vector3.Zero)*MathF.Tau;
            return Quaternion.CreateFromYawPitchRoll(Turns.Y,Turns.X,Turns.Z);
        }
        return Quaternion.Normalize(new Quaternion(Vector(Value,Vector3.Zero),(float?)Obj["W"]??1));
    }
    private static Matrix4x4 WorldOf(JsonObject Members,Matrix4x4 Parent)=>
        Matrix4x4.CreateScale(Vector(Members["Scale"],Vector3.One))*Matrix4x4.CreateFromQuaternion(Rotation(Members["Rotation"]))*
        Matrix4x4.CreateTranslation(Vector(Members["Position"],Vector3.Zero))*Parent;
    private void Visit(JsonObject Node,string Path,Matrix4x4 Parent){
        var Members=Node["components"]?.AsArray().OfType<JsonObject>()
            .FirstOrDefault(Component=>(string?)Component["type"]=="AIGameEngine.Entities.Transform")?["members"]?.AsObject();
        var World=Parent;
        if(Members!=null){
            World=WorldOf(Members,Parent);
            var Id=(string)Node["id"]!;
            this.Handles.Add(new(Id,Path,(string?)Node["name"]??Id,Members,Parent,World));
        }
        if(Node["children"] is not JsonArray Children){return;}
        for(var Index=0;Index<Children.Count;Index++){
            this.Visit(Children[Index]!.AsObject(),Path=="(root)"?Index.ToString():Path+"/"+Index,World);
        }
    }

    // ---- 画面との対応 ----

    private Vector3 Eye=>new(this.Camera.Position[0],this.Camera.Position[1],this.Camera.Position[2]);
    private Quaternion Orientation=>new(this.Camera.Rotation[0],this.Camera.Rotation[1],this.Camera.Rotation[2],this.Camera.Rotation[3]);
    /// <summary>平行投影のときに画面へ入る高さ。透視のときは 0。</summary>
    private float FlatHeight;
    private ViewLens Lens=>new(1/MathF.Tan(this.Camera.FovYRadians/2),this.FlatHeight);
    private Vector3 InView(Vector3 World)=>Vector3.Transform(World-this.Eye,Quaternion.Inverse(this.Orientation));
    private Vector2? Project(Vector3 World){
        var Local=this.InView(World);
        if(Local.Z<=this.Camera.NearZ){return null;}
        var Scale=this.Size.Height/this.Lens.SpanAt(Local.Z);
        return new(this.Size.Width*.5f+Local.X*Scale,this.Size.Height*.5f-Local.Y*Scale);
    }
    private (Vector3 Origin,Vector3 Direction) Ray(Point At){
        float Height=Math.Max(1,this.Size.Height);
        return this.Lens.Ray(this.Eye,this.ViewRight,this.ViewUp,this.ViewForward,new((At.X-this.Size.Width*.5f)/Height,(this.Size.Height*.5f-At.Y)/Height));
    }
    /// <summary>選んだ物から、見ている側への向き。長さは決めない。</summary>
    private Vector3 TowardEye=>this.Lens.IsFlat?-this.ViewForward:this.Eye-this.Origin;

    internal Vector3 ViewRight=>Vector3.Transform(Vector3.UnitX,this.Orientation);
    internal Vector3 ViewUp=>Vector3.Transform(Vector3.UnitY,this.Orientation);
    internal Vector3 ViewForward=>Vector3.Transform(Vector3.UnitZ,this.Orientation);

    /// <summary>選んだ物の中心。</summary>
    internal Vector3 Origin=>this.Selected?.World.Translation??default;
    /// <summary>移動のドラッグで、中心が動いた量。</summary>
    internal Vector3 Shift{
        get{
            if(this.Axis<0||this.Mode!="Position"){return default;}
            if(this.Axis is >=6 and <=8){return this.WorldShift;}
            if(this.Axis is >=3 and <=5){
                var P=Planes[this.Axis-3];
                return this.Direction(P.A)*(float)this.Amount+this.Direction(P.B)*(float)this.Amount2;
            }
            return this.Direction(this.Axis)*(float)this.Amount;
        }
    }
    internal float Length=>this.LengthOf(this.Origin);
    private float LengthOf(Vector3 At)=>this.Lens.SpanAt(MathF.Max(this.InView(At).Z,this.Camera.NearZ))*ScreenLength;
    /// <summary>今の道具で使う軸の、世界での向き。</summary>
    internal Vector3 Direction(int Index){
        if(Index==7){return this.ViewRight;}
        if(Index==8){return this.ViewUp;}
        if(Index==9){return this.ViewForward;}
        if(this.Selected is not {} H||Index is <0 or >2){return Units[Math.Clamp(Index,0,2)];}
        var Frame=H.Parent;
        if(this.Mode!="Position"){Frame=Matrix4x4.CreateFromQuaternion(Rotation(H.Members["Rotation"]))*H.Parent;}
        var Found=Vector3.TransformNormal(Units[Index],Frame);
        return Found.LengthSquared()<1e-12f?Units[Index]:Vector3.Normalize(Found);
    }
    /// <summary>軸の先端。</summary>
    internal Vector3 Tip(int Index)=>this.Origin+this.Direction(Index)*this.Length;
    /// <summary>2 軸回転コーナーハンドルの位置（3=RF, 4=FU, 5=UR）。</summary>
    internal Vector3 RotateCornerPoint(int PlaneIndex){
        var P=Planes[PlaneIndex];
        var (FromA,ToA)=this.Quarter(P.Normal);
        var Mid=(FromA+ToA)*.5f;
        var SignA=MathF.Cos(Mid)>=0?1f:-1f;
        var SignB=MathF.Sin(Mid)>=0?1f:-1f;
        var U=this.Direction((P.Normal+1)%3);
        var V=this.Direction((P.Normal+2)%3);
        return this.Origin+(U*SignA+V*SignB)*(this.Length*RotateCorner);
    }
    /// <summary>軸のまわりの輪の上の点。角度は、次の軸から、その次の軸へ向かって増える。Index==9 は視点奥行軸リング。</summary>
    internal Vector3 OnRing(int Index,float Angle,float Scale=1){
        var (Sin,Cos)=MathF.SinCos(Angle);
        if(Index==9){
            return this.Origin+(this.ViewRight*Cos+this.ViewUp*Sin)*(this.Length*Scale);
        }
        return this.Origin+(this.Direction((Index+1)%3)*Cos+this.Direction((Index+2)%3)*Sin)*(this.Length*Scale);
    }
    /// <summary>待っているときに見せる 4 分の 1 の弧。カメラに近い側を向く。</summary>
    internal (float From,float To) Quarter(int Index){
        if(Index==9){return (0,MathF.Tau);}
        var Toward=this.TowardEye;
        var A=Vector3.Dot(this.Direction((Index+1)%3),Toward)>=0;
        var B=Vector3.Dot(this.Direction((Index+2)%3),Toward)>=0;
        const float Right=MathF.PI/2;
        if(A){return B?(0,Right):(-Right,0);}
        return B?(Right,2*Right):(2*Right,3*Right);
    }
    internal (Vector2 A,Vector2 B)? ScreenAxis(int Index)=>
        this.Selected!=null&&this.Project(this.Origin) is {} From&&this.Project(this.Tip(Index)) is {} End?(From,End):null;
    /// <summary>つかめる場所の真ん中。移動と拡縮は軸、回転は弧の中央。</summary>
    internal Vector2? GrabPoint(int Index){
        if(Index==6){return this.Selected==null?null:this.Project(this.Origin);}
        if(Index is >=3 and <=5){
            if(this.Selected==null){return null;}
            if(this.Mode=="Rotation"){return this.Project(this.RotateCornerPoint(Index-3));}
            var P=Planes[Index-3];
            var Mid=(PlaneMin+PlaneMax)*.5f*this.Length;
            return this.Project(this.Origin+(this.Direction(P.A)+this.Direction(P.B))*Mid);
        }
        if(this.Mode!="Rotation"){return this.ScreenAxis(Index) is {} Line?(Line.A+Line.B)*.5f:null;}
        var (From,To)=this.Quarter(Index);
        return this.Selected==null?null:this.Project(this.OnRing(Index,(From+To)*.5f));
    }

    internal void Select(string? Id)=>this.Selected=this.Handles.FirstOrDefault(H=>H.Id==Id);
    /// <param name="FlatHeight">平行投影なら、画面に入る高さ。</param>
    internal void SetView(RenderPreviewCamera Camera,Size Size,float FlatHeight=0){
        this.Camera=Camera;
        this.Size=Size;
        this.FlatHeight=FlatHeight;
    }
    internal void PointerDown(Point At){
        if(this.TryBeginAxis(At)){return;}
        var Cursor=new Vector2(At.X,At.Y);
        this.Selected=this.Handles.Select(H=>(Handle:H,Screen:this.Project(H.World.Translation)))
            .Where(Item=>Item.Screen!=null&&Vector2.Distance(Item.Screen.Value,Cursor)<20)
            .OrderBy(Item=>Vector2.DistanceSquared(Item.Screen!.Value,Cursor)).Select(Item=>Item.Handle).FirstOrDefault();
    }

    // ---- つかむ ----

    private static bool PointInQuad(Vector2 P,Vector2 A,Vector2 B,Vector2 C,Vector2 D){
        static float Cross(Vector2 O,Vector2 X,Vector2 Y)=>(X.X-O.X)*(Y.Y-O.Y)-(X.Y-O.Y)*(Y.X-O.X);
        var C1=Cross(A,B,P);var C2=Cross(B,C,P);var C3=Cross(C,D,P);var C4=Cross(D,A,P);
        return (C1>=0&&C2>=0&&C3>=0&&C4>=0)||(C1<=0&&C2<=0&&C3<=0&&C4<=0);
    }
    /// <summary>板を真横から見て、線に見えるとき。軸と重なり、つかんでも動かせないので、軸を優先する。</summary>
    private static bool IsEdgeOn(Vector2 Corner,Vector2 A,Vector2 B){
        const float Thinnest=3;
        var (U,V)=(A-Corner,B-Corner);
        return MathF.Abs(U.X*V.Y-U.Y*V.X)<=Thinnest*MathF.Max(U.Length(),V.Length());
    }

    private (int Axis,float Angle) Find(Point At){
        var Found=(Axis:-1,Angle:0f);
        if(this.Selected==null||this.Project(this.Origin) is not {} Center){return Found;}
        var Cursor=new Vector2(At.X,At.Y);
        var Best=12f;

        if(this.ViewSpace&&this.Mode=="Position"){
            if(Vector2.Distance(Cursor,Center)<=18f){return (6,0);}
            foreach(var ViewAxis in new[]{7,8}){
                if(this.Project(this.Tip(ViewAxis)) is {} End&&Vector2.DistanceSquared(Center,End)>=4){
                    Check(Center,End,ViewAxis,0,0);
                }
            }
            return Found;
        }
        if(this.ViewSpace&&this.Mode=="Rotation"){
            const int RingSteps=48;
            for(var Step=0;Step<RingSteps;Step++){
                var A=MathF.Tau*Step/RingSteps;
                var B=MathF.Tau*(Step+1)/RingSteps;
                if(this.Project(this.OnRing(9,A)) is {} P&&this.Project(this.OnRing(9,B)) is {} Q){Check(P,Q,9,A,B);}
            }
            return Found;
        }

        if(this.Mode=="Scale"&&Vector2.Distance(Cursor,Center)<=16f){
            // ピボット中心の白い立方体は全方向スケール。
            return (6,0);
        }

        if(this.Mode=="Rotation"){
            // 2 軸回転コーナーハンドル（3=RF, 4=FU, 5=UR）を単軸弧より先に判定する。
            for(var PIdx=0;PIdx<3;PIdx++){
                if(this.Project(this.RotateCornerPoint(PIdx)) is {} Corner&&Vector2.Distance(Cursor,Corner)<=14f){
                    return (3+PIdx,0);
                }
            }
        }else{
            // 2 軸平面ハンドル（3=RF, 4=FU, 5=UR）を単軸より先に判定する。
            var L=this.Length;
            for(var PIdx=0;PIdx<3;PIdx++){
                var P=Planes[PIdx];
                var Da=this.Direction(P.A);
                var Db=this.Direction(P.B);
                var Q0=this.Origin+Da*(L*PlaneMin)+Db*(L*PlaneMin);
                var Q1=this.Origin+Da*(L*PlaneMax)+Db*(L*PlaneMin);
                var Q2=this.Origin+Da*(L*PlaneMax)+Db*(L*PlaneMax);
                var Q3=this.Origin+Da*(L*PlaneMin)+Db*(L*PlaneMax);
                if(this.Project(Q0) is {} S0&&this.Project(Q1) is {} S1&&this.Project(Q2) is {} S2&&this.Project(Q3) is {} S3
                    &&!IsEdgeOn(S0,S1,S3)&&PointInQuad(Cursor,S0,S1,S2,S3)){
                    return (3+PIdx,0);
                }
            }
        }

        for(var Index=0;Index<3;Index++){
            if(this.Mode!="Rotation"){
                if(this.Project(this.Tip(Index)) is not {} End||Vector2.DistanceSquared(Center,End)<4){continue;}
                Check(Center,End,Index,0,0);
                continue;
            }
            // 扇の面は素通しにし、弧だけをつかめるようにする。
            var (From,To)=this.Quarter(Index);
            const int Steps=24;
            for(var Step=0;Step<Steps;Step++){
                var A=From+(To-From)*Step/Steps;
                var B=From+(To-From)*(Step+1)/Steps;
                if(this.Project(this.OnRing(Index,A)) is {} P&&this.Project(this.OnRing(Index,B)) is {} Q){Check(P,Q,Index,A,B);}
            }
        }
        return Found;
        void Check(Vector2 A,Vector2 B,int Index,float FromAngle,float ToAngle){
            var Part=Math.Clamp(Vector2.Dot(Cursor-A,B-A)/MathF.Max(1e-6f,Vector2.DistanceSquared(A,B)),0,1);
            var Distance=Vector2.Distance(Cursor,Vector2.Lerp(A,B,Part));
            if(Distance>=Best){return;}
            Best=Distance;
            Found=(Index,FromAngle+(ToAngle-FromAngle)*Part);
        }
    }
    /// <summary>ポインターの下の軸を調べる。変わったら真を返す。</summary>
    internal bool PointAt(Point? At){
        var Next=At is {} Place?this.Find(Place).Axis:-1;
        var Changed=Next!=this.Hover;
        this.Hover=Next;
        return Changed;
    }
    internal bool TryBeginAxis(Point At){
        (this.Axis,this.TurnFrom)=this.Find(At);
        this.Start=At;
        this.Amount=0;
        this.Amount2=0;
        this.WorldShift=default;
        this.Dragged=false;
        if(this.Axis<0){return false;}
        this.LastAngle=this.Axis is >=0 and <=2 or 9?this.AngleAt(At):null;
        this.StartAlong=this.Axis is >=0 and <=2?this.AlongAxis(At)??0:0;
        if(this.ActivePlaneNormal() is {} PlaneNormal){
            this.StartPlaneHit=this.PlaneHit(At,PlaneNormal)??this.Origin;
        }
        return true;
    }
    internal void Cancel(){this.Axis=-1;this.Amount=0;this.Amount2=0;this.WorldShift=default;}

    private Vector3? ActivePlaneNormal()=>this.Axis switch{
        >=3 and <=5 when this.Mode=="Position"=>this.Direction(Planes[this.Axis-3].Normal),
        >=6 and <=8 when this.Mode=="Position"=>this.ViewForward,
        _=>null
    };
    private Vector3? PlaneHit(Point At,Vector3 Normal){
        var (From,Ray)=this.Ray(At);
        var Denom=Vector3.Dot(Normal,Ray);
        if(MathF.Abs(Denom)<1e-4f){return null;}
        var Distance=Vector3.Dot(Normal,this.Origin-From)/Denom;
        if(!float.IsFinite(Distance)||Distance<=0){return null;}
        return From+Ray*Distance;
    }

    /// <summary>ポインターの指す場所の、輪の面の上での角度。輪が真横に近いときは null。</summary>
    private double? AngleAt(Point At){
        var Normal=this.Axis==9?this.ViewForward:this.Direction(this.Axis);
        var AxisU=this.Axis==9?this.ViewRight:this.Direction((this.Axis+1)%3);
        var AxisV=this.Axis==9?this.ViewUp:this.Direction((this.Axis+2)%3);
        if(MathF.Abs(Vector3.Dot(Normal,Vector3.Normalize(this.TowardEye)))<.15f){return null;}
        var (From,Ray)=this.Ray(At);
        var Distance=Vector3.Dot(Normal,this.Origin-From)/Vector3.Dot(Normal,Ray);
        if(!float.IsFinite(Distance)||Distance<=0){return null;}
        var Local=From+Ray*Distance-this.Origin;
        return Math.Atan2(Vector3.Dot(Local,AxisV),Vector3.Dot(Local,AxisU));
    }
    /// <summary>軸の上で、ポインターの指す線にいちばん近い場所。軸が奥を向いているときは null。</summary>
    private float? AlongAxis(Point At){
        var Along=this.Direction(this.Axis);
        var (From,Ray)=this.Ray(At);
        var Cos=Vector3.Dot(Along,Ray);
        var Offset=this.Origin-From;
        if(1-Cos*Cos<.02f){return null;}
        var Found=(Cos*Vector3.Dot(Ray,Offset)-Vector3.Dot(Along,Offset))/(1-Cos*Cos);
        return Vector3.Dot(Ray,Offset)+Cos*Found>0?Found:null;
    }

    // ---- ドラッグ ----

    /// <summary>ドラッグを進める。物の見た目に掛ける変換は <see cref="Moved"/>、保存する値は <see cref="Edit"/> で得る。</summary>
    internal void PointerMove(Point At){
        if(this.Axis<0||this.Selected is not {} H){return;}
        var Drag=new Vector2(At.X-this.Start.X,At.Y-this.Start.Y);
        // 押しただけのわずかなずれでは動かさない。
        if(!this.Dragged&&Drag.LengthSquared()<4){return;}
        this.Dragged=true;
        if(this.Mode=="Rotation"){
            if(this.Axis is >=3 and <=5){
                // 2 軸回転（3=RF, 4=FU, 5=UR）：上下ドラッグで A 軸、左右ドラッグで B 軸を回す。
                this.Amount=-Drag.Y*.008;
                this.Amount2=Drag.X*.008;
                return;
            }
            if(this.LastAngle==null){
                // 輪が真横を向いている。つかんだ場所の弧に沿った移動量で回す。
                if(this.Project(this.OnRing(this.Axis,this.TurnFrom)) is {} P&&this.Project(this.OnRing(this.Axis,this.TurnFrom+.01f)) is {} Q&&P!=Q){
                    var Along=(Q-P)*100;
                    // 正面を向いた端では弧が点に見える。1 画素が 0.05 ラジアンより大きくならないようにする。
                    this.Amount=Vector2.Dot(Drag,Along)/MathF.Max(Along.LengthSquared(),400);
                }
            }else if(this.AngleAt(At) is {} Angle){
                this.Amount+=Math.IEEERemainder(Angle-this.LastAngle.Value,Math.Tau);
                this.LastAngle=Angle;
            }
            return;
        }
        if(this.Mode=="Scale"&&this.Axis==6){
            // 白い立方体：全方向スケール。右または上へのドラッグで拡大。
            var Unit=Math.Max(40f,this.Size.Height*ScreenLength);
            this.Amount=Math.Max(-.99,(Drag.X-Drag.Y)/Unit);
            return;
        }
        if(this.Mode=="Scale"&&this.Axis is >=3 and <=5){
            var P=Planes[this.Axis-3];
            var Diag=Vector3.Normalize(this.Direction(P.A)+this.Direction(P.B));
            if(this.Project(this.Origin) is {} C&&this.Project(this.Origin+Diag*this.Length) is {} E){
                var OnScreen=E-C;
                var Pixels=Vector2.Dot(Drag,OnScreen)/MathF.Max(OnScreen.Length(),4);
                this.Amount=Math.Max(-.99,Pixels/Math.Max(20,OnScreen.Length()));
            }
            return;
        }
        if(this.Mode=="Position"&&this.Axis is >=6 and <=8){
            // Shift+Ctrl 視点基準移動：奥行（ViewForward）成分を厳密に 0 にして左右・上下へ移動。
            if(this.PlaneHit(At,this.ViewForward) is {} Hit){
                var Delta=Hit-this.StartPlaneHit;
                var Right=Vector3.Dot(Delta,this.ViewRight);
                var Up=Vector3.Dot(Delta,this.ViewUp);
                this.WorldShift=(this.Axis==8?Vector3.Zero:this.ViewRight*Right)+(this.Axis==7?Vector3.Zero:this.ViewUp*Up);
                if(this.WorldShift.Length()>this.Length*1000){this.WorldShift=Vector3.Normalize(this.WorldShift)*(this.Length*1000);}
                this.Amount=this.Axis==8?Up:Right;
                this.Amount2=this.Axis==6?Up:0;
            }
            return;
        }
        if(this.Mode=="Position"&&this.Axis is >=3 and <=5){
            var P=Planes[this.Axis-3];
            var Normal=this.Direction(P.Normal);
            if(this.PlaneHit(At,Normal) is {} Hit){
                var Delta=Hit-this.StartPlaneHit;
                var Da=Vector3.Dot(Delta,this.Direction(P.A));
                var Db=Vector3.Dot(Delta,this.Direction(P.B));
                if(MathF.Abs(Da)<this.Length*1000&&MathF.Abs(Db)<this.Length*1000){
                    this.Amount=Da;
                    this.Amount2=Db;
                }
            }
            return;
        }
        if(this.ScreenAxis(this.Axis) is not {} Line){return;}
        var LineVec=Line.B-Line.A;
        var LinePixels=Vector2.Dot(Drag,LineVec)/MathF.Max(LineVec.Length(),4);
        if(this.Mode=="Scale"){
            this.Amount=Math.Max(-.99,LinePixels/Math.Max(20,LineVec.Length()));
            return;
        }
        var Next=this.AlongAxis(At)-this.StartAlong??LinePixels*this.Length/MathF.Max(LineVec.Length(),4);
        // 地平線の近くでは、わずかな動きで無限に遠くなる。
        if(MathF.Abs(Next)<this.Length*1000){this.Amount=Next;}
    }

    /// <summary>
    /// カーソル非表示・無限ドラッグ時の移動量（開始位置からの累積ピクセル）で更新する。
    /// 画面端や地平線の射影破綻を避け、どの方向にも滑らかにどこまでも操作できる。
    /// </summary>
    internal void PointerMoveInfinite(Vector2 Drag){
        if(this.Axis<0||this.Selected is not {} H){return;}
        if(!this.Dragged&&Drag.LengthSquared()<4){return;}
        this.Dragged=true;
        if(this.Mode=="Rotation"){
            if(this.Axis is >=3 and <=5){
                this.Amount=-Drag.Y*.008;
                this.Amount2=Drag.X*.008;
                return;
            }
            if(this.Project(this.OnRing(this.Axis,this.TurnFrom)) is {} P&&this.Project(this.OnRing(this.Axis,this.TurnFrom+.01f)) is {} Q&&P!=Q){
                var Tangent=Vector2.Normalize(Q-P);
                var RadiusPx=this.Project(this.Origin) is {} Center?MathF.Max(24f,Vector2.Distance(Center,P)):MathF.Max(24f,this.Size.Height*ScreenLength);
                this.Amount=Vector2.Dot(Drag,Tangent)/RadiusPx;
            }else{
                this.Amount=Drag.X*.008;
            }
            return;
        }
        if(this.Mode=="Scale"){
            if(this.Axis==6){
                var Unit=Math.Max(40f,this.Size.Height*ScreenLength);
                this.Amount=Math.Max(-.99,(Drag.X-Drag.Y)/Unit);
                return;
            }
            if(this.Axis is >=3 and <=5){
                var P=Planes[this.Axis-3];
                var Diag=Vector3.Normalize(this.Direction(P.A)+this.Direction(P.B));
                if(this.Project(this.Origin) is {} C&&this.Project(this.Origin+Diag*this.Length) is {} E){
                    var OnScreen=E-C;
                    var Pixels=Vector2.Dot(Drag,OnScreen)/MathF.Max(OnScreen.Length(),4);
                    this.Amount=Math.Max(-.99,Pixels/Math.Max(20,OnScreen.Length()));
                }
                return;
            }
            if(this.ScreenAxis(this.Axis) is {} SLine){
                var Vec=SLine.B-SLine.A;
                var Pixels=Vector2.Dot(Drag,Vec)/MathF.Max(Vec.Length(),4);
                this.Amount=Math.Max(-.99,Pixels/Math.Max(20,Vec.Length()));
            }
            return;
        }
        // Position: 開始時の Origin における画面投影の線形ヤコビアンで無限に移動する。
        if(this.Axis is >=6 and <=8){
            var MetersPerPx=this.Lens.SpanAt(MathF.Max(this.InView(this.Origin).Z,this.Camera.NearZ))/Math.Max(1,this.Size.Height);
            var Right=this.Axis==8?0:Drag.X*MetersPerPx;
            var Up=this.Axis==7?0:-Drag.Y*MetersPerPx;
            this.WorldShift=this.ViewRight*Right+this.ViewUp*Up;
            this.Amount=this.Axis==8?Up:Right;
            this.Amount2=this.Axis==6?Up:0;
            return;
        }
        if(this.Axis is >=3 and <=5){
            var P=Planes[this.Axis-3];
            var Da=this.Direction(P.A);
            var Db=this.Direction(P.B);
            if(this.Project(this.Origin) is {} C&&this.Project(this.Origin+Da*this.Length) is {} Ea&&this.Project(this.Origin+Db*this.Length) is {} Eb){
                var A=(Ea-C)/this.Length;
                var B=(Eb-C)/this.Length;
                var Det=A.X*B.Y-A.Y*B.X;
                if(MathF.Abs(Det)>1e-5f){
                    this.Amount=(Drag.X*B.Y-Drag.Y*B.X)/Det;
                    this.Amount2=(A.X*Drag.Y-A.Y*Drag.X)/Det;
                    return;
                }
            }
            return;
        }
        if(this.ScreenAxis(this.Axis) is {} Line){
            var LineVec=Line.B-Line.A;
            var LineLen=MathF.Max(LineVec.Length(),4);
            this.Amount=Vector2.Dot(Drag,LineVec)/LineLen*(this.Length/LineLen);
        }
    }

    /// <summary>今のドラッグの結果。動かしていなければ null。</summary>
    internal (string Id,string Member,JsonElement Value)? Edit(){
        if(this.Axis<0||!this.Dragged||this.Selected is not {} H){return null;}
        return (H.Id,this.Mode,JsonValueElement(this.Result(H)));
    }
    private JsonObject Result(Handle H){
        if(this.Mode=="Rotation"){
            var Base=Rotation(H.Members["Rotation"]);
            if(this.Axis==9){
                // 視点奥行軸（ViewForward）まわりのワールド回転を親空間へ戻す。
                var WorldDelta=Quaternion.CreateFromAxisAngle(this.ViewForward,(float)this.Amount);
                var Outer=Matrix4x4.Decompose(H.Parent,out _,out var ParentRot,out _)?ParentRot:Quaternion.Identity;
                return TurnsOf(Quaternion.Normalize(Quaternion.Inverse(Outer)*WorldDelta*Outer*Base));
            }
            if(this.Axis is >=3 and <=5){
                var P=Planes[this.Axis-3];
                var Turn=Quaternion.CreateFromAxisAngle(Units[P.A],(float)this.Amount)
                    *Quaternion.CreateFromAxisAngle(Units[P.B],(float)this.Amount2);
                return TurnsOf(Quaternion.Normalize(Base*Turn));
            }
            return TurnsOf(Quaternion.Normalize(Base*Quaternion.CreateFromAxisAngle(Units[this.Axis],(float)this.Amount)));
        }
        var IsScale=this.Mode=="Scale";
        var Default=IsScale?1d:0d;
        var Axes=H.Members[this.Mode]?.DeepClone().AsObject()??new JsonObject{["R"]=Default,["U"]=Default,["F"]=Default};
        void ApplyAxis(int Idx,double WorldDelta){
            var Key=Keys[Idx];
            var Before=(double?)Axes[Key]??Default;
            double Delta,Step;
            if(IsScale){
                Delta=Before*this.Amount;
                Step=Math.Abs(Before)*.01;
            }else{
                var Local=Math.Max(.0001f,Vector3.TransformNormal(Units[Idx],H.Parent).Length());
                Delta=WorldDelta/Local;
                Step=this.Length/(ScreenLength*Math.Max(1,this.Size.Height))/Local;
            }
            var Digits=Step>0?Math.Clamp((int)Math.Ceiling(-Math.Log10(Step)),0,12):12;
            Delta=Math.Round(Delta,Digits);
            if(Axes[Key] is JsonValue Existing&&Existing.TryGetValue<decimal>(out var Current)&&
                double.IsFinite(Delta)&&Math.Abs(Delta)<1e20&&Math.Abs(Current)<decimal.MaxValue/2){
                Axes[Key]=Current+(decimal)Delta;
            }else{
                Axes[Key]=Before+Delta;
            }
        }
        if(IsScale&&this.Axis==6){
            ApplyAxis(0,0);ApplyAxis(1,0);ApplyAxis(2,0);
            return Axes;
        }
        if(!IsScale&&this.Axis is >=6 and <=8){
            if(Matrix4x4.Invert(H.Parent,out var InvParent)){
                var LocalDelta=Vector3.TransformNormal(this.WorldShift,InvParent);
                var Step=this.Length/(ScreenLength*Math.Max(1,this.Size.Height));
                var Digits=Step>0?Math.Clamp((int)Math.Ceiling(-Math.Log10(Step)),0,12):12;
                double[] Comps=[LocalDelta.X,LocalDelta.Y,LocalDelta.Z];
                for(var Idx=0;Idx<3;Idx++){
                    var Key=Keys[Idx];
                    var Rounded=Math.Round(Comps[Idx],Digits);
                    var Before=(double?)Axes[Key]??0d;
                    if(Axes[Key] is JsonValue Existing&&Existing.TryGetValue<decimal>(out var Current)&&
                        double.IsFinite(Rounded)&&Math.Abs(Rounded)<1e20&&Math.Abs(Current)<decimal.MaxValue/2){
                        Axes[Key]=Current+(decimal)Rounded;
                    }else{
                        Axes[Key]=Before+Rounded;
                    }
                }
            }
            return Axes;
        }
        if(this.Axis is >=3 and <=5){
            var P=Planes[this.Axis-3];
            ApplyAxis(P.A,this.Amount);
            ApplyAxis(P.B,this.Amount2);
            return Axes;
        }
        ApplyAxis(this.Axis,this.Amount);
        return Axes;
    }
    /// <summary>元の形に掛けると、ドラッグの結果の形になる変換。子も同じ変換で動く。</summary>
    internal Matrix4x4? Moved(){
        if(this.Axis<0||!this.Dragged||this.Selected is not {} H||!Matrix4x4.Invert(H.World,out var Back)){return null;}
        var Members=H.Members.DeepClone().AsObject();
        // 計算したばかりの値は decimal のままで、float として読めない。保存した値と同じ形に直してから読む。
        Members[this.Mode]=JsonNode.Parse(this.Result(H).ToJsonString());
        return Back*WorldOf(Members,H.Parent);
    }
    /// <summary>保存する前の値 1 つを、実行側のプレビューへ渡す形にする。</summary>
    internal RenderPreviewTransformOverride? Override(string Id,string Member,JsonElement Value){
        if(this.Handles.FirstOrDefault(Item=>Item.Id==Id) is not {} H){return null;}
        var Members=H.Members.DeepClone().AsObject();
        Members[Member]=JsonNode.Parse(Value.GetRawText());
        var (At,Turn,Size)=(Vector(Members["Position"],Vector3.Zero),Rotation(Members["Rotation"]),Vector(Members["Scale"],Vector3.One));
        return new(){ObjectId=H.Path,Position=[At.X,At.Y,At.Z],Rotation=[Turn.X,Turn.Y,Turn.Z,Turn.W],Scale=[Size.X,Size.Y,Size.Z]};
    }
    internal (string Id,string Member,JsonElement Value)? PointerUp(Point At){
        this.PointerMove(At);
        var Found=this.Edit();
        this.Cancel();
        return Found;
    }
    private static JsonElement JsonValueElement(JsonObject Value){
        using var Document=JsonDocument.Parse(Value.ToJsonString());
        return Document.RootElement.Clone();
    }

    /// <summary>選んだ物の F の向き。光源では、光の進む向き。</summary>
    internal Vector3 Facing=>this.Selected is {} H?FacingOf(H):Vector3.UnitZ;
    private static Vector3 FacingOf(Handle H){
        var Found=Vector3.TransformNormal(Vector3.UnitZ,H.World);
        return Found.LengthSquared()<1e-12f?Vector3.UnitZ:Vector3.Normalize(Found);
    }
    /// <summary>
    /// 光源を世界の軸で回す。<paramref name="Yaw"/> は U の軸のまわり、<paramref name="Pitch"/> は高さ。
    /// 真上と真下を越えると左右が入れ替わるので、その手前で止め、止めた後の <paramref name="Pitch"/> も返す。
    /// </summary>
    internal (JsonElement Value,Vector3 Forward,float Pitch)? TurnLight(string Id,float Yaw,float Pitch){
        if(this.Handles.FirstOrDefault(Item=>Item.Id==Id) is not {} H){return null;}
        var Forward=FacingOf(H);
        const float Limit=89.5f*MathF.PI/180;
        var Rise=MathF.Asin(Math.Clamp(Forward.Y,-1,1));
        Pitch=Math.Clamp(Rise+Pitch,-Limit,Limit)-Rise;
        var Around=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw);
        var Side=Vector3.Cross(Vector3.Transform(Forward,Around),Vector3.UnitY);
        if(Side.LengthSquared()<1e-6f){Side=Vector3.UnitX;}
        var Turn=Quaternion.CreateFromAxisAngle(Vector3.Normalize(Side),Pitch)*Around;
        // 親が回っていても世界の軸で回るように、親の回転を外してから値へ戻す。
        var Outer=Matrix4x4.Decompose(H.Parent,out _,out var Parent,out _)?Parent:Quaternion.Identity;
        var Local=Quaternion.Normalize(Quaternion.Inverse(Outer)*Turn*Outer*Rotation(H.Members["Rotation"]));
        return (JsonValueElement(TurnsOf(Local)),Vector3.Transform(Forward,Turn),Pitch);
    }
    private static JsonObject TurnsOf(Quaternion Value){
        var Parts=RotationValue.Read(new JsonObject{["R"]=Value.X,["U"]=Value.Y,["F"]=Value.Z,["W"]=Value.W});
        return RotationValue.Write(Parts.Select(Part=>
            decimal.Round(decimal.Parse(Part,NumberStyles.Float,CultureInfo.InvariantCulture),5).ToString("0.#####",CultureInfo.InvariantCulture)).ToArray()).AsObject();
    }

    /// <summary>実行側のプレビューに渡す、選択と軸の線。</summary>
    internal RenderPreviewFrame Frame(){
        var Frame=new RenderPreviewFrame{Camera=this.Camera};
        if(this.Selected is not {} H){return Frame;}
        Frame.Objects=[new RenderPreviewObjectTransform{ObjectId=H.Path,SelectionWeight=1}];
        var Vertices=new List<RenderPreviewOverlayVertex>();
        for(var Index=0;Index<3;Index++){
            float[] Color=[Index==0?1:.2f,Index==1?1:.2f,Index==2?1:.2f,1];
            if(this.Mode!="Rotation"){
                Add(this.Origin,this.Tip(Index),Color);
                continue;
            }
            var (From,To)=this.Quarter(Index);
            for(var Step=0;Step<12;Step++){
                Add(this.OnRing(Index,From+(To-From)*Step/12),this.OnRing(Index,From+(To-From)*(Step+1)/12),Color);
            }
        }
        Frame.OverlayLines=Vertices.ToArray();
        return Frame;
        void Add(Vector3 A,Vector3 B,float[] Color){
            Vertices.Add(new(){Position=[A.X,A.Y,A.Z],Color=Color});
            Vertices.Add(new(){Position=[B.X,B.Y,B.Z],Color=Color});
        }
    }
}
