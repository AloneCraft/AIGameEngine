using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Studio;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ボスをシーンに置く。</summary>
public static class DccBossScene{
    public const string ComponentType="DccTools.Boss";

    private const float Radius=0.5f;
    private const float Half=1.2f;
    public static string NoGround=>T("立てる地面が見つからないため、原点の近くに置きました。床の上へ動かしてください","No standable ground was found, so it was placed near the origin. Move it onto a floor","No se encontró suelo; se colocó cerca del origen. Muévalo sobre un suelo","找不到可站立的地面，已放在原点附近。请移到地板上","설 수 있는 지면이 없어 원점 근처에 놓았습니다. 바닥 위로 옮기세요");

    /// <summary>同じボスが既に置いてあれば増やさず、人が変えた見た目と設定も残す。初めて置くときは、始まりの場所の近くの、平らで空いた地面に置く。</summary>
    /// <param name="Note">気を付けること。なければ空。</param>
    public static (string Text,string Id) Place(Document Doc,DccBossPatternRecipe Recipe,string GameDirectory,out string Note){
        ArgumentNullException.ThrowIfNull(Doc);
        ArgumentNullException.ThrowIfNull(Recipe);
        Note="";
        bool IsSame(JsonObject Node)=>(string?)SceneEditing.MembersOf(Node,ComponentType)?["Pattern"]==Recipe.Name;
        var Root=JsonNode.Parse(Doc.Text)?["root"]?.AsObject();
        if(Root!=null&&SceneEditing.Walk(Root).FirstOrDefault(Entry=>IsSame(Entry.Node)).Node is {} Placed){return (Doc.Text,(string)Placed["id"]!);}
        var Solids=DccSceneSolids.Read(Doc.Text,GameDirectory);
        var Spot=new Vector3(0f,0f,6f);
        if(FindSpot(Solids) is {} Found){Spot=Found;}
        else{Note=NoGround;}
        Spot.Y+=Half;
        // シーンの一番外の物を動かしてあっても、世界で見た場所を合わせる。
        if(Root!=null&&Matrix4x4.Invert(ScenePreviewGeometry.WorldOf(ScenePreviewGeometry.ComponentsOf(Root),Matrix4x4.Identity),out var ToLocal)){Spot=Vector3.Transform(Spot,ToLocal);}
        static decimal Round(float Value)=>Math.Round((decimal)Value,3);
        return SceneEditing.PlaceNode(Doc,new(ToolNames.Boss.With(Recipe.Name),[
                SceneEditing.TransformComponent(Round(Spot.X),Round(Spot.Y),Round(Spot.Z)),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Character.CharacterMotion",new(){["CapsuleRadius"]=(decimal)Radius,["CapsuleHalfHeight"]=(decimal)Half,["FaceMovement"]=false}),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Character.CharacterMotionState",new()),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Character.MoveIntent",new()),
                SceneEditing.GeneratedComponent(ComponentType,new(){["Pattern"]=Recipe.Name,["ShowMarks"]=true})
            ],[
                Part(ToolNames.Body.Text,"Capsule",0,0,1,1.2m,1),
                Part(ToolNames.Front.Text,"Box",0.6m,0.45m,0.5m,0.15m,0.3m)
            ]));
    }

    /// <summary>始まりの場所から 6～14m の、平らで周りの空いた地面。</summary>
    private static Vector3? FindSpot(DccSceneSolids Solids){
        var Start=Solids.Points.FirstOrDefault(static Point=>Point.Kind==DccScenePointKind.PlayerStart)??Solids.Points.FirstOrDefault(static Point=>Point.Kind==DccScenePointKind.Character);
        var Middle=Start?.Place??Vector3.Zero;
        for(var Distance=6f;Distance<=14f;Distance+=2f){
            for(var Turn=0;Turn<16;Turn++){
                var (Sin,Cos)=MathF.SinCos(Turn*MathF.Tau/16f);
                var (X,Z)=(Middle.X+Sin*Distance,Middle.Z+Cos*Distance);
                if(Solids.TryGround(X,Z,out var Height,out _,out var IsCovered)&&!IsCovered&&(Start==null||MathF.Abs(Height-Middle.Y)<=2f)&&IsOpen(Solids,X,Z,Height)){return new(X,Height,Z);}
            }
        }
        return null;
    }

    private static bool IsOpen(DccSceneSolids Solids,float X,float Z,float Height){
        for(var Turn=0;Turn<8;Turn++){
            var (Sin,Cos)=MathF.SinCos(Turn*MathF.Tau/8f);
            if(!Solids.TryGround(X+Sin*Radius*2f,Z+Cos*Radius*2f,out var Here,out _,out var IsCovered)||IsCovered||MathF.Abs(Here-Height)>0.2f){return false;}
        }
        return true;
    }

    private static SceneGeneratedNode Part(string Name,string Shape,decimal U,decimal F,decimal Width,decimal Height,decimal Depth){
        var Place=SceneEditing.TransformComponent(0,U,F);
        Place["members"]!["Scale"]=new JsonObject{["R"]=Width,["U"]=Height,["F"]=Depth};
        return new(Name,[
            Place,
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.PrimitiveMesh",new(){["Type"]=Shape}),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.PrimitiveMaterial",new(){["ColorR"]=0.35,["ColorG"]=0.05,["ColorB"]=0.08,["Roughness"]=0.5})
        ],[]);
    }
}
