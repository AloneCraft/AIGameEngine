using System.Numerics;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ダンジョンと、近づくと開く扉、松明の灯りをシーンに置く。</summary>
public static class DccDungeonScene{
    public static string DoorsName=>ToolNames.Doors.Text;
    public static string TorchesName=>ToolNames.Torches.Text;

    public static string DoorPath(string ModelPath,bool AlongX){
        var Stem=ModelPath[..^Path.GetExtension(ModelPath).Length];
        if(AlongX){return Stem+"_door_z.glb";}
        return Stem+"_door_x.glb";
    }

    public static (string Text,string Id) Place(Document Doc,DccDungeonRecipe Recipe,DccDungeonBuildResult Built,string ModelPath){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Built);
        var Made=new List<SceneGeneratedNode>();
        var Gone=new List<string>();
        Add(DoorsName,Built.Doors.Select((Door,Index)=>DoorNode(Built,Door,Index+1,ModelPath)));
        Add(TorchesName,Torches(Built));
        return SceneEditing.PlaceGenerated(Doc,Recipe.Name,ModelPath,Made,Gone);

        void Add(string Name,IEnumerable<SceneGeneratedNode> Nodes){
            var Children=Nodes.ToArray();
            if(Children.Length==0){Gone.Add(Name);}
            else{Made.Add(new(Name,[SceneEditing.TransformComponent(0,0,0)],Children));}
        }
    }

    private static SceneGeneratedNode DoorNode(DccDungeonBuildResult Built,DccDungeonDoor Door,int Number,string ModelPath){
        var Size=DccDungeonMesh.DoorSize(Built.CellSize,Built.WallHeight);
        var (Center,Half)=(new Vector3(Size.X*0.5f,Size.Y*0.5f,0f),Size*0.5f);
        if(Door.AlongX){(Center,Half)=(new(0f,Size.Y*0.5f,Size.X*0.5f),new(Size.Z*0.5f,Size.Y*0.5f,Size.X*0.5f));}
        return new(ToolNames.Door.With(Number),[
            At(DccDungeonMesh.HingePoint(Door,Built.Width,Built.Height,Built.CellSize)),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.StaticMesh",new(){["AssetPath"]=DoorPath(ModelPath,Door.AlongX)}),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Physics.Collider",new(){["Shape"]="Box",["Center"]=Ruf(Center),["HalfExtents"]=Ruf(Half,Mirror:false)}),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Physics.RigidBody",new(){["MotionType"]="Kinematic"}),
            SceneEditing.GeneratedComponent(DccDungeonDoorSource.ComponentType,new(){["Middle"]=Ruf(Center)})
        ],[]);
    }

    private static IEnumerable<SceneGeneratedNode> Torches(DccDungeonBuildResult Built){
        var Number=0;
        for(var Y=0;Y<Built.Height;Y++){
            for(var X=0;X<Built.Width;X++){
                if(Built.Cells[Y*Built.Width+X]!=DccDungeonCellKind.Torch){continue;}
                Number++;
                yield return new(ToolNames.Torch.With(Number),[
                    At(new((X-Built.Width*0.5f)*Built.CellSize+0.26f,1.85f,(Y-Built.Height*0.5f)*Built.CellSize+0.26f)),
                    SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Lighting.PointLight",new(){
                        ["Color"]=new JsonObject{["R"]=1,["G"]=0.56,["B"]=0.22},
                        ["Flux"]=new JsonObject{["Lumens"]=1600},
                        ["Range"]=new JsonObject{["Meters"]=12}})
                ],[]);
            }
        }
    }

    /// <summary>GLB の位置を、シーンの位置に直す。Z と F は符号が逆になる。</summary>
    private static JsonObject At(Vector3 Point)=>SceneEditing.TransformComponent(Number(Point.X),Number(Point.Y),-Number(Point.Z));
    private static JsonObject Ruf(Vector3 Point,bool Mirror=true){
        var F=Number(Point.Z);
        if(Mirror){F=-F;}
        return new(){["R"]=Number(Point.X),["U"]=Number(Point.Y),["F"]=F};
    }
    private static decimal Number(float Value)=>Math.Round((decimal)Value,3);
}
