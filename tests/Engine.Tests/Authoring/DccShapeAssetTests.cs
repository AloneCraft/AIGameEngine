using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Import.Gltf;

namespace AIGameEngine.AuthoringTests;

/// <summary>造形を保存し、ゲームと同じ読み手で読み、開き直し、シーンに置く。</summary>
public sealed class DccShapeAssetTests:IDisposable{
    private readonly string GameDir=Path.Combine(Path.GetTempPath(),"aige_dcc_shape_"+Guid.NewGuid().ToString("N"));
    private static readonly Document Scene=new("Scenes/Test.json","""{"schemaVersion":3,"root":{"id":"11111111-1111-4111-8111-111111111111","name":"根","components":[],"children":[]}}""","r1");

    public DccShapeAssetTests()=>Directory.CreateDirectory(this.GameDir);
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private ImportedMeshData Read(string Model){
        var Result=GltfImporter.ImportScene(Path.Combine(this.GameDir,Model));
        Assert.True(Result.Success,string.Join("\n",Result.Diagnostics));
        return Assert.Single(Result.Scene!.Meshes);
    }

    [Fact,Trait("Category","Unit")]public void SaveShapeAsset(){
        {
            //前（+F）と右（+R）へ伸ばした形は、ゲームの読み手で読んでも前と右へ伸びている
            var Recipe=new DccShapeRecipe{Name="前へ",Kind=DccShapeKind.Curve,CurvePoints=[Vector3.Zero,new(0.5f,0f,0f),new(0.5f,0f,2f)],CurveRadius=0.1f};
            var Mesh=this.Read(DccAssetBridge.SaveShapeAsset(this.GameDir,Recipe).SidecarRelativePaths[0]);
            //読み手の Z は F と同じ向きなので、前へ 2 m は Z=2
            Assert.InRange(Mesh.Positions.Max(static Point=>Point.Z),1.8f,2.2f);
            Assert.InRange(Mesh.Positions.Min(static Point=>Point.Z),-0.3f,0f);
            Assert.InRange(Mesh.Positions.Max(static Point=>Point.X),0.5f,0.8f);
        }
        {
            //面は外を向く。裏返っていると、面の並びから求めた向きと法線が逆になる
            var Mesh=this.Read(DccAssetBridge.SaveShapeAsset(this.GameDir,new DccShapeRecipe{Name="玉"}).SidecarRelativePaths[0]);
            for(var First=0;First<Mesh.Indices.Count;First+=3){
                var A=Mesh.Positions[(int)Mesh.Indices[First]];
                var B=Mesh.Positions[(int)Mesh.Indices[First+1]];
                var C=Mesh.Positions[(int)Mesh.Indices[First+2]];
                var Face=Vector3.Cross(B-A,C-A);
                if(Face.Length()<1e-7f){continue;}
                Assert.True(Vector3.Dot(Face,A+B+C)>0f);
                Assert.True(Vector3.Dot(Mesh.Normals[(int)Mesh.Indices[First]],A)>0f);
            }
        }
        {
            //保存した物を開き直すと、同じ形になる
            var Recipe=new DccShapeRecipe{Name="粘土",Anchor=new(1f,2f,3f),Strokes=[new(new(0f,0f,0.6f),0.2f,false),new(new(0.6f,0f,0f),0.25f,true)]};
            var Saved=DccAssetBridge.SaveShapeAsset(this.GameDir,Recipe);
            var Opened=DccShapeRecipe.ReadJson(File.ReadAllText(Saved.FullPath));
            Assert.Equal(Recipe.Anchor,Opened.Anchor);
            Assert.Equal(Recipe.BuildMesh().Positions,Opened.BuildMesh().Positions);
            //同じ名前で、続きを保存できる
            Opened.Strokes.Add(new(new(0f,0.6f,0f),0.2f,false));
            DccAssetBridge.SaveShapeAsset(this.GameDir,Opened);
        }
        {
            //ほかから取り込んだモデルと、保存した後に直したモデルは、上書きしない
            var Mine=Path.Combine(this.GameDir,"Assets/Models/自分の.glb");
            File.WriteAllText(Mine,"取り込んだモデル");
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveShapeAsset(this.GameDir,new DccShapeRecipe{Name="自分の"}));
            Assert.Equal("取り込んだモデル",File.ReadAllText(Mine));
            var Edited=Path.Combine(this.GameDir,"Assets/Models/玉.glb");
            File.AppendAllText(Edited,"直した");
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveShapeAsset(this.GameDir,new DccShapeRecipe{Name="玉"}));
        }
        {
            //削りきって何も残らない形は、空のモデルを書かずに断る
            var Empty=new DccShapeRecipe{Name="空",Strokes=[new(Vector3.Zero,3f,true)]};
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveShapeAsset(this.GameDir,Empty));
            Assert.False(File.Exists(Path.Combine(this.GameDir,"Assets/Models/空.glb")));
        }
    }

    [Fact,Trait("Category","Unit")]public void SavePoseAsset(){
        var Session=new DccViewportEditSession();
        Session.SetMode(DccViewportEditMode.BoneRig);
        var Hand=Session.GetBoneOverlays().Single(static Bone=>Bone.BoneName=="Head").Tail;
        Assert.True(Session.TryBeginPointer(Hand+new Vector3(0f,0f,5f),-Vector3.UnitZ,-Vector3.UnitZ));
        Assert.True(Session.TryMovePointer(Hand+new Vector3(0.3f,0f,5f),-Vector3.UnitZ));
        var Before=Session.GetBoneOverlays();
        var Saved=DccAssetBridge.SavePoseAsset(this.GameDir,Session.ToPose("構え"));
        var Next=new DccViewportEditSession();
        Next.Open(DccPoseRecipe.ReadJson(File.ReadAllText(Saved.FullPath)));
        Assert.Equal(Before.Select(static Bone=>(Bone.BoneName,Bone.Head,Bone.Tail)),Next.GetBoneOverlays().Select(static Bone=>(Bone.BoneName,Bone.Head,Bone.Tail)));
    }

    [Fact,Trait("Category","Unit")]public void PlacingTwiceKeepsOneObjectWhereItWasPut(){
        var (Text,Id)=SceneEditing.PlaceGenerated(Scene,"粘土","Assets/Models/粘土.glb",At:(1.5m,2m,-3m));
        var Node=Assert.Single(JsonNode.Parse(Text)!["root"]!["children"]!.AsArray())!;
        var Parts=Node["components"]!.AsArray();
        Assert.Contains(Parts,static Part=>(string?)Part!["type"]=="AIGameEngine.Runtime.Physics.StaticMeshCollider");
        Assert.Equal("""{"R":1.5,"U":2,"F":-3}""",Parts[0]!["members"]!["Position"]!.ToJsonString());
        Assert.Equal((1.5m,2m,-3m),SceneEditing.PlaceOf(Scene with{Text=Text},"Assets/Models/粘土.glb"));
        Assert.Null(SceneEditing.PlaceOf(Scene with{Text=Text},"Assets/Models/別.glb"));
        Parts[0]!["members"]!["Position"]!["R"]=9;
        var (Again,Same)=SceneEditing.PlaceGenerated(Scene with{Text=Node.Root.ToJsonString()},"粘土","Assets/Models/粘土.glb",At:(0m,0m,0m));
        Assert.Equal(Id,Same);
        var Kept=Assert.Single(JsonNode.Parse(Again)!["root"]!["children"]!.AsArray())!;
        Assert.Equal(9,(int)Kept["components"]![0]!["members"]!["Position"]!["R"]!);
    }
}

public sealed class DccViewportEditSessionTests{
    private static readonly Vector3 Back=-Vector3.UnitZ;
    private static Vector3 From(float X,float Y)=>new(X,Y,6f);

    [Fact,Trait("Category","Unit")]public void TryMovePointer(){
        {
            //粘土は、押したまま動かした道筋に沿って、途切れず盛れる
            var Session=new DccViewportEditSession{AnchorOrigin=Vector3.Zero,SculptRadius=0.15f};
            Session.SetMode(DccViewportEditMode.Sculpt);
            Assert.True(Session.TryBeginPointer(From(-0.4f,0f),Back,Back));
            Assert.True(Session.TryMovePointer(From(0.4f,0f),Back));
            Session.EndPointer();
            Assert.InRange(Session.SculptStrokes.Min(static Stroke=>Stroke.Center.X),-0.5f,-0.3f);
            Assert.InRange(Session.SculptStrokes.Max(static Stroke=>Stroke.Center.X),0.3f,0.5f);
            var Across=Session.SculptStrokes.Select(static Stroke=>Stroke.Center.X).Order().ToArray();
            for(var Index=1;Index<Across.Length;Index++){Assert.True(Across[Index]-Across[Index-1]<Session.SculptRadius);}
            //離した後に動かしても、跡は増えない
            var Count=Session.SculptStrokes.Count;
            Assert.False(Session.TryMovePointer(From(0f,0.3f),Back));
            Assert.Equal(Count,Session.SculptStrokes.Count);
            //1 回の「戻す」で、押してから離すまでの跡がまとめて消える
            Assert.True(Session.UndoStrokes());
            Assert.Empty(Session.SculptStrokes);
            Assert.False(Session.UndoStrokes());
        }
        {
            //長く描き続けても、跡の数は上限を超えない
            var Session=new DccViewportEditSession{AnchorOrigin=Vector3.Zero,SculptRadius=0.02f};
            Session.SetMode(DccViewportEditMode.Sculpt);
            Assert.True(Session.TryBeginPointer(From(0f,0f),Back,Back));
            for(var Index=0;Index<3000;Index++){Session.TryMovePointer(From(0.4f*MathF.Sin(Index*0.7f),0.4f*MathF.Cos(Index*0.31f)),Back);}
            Assert.InRange(Session.SculptStrokes.Count,1,DccViewportEditSession.MaxStrokes);
        }
    }

    [Fact,Trait("Category","Unit")]public void TryApplySculptRay(){
        //形の外を押しても、何も足さない
        var Session=new DccViewportEditSession{AnchorOrigin=Vector3.Zero};
        Session.SetMode(DccViewportEditMode.Sculpt);
        Assert.False(Session.TryApplySculptRay(From(3f,0f),Back));
        //強くすると、面から高く出る
        float Height(float Strength){
            var Next=new DccViewportEditSession{AnchorOrigin=Vector3.Zero,SculptStrength=Strength};
            Next.SetMode(DccViewportEditMode.Sculpt);
            Assert.True(Next.TryApplySculptRay(From(0f,0f),Back));
            return Next.BuildCurrentMesh().Positions.Max(static Point=>Point.Z);
        }
        Assert.True(Height(1f)>Height(0.2f)+0.05f);
    }

    [Fact,Trait("Category","Unit")]public void RemoveCurvePoint(){
        var Session=new DccViewportEditSession{AnchorOrigin=new(5f,2f,-3f)};
        Session.SetMode(DccViewportEditMode.Curve3D);
        //最初の点は、編集する場所の近くにある
        Assert.All(Session.CurveControlPoints,Point=>Assert.True(Vector3.Distance(Point,Session.AnchorOrigin)<1.5f));
        var Removed=Session.CurveControlPoints[1];
        Assert.True(Session.TryBeginPointer(Removed+Vector3.UnitZ*5f,Back,Back));
        Assert.True(Session.RemoveCurvePoint());
        Assert.DoesNotContain(Removed,Session.CurveControlPoints);
        Assert.True(Session.RemoveCurvePoint());
        Assert.False(Session.RemoveCurvePoint());
        Assert.Equal(2,Session.CurveControlPoints.Count);
    }

    [Fact,Trait("Category","Unit")]public void BuildCurrentMesh(){
        //同じ場所に点を重ねても、管は壊れない
        var Mesh=DccCurveTube.Sweep([Vector3.Zero,Vector3.Zero,Vector3.UnitX,Vector3.UnitX,Vector3.Zero],0.1f,RadialSegments:10);
        Assert.NotEqual(0,Mesh.TriangleCount);
        Assert.All(Mesh.Positions,static Point=>Assert.True(float.IsFinite(Point.X+Point.Y+Point.Z)));
        Assert.All(Mesh.Normals,static Normal=>Assert.InRange(Normal.Length(),0.99f,1.01f));
        Assert.Throws<InvalidOperationException>(()=>DccCurveTube.Sweep([Vector3.One,Vector3.One],0.1f,RadialSegments:10));
    }
}

public sealed class DccShapeCameraTests{
    [Fact,Trait("Category","Unit")]public void Ray(){
        {
            //押した場所を通る線の上の点は、どの向き・大きさ・中心でも、押した場所に描かれる
            foreach(var (TurnX,TurnY,Zoom) in new[]{(0f,0f,1f),(0.3f,0.2f,1f),(-0.8f,-0.4f,2f),(1.4f,5f,0.5f)}){
                var Camera=new DccShapeCamera{Center=new(1f,2f,-3f)};
                Camera.Turn(TurnX,TurnY);
                Camera.Zoom(Zoom);
                foreach(var (X,Y) in new[]{(0.5f,0.5f),(0f,1f),(0.8f,0.1f)}){
                    var (Origin,Direction)=Camera.Ray(X,Y);
                    Assert.Equal(1f,Direction.Length(),0.0001f);
                    var (At,Depth)=Camera.Project(Origin+Direction*5f);
                    Assert.Equal(X,At.X,0.0001f);
                    Assert.Equal(Y,At.Y,0.0001f);
                    Assert.Equal(5f,Depth,0.001f);
                }
            }
        }
        {
            //正面では、右の物が右、上の物が上に出る
            var Camera=new DccShapeCamera();
            var (At,_)=Camera.Project(new(0.5f,0.5f,0f));
            Assert.True(At.X>0.5f&&At.Y<0.5f);
        }
    }

    [Fact,Trait("Category","Unit")]public void Reset(){
        var Camera=new DccShapeCamera();
        Camera.Turn(0.4f,0.4f);
        Camera.Zoom(3f);
        Camera.Reset();
        Assert.Equal((0f,0f,new DccShapeCamera().Span),(Camera.Yaw,Camera.Pitch,Camera.Span));
    }
}
