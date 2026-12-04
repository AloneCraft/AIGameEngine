using System.Reflection;
using System.Runtime.Loader;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Core.Spatial;
namespace AIGameEngine.Cooking;
/// <summary>モジュールを読み込むのはワーカーだけ。コントラクトの識別情報は常にワーカーの既定コンテキストから取得する。</summary>
public sealed class PluginModuleLoadContext:AssemblyLoadContext{
    private readonly AssemblyDependencyResolver Resolver;
    private static readonly IReadOnlyDictionary<string,Assembly>Shared=new[]{typeof(IAssetCooker).Assembly,typeof(AssetId).Assembly,typeof(ICoordinateConvention).Assembly}
        .ToDictionary(Assembly=>Assembly.GetName().Name!,StringComparer.Ordinal);
    public PluginModuleLoadContext(string ModulePath):base(isCollectible:true){
        this.Resolver=new AssemblyDependencyResolver(Path.GetFullPath(ModulePath));
    }
    protected override Assembly?Load(AssemblyName Name){
        if(Name.Name is{}Identity&&Shared.TryGetValue(Identity,out var Assembly)){return Assembly;}
        if(this.Resolver.ResolveAssemblyToPath(Name)is{}Path){
            return this.LoadFromAssemblyPath(Path);
        }else{
            return null;
        }
    }
    protected override IntPtr LoadUnmanagedDll(string Name){
        if(this.Resolver.ResolveUnmanagedDllToPath(Name)is{}Path){
            return this.LoadUnmanagedDllFromPath(Path);
        }else{
            return IntPtr.Zero;
        }
    }
}
