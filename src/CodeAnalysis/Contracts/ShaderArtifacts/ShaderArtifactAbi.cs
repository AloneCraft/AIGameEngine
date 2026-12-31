using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
namespace AIGameEngine.ShaderArtifacts;
public sealed class ShaderArtifactEntryContract{
    public ShaderArtifactEntryContract(string LogicalName,string Profile,ShaderArtifactEntryStage Stage){
        this.LogicalName=LogicalName;
        this.Profile=Profile;
        this.Stage=Stage;
    }
    public string LogicalName{get;}
    public string Profile{get;}
    public ShaderArtifactEntryStage Stage{get;}
}
public static class ShaderArtifactAbi{
    private static readonly IReadOnlyList<ShaderArtifactEntryContract>StageEntries=new[]{
        new ShaderArtifactEntryContract("VSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("PSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("VSShadowMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("ShadowPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("FullscreenVS","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("PostProcessPS","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("PreviewPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("PreviewCleanPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("OverlayVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("OverlayPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("ScreenVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("ScreenPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("ObserverVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("SurfacePrepassPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("LumenCardPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("VirtualGeometryVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("VirtualGeometryShadowVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("SurfacePSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("OutlineVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("OutlinePSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("SurfaceNormalPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("SurfaceShadowVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("SurfaceShadowPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("BlendPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("VolumetricFogPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("ObjectMotionVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("ObjectMotionPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("SceneCaptureCopyPS","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("ParticleVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("ParticlePSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("ParticleMeshVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("ParticleMeshPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("GasVSMain","vs_6_0",ShaderArtifactEntryStage.Vertex),
        new ShaderArtifactEntryContract("GasPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("LiquidPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("ValuesPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
        new ShaderArtifactEntryContract("SurfaceValuesPSMain","ps_6_0",ShaderArtifactEntryStage.Pixel),
    };
    private static readonly IReadOnlyList<ShaderArtifactEntryContract>ComputeEntries=new[]{
        new ShaderArtifactEntryContract("CSMain","cs_6_0",ShaderArtifactEntryStage.Compute),
    };
    private static readonly string StageEntryList=JoinEntryNames(StageEntries);
    private static readonly string ComputeEntryList=JoinEntryNames(ComputeEntries);
    private static readonly string MaterialProgramEntryList=JoinEntryNames(MaterialProgramDocument.AllEntries);
    public static string GetHash(ShaderArtifactTargetKind Target){
        var Contract=Target switch{
            ShaderArtifactTargetKind.Stage=>
                "stage-v31:mrt1-physical-scene-distance,b0-frame2016-depth-encoding-inverse-viewport-virtual-shadow-maps16-soft-shadows,b1-draw-instance-presentation-flags-object-normal-map,space1-t0-unbounded-material-textures,t4-shadow-environment-table,t5-lights,t6-tiles,t7-spot,t8-point,t9-area-meta,t10-area-projection,t11-sky-irradiance-sh,t12-gi-irradiance,t13-gi-distance,t14-ambient-occlusion,t15-exposure-state,t16-lumen-diffuse,t17-lumen-reflection,t18-virtual-shadow,t19-virtual-pages,t20-instances84,t21-materials128-texture-indices,t22-vg-vertices48,t23-vg-indices,t24-vg-clusters16,t25-vg-visible,t26-surface-extras192,t27-blend-distance,t28-blend-scene-copy,t29-moved-objects64-particle-sprites-gas-cells,t30-program-rows,t31-vertex-extras48,u0-blend-target-rov,shadow-t22-t25-vg,shadow-t21-t26-space1-surfaces,s0-anisotropic-wrap,s1-shadow,post-b0-params,screen-t0-texture,screen-b0-params:"
                +StageEntryList+":"
                +ComputeHash(StagePresentationShaderSource.SceneEncoding+StagePresentationShaderSource.Source),
            // Compute アーティファクトは共通のエントリー契約と対数エンコード契約から ABI ハッシュを算出する。
            ShaderArtifactTargetKind.Compute=>"compute-v3:"+ComputeEntryList+":"+ComputeHash(StagePresentationShaderSource.SceneEncoding),
            // 材質の計算は Stage のシェーダーの続きなので、Stage の決まりが変わったら翻訳し直す。
            ShaderArtifactTargetKind.MaterialProgram=>"material-program-v2:"+MaterialProgramEntryList+":"+GetHash(ShaderArtifactTargetKind.Stage)+ComputeHash(MaterialProgramShaderSource.Inputs+MaterialProgramShaderSource.Entries),
            ShaderArtifactTargetKind.ComputeProgram=>ComputeProgramDocument.Abi,
            _=>throw new ArgumentOutOfRangeException(nameof(Target)),
        };
        using(var Hash=SHA256.Create()){
            return BitConverter.ToString(Hash.ComputeHash(Encoding.UTF8.GetBytes(Contract))).Replace("-","");
        }
    }
    public static IReadOnlyList<ShaderArtifactEntryContract>GetEntries(ShaderArtifactTargetKind Target){
        return Target switch{
            ShaderArtifactTargetKind.Stage=>StageEntries,
            ShaderArtifactTargetKind.Compute=>ComputeEntries,
            ShaderArtifactTargetKind.MaterialProgram=>MaterialProgramDocument.AllEntries,
            _=>throw new ArgumentOutOfRangeException(nameof(Target)),
        };
    }
    /// <summary>
    /// 計算シェーダーの入口。<c>//@kernel 名前</c> の行があれば書いた順の名前、無ければ <c>CSMain</c> の 1 つ。
    /// 仕事の違う計算を 1 つの入口にまとめると、軽い計算も重い計算と同じ数のレジスターを取り、遅くなる。
    /// </summary>
    public static IReadOnlyList<ShaderArtifactEntryContract>GetComputeEntries(string Source)=>
        ComputeProgramDocument.HasKernels(Source)?ComputeProgramDocument.Parse(Source).Entries():ComputeEntries;
    private static string JoinEntryNames(IReadOnlyList<ShaderArtifactEntryContract>Entries){
        var Builder=new StringBuilder();
        for(int Index=0;Index<Entries.Count;Index++){
            if(Index>0){Builder.Append(',');}
            Builder.Append(Entries[Index].LogicalName).Append(':').Append(Entries[Index].Profile).Append(':').Append(Entries[Index].Stage);
        }
        return Builder.ToString();
    }
    private static string ComputeHash(string Value){
        using(var Hash=SHA256.Create()){
            return BitConverter.ToString(Hash.ComputeHash(Encoding.UTF8.GetBytes(Value))).Replace("-","");
        }
    }
}
