using System.Text;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>見た目の保存で書いたファイル。付けない物は null。</summary>
public sealed record DccLookFiles(string Model,string? Headgear,string? Weapon,string? Cape,string? Skirt,string? Hair,string? ClothesMaterial);

public static partial class DccAssetBridge{
    private const string CharacterFolder="Assets/Characters";
    /// <summary>モデルを選ばないときに使う、見本の体。</summary>
    public const string SampleBodyPath=CharacterFolder+"/SampleBody.glb";
    private static readonly Lazy<DccRigResult> SampleRig=new(static ()=>DccRigBuilder.Build(DccSampleBody.Build(),".",DccRigRecipe.CreateDefault("SampleBody")));

    /// <summary>キャラクターのモデルを読む。<paramref name="ModelPath"/> が空なら、見本の体。</summary>
    public static DccCharacterModel ReadCharacter(string GameDirectory,string ModelPath){
        if(string.IsNullOrWhiteSpace(ModelPath)){return SampleRig.Value.Model;}
        return DccCharacterModel.Load(InsideGame(GameDirectory,ModelPath));
    }

    /// <summary>骨付けの設定と、骨付きの GLB を保存する。検証に通らなくても保存し、結果は <see cref="DccRigResult.Report"/> で返す。</summary>
    public static (DccSavedAssetResult Saved,DccRigResult Result) SaveRigAsset(string GameDirectory,DccRigRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_rig");
        var Rel=$"{CharacterFolder}/{Stem}.rig.json";
        var Model=$"{CharacterFolder}/{Stem}.glb";
        if(string.Equals(Recipe.SourceModel,Model,StringComparison.OrdinalIgnoreCase)){throw new InvalidOperationException("元のモデルと同じ名前では保存できません。別の名前にしてください。");}
        RequireOwnFile(GameDirectory,Model,Rel);
        var Result=BuildRig(GameDirectory,Recipe);
        Directory.CreateDirectory(Path.Combine(GameDirectory,CharacterFolder));
        var Full=WriteText(GameDirectory,Rel,Recipe.ToJson());
        File.WriteAllBytes(Path.Combine(GameDirectory,Model),Result.Glb);
        return (new(Rel,Full,[Model]),Result);
    }

    /// <summary>保存せずに、骨を付けた結果だけを作る。</summary>
    public static DccRigResult BuildRig(string GameDirectory,DccRigRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(string.IsNullOrWhiteSpace(Recipe.SourceModel)){return DccRigBuilder.Build(DccSampleBody.Build(),".",Recipe);}
        return DccRigBuilder.Build(InsideGame(GameDirectory,Recipe.SourceModel),Recipe);
    }

    /// <summary>動きの設定、4 つの動きが入った GLB、足音、切り替えの C# を保存する。</summary>
    /// <returns>付属は、動きの GLB、足音 3 つ、C#、キャラクターのモデルの順。</returns>
    public static DccSavedAssetResult SaveLocomotionAsset(string GameDirectory,DccLocomotionGraph Graph){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Graph);
        var Stem=SanitizeFileStem(Graph.Name,"dcc_locomotion");
        var Rel=$"Assets/Motions/{Stem}.locomotion.json";
        var Motion=$"Assets/Motions/{Stem}.glb";
        RequireOwnFile(GameDirectory,Motion,Rel);
        var Model=ReadCharacter(GameDirectory,Graph.Model);
        if(Model.Skeleton is not {} Skeleton||!DccCharacterPoser.Fits(Skeleton)){throw new InvalidOperationException("このモデルの骨には、動きを付けられません。「自動リグ」で骨を付けたモデルを選んでください。");}
        var Glb=DccMotionBaker.Bake(Skeleton,Graph);
        var ModelPath=UseCharacter(GameDirectory,Graph.Model);
        var Full=WriteText(GameDirectory,Rel,Graph.ToJson());
        File.WriteAllBytes(Path.Combine(GameDirectory,Motion),Glb);
        var Sidecars=new List<string>{Motion};
        foreach(var Ground in DccLocomotionGraph.GroundMaterials){
            var Sound=$"{AudioFolder}/Footsteps/{Ground}.wav";
            var Target=Path.Combine(GameDirectory,Sound);
            // 差し替えた足音は残す。
            if(!File.Exists(Target)){
                Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
                DccVideoFileWriter.WriteWavMono16(Target,DccLocomotionPreviewSession.SynthesizeFootstep(Ground,6.5f),DccAudioSynthEngine.DefaultSampleRate);
            }
            Sidecars.Add(Sound);
        }
        WriteSharedSource(GameDirectory,DccCharacterSource.SourcePath,DccCharacterSource.SourceCode());
        return new(Rel,Full,[..Sidecars,DccCharacterSource.SourcePath,ModelPath]);
    }

    /// <summary>見た目の設定と、衣装・布のファイル、表情の C# を保存する。</summary>
    public static DccSavedAssetResult SaveCharacterLookAsset(string GameDirectory,DccCharacterLookRecipe Recipe)=>SaveCharacterLook(GameDirectory,Recipe).Saved;

    public static (DccSavedAssetResult Saved,DccLookFiles Files) SaveCharacterLook(string GameDirectory,DccCharacterLookRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_look");
        var Rel=$"{CharacterFolder}/{Stem}.look.json";
        var Outfit=Recipe.Outfit;
        var Body=DccBodyMeasure.Of(ReadCharacter(GameDirectory,Recipe.Model));
        // 途中で断ると半端に残るので、形を全部作ってから書く。
        var Writes=new List<(string Path,Action<string> Write)>();
        var Headgear=Carried("head",Outfit.HeadgearModel,()=>DccOutfitShapes.Headgear(Outfit,Body));
        var Weapon=Carried("weapon",Outfit.WeaponModel,()=>DccOutfitShapes.Weapon(Outfit,Body));
        var Cape=Cloth("cape",Recipe.Chain("Cape"),DccOutfitShapes.Cape);
        var Skirt=Cloth("skirt",Recipe.Chain("Skirt"),DccOutfitShapes.Skirt);
        string? Hair=null;
        if(Recipe.Chain("Hair") is {} Strands){
            var Bytes=DccHairShape.Build(Strands,Body,DccOutfitShapes.HeadgearShape(Outfit)).ToBytes();
            Hair=$"{CharacterFolder}/{Stem}_hair.cgehair";
            Writes.Add((Hair,Target=>File.WriteAllBytes(Target,Bytes)));
        }
        string? Clothes=null;
        if(Recipe.ClothesMaterial.Length>0){
            if(!ReadCharacter(GameDirectory,Recipe.Model).Materials.Contains(Recipe.ClothesMaterial)){throw new InvalidOperationException($"モデルに「{Recipe.ClothesMaterial}」という材質がありません。服の材質を選び直してください。");}
            var Color=DccOutfitShapes.ReadColor(Outfit.PrimaryHex);
            Clothes=DccCharacterScene.ClothesMaterialPath(Stem);
            var Text=new JsonObject{["ColorR"]=Color.X,["ColorG"]=Color.Y,["ColorB"]=Color.Z,["Roughness"]=0.8f}.ToJsonString();
            Writes.Add((Clothes,Target=>File.WriteAllText(Target,Text+"\n",new UTF8Encoding(false))));
        }
        foreach(var (Target,_) in Writes){RequireOwnFile(GameDirectory,Target,Rel);}
        var ModelPath=UseCharacter(GameDirectory,Recipe.Model);
        var Full=WriteText(GameDirectory,Rel,Recipe.ToJson());
        foreach(var (Target,Write) in Writes){Write(Path.Combine(GameDirectory,Target));}
        WriteSharedSource(GameDirectory,DccCharacterSource.SourcePath,DccCharacterSource.SourceCode());
        return (new(Rel,Full,[..Writes.Select(static Entry=>Entry.Path),DccCharacterSource.SourcePath,ModelPath]),new(ModelPath,Headgear,Weapon,Cape,Skirt,Hair,Clothes));

        string? Carried(string Part,string Chosen,Func<IReadOnlyList<DccMeshPart>> Make){
            if(Chosen.Length>0){
                InsideGame(GameDirectory,Chosen);
                return Chosen;
            }
            var Shape=Make();
            if(Shape.Count==0){return null;}
            var Target=$"{CharacterFolder}/{Stem}_{Part}.glb";
            Writes.Add((Target,File_=>WriteGlbParts(Shape,File_)));
            return Target;
        }
        string? Cloth(string Part,DccSpringBoneChain? Chain,Func<DccSpringBoneChain,DccBodyMeasure,AIGameEngine.Rendering.ClothGarment> Make){
            if(Chain==null){return null;}
            var Bytes=Make(Chain,Body).ToBytes();
            var Target=$"{CharacterFolder}/{Stem}_{Part}.cgecloth";
            Writes.Add((Target,File_=>File.WriteAllBytes(File_,Bytes)));
            return Target;
        }
    }

    /// <summary>置くときに使うモデルの道。選んでいなければ、見本の体をゲームへ書いて使う。</summary>
    private static string UseCharacter(string GameDirectory,string ModelPath){
        if(!string.IsNullOrWhiteSpace(ModelPath)){return ModelPath.Replace('\\','/');}
        var Full=Path.Combine(GameDirectory,SampleBodyPath);
        if(!File.Exists(Full)){
            Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
            File.WriteAllBytes(Full,SampleRig.Value.Glb);
        }
        return SampleBodyPath;
    }

    private static string WriteText(string GameDirectory,string RelativePath,string Text){
        var Full=Path.Combine(GameDirectory,RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text+"\n",new UTF8Encoding(false));
        return Full;
    }

    /// <summary>ゲームの中のファイルの、本当の場所。外や、無い物は断る。</summary>
    private static string InsideGame(string GameDirectory,string RelativePath){
        var Full=Path.GetFullPath(Path.Combine(GameDirectory,RelativePath));
        if(!Full.StartsWith(Path.GetFullPath(GameDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(Full)){
            throw new InvalidOperationException($"「{RelativePath}」が、ゲームの中に見つかりません。");
        }
        return Full;
    }
}
