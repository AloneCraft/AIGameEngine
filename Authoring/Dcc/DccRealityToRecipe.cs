using System.Globalization;
using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccPhotoObservation(
    string SourceMediaPath,
    string CategoryHint,
    float WidthMeters,
    float HeightMeters,
    float DepthMeters,
    Vector3 AverageLinearColor,
    float RoughnessEstimate,
    float MetallicEstimate,
    bool SymmetricX);

public sealed record DccReconstructedAsset(DccRecipeDocument Recipe,DccMaterialRecipe Material);

public sealed record DccDoorShowcaseResult(
    DccReconstructedAsset Asset,
    DccAutoOptimizeOutput Optimized,
    DccCompiledMaterialShaders Shaders,
    string MergedBranchNodeId);

public static class DccRealityReconstructor {
    public static DccReconstructedAsset Reconstruct(DccPhotoObservation Observation,uint Seed=1u){
        ArgumentNullException.ThrowIfNull(Observation);
        var Category=Observation.CategoryHint;
        if(string.IsNullOrWhiteSpace(Category)){
            Category="Prop";
        }
        var MaterialTag=ClassifyMaterialTag(Observation);
        var SymmetricText="false";
        if(Observation.SymmetricX){
            SymmetricText="true";
        }
        var HasHandleText="false";
        if(string.Equals(Category,"Door",StringComparison.OrdinalIgnoreCase)){
            HasHandleText="true";
        }
        var Recipe=new DccRecipeDocument{
            FormatVersion=1,
            AssetId=DccElementId.FromName("RealityReconstruct",$"{Category}:{Seed}").ToString(),
            Domain=DccDomain.Geometry3D,
            RecipeType=Category,
            Seed=Seed,
            ScriptPath=$"Recipes/{Category}.cs",
            Settings=new Dictionary<string,string>(StringComparer.Ordinal){
                ["Width"]=Observation.WidthMeters.ToString("0.###",CultureInfo.InvariantCulture),
                ["Height"]=Observation.HeightMeters.ToString("0.###",CultureInfo.InvariantCulture),
                ["Depth"]=Observation.DepthMeters.ToString("0.###",CultureInfo.InvariantCulture),
                ["SymmetricX"]=SymmetricText,
                ["MaterialTag"]=MaterialTag,
                ["HasHandle"]=HasHandleText
            }
        };
        var Material=new DccMaterialRecipe{
            Name=$"{Category}_{MaterialTag}",
            PhysicsMaterialTag=MaterialTag,
            AudioMaterialTag=MaterialTag,
            Layers=[
                new DccMaterialLayer("Base",Observation.AverageLinearColor,Math.Clamp(Observation.RoughnessEstimate,0f,1f),Math.Clamp(Observation.MetallicEstimate,0f,1f),Vector3.Zero,DccMaskSource.Uniform,1f),
                new DccMaterialLayer("EdgeWear",Vector3.Clamp(Observation.AverageLinearColor*1.35f,Vector3.Zero,Vector3.One),Math.Clamp(Observation.RoughnessEstimate*0.75f,0f,1f),Math.Clamp(Observation.MetallicEstimate,0f,1f),Vector3.Zero,DccMaskSource.Curvature,0.35f)
            ]
        };
        return new DccReconstructedAsset(Recipe,Material);
    }

    public static DccSdfNode BuildSdfFromRecipe(DccRecipeDocument Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Width=float.Parse(Recipe.Settings.GetValueOrDefault("Width","1.0"),CultureInfo.InvariantCulture);
        var Height=float.Parse(Recipe.Settings.GetValueOrDefault("Height","2.0"),CultureInfo.InvariantCulture);
        var Depth=float.Parse(Recipe.Settings.GetValueOrDefault("Depth","0.08"),CultureInfo.InvariantCulture);
        var Panel=DccSdfNode.Box(new Vector3(0f,Height*0.5f,0f),new Vector3(Width*0.5f,Height*0.5f,Depth*0.5f));
        var HasHandle=string.Equals(Recipe.Settings.GetValueOrDefault("HasHandle","false"),"true",StringComparison.OrdinalIgnoreCase);
        if(!HasHandle){
            return Panel;
        }
        var Handle=DccSdfNode.Capsule(
            new Vector3(Width*0.5f-0.12f,Height*0.48f,Depth*0.5f+0.03f),
            new Vector3(Width*0.5f-0.12f,Height*0.48f+0.12f,Depth*0.5f+0.03f),
            0.025f);
        return DccSdfNode.SmoothUnion(Panel,Handle,0.015f);
    }

    public static DccDoorShowcaseResult BuildOldWoodenDoorShowcase(DccPhotoObservation Photo,uint Seed=7u){
        var Asset=Reconstruct(Photo,Seed);
        var Sdf=BuildSdfFromRecipe(Asset.Recipe);
        var Width=float.Parse(Asset.Recipe.Settings["Width"],CultureInfo.InvariantCulture);
        var Height=float.Parse(Asset.Recipe.Settings["Height"],CultureInfo.InvariantCulture);
        var Depth=float.Parse(Asset.Recipe.Settings["Depth"],CultureInfo.InvariantCulture);
        var MarginXY=0.25f;
        var HalfZ=Depth*0.5f+0.09f;
        var Hints=new DccJointAxisHint[]{
            new("LeftHinge",new Vector3(-Width*0.5f,Height*0.5f,0f),Vector3.UnitY,0f,90f)
        };
        var Optimized=DccAutoOptimizePipeline.Run(
            Sdf,
            new Vector3(-Width*0.5f-MarginXY,-MarginXY,-HalfZ),
            new Vector3(Width*0.5f+MarginXY,Height+MarginXY,HalfZ),
            MeshResolution:14,
            FieldResolution:12,
            JointHints:Hints);
        var Shaders=DccMaterialCompiler.Compile(Asset.Material);
        var History=new DccHistoryTree(new DccProjectState{
            Sections=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal){
                ["DoorShape"]=new(StringComparer.Ordinal){["Width"]=Asset.Recipe.Settings["Width"]},
                ["DoorMaterial"]=new(StringComparer.Ordinal){["Tag"]=Asset.Material.PhysicsMaterialTag}
            }
        },"InitialDoor");
        var BaseId=History.CurrentNodeId;
        var BranchWide=History.Commit("Wider Door","AI",static S=>{S.Sections["DoorShape"]["Width"]="1.2";});
        History.SwitchTo(BaseId);
        var BranchRust=History.Commit("Rusted Iron","AI",static S=>{S.Sections["DoorMaterial"]["Tag"]="Iron";});
        var MergedId=History.MergeCherryPick(
            BaseId,
            new Dictionary<string,string>(StringComparer.Ordinal){
                ["DoorShape"]=BranchWide,
                ["DoorMaterial"]=BranchRust
            },
            "Adopted Door");
        return new DccDoorShowcaseResult(Asset,Optimized,Shaders,MergedId);
    }

    private static string ClassifyMaterialTag(DccPhotoObservation Observation){
        if(Observation.MetallicEstimate>=0.5f){
            return "Metal";
        }
        if(Observation.AverageLinearColor.X>Observation.AverageLinearColor.Z*1.3f&&Observation.RoughnessEstimate>=0.5f){
            return "Wood";
        }
        return "Stone";
    }
}
