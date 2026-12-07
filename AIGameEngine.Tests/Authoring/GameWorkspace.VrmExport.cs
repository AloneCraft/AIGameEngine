using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;
namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed partial class GameWorkspace{
    [Fact,Trait("Category","Integration")]public async Task ExportsWholeAvatarAndReexportsItsRegisteredSnapshot(){
        var Root=Directory.CreateTempSubdirectory("aige-vrm-").FullName;
        try{
            var Workspace=new AIGameEngine.Authoring.GameWorkspace(ComponentForms.RepositoryRoot(),Root,null);
            const string Game="Avatar";
            var Project=Directory.CreateDirectory(Workspace.GameDirectory(Game)).FullName;
            File.WriteAllText(Path.Combine(Project,"game.json"),"{}");
            var Input=Path.Combine(Root,"T Pose.gltf");
            File.WriteAllText(Input,Avatar().ToJsonString());
            var Catalog=await Workspace.ImportAssetAsync(Game,Input,default);
            var Entry=Assert.Single(Catalog.Children,Item=>AIGameEngine.Authoring.GameWorkspace.CanExportVrmAvatar(Catalog,Item));
            var PathName=Path.Combine(Root,"export.vrm");
            Workspace.ExportVrmAvatar(Game,Catalog,Entry,PathName,new("Avatar","Sample Author"));
            var Gltf=ReadGlbJson(PathName);
            var Vrm=Gltf["extensions"]!["VRMC_vrm"]!;
            Assert.Equal("1.0",(string?)Vrm["specVersion"]);
            Assert.Equal("Sample Author",(string?)Vrm["meta"]!["authors"]![0]);
            Assert.Equal(HumanoidBones.Required.Count,Vrm["humanoid"]!["humanBones"]!.AsObject().Count);
            Assert.Equal(2,Gltf["meshes"]!.AsArray().Count);
            var RegisteredGltf=ReadGlbJson(Path.Combine(Project,Entry.AssetPath!));
            Assert.True(JsonNode.DeepEquals(RegisteredGltf["scenes"]![0]!["nodes"],Gltf["scenes"]![0]!["nodes"]));
            Assert.Single(Gltf["skins"]!.AsArray());
            Assert.Null(Gltf["animations"]);
            Assert.Throws<IOException>(()=>Workspace.ExportVrmAvatar(Game,Catalog,Entry,PathName,new("Replacement","Other")));
            var Returned=await Workspace.ImportAssetAsync(Game,PathName,default);
            var Original=Assert.Single(Returned.Children,Item=>AIGameEngine.Authoring.GameWorkspace.CanExportVrmAvatar(Returned,Item));
            File.Delete(PathName);
            var Reexport=Path.Combine(Root,"again.vrm");
            Workspace.ExportVrmAvatar(Game,Returned,Original,Reexport,null);
            Assert.True(JsonNode.DeepEquals(Gltf,ReadGlbJson(Reexport)));
        }finally{Directory.Delete(Root,true);}
    }
    [Theory,Trait("Category","Integration")][InlineData(false)][InlineData(true)]public void SpreadsTheArmsOfAnAPoseOnlyInTheExport(bool MatrixArm){
        var Root=Directory.CreateTempSubdirectory("aige-vrm-spread-").FullName;
        try{
            var Input=Path.Combine(Root,"start.gltf");
            var Model=Avatar();
            var Nodes=Model["nodes"]!.AsArray();
            var Arm=Nodes[(int)HumanoidBone.LeftUpperArm]!.AsObject();
            var Angle=-MathF.PI/4;
            if(MatrixArm){
                var Matrix=Matrix4x4.CreateRotationZ(Angle);
                Matrix.Translation=new(.23f,.28f,0);
                Arm.Remove("translation");
                Arm["matrix"]=new JsonArray(Matrix.M11,Matrix.M12,Matrix.M13,Matrix.M14,Matrix.M21,Matrix.M22,Matrix.M23,Matrix.M24,
                    Matrix.M31,Matrix.M32,Matrix.M33,Matrix.M34,Matrix.M41,Matrix.M42,Matrix.M43,Matrix.M44);
            }else{
                var Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,Angle);
                Arm["rotation"]=new JsonArray(Rotation.X,Rotation.Y,Rotation.Z,Rotation.W);
            }
            var Right=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-Angle);
            Nodes[(int)HumanoidBone.RightUpperArm]!["rotation"]=new JsonArray(Right.X,Right.Y,Right.Z,Right.W);
            var Json=Model.ToJsonString();
            File.WriteAllText(Input,Json);
            var Output=Path.Combine(Root,"t-pose.vrm");
            AssetGltf.Read(Input).WriteVrm(Output,new("Avatar","Sample Author"));
            var Export=ReadGlbJson(Output);
            var Result=Export["nodes"]![(int)HumanoidBone.LeftUpperArm]!;
            if(MatrixArm){
                Assert.InRange((float)Result["matrix"]![0]!,.9999f,1.0001f);
                Assert.InRange(MathF.Abs((float)Result["matrix"]![1]!),0,1e-5f);
                Assert.Equal(.23f,(float)Result["matrix"]![12]!);
                Assert.Equal(.28f,(float)Result["matrix"]![13]!);
            }else{
                Assert.InRange(MathF.Abs((float)Result["rotation"]![2]!),0,1e-5f);
                Assert.True(JsonNode.DeepEquals(Arm["translation"],Result["translation"]));
            }
            Assert.InRange(MathF.Abs((float)Export["nodes"]![(int)HumanoidBone.RightUpperArm]!["rotation"]![2]!),0,1e-5f);
            Assert.True(JsonNode.DeepEquals(Model["skins"],Export["skins"]));
            Assert.True(JsonNode.DeepEquals(Model["meshes"],Export["meshes"]));
            Assert.Equal(Json,File.ReadAllText(Input));
        }finally{Directory.Delete(Root,true);}
    }
    [Fact,Trait("Category","Integration")]public void RejectsACrossedArmBeforeWriting(){
        var Root=Directory.CreateTempSubdirectory("aige-vrm-pose-").FullName;
        try{
            var Input=Path.Combine(Root,"a-pose.gltf");
            var Model=Avatar();
            var Nodes=Model["nodes"]!.AsArray();
            Nodes[(int)HumanoidBone.LeftLowerArm]!["translation"]=new JsonArray(-.2f,-.2f,0f);
            File.WriteAllText(Input,Model.ToJsonString());
            var Output=Path.Combine(Root,"no-export.vrm");
            var Error=Assert.Throws<InvalidDataException>(()=>AssetGltf.Read(Input).WriteVrm(Output,new("Avatar","Sample Author")));
            Assert.Contains("LeftUpperArm",Error.Message);
            Assert.False(File.Exists(Output));
        }finally{Directory.Delete(Root,true);}
    }
    [Theory,Trait("Category","Integration")][InlineData(false)][InlineData(true)]public async Task UnityAvatarUsesDeclaredNamesDuringReimportAndVrmExport(bool SeparateClothingSkin){
        var Root=Directory.CreateTempSubdirectory("aige-unity-avatar-").FullName;
        try{
            var Workspace=new AIGameEngine.Authoring.GameWorkspace(ComponentForms.RepositoryRoot(),Root,null);
            const string Game="Custom Rig";
            var Project=Directory.CreateDirectory(Workspace.GameDirectory(Game)).FullName;
            File.WriteAllText(Path.Combine(Project,"game.json"),"{}");
            var Source=Path.Combine(Root,"Custom.gltf");
            var Model=Avatar();
            var Nodes=Model["nodes"]!.AsArray();
            var Mapping=new JsonArray();
            foreach(var Role in HumanoidBones.Required){
                var Name="joint_custom_"+(int)Role;
                Nodes[(int)Role]!["name"]=Name;
                Mapping.Add(new JsonObject{["humanName"]=Role.ToString(),["boneName"]=Name});
            }
            if(SeparateClothingSkin){
                var SkinList=Model["skins"]!.AsArray();
                var Body=SkinList[0]!["joints"]!.AsArray();
                var Clothing=new JsonArray(Body.Skip(8).Select(Joint=>Joint!.DeepClone()).ToArray());
                while(Body.Count>8){Body.RemoveAt(Body.Count-1);}
                SkinList.Add(new JsonObject{["joints"]=Clothing,["skeleton"]=0});
                Nodes[^1]!["skin"]=1;
            }
            File.WriteAllText(Source,Model.ToJsonString());
            var Companion=Source+".unity-avatar.json";
            var Description=new JsonObject{["version"]=1,["bones"]=Mapping};
            File.WriteAllText(Companion,Description.ToJsonString());
            var Catalog=await Workspace.ImportAssetAsync(Game,Source,default);
            var Whole=Assert.Single(Catalog.Children,Item=>AIGameEngine.Authoring.GameWorkspace.CanExportVrmAvatar(Catalog,Item));
            var Clip=Assert.Single(Catalog.Children,Item=>Item.Kind=="アニメーション");
            Assert.NotNull(Clip.AnimationModelPath);
            var Snapshot=Path.Combine(Project,Whole.AssetPath!);
            var Content=ReadGlbJson(Snapshot);
            Assert.Equal((int)HumanoidBone.Hips,(int?)Content["extras"]?[HumanoidBones.UnityGltfExtras]?["humanoid"]?["humanBones"]?["hips"]?["node"]);
            Assert.Equal("joint_custom_0",(string?)Content["nodes"]![0]!["name"]);
            int 選んだ値;
            if(SeparateClothingSkin){
                選んだ値=2;
            }else{
                選んだ値=1;
            }
            Assert.Equal(選んだ値,Content["skins"]!.AsArray().Count);
            var Before=File.ReadAllBytes(Snapshot);
            Mapping[0]!["boneName"]="Renamed without updating model";
            File.WriteAllText(Companion,Description.ToJsonString());
            var Failure=await Assert.ThrowsAsync<InvalidDataException>(()=>Workspace.ImportAssetAsync(Game,Source,default));
            Assert.Contains("Hips",Failure.Message);
            Assert.Equal(Before,File.ReadAllBytes(Snapshot));
            var Output=Path.Combine(Root,"unity-avatar.vrm");
            Workspace.ExportVrmAvatar(Game,Catalog,Whole,Output,new("Custom","Author"));
            var Vrm=ReadGlbJson(Output);
            Assert.Equal((int)HumanoidBone.Hips,(int?)Vrm["extensions"]?["VRMC_vrm"]?["humanoid"]?["humanBones"]?["hips"]?["node"]);
            Assert.Null(Vrm["extras"]?[HumanoidBones.UnityGltfExtras]);
        }finally{Directory.Delete(Root,true);}
    }
    private static JsonObject ReadGlbJson(string PathName){
        var Data=File.ReadAllBytes(PathName);
        return JsonNode.Parse(Data.AsSpan(20,BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(12,4))))!.AsObject();
    }
    private static JsonObject Avatar(){
        var Nodes=new JsonArray();
        foreach(var Role in Enum.GetValues<HumanoidBone>()){Nodes.Add((JsonNode?)new JsonObject{["name"]=JsonNamingPolicy.CamelCase.ConvertName(Role.ToString())});}
        var Joints=new JsonArray();
        foreach(var Role in HumanoidBones.Required){Joints.Add((int)Role);}
        Node(HumanoidBone.Hips,null,0,1,0);
        Node(HumanoidBone.Spine,HumanoidBone.Hips,0,.4f,0);
        Node(HumanoidBone.Head,HumanoidBone.Spine,0,.4f,0);
        Limb(1,HumanoidBone.LeftUpperArm,HumanoidBone.LeftLowerArm,HumanoidBone.LeftHand,
            HumanoidBone.LeftUpperLeg,HumanoidBone.LeftLowerLeg,HumanoidBone.LeftFoot);
        Limb(-1,HumanoidBone.RightUpperArm,HumanoidBone.RightLowerArm,HumanoidBone.RightHand,
            HumanoidBone.RightUpperLeg,HumanoidBone.RightLowerLeg,HumanoidBone.RightFoot);
        for(int Mesh=0;Mesh<2;Mesh++){Nodes.Add((JsonNode?)new JsonObject{["name"]="Piece "+Mesh,["mesh"]=Mesh,["skin"]=0});}
        var Model=JsonNode.Parse("""
            {"asset":{"version":"2.0"},"scene":0,
            "meshes":[{"name":"body","primitives":[{"attributes":{"POSITION":0,"JOINTS_0":1,"WEIGHTS_0":2}}]},
                       {"name":"armour","primitives":[{"attributes":{"POSITION":0,"JOINTS_0":1,"WEIGHTS_0":2}}]}],
            "animations":[{"name":"Direction","channels":[{"sampler":0,"target":{"node":0,"path":"translation"}}],"samplers":[{"input":3,"output":0}]}],
            "bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":12},
                           {"buffer":0,"byteOffset":48,"byteLength":48},{"buffer":0,"byteOffset":96,"byteLength":12}],
            "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]},
                         {"bufferView":1,"componentType":5121,"count":3,"type":"VEC4"},
                         {"bufferView":2,"componentType":5126,"count":3,"type":"VEC4"},
                         {"bufferView":3,"componentType":5126,"count":3,"type":"SCALAR","min":[0],"max":[2]}]}
            """)!.AsObject();
        var Data=new byte[108];
        foreach(int Offset in new[]{12,28,48,64,80,100}){BinaryPrimitives.WriteSingleLittleEndian(Data.AsSpan(Offset),1f);}
        BinaryPrimitives.WriteSingleLittleEndian(Data.AsSpan(104),2f);
        Model["buffers"]=new JsonArray(new JsonObject{["byteLength"]=Data.Length,["uri"]="data:application/octet-stream;base64,"+Convert.ToBase64String(Data)});
        Model["nodes"]=Nodes;
        Model["skins"]=new JsonArray(new JsonObject{["joints"]=Joints,["skeleton"]=0});
        Model["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray(0,Nodes.Count-2,Nodes.Count-1)});
        return Model;
        void Node(HumanoidBone Role,HumanoidBone?Parent,float X,float Y,float Z){
            Nodes[(int)Role]!["translation"]=new JsonArray(X,Y,Z);
            if(Parent is{}Value){((Nodes[(int)Value]!["children"]??=new JsonArray()).AsArray()).Add((int)Role);}
        }
        void Limb(float Side,HumanoidBone UpperArm,HumanoidBone LowerArm,HumanoidBone Hand,HumanoidBone UpperLeg,HumanoidBone LowerLeg,HumanoidBone Foot){
            Node(UpperArm,HumanoidBone.Spine,Side*.23f,.28f,0);
            Node(LowerArm,UpperArm,Side*.3f,0,0);
            Node(Hand,LowerArm,Side*.25f,0,0);
            Node(UpperLeg,HumanoidBone.Hips,Side*.14f,0,0);
            Node(LowerLeg,UpperLeg,0,-.5f,0);
            Node(Foot,LowerLeg,0,-.45f,0);
        }
    }
}
