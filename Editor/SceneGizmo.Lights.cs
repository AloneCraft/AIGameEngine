using System.Drawing;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;

namespace AIGameEngine.Editor;

internal sealed partial class SceneGizmo{
    private const string Lighting="CSharpGameEngine.Runtime.Lighting.";
    private const string Inner="InnerFullAngleDegrees";
    private const string Outer="OuterFullAngleDegrees";
    private enum LightShape{ Direction, Sphere, Spot }
    private sealed record LightComponent(string Type,LightShape Shape);
    private static readonly LightComponent[] LightComponents=[
        new(Lighting+"DirectionalLight",LightShape.Direction),
        new(Lighting+"PointLight",LightShape.Sphere),
        new(Lighting+"SpotLight",LightShape.Spot),
    ];
    internal sealed record LightGuide(Vector2[] Points,Vector2? Handle,string? Label,bool Highlighted=false);
    private sealed record LightHandle(string Type,string Member,string Field,float Value,float Minimum,float Maximum,Vector2 Start,Vector2 End);
    private LightHandle? LightDrag;
    private LightHandle? HoveredLight;
    private (string Key,JsonObject Value)? LightPreview;

    internal static string ApplyEdit(Document Doc,string Id,string Member,JsonElement Value){
        var Parts=Member.Split('/');
        if(Parts.Length==1){return SceneEditing.SetTransform(Doc,Id,Member,Value);}
        if(Parts.Length!=2||!LightComponents.Any(Component=>Component.Type==Parts[0])||Parts[1] is not ("Range" or "Cone")){
            throw new ArgumentException("ライトの編集項目が無効です。",nameof(Member));
        }
        var Component=SceneEditing.Inspect(Doc,Id)["components"]!.AsArray().OfType<JsonObject>()
            .Single(Item=>(string?)Item["type"]==Parts[0]);
        return SceneEditing.EditMembers(Doc,Id,[new(Parts[0],Parts[1],Component["members"]?[Parts[1]],JsonNode.Parse(Value.GetRawText()))]);
    }

    internal LightGuide[] LightGuides()=>this.BuildLightGuides(out _);

    internal bool UpdateLightHover(Point Point){
        var Next=this.LightDrag??this.PickLight(new Vector2(Point.X,Point.Y));
        if(Next==this.HoveredLight){return false;}
        this.HoveredLight=Next;
        return true;
    }

    private LightGuide[] BuildLightGuides(out List<LightHandle> Controls){
        var Handles=new List<LightHandle>();
        Controls=Handles;
        if(this.Selected is not { } H||this.SelectedPosition is not { } Origin){return [];}
        Origin+=this.DisplayOffset;
        var Result=new List<LightGuide>();
        var Forward=Vector3.Transform(Vector3.UnitZ,H.WorldRotation);
        var Right=Vector3.Transform(Vector3.UnitX,H.WorldRotation);
        var Up=Vector3.Transform(Vector3.UnitY,H.WorldRotation);
        if(this.Mode=="Rotation"&&this.Axis>=0){
            Forward=Vector3.Normalize(Vector3.TransformNormal(Forward,this.PreviewTransform));
            Right=Vector3.Normalize(Vector3.TransformNormal(Right,this.PreviewTransform));
            Up=Vector3.Normalize(Vector3.TransformNormal(Up,this.PreviewTransform));
        }
        var WidgetSize=Math.Clamp(Vector3.Distance(Origin,this.Eye)*.15f,.5f,100);
        foreach(var Component in H.Node["components"]!.AsArray().OfType<JsonObject>()){
            var Definition=LightComponents.FirstOrDefault(Item=>Item.Type==(string?)Component["type"]);
            if(Definition==null){continue;}
            var Values=Component["members"];
            var Range=Read("Range","Meters",10);
            if(Definition.Shape==LightShape.Direction){
                var Tip=Origin+Forward*WidgetSize*1.6f;
                Add([Origin,Tip,Tip-Forward*WidgetSize*.25f+Right*WidgetSize*.12f]);
                Add([Tip,Tip-Forward*WidgetSize*.25f-Right*WidgetSize*.12f]);
                continue;
            }
            var Reach=Origin+Forward*Range;
            if(Definition.Shape==LightShape.Sphere){
                Ring(Origin,Right*Range,Up*Range);
                Ring(Origin,Right*Range,Forward*Range);
                Ring(Origin,Up*Range,Forward*Range);
                Reach=Origin+Right*Range;
            }else{
                Cone(Inner,Read("Cone",Inner,30),-1);
                Cone(Outer,Read("Cone",Outer,45),1);
                Add([Origin,Reach]);
            }
            Handle("Range","Meters",Range,.01f,100000,Origin,Reach,"距離");

            float Read(string Member,string Field,float Default){
                if(this.LightPreview is { } Preview&&Preview.Key==Definition.Type+"/"+Member
                    &&Preview.Value[Field] is JsonValue Value){return Value.GetValue<float>();}
                return (float?)Values?[Member]?[Field]??Default;
            }

            void Cone(string Field,float Angle,int Side){
                var Half=Angle*MathF.PI/360;
                var Center=Origin+Forward*(Range*MathF.Cos(Half));
                var Radius=Range*MathF.Sin(Half);
                Ring(Center,Right*Radius,Up*Radius);
                var End=Center+Right*Radius*Side;
                Add([Center-Right*Radius,Origin,Center+Right*Radius]);
                var Min=Field==Inner?.1f:Read("Cone",Inner,30);
                var Max=Field==Inner?Read("Cone",Outer,45):180f;
                Handle("Cone",Field,Angle,Min,Max,Center,End,Field==Inner?"内角":"外角");
            }

            void Handle(string Member,string Field,float Value,float Min,float Max,Vector3 Start,Vector3 End,string Label){
                if(this.Project(Start) is not { } A||this.Project(End) is not { } B){return;}
                var Handle=new LightHandle(Definition.Type,Member,Field,Value,Min,Max,A,B);
                Handles.Add(Handle);
                var Active=this.LightDrag??this.HoveredLight;
                Result.Add(new([],B,Label,Active?.Type==Handle.Type&&Active.Member==Handle.Member&&Active.Field==Handle.Field));
            }
        }
        return Result.ToArray();

        void Ring(Vector3 Center,Vector3 A,Vector3 B){
            var World=new Vector3[33];
            for(var I=0;I<World.Length;I++){
                var Angle=I*MathF.Tau/(World.Length-1);
                World[I]=Center+A*MathF.Cos(Angle)+B*MathF.Sin(Angle);
            }
            Add(World);
        }

        void Add(Vector3[] World){
            var Points=World.Select(this.Project).ToArray();
            if(Points.All(Point=>Point.HasValue)){Result.Add(new(Points.Select(Point=>Point!.Value).ToArray(),null,null));}
        }
    }

    private bool TryBeginLight(Vector2 Cursor){
        this.LightDrag=this.PickLight(Cursor);
        return this.LightDrag!=null;
    }

    private LightHandle? PickLight(Vector2 Cursor){
        this.BuildLightGuides(out var Handles);
        return Handles.Where(Handle=>Vector2.DistanceSquared(Handle.End,Cursor)<=64)
            .MinBy(Handle=>Vector2.DistanceSquared(Handle.End,Cursor));
    }

    private (string Key,JsonObject Value)? EvaluateLight(Point Location){
        if(this.LightDrag is not { } Handle||this.Selected is not { } Selection){return null;}
        var Delta=new Vector2(Location.X-this.Start.X,Location.Y-this.Start.Y);
        var Guide=Handle.End-Handle.Start;
        if(Delta.LengthSquared()<4||Guide.LengthSquared()<1){return null;}
        var Change=Vector2.Dot(Delta,Guide)/Guide.LengthSquared()*Handle.Value;
        var Value=Math.Clamp(Handle.Value+Change,Handle.Minimum,Handle.Maximum);
        var Original=Selection.Node["components"]!.AsArray().OfType<JsonObject>()
            .Single(Item=>(string?)Item["type"]==Handle.Type)["members"]?[Handle.Member];
        var Result=Original?.DeepClone().AsObject()??new JsonObject();
        if(Handle.Member=="Cone"){
            Result[Inner]??=JsonValue.Create(30f);
            Result[Outer]??=JsonValue.Create(45f);
        }
        Result[Handle.Field]=Value;
        return (Handle.Type+"/"+Handle.Member,Result);
    }
}
