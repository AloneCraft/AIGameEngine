using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.ImportedReferenceCheck;
using Workspace=AIGameEngine.Authoring.GameWorkspace;

namespace AIGameEngine.Authoring.Tests;

public sealed class ImportedReferenceCheck{
    private const string SourceId="0123456789abcdef01234567";
    private const string Prefix="Assets/Imported/"+SourceId+"/";
    private const string StaticType="CSharpGameEngine.Runtime.Windows.StaticMesh";
    private const string SkeletalType="CSharpGameEngine.Runtime.Animation.SkeletalMesh";
    private const string LocomotionType="CSharpGameEngine.Runtime.Animation.Locomotion";

    [Fact,Trait("Category","Unit")]public void Find(){
        {
            //改名で消えたメッシュを見つけ、新しく現れた同じ種類のメッシュを提案する
            var Previous=Source(Mesh("Crate","a.glb"),Mesh("Barrel","b.glb"));
            var Current=Source(Mesh("CrateRenamed","c.glb"),Mesh("Barrel","b.glb"));
            var Scene=SceneOf(("box",StaticType,"AssetPath",Prefix+"a.glb"),("barrel",StaticType,"AssetPath",Prefix+"b.glb"));
            var Issue=Assert.Single(Target.Find([Scene],Current,Previous));
            Assert.Equal("box",Issue.Reference.NodeId);
            Assert.Equal("メッシュ「Crate」が元ファイルにありません。",Issue.Problem);
            Assert.Equal(new[]{Prefix+"b.glb",Prefix+"c.glb"},Issue.Candidates.Select(Item=>Item.Value).Order());
            Assert.Equal(Prefix+"c.glb",Issue.Suggested);
        }
        {
            //残っているメッシュ、残っているメッシュのマテリアル版、別の元ファイルの参照は問題にしない
            var Material=new ImportedAsset("feedfacefeedfacefeedface","マテリアル","Wood","");
            var Current=Source(Mesh("Crate","a.glb"),Material);
            var Variant=Prefix+Workspace.AssetId("a.glb:"+Material.Id)+".glb";
            var Scene=SceneOf(("a",StaticType,"AssetPath",Prefix+"a.glb"),("v",StaticType,"AssetPath",Variant),
                ("other",StaticType,"AssetPath","Assets/Imported/ffffffffffffffffffffffff/x.glb"));
            Assert.Empty(Target.Find([Scene],Current,Current));
        }
        {
            //消えたクリップを見つけ、新しく現れたクリップを提案する
            var Previous=Source(Mesh("Hero","hero.glb",Skin:true),Clip("Run"),Clip("Idle"));
            var Current=Source(Mesh("Hero","hero.glb",Skin:true),Clip("Sprint"),Clip("Idle"));
            var Scene=SceneOf(("hero",LocomotionType,"Jog",Prefix+"hero.glb:Run"),("hero2",LocomotionType,"Idle",Prefix+"hero.glb:Idle"));
            var Issue=Assert.Single(Target.Find([Scene],Current,Previous));
            Assert.Equal("クリップ「Run」が元ファイルにありません。",Issue.Problem);
            Assert.Equal(new[]{Prefix+"hero.glb:Idle",Prefix+"hero.glb:Sprint"},Issue.Candidates.Select(Item=>Item.Value));
            Assert.Equal(Prefix+"hero.glb:Sprint",Issue.Suggested);
        }
        {
            //スケルタルメッシュの候補はスキンのあるメッシュに限り、クリップ名を引き継ぐ
            var Previous=Source(Mesh("Hero","hero.glb",Skin:true),Clip("Idle"));
            var Current=Source(Mesh("HeroV2","hero2.glb",Skin:true),Mesh("Rock","rock.glb"),Clip("Idle"));
            var Scene=SceneOf(("mesh",SkeletalType,"AssetPath",Prefix+"hero.glb"),("motion",LocomotionType,"Idle",Prefix+"hero.glb:Idle"));
            var Issues=Target.Find([Scene],Current,Previous);
            Assert.Equal(2,Issues.Length);
            Assert.Equal(new[]{Prefix+"hero2.glb"},Issues[0].Candidates.Select(Item=>Item.Value));
            Assert.Equal(new[]{Prefix+"hero2.glb:Idle"},Issues[1].Candidates.Select(Item=>Item.Value));
            Assert.Equal(Prefix+"hero2.glb:Idle",Issues[1].Suggested);
        }
        {
            //以前の取り込み結果が分からない場合と、新しい候補が複数ある場合は提案しない
            var Current=Source(Mesh("One","one.glb"),Mesh("Two","two.glb"));
            var Scene=SceneOf(("box",StaticType,"AssetPath",Prefix+"gone.glb"));
            Assert.Null(Assert.Single(Target.Find([Scene],Current,null)).Suggested);
            Assert.Null(Assert.Single(Target.Find([Scene],Current,Source())).Suggested);
        }
        {
            //シーンではない JSON は誤りとして知らせる
            var Broken=new Document("Scenes/Broken.json","{}","r1");
            Assert.Throws<InvalidDataException>(()=>Target.Find([Broken],Source(),null));
        }
    }

    [Fact,Trait("Category","Unit")]public void Replace(){
        {
            //指定した参照だけを置き換え、ほかのメンバーは残す
            var Scene=SceneOf(("box",StaticType,"AssetPath",Prefix+"a.glb"),("barrel",StaticType,"AssetPath",Prefix+"b.glb"));
            var Issue=Assert.Single(Target.Find([Scene],Source(Mesh("Crate","c.glb"),Mesh("Barrel","b.glb")),null));
            var Text=Target.Replace(Scene,[new ImportedReferenceReplacement(Issue.Reference,Prefix+"c.glb")]);
            var Root=JsonNode.Parse(Text)!["root"]!;
            Assert.Equal(Prefix+"c.glb",(string?)MemberOf(Root,"box","AssetPath"));
            Assert.Equal(Prefix+"b.glb",(string?)MemberOf(Root,"barrel","AssetPath"));
        }
        {
            //検出後に同じメンバーが編集されていれば上書きしない
            var Scene=SceneOf(("box",StaticType,"AssetPath",Prefix+"a.glb"));
            var Issue=Assert.Single(Target.Find([Scene],Source(Mesh("Crate","c.glb")),null));
            var Edited=SceneOf(("box",StaticType,"AssetPath",Prefix+"edited.glb"));
            Assert.Throws<IOException>(()=>Target.Replace(Edited,[new ImportedReferenceReplacement(Issue.Reference,Prefix+"c.glb")]));
        }
        {
            //取り込み素材以外へは置き換えない
            var Scene=SceneOf(("box",StaticType,"AssetPath",Prefix+"a.glb"));
            var Issue=Assert.Single(Target.Find([Scene],Source(Mesh("Crate","c.glb")),null));
            Assert.Throws<ArgumentException>(()=>Target.Replace(Scene,[new ImportedReferenceReplacement(Issue.Reference,Path.Combine(Path.GetTempPath(),"outside.glb"))]));
        }
    }

    private static AssetSource Source(params ImportedAsset[] Children)=>new(SourceId,Path.Combine(Path.GetTempPath(),"Art","source.blend"),Children);

    private static ImportedAsset Mesh(string Name,string File,bool Skin=false)=>
        new(Workspace.AssetId(File),"メッシュ",Name,"",Prefix+File,Skin);

    private static ImportedAsset Clip(string Name)=>new(Workspace.AssetId("clip:"+Name),"アニメーション",Name,"");

    private static Document SceneOf(params (string Id,string Type,string Member,string Value)[] Nodes){
        var Children=new JsonArray();
        foreach(var (Id,Type,Member,Value) in Nodes){
            Children.Add((JsonNode)new JsonObject{
                ["id"]=Id,["name"]=Id,["children"]=new JsonArray(),
                ["components"]=new JsonArray(new JsonObject{["type"]=Type,["members"]=new JsonObject{[Member]=Value,["Other"]=1}})
            });
        }
        var Scene=new JsonObject{["root"]=new JsonObject{["id"]="root",["children"]=Children}};
        return new Document("Scenes/Lvl_Test.json",Scene.ToJsonString(),"r1");
    }

    private static JsonNode? MemberOf(JsonNode Root,string Id,string Member){
        var Node=Root["children"]!.AsArray().Single(Item=>(string?)Item!["id"]==Id)!;
        return Node["components"]![0]!["members"]![Member];
    }
}
