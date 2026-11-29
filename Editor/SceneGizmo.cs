using System.Numerics;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using CSharpGameEngine.Contracts;
namespace AIGameEngine.Editor;
internal sealed class SceneGizmo {
    private sealed record Handle(string Id,string Path,JsonObject Members,Matrix4x4 Parent,Matrix4x4 World);
    private readonly List<Handle> Handles=[];
    private RenderPreviewCamera Camera;
    private Size Size;
    private Handle? Selected;
    private int Axis=-1;
    private Point Start;
    internal string Mode="Position";
    internal string? Selection=>this.Selected?.Id;
    internal Vector3? SelectedPosition=>this.Selected?.World.Translation;
    internal SceneGizmo(Document Doc,Size Size,RenderPreviewCamera Camera,bool RelativeToRoot=false){
        this.Camera=Camera;this.Size=Size;
        var Root=JsonNode.Parse(Doc.Text)!["root"]!.AsObject();
        this.Visit(Root,"(root)",Matrix4x4.Identity,RelativeToRoot);
    }
    private static Vector3 Vector(JsonNode? Value,Vector3 Default){
        if(Value is not JsonObject Obj){return Default;}
        return new((float?)Obj["R"]??Default.X,(float?)Obj["U"]??Default.Y,(float?)Obj["F"]??Default.Z);
    }
    private static Quaternion Rotation(JsonNode? Value){
        if(Value is not JsonObject Obj){return Quaternion.Identity;}
        if(Obj["EulerRuf"] is {} Euler){var V=Vector(Euler,Vector3.Zero)*MathF.Tau;return Quaternion.CreateFromYawPitchRoll(V.Y,V.X,V.Z);}
        return Quaternion.Normalize(new Quaternion(Vector(Value,Vector3.Zero),(float?)Obj["W"]??1));
    }
    private void Visit(JsonObject Node,string Path,Matrix4x4 Parent,bool OmitTranslation=false){
        var Members=Node["components"]?.AsArray().OfType<JsonObject>().FirstOrDefault(c=>(string?)c["type"]=="CSharpGameEngine.Entities.Transform")?["members"]?.AsObject();
        var World=Parent;
        if(Members!=null){
            var Translation=OmitTranslation?Vector3.Zero:Vector(Members["Position"],Vector3.Zero);
            World=Matrix4x4.CreateScale(Vector(Members["Scale"],Vector3.One))*Matrix4x4.CreateFromQuaternion(Rotation(Members["Rotation"]))*Matrix4x4.CreateTranslation(Translation)*Parent;
            this.Handles.Add(new((string)Node["id"]!,Path,Members,Parent,World));
        }
        if(Node["children"] is not JsonArray Children){return;}
        for(var I=0;I<Children.Count;I++){this.Visit(Children[I]!.AsObject(),Path=="(root)"?I.ToString():Path+"/"+I,World);}
    }
    private Vector3 Eye=>new(this.Camera.Position[0],this.Camera.Position[1],this.Camera.Position[2]);
    private Quaternion Orientation=>new(this.Camera.Rotation[0],this.Camera.Rotation[1],this.Camera.Rotation[2],this.Camera.Rotation[3]);
    private Vector2? Project(Vector3 World){
        var Local=Vector3.Transform(World-this.Eye,Quaternion.Inverse(this.Orientation));
        if(Local.Z<=this.Camera.NearZ){return null;}
        var Scale=this.Size.Height/(2*MathF.Tan(this.Camera.FovYRadians/2)*Local.Z);
        return new(this.Size.Width*.5f+Local.X*Scale,this.Size.Height*.5f-Local.Y*Scale);
    }
    private Vector3 Tip(Handle H,int I){
        var Direction=Vector3.TransformNormal(I==0?Vector3.UnitX:I==1?Vector3.UnitY:Vector3.UnitZ,H.Parent);
        if(Direction.LengthSquared()<1e-8f){return H.World.Translation;}
        return H.World.Translation+Vector3.Normalize(Direction)*Math.Clamp(Vector3.Distance(H.World.Translation,this.Eye)*.12f,.4f,10);
    }
    internal void Select(string? Id){this.Selected=this.Handles.FirstOrDefault(h=>h.Id==Id);}
    internal void SetView(RenderPreviewCamera Camera,Size Size){this.Camera=Camera;this.Size=Size;}
    internal void PointerDown(Point P){
        if(this.TryBeginAxis(P)){return;}
        var Cursor=new Vector2(P.X,P.Y);
        this.Selected=this.Handles.Select(h=>(Handle:h,Screen:this.Project(h.World.Translation)))
            .Where(p=>p.Screen!=null&&Vector2.Distance(p.Screen.Value,Cursor)<20)
            .OrderBy(p=>Vector2.DistanceSquared(p.Screen!.Value,Cursor)).Select(p=>p.Handle).FirstOrDefault();
    }
    internal bool TryBeginAxis(Point P){
        this.Start=P;this.Axis=-1;var Cursor=new Vector2(P.X,P.Y);
        if(this.Selected is {} H&&this.Project(H.World.Translation) is {} Origin){
            var Best=10f;
            for(var I=0;I<3;I++){
                if(this.Project(this.Tip(H,I)) is not {} Tip){continue;}
                var Delta=Tip-Origin;if(Delta.LengthSquared()<4){continue;}
                var Fraction=Math.Clamp(Vector2.Dot(Cursor-Origin,Delta)/Delta.LengthSquared(),0,1);
                var Distance=Vector2.Distance(Cursor,Origin+Fraction*Delta);
                if(Distance<Best){Best=Distance;this.Axis=I;}
            }
        }
        return this.Axis>=0;
    }
    internal (Vector2 A,Vector2 B)? ScreenAxis(int Index)=>
        this.Selected is { } H&&this.Project(H.World.Translation) is { } Origin&&this.Project(this.Tip(H,Index)) is { } End
            ?(Origin,End):null;
    internal (string Id,string Member,JsonElement Value)? PointerUp(Point P){
        var I=this.Axis;this.Axis=-1;
        if(I<0||this.Selected is not {} H||this.Project(H.World.Translation) is not {} A||this.Project(this.Tip(H,I)) is not {} B){return null;}
        var Drag=new Vector2(P.X-this.Start.X,P.Y-this.Start.Y);
        if(Drag.LengthSquared()<4||(B-A).LengthSquared()<4){return null;}
        var Amount=Vector2.Dot(Drag,Vector2.Normalize(B-A));
        var Unit=I==0?Vector3.UnitX:I==1?Vector3.UnitY:Vector3.UnitZ;
        JsonElement Value;
        if(this.Mode=="Rotation"){
            var Q=Quaternion.Normalize(Rotation(H.Members["Rotation"])*Quaternion.CreateFromAxisAngle(Unit,Amount*.012f));
            Value=JsonValueElement(new JsonObject{["R"]=Q.X,["U"]=Q.Y,["F"]=Q.Z,["W"]=Q.W});
        }else{
            var Units=this.Mode=="Scale"?.01f:Vector3.Distance(H.World.Translation,this.Tip(H,I))/Vector2.Distance(A,B)/Math.Max(.0001f,Vector3.TransformNormal(Unit,H.Parent).Length());
            var Default=this.Mode=="Scale"?1d:0d;
            var Axes=H.Members[this.Mode]?.DeepClone().AsObject()??new JsonObject{["R"]=Default,["U"]=Default,["F"]=Default};
            var Key=I==0?"R":I==1?"U":"F";
            var Delta=(double)Amount*Units;
            if(Axes[Key] is JsonValue Existing&&Existing.TryGetValue<decimal>(out var Current)&&
                double.IsFinite(Delta)&&Math.Abs(Delta)<1e20&&Math.Abs(Current)<decimal.MaxValue/2){
                Axes[Key]=Current+(decimal)Delta;
            }else{
                Axes[Key]=((double?)Axes[Key]??Default)+Delta;
            }
            Value=JsonValueElement(Axes);
        }
        return (H.Id,this.Mode,Value);
    }
    private static JsonElement JsonValueElement(JsonObject Value){
        using var Document=JsonDocument.Parse(Value.ToJsonString());
        return Document.RootElement.Clone();
    }
    internal RenderPreviewFrame Frame(){
        var Frame=new RenderPreviewFrame{Camera=this.Camera};if(this.Selected is not {} H){return Frame;}
        Frame.Objects=[new RenderPreviewObjectTransform{ObjectId=H.Path,SelectionWeight=1}];
        var Vertices=new List<RenderPreviewOverlayVertex>();
        for(var I=0;I<3;I++){
            float[] Color=[I==0?1:.2f,I==1?1:.2f,I==2?1:.2f,1];
            foreach(var P in new[]{H.World.Translation,this.Tip(H,I)}){Vertices.Add(new(){Position=[P.X,P.Y,P.Z],Color=Color});}
        }
        Frame.OverlayLines=Vertices.ToArray();return Frame;
    }
}
