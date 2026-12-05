using System.Drawing;
using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Studio;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
namespace AIGameEngine.Studio.Probe;
internal static class SunAndPlaneProbe{
    internal static void Run(){
        Require(SolarPosition.TryCalculate(2026,6,21,12,0,0,0,0,out var Noon)
            &&MathF.Abs(Noon.ElevationDegrees-66.56f)<.2f&&MathF.Min(Noon.AzimuthDegrees,360-Noon.AzimuthDegrees)<2,"夏至の赤道で正午");
        Require(SolarPosition.TryCalculate(2026,6,21,21,540,0,0,0,out var Same)&&Noon==Same,"UTC オフセットを変えた同じ瞬間");
        Require(SolarPosition.TryCalculate(2026,6,22,3,540,0,0,0,out var AcrossMidnight)
            &&SolarPosition.TryCalculate(2026,6,21,18,0,0,0,0,out var Evening)
            &&Vector3.Distance(AcrossMidnight.TowardSun(),Evening.TowardSun())<.00001f,"日付をまたぐ同じ瞬間");
        Require(SolarPosition.TryCalculate(2026,6,21,0,0,0,0,0,out var Night)&&Night.ElevationDegrees<0,"地平線下の太陽");
        Require(!SolarPosition.TryCalculate(2026,2,29,12,0,0,0,0,out _),"実在しない日付");
        var Doc=new Document("Scenes/SunAndPlane.json","""
            {"root":{"id":"box","name":"Box","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":0,"F":0},"Scale":{"R":2,"U":1,"F":4}}},
            {"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}],"children":[]}}
            ""","baseline");
        var(Text,Id)=SceneEditing.AddSunAndSky(Doc);
        var Setup=Doc with{Text=Text};
        Require(SceneEditing.AddSunAndSky(Setup)==(Text,Id),"太陽と空の重複追加を防ぐ");
        var Geometry=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.ScenePreviewGeometry",throwOnError:true)!;
        var Read=Geometry.GetMethod("Read",BindingFlags.Static|BindingFlags.NonPublic,null,
            [typeof(string),typeof(string),typeof(string),typeof(CancellationToken)],null)!;
        var Lighting=Read.Invoke(null,[Text,"",null,CancellationToken.None]);
        var Direction=(Vector3)Geometry.GetProperty("TowardLight")!.GetValue(Lighting)!;
        Require(Vector3.Distance(Direction,new SolarAngles(135,45).TowardSun())<.00001f,"プレビューが太陽方向を読む");
        var Rotation=Quaternion.CreateFromYawPitchRoll(.56f,.56f,0);
        var Eye=Vector3.Transform(-Vector3.UnitZ*12,Rotation);
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],Rotation=[Rotation.X,Rotation.Y,Rotation.Z,Rotation.W],
            FovYRadians=2*MathF.Atan(.5f),NearZ=.08f,
        };
        var Gizmo=new SceneGizmo(Setup,new Size(800,600),Camera);
        Gizmo.Select(Id);
        Require(Gizmo.BeginSolarShortcut(new Point(400,300)),"太陽操作を開始");
        Gizmo.PointerMove(new Point(445,325));
        Require(Gizmo.SunPreview is{}Live&&Live.ElevationDegrees==30,"手動ドラッグ中に高度を更新");
        var Edit=Gizmo.PointerUp(new Point(445,325))??throw new InvalidDataException("太陽編集の確定結果がありません。");
        var Commit=SceneGizmo.ApplyEdit(Setup,Edit.Id,Edit.Member,Edit.Value);
        var Sun=SceneEditing.Inspect(Setup with{Text=Commit},Id)["components"]!.AsArray()
            .Single(Item=>(string?)Item?["type"]==SceneEditing.SunPositionType);
        Require(SceneEditing.TryReadSunAngles(Sun!["members"],out var Saved)&&Saved.ElevationDegrees==30
            &&(int?)Sun["members"]?["Month"]==6,"太陽編集の保存値と日時の保持");
        Gizmo=new SceneGizmo(Doc,new Size(800,600),Camera);
        Gizmo.Select("box");
        var Plane=Gizmo.ScreenPlane(2);
        Require(Plane.Length==4,"R・F 面の表示");
        var Center=Mouse(Plane.Aggregate(Vector2.Zero,(Sum,Vertex)=>Sum+Vertex)/4);
        Require(Gizmo.TryBeginAxis(Center)&&Gizmo.ActiveAxis==6,"R・F 面を選択");
        var End=new Point(Center.X+28,Center.Y+14);
        var Move=Gizmo.PointerMove(End).Translation;
        Require(Move.Length()>.05f&&Move.Y==0,"R・F 面の移動で高さを維持");
        var MoveEdit=Gizmo.PointerUp(End)??throw new InvalidDataException("面移動の確定結果がありません。");
        Require(MoveEdit.Value.GetProperty("U").GetInt32()==0,"論理座標の高さを維持");
        Gizmo.Mode="Scale";
        Require(Gizmo.TryBeginAxis(Center)&&Gizmo.ActiveAxis==6,"R・F 面の拡縮ハンドル");
        var ScaleEdit=Gizmo.PointerUp(End)??throw new InvalidDataException("面拡縮の結果がありません。");
        var Scale=ScaleEdit.Value;
        var R=Scale.GetProperty("R").GetSingle();
        Require(MathF.Abs(R-2)>.01f&&Scale.GetProperty("U").GetSingle()==1
            &&MathF.Abs(Scale.GetProperty("F").GetSingle()-2*R)<.00001f,"R・F だけを同率で拡縮");
        Gizmo.Mode="Position";
        var Pivot=Mouse(Gizmo.ScreenPivot!.Value);
        Require(Gizmo.TryBeginAxis(Pivot)&&Gizmo.ActiveAxis==3,"画面平面移動の中央優先");
        var Free=Gizmo.PointerMove(new Point(Pivot.X+18,Pivot.Y+21)).Translation;
        Require(Free.Length()>.01f&&MathF.Abs(Vector3.Dot(Free,Vector3.Transform(Vector3.UnitZ,Rotation)))<.00001f,"画面に平行な中央移動");
        Console.WriteLine("太陽の時刻・方位、太陽と空の再配置、太陽の確定、R・F 面の移動・拡縮、中央移動を確認しました。");
    }
    private static Point Mouse(Vector2 Position)=>new((int)MathF.Round(Position.X),(int)MathF.Round(Position.Y));
    private static void Require(bool Condition,string Operation){
        if(!Condition){throw new InvalidDataException(Operation+" に失敗しました。");}
    }
}
