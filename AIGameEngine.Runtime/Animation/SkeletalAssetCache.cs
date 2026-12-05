using AIGameEngine.Engine.Content.Models;
namespace AIGameEngine.Runtime.Animation;
/// <summary>描画と姿勢評価で同じ保存済みモデル・スキン対応表を共有する。</summary>
public static class SkeletalAssetCache{
    private static readonly Lock Gate=new();
    private static readonly Dictionary<string,ModelAssetBundle>Assets=new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,Skeleton>Skeletons=new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string Path,string?Selector,Skeleton Skeleton),AnimationClip>Clips=[];
    private static string CacheKey(string FullPath)=>Path.GetFullPath(AIGameEngine.Entities.ContentRoot.ModelDirectory)+"|"+FullPath;
    public static string ResolvePath(string AssetPath)=>AIGameEngine.Entities.ContentRoot.Resolve(AssetPath);
    public static void Clear(){
        lock(Gate){foreach(var Bundle in Assets.Values){Bundle.Dispose();}Assets.Clear();Skeletons.Clear();Clips.Clear();}
    }
    internal static TResult?UseLoadedAsset<TResult>(string FullPath,Func<ModelAssetBundle,TResult>Use)where TResult:class{
        var Key=CacheKey(FullPath);
        lock(Gate){if(Assets.TryGetValue(Key,out var Cached)){
            return Use(Cached);
        }else{
            return null;
        }}
    }
    public static ModelAssetBundle Asset(string AssetPath){
        var FullPath=ResolvePath(AssetPath);
        var Key=CacheKey(FullPath);
        lock(Gate){
            if(Assets.TryGetValue(Key,out var Cached)){return Cached;}
            var Root=AIGameEngine.Entities.ContentRoot.Directory;
            var SourceUri=Path.GetRelativePath(Root,FullPath).Replace('\\','/');
            var Bundle=OpenBundle(SourceUri);
            if(Bundle.Model.Skins.Length!=1){Bundle.Dispose();throw new InvalidDataException("A skeletal model must contain exactly one normalized skin.");}
            Assets.Add(Key,Bundle);return Bundle;
        }
    }
    public static Skeleton Skeleton(string AssetPath){
        var FullPath=ResolvePath(AssetPath);var Key=CacheKey(FullPath);var Bundle=Asset(AssetPath);
        lock(Gate){
            if(!Skeletons.TryGetValue(Key,out var Cached)){
                var Skin=Bundle.Model.Skins[0];
                var Avatar=Bundle.Model.Avatars.FirstOrDefault(Value=>Value.SkeletonIndex==Skin.SkeletonIndex);
                Cached=Animation.Skeleton.FromModel(Bundle.Skeletons[Skin.SkeletonIndex],Skin,Avatar);
                Skeletons.Add(Key,Cached);
            }
            return Cached;
        }
    }
    public static AnimationClip Clip(string AssetPath,Skeleton Skeleton){
        var Separator=AssetPath.LastIndexOf(':');
        var HasSelector=Separator>1&&Separator>AssetPath.LastIndexOfAny(['\\','/']);
        string Source;
        if(HasSelector){
            Source=AssetPath[..Separator];
        }else{
            Source=AssetPath;
        }string?Selector;
        if(HasSelector){
            Selector=AssetPath[(Separator+1)..];
        }else{
            Selector=null;
        }
        var FullPath=ResolvePath(Source);
        var Key=CacheKey(FullPath);
        lock(Gate){
            if(Clips.TryGetValue((Key,Selector,Skeleton),out var Cached)){return Cached;}
            var Root=AIGameEngine.Entities.ContentRoot.Directory;
            var SourceUri=Path.GetRelativePath(Root,FullPath).Replace('\\','/');
            using var Bundle=OpenBundle(SourceUri);
            ModelAnimationClipData?Data;
            if(Selector is null){
                Data=Bundle.Clips.FirstOrDefault();
            }else{
                Data=Bundle.Clips.SingleOrDefault(Value=>Value.Name==Selector);
            }
            if(Data is null){throw new InvalidDataException("The saved animation model has no selected clip.");}
            AnimationClip Bound;
            if(Skeletons.TryGetValue(Key,out var SameAsset)&&ReferenceEquals(SameAsset,Skeleton)){
                Bound=AnimationClip.Bind(Data,Skeleton);
            }else{
                Bound=BindClip(Data,Bundle,Skeleton);
            }
            if(Bound.BoundTrackCount==0){throw new InvalidDataException("The saved animation clip animates none of the skeleton joints.");}
            Clips.Add((Key,Selector,Skeleton),Bound);return Bound;
        }
    }
    internal static AnimationClip BindClip(ModelAnimationClipData Data,ModelAssetBundle Bundle,Skeleton Target){
        if(Target.Humanoid is{}TargetRoles&&Animation.Skeleton.MotionSource(Bundle)is{Humanoid:{}SourceRoles}Source){
            bool SameNames=TargetRoles.All(Pair=>SourceRoles.TryGetValue(Pair.Key,out int Joint)&&
                Target.JointNames[Pair.Value]==Source.JointNames[Joint]);
            if(!SameNames||Source.HasExplicitHumanoid||Target.HasExplicitHumanoid){return AnimationClip.BindHumanoid(Data,Source,Target);}
        }
        return AnimationClip.Bind(Data,Target);
    }
    private static ModelAssetBundle OpenBundle(string SourceUri){
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        return global::AIGameEngine.Runtime.Portable.PortableScene.OpenModelBundle(SourceUri).GetAwaiter().GetResult();
#else
        return ModelAssetBundle.OpenAsync(AIGameEngine.Entities.ContentRoot.ModelDirectory,SourceUri).GetAwaiter().GetResult();
#endif
    }
}
