using AIGameEngine.Contracts;
using AIGameEngine.Cooking;

namespace AIGameEngine.ContentCompiler.Tests;

public sealed class ImporterRegistryTests{
    private static ImporterRegistry Registry()=>new([new("Import.dll",Hash256.Compute([1]),new("cge.gltf",1,"glTF",[".glb",".gltf"],0,"engine",ImporterIsolation.Shared,ImporterDeterminism.Deterministic,default,[],[],[]),false)]);

    [Fact,Trait("Category","Unit")]public void IsValid(){
        {
            //素材の側が使う別名も、同じ取り込み部品として扱う
            Assert.True(Registry().IsValid("aige.gltf",".glb"));
        }
        {
            //知らない名前は受け付けない
            Assert.False(Registry().IsValid("aige.fbx",".glb"));
        }
    }
    [Fact,Trait("Category","Unit")]public void Resolve(){
        {
            //別名で指定しても、記録される名前は本来の名前
            Assert.Equal("cge.gltf",Registry().Resolve("aige.gltf",".glb").Descriptor.Identity);
        }
        {
            //知らない名前は、指定された名前のまま理由に出す
            Assert.Contains("aige.fbx",Assert.Throws<InvalidDataException>(()=>Registry().Resolve("aige.fbx",".glb")).Message);
        }
    }
}
