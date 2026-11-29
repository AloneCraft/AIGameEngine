using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>シーンのコンポーネントのメンバーが、取り込んだ素材を参照している箇所。</summary>
public sealed record ImportedReference(string Scene,string NodeId,string NodeName,string Component,string Member,string Value);
public sealed record ImportedReferenceCandidate(string Value,string Label);
/// <summary>再取り込み後に参照先が見つからない箇所と、置き換え先の候補。<see cref="Suggested"/> は候補を1つに絞れたときだけ入る。</summary>
public sealed record ImportedReferenceIssue(ImportedReference Reference,string Problem,ImportedReferenceCandidate[] Candidates,string? Suggested);
public sealed record ImportedReferenceReplacement(ImportedReference Reference,string Value);

/// <summary>
/// 元ファイルを取り込み直した後、シーンが参照するメッシュやクリップが新しい取り込み結果に残っているかを調べる。
/// 取り込みは古い GLB を消さないため、参照は壊れずに古い内容を指し続ける。その箇所を見つけて置き換え先を示す。
/// </summary>
public static class ImportedReferenceCheck{
    private const string ImportedRoot="Assets/Imported/";

    public static ImportedReferenceIssue[] Find(IEnumerable<Document> Scenes,AssetSource Current,AssetSource? Previous){
        var Prefix=ImportedRoot+Current.Id+"/";
        var Meshes=Current.Children.Where(Child=>Child.AssetPath!=null).ToArray();
        var Valid=Meshes.Select(Child=>Child.AssetPath!).ToHashSet(StringComparer.Ordinal);
        foreach(var Mesh in Meshes){
            foreach(var Material in Current.Children.Where(Child=>Child.Kind=="マテリアル")){
                Valid.Add(Prefix+GameWorkspace.MaterialVariantFileName(Path.GetFileName(Mesh.AssetPath!),Material.Id));
            }
        }
        var Clips=Current.Children.Where(Child=>Child.Kind=="アニメーション").Select(Child=>Child.Name).ToHashSet(StringComparer.Ordinal);
        var PreviousMeshes=(Previous?.Children??[]).Where(Child=>Child.AssetPath!=null)
            .GroupBy(Child=>Child.AssetPath!,StringComparer.Ordinal).ToDictionary(Group=>Group.Key,Group=>Group.First().Name,StringComparer.Ordinal);
        var PreviousClips=(Previous?.Children??[]).Where(Child=>Child.Kind=="アニメーション").Select(Child=>Child.Name).ToHashSet(StringComparer.Ordinal);
        var Issues=new List<ImportedReferenceIssue>();
        foreach(var Reference in Scenes.SelectMany(Scene=>References(Scene,Prefix))){
            var (MeshPath,Clip)=Split(Reference.Value);
            bool? Skinned=null;
            if(Clip!=null||Reference.Component.EndsWith(".SkeletalMesh",StringComparison.Ordinal)||
                Reference.Component.EndsWith(".Locomotion",StringComparison.Ordinal)){
                Skinned=true;
            }else if(Reference.Component.EndsWith(".StaticMesh",StringComparison.Ordinal)){
                Skinned=false;
            }
            if(!Valid.Contains(MeshPath)){
                var Fits=Meshes.Where(Mesh=>Skinned==null||Mesh.HasSkin==Skinned).ToArray();
                string Value(ImportedAsset Mesh){
                    if(Clip==null){return Mesh.AssetPath!;}
                    return Mesh.AssetPath+":"+Clip;
                }
                var Added=Fits.Where(Mesh=>!PreviousMeshes.ContainsKey(Mesh.AssetPath!)).ToArray();
                var Name=PreviousMeshes.GetValueOrDefault(MeshPath)??Path.GetFileName(MeshPath);
                Issues.Add(new(Reference,$"メッシュ「{Name}」が元ファイルにありません。",
                    Fits.Select(Mesh=>new ImportedReferenceCandidate(Value(Mesh),Mesh.Kind+" · "+Mesh.Name)).ToArray(),
                    Suggest(Previous,Added.Select(Value))));
            }else if(Clip!=null&&!Clips.Contains(Clip)){
                var Added=Clips.Where(Name=>!PreviousClips.Contains(Name)).Order(StringComparer.Ordinal);
                Issues.Add(new(Reference,$"クリップ「{Clip}」が元ファイルにありません。",
                    Clips.Order(StringComparer.Ordinal).Select(Name=>new ImportedReferenceCandidate(MeshPath+":"+Name,"アニメーション · "+Name)).ToArray(),
                    Suggest(Previous,Added.Select(Name=>MeshPath+":"+Name))));
            }
        }
        return Issues.ToArray();
    }

    /// <summary>
    /// 1つのシーンの参照を置き換えた本文を返す。参照の値が検出時から変わっていれば <see cref="IOException"/> を投げる。
    /// </summary>
    public static string Replace(Document Scene,IEnumerable<ImportedReferenceReplacement> Replacements){
        var Text=Scene.Text;
        foreach(var Node in Replacements.GroupBy(Item=>Item.Reference.NodeId,StringComparer.Ordinal)){
            foreach(var Item in Node){
                if(Item.Reference.Scene!=Scene.Path){throw new ArgumentException("別のシーンの参照は置き換えられません。",nameof(Replacements));}
                if(!Item.Value.StartsWith(ImportedRoot,StringComparison.Ordinal)){
                    throw new ArgumentException("置き換え先は取り込んだ素材のパスにしてください。",nameof(Replacements));
                }
            }
            var Edits=Node.Select(Item=>new SceneMemberEdit(Item.Reference.Component,Item.Reference.Member,
                JsonValue.Create(Item.Reference.Value),JsonValue.Create(Item.Value)));
            Text=SceneEditing.EditMembers(Scene with{Text=Text},Node.Key,Edits);
        }
        return Text;
    }

    /// <summary>シーンごとに読み直して置き換え、保存した文書を返す。</summary>
    public static Document[] Apply(GameWorkspace Workspace,string Game,IEnumerable<ImportedReferenceReplacement> Replacements){
        var Saved=new List<Document>();
        foreach(var Group in Replacements.GroupBy(Item=>Item.Reference.Scene,StringComparer.Ordinal)){
            var Scene=Workspace.Read(Game,Group.Key);
            Saved.Add(Workspace.Save(Game,Group.Key,Replace(Scene,Group),Scene.Revision));
        }
        return Saved.ToArray();
    }

    private static IEnumerable<ImportedReference> References(Document Scene,string Prefix){
        if(JsonNode.Parse(Scene.Text) is not JsonObject Root||Root["root"] is not JsonObject Top){
            throw new InvalidDataException(Scene.Path+" は有効なシーンではありません。");
        }
        foreach(var (Node,_) in SceneEditing.Walk(Top)){
            var Id=(string?)Node["id"];
            if(Id==null){continue;}
            foreach(var Component in (Node["components"] as JsonArray??[]).OfType<JsonObject>()){
                if((string?)Component["type"] is not { } Type||Component["members"] is not JsonObject Members){continue;}
                foreach(var (Member,Value) in Members){
                    if(Value is JsonValue Text&&Text.TryGetValue<string>(out var PathName)&&PathName.StartsWith(Prefix,StringComparison.Ordinal)){
                        yield return new(Scene.Path,Id,(string?)Node["name"]??"",Type,Member,PathName);
                    }
                }
            }
        }
    }

    private static (string Mesh,string? Clip) Split(string Value){
        var Index=Value.IndexOf(".glb:",StringComparison.Ordinal);
        if(Index<0){return (Value,null);}
        return (Value[..(Index+4)],Value[(Index+5)..]);
    }

    /// <summary>以前の取り込みになかった候補がちょうど1つなら、改名先とみなして提案する。</summary>
    private static string? Suggest(AssetSource? Previous,IEnumerable<string> Added){
        if(Previous==null){return null;}
        var Items=Added.Take(2).ToArray();
        if(Items.Length!=1){return null;}
        return Items[0];
    }
}
