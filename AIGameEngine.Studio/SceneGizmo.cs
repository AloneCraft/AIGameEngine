using System.Numerics;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
namespace AIGameEngine.Studio;
internal sealed partial class SceneGizmo{
    private sealed record Handle(string Id,string Path,JsonObject Members,Matrix4x4 Parent,Matrix4x4 World,Quaternion ParentRotation,Quaternion WorldRotation,JsonObject Node);
    private readonly List<Handle>Handles=[];
    private RenderPreviewCamera Camera;
    private Size Size;
    private Handle?Selected;
    private int Axis=-1;
    private int HoverAxis=-1;
    private Point Start;
    private float StartAngle,LastAngle,RawAngle;
    private bool ProjectedRotation;
    internal Vector3 DisplayOffset{get;set;}
    internal bool LocalSpace{get;set;}
    internal float RotationSnapDegrees{get;set;}=10;
    internal float AppliedAngle{get;private set;}
    internal Vector2?ScreenPivot{
        get{
            if(this.SelectedPosition is{}Pivot){
                return this.Project(Pivot+this.DisplayOffset);
            }else{
                return null;
            }
        }
    }
    private Matrix4x4 PreviewTransform=Matrix4x4.Identity;
    internal string Mode="Position";
    internal string?Selection=>this.Selected?.Id;
    internal Vector3?SelectedPosition{
        get{
            if(this.Selected is{}H){
                return Vector3.Transform(H.World.Translation,this.PreviewTransform);
            }else{
                return null;
            }
        }
    }
    internal int ActiveAxis=>this.Axis;
    internal int HighlightedAxis{
        get{
            if(this.Axis>=0){
                return this.Axis;
            }else{
                return this.HoverAxis;
            }
        }
    }
    internal SceneGizmo(Document Doc,Size Size,RenderPreviewCamera Camera,bool RelativeToRoot=false){
        this.Camera=Camera;this.Size=Size;
        var Root=JsonNode.Parse(Doc.Text)!["root"]!.AsObject();
        this.Visit(Root,"(root)",Matrix4x4.Identity,RelativeToRoot);
    }
    private static Vector3 Vector(JsonNode?Value,Vector3 Default){
        if(Value is not JsonObject Obj){return Default;}
        return new((float?)Obj["R"]??Default.X,(float?)Obj["U"]??Default.Y,(float?)Obj["F"]??Default.Z);
    }
    private static Quaternion Rotation(JsonNode?Value){
        if(Value is not JsonObject Obj){return Quaternion.Identity;}
        if(Obj["EulerRuf"]is{}Euler){var V=Vector(Euler,Vector3.Zero)*MathF.Tau;return Quaternion.CreateFromYawPitchRoll(V.Y,V.X,V.Z);}
        return Quaternion.Normalize(new Quaternion(Vector(Value,Vector3.Zero),(float?)Obj["W"]??1));
    }
    private void Visit(JsonObject Node,string Path,Matrix4x4 Parent,bool OmitTranslation=false,Quaternion?ParentOrientation=null){
        var Members=Node["components"]?.AsArray().OfType<JsonObject>().FirstOrDefault(c=>(string?)c["type"]=="AIGameEngine.Entities.Transform")?["members"]?.AsObject();
        var World=Parent;
        var ParentRotation=ParentOrientation??Quaternion.Identity;
        var WorldRotation=ParentRotation;
        if(Members!=null){
            Vector3 Translation;
            if(OmitTranslation){
                Translation=Vector3.Zero;
            }else{
                Translation=Vector(Members["Position"],Vector3.Zero);
            }
            World=Matrix4x4.CreateScale(Vector(Members["Scale"],Vector3.One))*Matrix4x4.CreateFromQuaternion(Rotation(Members["Rotation"]))*Matrix4x4.CreateTranslation(Translation)*Parent;
            WorldRotation=Quaternion.Normalize(ParentRotation*Rotation(Members["Rotation"]));
            this.Handles.Add(new((string)Node["id"]!,Path,Members,Parent,World,ParentRotation,WorldRotation,Node));
        }
        if(Node["children"]is not JsonArray Children){return;}
        for(var I=0;I<Children.Count;I++){JsonObject 前の値=Children[I]!.AsObject();
        string 選んだ値;
        if(Path=="(root)"){
            選んだ値=I.ToString();
        }else{
            選んだ値=Path+"/"+I;
        }
        this.Visit(前の値,選んだ値,World,ParentOrientation:WorldRotation);}
    }
    private Vector3 Eye=>new(this.Camera.Position[0],this.Camera.Position[1],this.Camera.Position[2]);
    private Quaternion Orientation=>new(this.Camera.Rotation[0],this.Camera.Rotation[1],this.Camera.Rotation[2],this.Camera.Rotation[3]);
    private Vector2?Project(Vector3 World){
        var Local=Vector3.Transform(World-this.Eye,Quaternion.Inverse(this.Orientation));
        if(Local.Z<=this.Camera.NearZ){return null;}
        var Scale=this.Size.Height/(2*MathF.Tan(this.Camera.FovYRadians/2)*Local.Z);
        return new(this.Size.Width*.5f+Local.X*Scale,this.Size.Height*.5f-Local.Y*Scale);
    }
    private Vector3 Tip(Handle H,int I){
        var Direction=this.WorldAxis(H,I);
        if(Direction.LengthSquared()<1e-8f){return H.World.Translation;}
        return H.World.Translation+Vector3.Normalize(Direction)*Math.Clamp(Vector3.Distance(H.World.Translation,this.Eye)*.12f,.4f,10);
    }
    private static Vector3 Unit(int Axis){
        if(Axis==0){
            return Vector3.UnitX;
        }else if(Axis==1){
            return Vector3.UnitY;
        }else{
            return Vector3.UnitZ;
        }
    }
    private Vector3 WorldAxis(Handle H,int Axis){
        if(this.LocalSpace||this.Mode=="Scale"){
            return Vector3.Transform(Unit(Axis),H.WorldRotation);
        }else{
            return Unit(Axis);
        }
    }
    internal void Select(string?Id){this.Selected=this.Handles.FirstOrDefault(h=>h.Id==Id);}
    internal(int First,int End)NodeRange(Document Scene,string[]Nodes){
        if(this.Selection is not{}Id){return(0,0);}
        var First=Array.IndexOf(Nodes,Id);
        if(First<0){return(0,0);}
        var Descendants=new HashSet<string>(StringComparer.Ordinal){Id};
        foreach(var Node in SceneEditing.Outline(Scene)){
            if(Node.Parent!=null&&Descendants.Contains(Node.Parent)){Descendants.Add(Node.Id);}
        }
        var End=First+1;
        while(End<Nodes.Length&&Descendants.Contains(Nodes[End])){End++;}
        return(First,End);
    }
    internal void SetView(RenderPreviewCamera Camera,Size Size){this.Camera=Camera;this.Size=Size;}
    internal void PointerDown(Point P){
        if(this.TryBeginAxis(P,IncludeLights:false)){return;}
        var Cursor=new Vector2(P.X,P.Y);
        this.Selected=this.Handles.Select(h=>(Handle:h,Screen:this.Project(h.World.Translation)))
            .Where(p=>p.Screen!=null&&Vector2.Distance(p.Screen.Value,Cursor)<20)
            .OrderBy(p=>Vector2.DistanceSquared(p.Screen!.Value,Cursor)).Select(p=>p.Handle).FirstOrDefault();
    }
    internal bool TryBeginAxis(Point P,bool IncludeLights=true){
        this.CancelDrag();this.Start=P;var Cursor=new Vector2(P.X,P.Y);
        if(IncludeLights&&this.TryBeginSun(Cursor,Shortcut:false)){return true;}
        (this.Axis,this.StartAngle)=this.PickTransform(Cursor);
        if(this.Axis!=3&&IncludeLights&&this.HoveredLight!=null&&this.TryBeginLight(Cursor)){
            this.Axis=-1;
            return true;
        }
        if(this.Axis>=0&&this.Mode=="Rotation"){
            var Angle=this.PlaneAngle(Cursor);
            this.ProjectedRotation=Angle==null;
            this.StartAngle=this.LastAngle=Angle??this.StartAngle;
        }
        return this.Axis>=0||(IncludeLights&&this.TryBeginLight(Cursor));
    }
    internal bool UpdateTransformHover(Point P){
        var Next=this.PickTransform(new Vector2(P.X,P.Y)).Axis;
        if(Next==this.HoverAxis){return false;}
        this.HoverAxis=Next;
        return true;
    }
    private(int Axis,float Angle)PickTransform(Vector2 Cursor){
        if(this.ScreenPivot is not{}Origin){return(-1,0);}
        if(this.Mode!="Rotation"){
            var Offset=Cursor-Origin;
            if(MathF.Abs(Offset.X)<=7&&MathF.Abs(Offset.Y)<=7){return(3,0);}
            var BestPlane=-1;
            var BestDepth=float.PositiveInfinity;
            for(var I=0;I<3;I++){
                var Plane=this.ScreenPlane(I);
                if(Plane.Length!=4||!InsidePlane(Cursor,Plane)){continue;}
                var H=this.Selected!;
                var(First,Second)=PlaneAxes(I);
                var Center=H.World.Translation+.345f*(this.Tip(H,First)+this.Tip(H,Second)-2*H.World.Translation);
                var Depth=Vector3.DistanceSquared(Center,this.Eye);
                if(Depth<BestDepth){BestDepth=Depth;BestPlane=I;}
            }
            if(BestPlane>=0){return(4+BestPlane,0);}
        }
        float Best;
        if(this.Mode=="Rotation"){
            Best=8f;
        }else{
            Best=7f;
        }
        var Axis=-1;
        var Angle=0f;
        for(var I=0;I<3;I++){
            if(this.Mode=="Rotation"){
                var Ring=this.ScreenRotationRing(I);
                for(var Index=1;Index<Ring.Length;Index++){Consider(Ring[Index-1],Ring[Index],I,Index-1);}
            }else if(this.ScreenAxis(I)is{}Segment){Consider(Segment.A,Segment.B,I);}
        }
        return(Axis,Angle);
        void Consider(Vector2 A,Vector2 B,int Candidate,int Segment=0){
            var Delta=B-A;
            if(Delta.LengthSquared()<1){return;}
            var Fraction=Math.Clamp(Vector2.Dot(Cursor-A,Delta)/Delta.LengthSquared(),0,1);
            var Distance=Vector2.Distance(Cursor,A+Fraction*Delta);
            if(Distance>=Best){return;}
            Best=Distance;
            Axis=Candidate;
            Angle=(Segment+Fraction)*MathF.Tau/48;
        }
    }
    private static float Cross(Vector2 A,Vector2 B)=>A.X*B.Y-A.Y*B.X;
    private static bool InsidePlane(Vector2 Cursor,Vector2[]Plane){
        var Positive=false;
        var Negative=false;
        for(var I=0;I<Plane.Length;I++){
            var Side=Cross(Plane[(I+1)%Plane.Length]-Plane[I],Cursor-Plane[I]);
            Positive|=Side>0;
            Negative|=Side<0;
        }
        return!(Positive&&Negative);
    }
    internal static(int First,int Second)PlaneAxes(int Index)=>(Index,(Index+1)%3);
    internal Vector2[]ScreenPlane(int Index){
        if(this.Selected is not{}H||this.SelectedPosition is not{}Position){return[];}
        var(First,Second)=PlaneAxes(Index);
        var A=(this.Tip(H,First)-H.World.Translation)*.46f;
        var B=(this.Tip(H,Second)-H.World.Translation)*.46f;
        var P=Position+this.DisplayOffset;
        if(this.Project(P+A*.5f+B*.5f)is not{}Near||this.Project(P+A+B*.5f)is not{}Right
            ||this.Project(P+A+B)is not{}Far||this.Project(P+A*.5f+B)is not{}Left
            ||MathF.Abs(Cross(Right-Near,Left-Near))<18){return[];}
        return[Near,Right,Far,Left];
    }
    internal(Vector2 A,Vector2 B)?ScreenAxis(int Index){
        if(this.Selected is{}H&&this.SelectedPosition is{}Pivot&&this.Project(Pivot+this.DisplayOffset)is{}Origin
        &&this.Project(this.Tip(H,Index)+Pivot-H.World.Translation+this.DisplayOffset)is{}End){
            return(Origin,End);
        }else{
            return null;
        }
    }
    private(Vector3 A,Vector3 B,Vector3 Normal)RingBasis(Handle Handle,int Axis){
        var Normal=this.WorldAxis(Handle,Axis);
        var Radius=Vector3.Distance(Handle.World.Translation,this.Tip(Handle,Axis))*.84f;
        Vector3 選んだ値;
        if(MathF.Abs(Normal.Y)>.9f){
            選んだ値=Vector3.UnitX;
        }else{
            選んだ値=Vector3.UnitY;
        }
        var A=Vector3.Normalize(Vector3.Cross(Normal,選んだ値))*Radius;
        return(A,Vector3.Cross(Normal,A),Normal);
    }
    internal Vector2[]ScreenRotationRing(int Index)=>this.RingArc(Index,0,MathF.Tau,this.DisplayOffset);
    internal Vector2[]RotationSector(){
        if(this.Mode!="Rotation"||this.Axis<0||this.ScreenPivot is not{}Pivot||this.AppliedAngle==0){return[];}
        var Sweep=Math.Clamp(this.AppliedAngle,-MathF.Tau,MathF.Tau);
        return[Pivot,..this.RingArc(this.Axis,this.StartAngle,Sweep,this.DisplayOffset)];
    }
    internal Vector2[]RotationRadii(){
        if(this.Mode!="Rotation"||this.Axis<0||this.ScreenPivot is not{}Pivot||this.AppliedAngle==0){return[];}
        var Ends=this.RingArc(this.Axis,this.StartAngle,this.AppliedAngle,this.DisplayOffset);
        if(Ends.Length==0){
            return[];
        }else{
            return[Ends[0],Pivot,Ends[^1]];
        }
    }
    private Vector2[]RingArc(int Axis,float Start,float Sweep,Vector3 DisplayOffset){
        if(this.Selected is not{}Handle||this.SelectedPosition is not{}Pivot){return[];}
        var(A,B,_)=this.RingBasis(Handle,Axis);
        var Points=new Vector2[49];
        for(var Step=0;Step<Points.Length;Step++){
            var Angle=Start+Step*Sweep/(Points.Length-1);
            if(this.Project(Pivot+DisplayOffset+A*MathF.Cos(Angle)+B*MathF.Sin(Angle))is not{}Point){return[];}
            Points[Step]=Point;
        }
        return Points;
    }
    private float?PlaneAngle(Vector2 Cursor){
        var H=this.Selected!;
        var(A,B,Normal)=this.RingBasis(H,this.Axis);
        var Pixels=this.Size.Height/(2*MathF.Tan(this.Camera.FovYRadians/2));
        var Ray=Vector3.Normalize(Vector3.Transform(new Vector3((Cursor.X-this.Size.Width*.5f)/Pixels,
            (this.Size.Height*.5f-Cursor.Y)/Pixels,1),this.Orientation));
        var Denominator=Vector3.Dot(Ray,Normal);
        if(MathF.Abs(Denominator)<.08f){return null;}
        var Distance=Vector3.Dot(H.World.Translation-this.Eye,Normal)/Denominator;
        if(Distance<=0){return null;}
        var Radial=this.Eye+Distance*Ray-H.World.Translation;
        if(Radial.LengthSquared()<1e-6f){
            return null;
        }else{
            return MathF.Atan2(Vector3.Dot(Radial,B),Vector3.Dot(Radial,A));
        }
    }
    private float ProjectedAngle(Vector2 Cursor){
        var Ring=this.RingArc(this.Axis,0,MathF.Tau,Vector3.Zero);
        var Best=float.PositiveInfinity;
        var Angle=this.LastAngle;
        for(var I=1;I<Ring.Length;I++){
            var Delta=Ring[I]-Ring[I-1];
            if(Delta.LengthSquared()<.01f){continue;}
            var T=Math.Clamp(Vector2.Dot(Cursor-Ring[I-1],Delta)/Delta.LengthSquared(),0,1);
            var Candidate=(I-1+T)*MathF.Tau/48;
            var Change=MathF.IEEERemainder(Candidate-this.LastAngle,MathF.Tau);
            var Score=Vector2.DistanceSquared(Cursor,Ring[I-1]+T*Delta)+16*Change*Change;
            if(Score<Best){Best=Score;Angle=Candidate;}
        }
        return Angle;
    }
    internal void CancelDrag(){
        this.Axis=-1;
        this.LightDrag=null;
        this.LightPreview=null;
        this.DragSunStart=null;
        this.SunPreview=null;
        this.RawAngle=this.AppliedAngle=0;
        this.DisplayOffset=Vector3.Zero;
        this.PreviewTransform=Matrix4x4.Identity;
    }
    internal Matrix4x4 PointerMove(Point P){
        this.LightPreview=this.EvaluateSun(P)??this.EvaluateLight(P);
        this.PreviewTransform=this.EvaluateDrag(P,Commit:false)?.Preview??Matrix4x4.Identity;
        return this.PreviewTransform;
    }
    internal(string Id,string Member,JsonElement Value)?PointerUp(Point P){
        var Light=this.EvaluateSun(P)??this.EvaluateLight(P);
        var Result=this.EvaluateDrag(P,Commit:true);
        this.CancelDrag();
        if(Light is{}LightEdit){
            return(this.Selected!.Id,LightEdit.Key,JsonValueElement(LightEdit.Value));
        }else if(Result is{}Edit){
            return(Edit.Id,Edit.Member,Edit.Value);
        }else{
            return null;
        }
    }
    private(string Id,string Member,JsonElement Value,Matrix4x4 Preview)?EvaluateDrag(Point P,bool Commit){
        var I=this.Axis;
        if(I<0||this.Selected is not{}H||this.Project(H.World.Translation)is not{}A){return null;}
        var Cursor=new Vector2(P.X,P.Y);
        var Drag=Cursor-new Vector2(this.Start.X,this.Start.Y);
        JsonElement Value=default;
        Matrix4x4 Preview;
        var Rotation=SceneGizmo.Rotation(H.Members["Rotation"]);
        var Scale=Vector(H.Members["Scale"],Vector3.One);
        if(this.Mode=="Rotation"){
            float Angle;
            if(this.ProjectedRotation){
                Angle=this.ProjectedAngle(Cursor);
            }else{
                Angle=this.PlaneAngle(Cursor)??this.ProjectedAngle(Cursor);
            }
            this.RawAngle+=MathF.IEEERemainder(Angle-this.LastAngle,MathF.Tau);
            this.LastAngle=Angle;
            var Step=this.RotationSnapDegrees*MathF.PI/180;
            if(Step>0){
                this.AppliedAngle=MathF.Round(this.RawAngle/Step,MidpointRounding.AwayFromZero)*Step;
            }else{
                this.AppliedAngle=this.RawAngle;
            }
            if(MathF.Abs(this.AppliedAngle)<1e-5f){return null;}
            var AxisInParent=Vector3.Transform(this.WorldAxis(H,I),Quaternion.Inverse(H.ParentRotation));
            var Q=Quaternion.Normalize(Quaternion.CreateFromAxisAngle(AxisInParent,this.AppliedAngle)*Rotation);
            if(Commit){Value=JsonValueElement(new JsonObject{["R"]=Q.X,["U"]=Q.Y,["F"]=Q.Z,["W"]=Q.W});}
            Preview=PreviewLinear(H,Scale,Q);
        }else if(this.Mode=="Scale"&&I>=3){
            if(Commit&&Drag.LengthSquared()<4){return null;}
            var Amount=Drag.X-Drag.Y;
            var Mask=Vector3.One;
            if(I>=4){
                var(First,Second)=PlaneAxes(I-4);
                if(this.Project(this.Tip(H,First))is not{}B||this.Project(this.Tip(H,Second))is not{}C){return null;}
                var Direction=(B+C)*.5f-A;
                if(Direction.LengthSquared()<1){return null;}
                Amount=Vector2.Dot(Drag,Vector2.Normalize(Direction));
                Mask=Unit(First)+Unit(Second);
            }
            var Factor=MathF.Exp(Math.Clamp(Amount*.008f,-8,8));
            Scale*=Vector3.One+Mask*(Factor-1);
            if(Commit){Value=JsonValueElement(new JsonObject{["R"]=Scale.X,["U"]=Scale.Y,["F"]=Scale.Z});}
            Preview=PreviewLinear(H,Scale,Rotation);
        }else{
            if(Commit&&Drag.LengthSquared()<4){return null;}
            if(this.Mode=="Scale"){
                if(this.Project(this.Tip(H,I))is not{}B||(B-A).LengthSquared()<4){return null;}
                var Amount=Vector2.Dot(Drag,Vector2.Normalize(B-A));
                Scale+=Unit(I)*(Amount*.01f);
                if(Commit){Value=JsonValueElement(new JsonObject{["R"]=Scale.X,["U"]=Scale.Y,["F"]=Scale.Z});}
                Preview=PreviewLinear(H,Scale,Rotation);
            }else{
                if(!Matrix4x4.Invert(H.Parent,out var Inverse)){return null;}
                var WorldDelta=this.TranslationDelta(H,I,A,Cursor,Drag);
                if(Commit&&WorldDelta==Vector3.Zero){return null;}
                Preview=Matrix4x4.CreateTranslation(WorldDelta);
                if(!Commit){return(H.Id,this.Mode,Value,Preview);}
                var Delta=Vector3.TransformNormal(WorldDelta,Inverse);
                var Axes=H.Members["Position"]?.DeepClone().AsObject()??new JsonObject();
                if(!Add("R",Delta.X)||!Add("U",Delta.Y)||!Add("F",Delta.Z)){return null;}
                Value=JsonValueElement(Axes);
                bool Add(string Key,float Change){
                    if(Change==0){return true;}
                    if(!LogicalScalar.TryParseInvariant(Axes[Key]?.ToString()??"0",out var Current)
                        ||!LogicalScalar.TryFromSingle(Change,out var Offset)
                        ||!LogicalScalar.TryAdd(Current,Offset,out var Updated)){return false;}
                    Axes[Key]=JsonNode.Parse(Updated.ToStringInvariant());
                    return true;
                }
            }
        }
        return(H.Id,this.Mode,Value,Preview);
    }
    private Vector3 TranslationDelta(Handle H,int Index,Vector2 Pivot,Vector2 Cursor,Vector2 Drag){
        if(Index<3){
            var Tip=this.Tip(H,Index);
            if(this.Project(Tip)is not{}ScreenTip||(ScreenTip-Pivot).LengthSquared()<4){return Vector3.Zero;}
            var Direction=ScreenTip-Pivot;
            return(Tip-H.World.Translation)*(Vector2.Dot(Drag,Direction)/Direction.LengthSquared());
        }
        var Normal=Vector3.Transform(Vector3.UnitZ,this.Orientation);
        if(Index>=4){
            var(First,Second)=PlaneAxes(Index-4);
            Normal=Vector3.Cross(this.WorldAxis(H,First),this.WorldAxis(H,Second));
        }
        var StartPoint=Intersect(Cursor-Drag);
        var EndPoint=Intersect(Cursor);
        if(StartPoint is not{}Start||EndPoint is not{}End){return Vector3.Zero;}
        var Delta=End-Start;
        return Delta-Vector3.Dot(Delta,Normal)*Normal;
        Vector3?Intersect(Vector2 Screen){
            var Pixels=this.Size.Height/(2*MathF.Tan(this.Camera.FovYRadians/2));
            var Ray=Vector3.Transform(new Vector3((Screen.X-this.Size.Width*.5f)/Pixels,
                (this.Size.Height*.5f-Screen.Y)/Pixels,1),this.Orientation);
            var Denominator=Vector3.Dot(Ray,Normal);
            if(MathF.Abs(Denominator)<.02f){return null;}
            var Distance=Vector3.Dot(H.World.Translation-this.Eye,Normal)/Denominator;
            if(Distance>0){
                return this.Eye+Distance*Ray;
            }else{
                return null;
            }
        }
    }
    private static Matrix4x4 PreviewLinear(Handle Handle,Vector3 Scale,Quaternion Rotation){
        if(!Matrix4x4.Invert(Handle.World,out var Before)){return Matrix4x4.Identity;}
        var After=Matrix4x4.CreateScale(Scale)*Matrix4x4.CreateFromQuaternion(Rotation)*Handle.Parent;
        After.Translation=Handle.World.Translation;
        return Before*After;
    }
    private static JsonElement JsonValueElement(JsonObject Value){
        using var Document=JsonDocument.Parse(Value.ToJsonString());
        return Document.RootElement.Clone();
    }
    internal RenderPreviewFrame Frame(){
        var Frame=new RenderPreviewFrame{Camera=this.Camera};if(this.Selected is not{}H){return Frame;}
        Frame.Objects=[new RenderPreviewObjectTransform{ObjectId=H.Path,SelectionWeight=1}];
        var Vertices=new List<RenderPreviewOverlayVertex>();
        for(var I=0;I<3;I++){
            float 選んだ値2;
            if(I==0){
                選んだ値2=1;
            }else{
                選んだ値2=.2f;
            }
            float 選んだ値;
            if(I==1){
                選んだ値=1;
            }else{
                選んだ値=.2f;
            }
            float 選んだ値3;
            if(I==2){
                選んだ値3=1;
            }else{
                選んだ値3=.2f;
            }
            float[]Color=[選んだ値2,選んだ値,選んだ値3,1];
            foreach(var P in new[]{H.World.Translation,this.Tip(H,I)}){Vertices.Add(new(){Position=[P.X,P.Y,P.Z],Color=Color});}
        }
        Frame.OverlayLines=Vertices.ToArray();return Frame;
    }
}
