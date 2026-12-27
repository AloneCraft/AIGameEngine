using System.Numerics;
using System.Text.Json;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Windows;
namespace VrmProbe;
/// <summary>
/// ゲームのビルドが焼いた VRM を実行時の読み込みで開き、向き、表情の名前、人型の骨、材質の見せ方が届いていることを数える。
/// 見本は tests/取り込みのテスト の VrmSample が作る。
/// </summary>
internal static class Probe {
    private static int Main(string[] Arguments){
        Dictionary<string,object>Values=[];
        foreach(var (Key,Model) in (ReadOnlySpan<(string,string)>)[("modern","Assets/Avatar.vrm"),("legacy","Assets/Legacy.vrm")]){
            var Bundle=SkeletalAssetCache.Asset(Model);
            var Skeleton=SkeletalAssetCache.Skeleton(Model);
            List<StageMeshCreateInfo>Meshes=[];
            List<StageMaterialCreateInfo>Materials=[];
            var (Placements,_)=StageModelAssets.AppendSkeletal(Bundle,Meshes,Materials);
            Vector3[]Points=[..Placements.SelectMany(Placement=>Meshes[Placement.MeshIndex].Positions.Select(Point=>Vector3.Transform(Point,Placement.LocalTransform)))];
            var Morphs=Meshes.SelectMany(static Mesh=>(IEnumerable<StageMorphTarget>)(Mesh.Morphs??[])).Select(static Morph=>Morph.Name).ToHashSet(StringComparer.Ordinal);
            var Surfaces=Materials.Select(static Material=>Material.Surface).OfType<StageSurface>().ToArray();
            var Bones=Bundle.Model.Avatars.Length>0?Bundle.Model.Avatars[0].Bones.Length:0;
            Values[Key+"Joints"]=Skeleton.JointCount;
            Values[Key+"HumanBones"]=Bones;
            Values[Key+"Expressions"]=new[]{ "happy","aa","eyeClose" }.Count(Morphs.Contains);
            // 顔の鼻先（高さ 1.65m）は前（+Z）、左手の先（高さ 1.2m）は左（-X）にある。
            Values[Key+"NoseForward"]=Points.Count(static Point=>Vector3.Distance(Point,new(0f,1.65f,0.1f))<0.001f);
            Values[Key+"LeftHand"]=Points.Count(static Point=>Vector3.Distance(Point,new(-0.5f,1.2f,0f))<0.001f);
            Values[Key+"Masked"]=Surfaces.Count(static Surface=>Surface.Blend==StageSurfaceBlend.Masked);
            Values[Key+"Translucent"]=Surfaces.Count(static Surface=>Surface.Blend==StageSurfaceBlend.Translucent);
            Values[Key+"TwoSided"]=Surfaces.Count(static Surface=>Surface.TwoSided);
            Values[Key+"Toon"]=Surfaces.Count(static Surface=>Surface.Toon is not null);
            Values[Key+"Outline"]=Surfaces.Count(static Surface=>Surface.Outline is{ WidthMeters:>0.0019f and<0.0021f });
        }
        var Json=JsonSerializer.Serialize(Values);
        Console.WriteLine(Json);
        if(Arguments.Length>0){ File.WriteAllText(Arguments[^1],$"{{\"measures\":{Json}}}"); }
        return 0;
    }
}
