using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;

internal static class TopDownAuthoringProbe {
    internal static void Run(WorkspaceOptions Options){
        const string Name="TopDown Review";
        const string LevelPath="Scenes/Lvl_TopDown.json";
        const string CharacterPath="Scenes/TopDownCharacter.json";
        var Workspace=Options.Open();
        Workspace.Create(Name,"TopDown");
        var Level=Workspace.Read(Name,LevelPath);
        var (Text,Id)=SceneEditing.AddFloor(Level);
        using var Position=JsonDocument.Parse("""{"R":25,"U":-0.1,"F":0}""");
        Text=SceneEditing.SetTransform(Level with{Text=Text},Id,"Position",Position.RootElement);
        var WithCollider=SceneEditing.AddBoxCollider(Level with{Text=Text},Id);
        Workspace.Save(Name,LevelPath,WithCollider,Level.Revision);
        var Saved=Workspace.Read(Name,LevelPath);
        if(SceneEditing.Inspect(Saved,Id)["components"]!.AsArray().Count!=3){
            throw new InvalidDataException("床とボックス Collider が保存されませんでした。");
        }
        Saved=VerifyHierarchyReview(Options,Workspace,Name,Saved,Id);
        VerifyInvalidSceneReview(Options,Workspace,Name,Saved,Id);
        var Character=Workspace.Read(Name,CharacterPath);
        var Player=SceneEditing.Outline(Character).First(Node=>SceneEditing.Inspect(Character,Node.Id)["components"]!.AsArray()
            .Any(C=>C?["members"]?["WalkSpeed"]!=null));
        var Settings=SceneEditing.Inspect(Character,Player.Id)["components"]!.AsArray().Single(C=>C?["members"]?["WalkSpeed"]!=null)!;
        var Type=Settings["type"]!.GetValue<string>();
        using var Review=new GameChangeReview(Options,Workspace,Name);
        var Stage=Review.Options.Open();
        var StagedCharacter=Stage.Read(Name,CharacterPath);
        using var Speed=JsonDocument.Parse("7");
        SceneEditing.SetMember(Stage,Name,CharacterPath,StagedCharacter.Revision,Player.Id,Type,"WalkSpeed",Speed.RootElement);
        if(Workspace.Read(Name,CharacterPath)!=Character){throw new InvalidDataException("レビュー前に元のファイルが変更されました。");}
        var Changes=Review.Changes();
        if(Changes.Length!=1||Changes[0].Before.Path!=CharacterPath){throw new InvalidDataException("レビュー対象が一致しません。");}
        Review.Apply(Changes);
        var Updated=Workspace.Read(Name,CharacterPath);
        if(!Updated.Text.Contains("\"WalkSpeed\": 7",StringComparison.Ordinal)){throw new InvalidDataException("承認した速度を反映できませんでした。");}
        try{ Review.Apply(Changes); }
        catch(IOException)when(Workspace.Read(Name,CharacterPath)==Updated){
            Console.WriteLine("TopDown の床・Collider の保存、移動速度の変更レビュー、競合検出に成功しました。 "+Workspace.GameDirectory(Name));
            return;
        }
        throw new InvalidDataException("古いリビジョンからの再適用を拒否できませんでした。");
    }

    private static Document VerifyHierarchyReview(WorkspaceOptions Options,GameWorkspace Workspace,string Name,Document Level,string FloorId){
        using var Review=new GameChangeReview(Options,Workspace,Name);
        var Stage=Review.Options.Open();
        var Staged=Stage.Read(Name,Level.Path);
        var Scene=JsonNode.Parse(Staged.Text)!.AsObject();
        var Root=Scene["root"]!.AsObject();
        var Children=Root["children"]!.AsArray();
        var Floor=Children.Single(Node=>(string?)Node?["id"]==FloorId)!.AsObject();
        var BeforeName=(string)Floor["name"]!;
        var ParentId=Guid.NewGuid().ToString();
        const string ParentName="Floor Group";
        const string FloorName="Review Floor";
        Children.Remove(Floor);
        Floor["name"]=FloorName;
        Children.Add(new JsonObject{["id"]=ParentId,["name"]=ParentName,["components"]=new JsonArray(),["children"]=new JsonArray(Floor)});
        Stage.Save(Name,Level.Path,Scene.ToJsonString(new JsonSerializerOptions{WriteIndented=true}),Staged.Revision);

        var Change=Review.Changes().Single();
        var Summary=ChangeDescription.Describe(Change.Before,Change.After).Split("差分 · ",StringSplitOptions.None)[0];
        if(!Summary.Contains("名前  "+BeforeName+" → "+FloorName,StringComparison.Ordinal)
            ||!Summary.Contains("親ノード  "+(string)Root["name"]!+" → "+ParentName,StringComparison.Ordinal)
            ||Workspace.Read(Name,Level.Path)!=Level){
            throw new InvalidDataException("承認前にリネームと親ノード変更を確認できませんでした。");
        }
        Review.Apply([Change]);
        var Saved=Workspace.Read(Name,Level.Path);
        var Placed=SceneEditing.Outline(Saved).Single(Node=>Node.Id==FloorId);
        if(Placed.Parent!=ParentId||Placed.Name!=FloorName||SceneEditing.Inspect(Saved,FloorId)["components"]!.AsArray().Count!=3){
            throw new InvalidDataException("同じ Entity ID に階層変更と Collider を保存できませんでした。");
        }
        Console.WriteLine("TopDown のレビューでリネームと親ノードの変更を確認し、元の Entity ID と Collider を保持して保存しました。");
        return Saved;
    }

    private static void VerifyInvalidSceneReview(WorkspaceOptions Options,GameWorkspace Workspace,string Name,Document Level,string FloorId){
        using var Review=new GameChangeReview(Options,Workspace,Name);
        var Stage=Review.Options.Open();
        var Source=Workspace.Read(Name,"Gameplay/ClickToMove.cs");
        Stage.Save(Name,Source.Path,Source.Text+"\n",Stage.Read(Name,Source.Path).Revision);
        var RootId=SceneEditing.Outline(Level)[0].Id;
        foreach(var InvalidId in new[]{RootId,""}){
            var Changed=Level.Text.Replace(FloorId,InvalidId,StringComparison.Ordinal);
            Stage.Save(Name,Level.Path,Changed,Stage.Read(Name,Level.Path).Revision);
            var Changes=Review.Changes();
            try{Review.Apply(Changes);}
            catch(InvalidDataException)when(Workspace.Read(Name,Level.Path)==Level&&Workspace.Read(Name,Source.Path)==Source){continue;}
            throw new InvalidDataException("不正な Entity ID を含む提案が元のゲームに適用されました。");
        }
        Review.Apply(Review.Changes().Where(Change=>Change.Before.Path==Source.Path).ToArray());
        if(Workspace.Read(Name,Source.Path).Text!=Source.Text+"\n"||Workspace.Read(Name,Level.Path)!=Level){
            throw new InvalidDataException("選択した有効なファイルだけを適用できませんでした。");
        }
    }
}
