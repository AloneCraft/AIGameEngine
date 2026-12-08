#if CGE_ANDROID_VULKAN_SHADERS
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private sealed record FrameDrawData(float[] Vertices,float[] SurfaceVertices,uint[] Indices,SceneUniform[] Uniforms,DrawRange[] Draws,PortableSurface?[] Surfaces);
        private readonly record struct DrawRange(uint FirstIndex,uint IndexCount,int BaseVertex);
        private readonly record struct LiveDraw(object MeshIdentity,AndroidIndexedMesh Mesh,SceneUniform Uniform,bool Visible,bool CastsShadow,int Source);

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct SceneUniform {
            internal readonly Matrix4x4 ModelToEye,NormalToEye;
            internal readonly Vector4 Lens,Albedo,TowardLight,DirectLight,AmbientLight;
            internal readonly Matrix4x4 EyeToShadow;
            internal readonly Vector4 ShadowSettings;
            internal readonly Vector4 HeightFog,HeightFogColor;
            internal readonly Vector4 SkyRight,SkyColor,SkySun,CloudLayer,CloudTrace,CloudOrigin,CloudAlbedo;
            /// <summary>x: 粗さ、y: metallic（素材の係数。画像の値を掛ける）。</summary>
            internal readonly Vector4 Material;
            /// <summary>rgb: 画面の光の単位の発光（nit に換算係数と露出を掛けた値）。発光の画像の線形の色を掛ける。</summary>
            internal readonly Vector4 Emission;

            internal SceneUniform(in Matrix4x4 ModelToEye,in Matrix4x4 NormalToEye,Vector4 Lens,Vector4 Albedo,
                Vector4 TowardLight,Vector4 DirectLight,Vector4 AmbientLight,in Matrix4x4 EyeToShadow,float ShadowBias,
                Vector4 HeightFog,Vector4 HeightFogColor,PortableFrame Frame,PortableDraw Draw){
                this.ModelToEye=ModelToEye;
                this.NormalToEye=NormalToEye;
                this.Lens=Lens;
                this.Albedo=Albedo;
                this.TowardLight=TowardLight;
                this.DirectLight=DirectLight;
                this.AmbientLight=AmbientLight;
                this.EyeToShadow=EyeToShadow;
                float 素材の有無;
                if(Draw.Surface!=null){
                    素材の有無=1;
                }else{
                    素材の有無=0;
                }
                this.ShadowSettings=new(ShadowBias,素材の有無,0,0);
                this.Material=new(Draw.Roughness,Draw.Metallic,0,0);
                this.Emission=new((Draw.Surface?.Material.EmissiveNits??Vector3.Zero)*Frame.EmissiveScale,0);
                this.HeightFog=HeightFog;
                this.HeightFogColor=HeightFogColor;
                this.SkyRight=new(Frame.WorldRight,Frame.AtmosphereAltitudeMeters*.001f);
                this.SkyColor=new(Frame.AtmosphereRadiance??Vector3.Zero,Frame.AtmosphereRadiance.HasValue?1:0);
                this.SkySun=new(Frame.AtmosphereSun*Frame.AtmosphereExposure,Frame.Atmosphere is { IsValid:true }?1:0);
                if(Frame.Clouds is { IsValid:true } Cloud){
                    this.CloudLayer=new(Cloud.LayerBottomAltitudeKm,Cloud.LayerHeightKm,Cloud.DensityPerMeter,Cloud.Coverage);
                    this.CloudTrace=new(Cloud.TracingStartMaxDistanceKm,Cloud.TracingMaxDistanceKm,Cloud.LayoutScaleKm,Cloud.StopTracingTransmittanceThreshold);
                    this.CloudOrigin=new(Cloud.CameraPositionKm-Cloud.WindOffsetKm,Cloud.PhaseG,Cloud.MultiScatteringContribution);
                    this.CloudAlbedo=new(Cloud.Albedo,Cloud.SkyLightBottomOcclusion);
                }else{
                    this.CloudLayer=this.CloudTrace=this.CloudOrigin=this.CloudAlbedo=Vector4.Zero;
                }
            }
        }

        private static FrameDrawData CreateFrameDrawData(PortableFrame Frame,uint Width,uint Height){
            const int VertexComponents=6;
            var LiveDraws=CreateLiveDraws(Frame,Width,Height);
            var Vertices=new List<float>();
            var Indices=new List<uint>();
            var Surface=new List<float>();
            var Surfaces=new PortableSurface?[LiveDraws.Length];
            var Uniforms=new SceneUniform[LiveDraws.Length];
            var Draws=new DrawRange[LiveDraws.Length];
            var MeshRanges=new Dictionary<AndroidIndexedMesh,DrawRange>(ReferenceEqualityComparer.Instance);

            for(int I=0;I<LiveDraws.Length;I++){
                var Mesh=LiveDraws[I].Mesh;
                if(!MeshRanges.TryGetValue(Mesh,out var Range)){
                    Range=new((uint)Indices.Count,(uint)MeshIndexCount(Mesh),Vertices.Count/VertexComponents);
                    Vertices.AddRange(Mesh.Vertices);
                    Surface.AddRange(new float[Mesh.Vertices.Length/VertexComponents*SurfaceVertexFloats]);
                    if(Mesh.Indices16 is { } Indices16){
                        foreach(short Index in Indices16){Indices.Add(unchecked((ushort)Index));}
                    }else if(Mesh.Indices32 is { } Indices32){
                        foreach(int Index in Indices32){Indices.Add(checked((uint)Index));}
                    }
                    MeshRanges.Add(Mesh,Range);
                }
                Draws[I]=Range;
                Uniforms[I]=LiveDraws[I].Uniform;
                var Draw=Frame.Draws[LiveDraws[I].Source];
                if(Draw.Surface is { } DrawSurface){
                    Surfaces[I]=DrawSurface.Material;
                    var Values=SurfaceVertices(DrawSurface,Draw.SkinPose?.Tangents);
                    for(int Value=0;Value<Values.Length;Value++){Surface[Range.BaseVertex*SurfaceVertexFloats+Value]=Values[Value];}
                }
            }

            return new(Vertices.ToArray(),Surface.ToArray(),Indices.ToArray(),Uniforms,Draws,Surfaces);
        }

        private static LiveDraw[] CreateLiveDraws(PortableFrame Frame,uint Width,uint Height,
            Matrix4x4 EyeToShadow=default,float ShadowBias=-1,bool IncludeLocalCasters=false){
            if(Width==0||Height==0){throw new InvalidOperationException("A Vulkan scene frame requires a nonempty extent.");}

            float LensY=1/MathF.Tan(Frame.Camera.FovYRadians/2);
            float LensX=LensY*Height/Width;
            var Lens=new Vector4(LensX,LensY,Frame.Camera.NearZ,Frame.Camera.FarZ);
            var TowardLight=new Vector4(Frame.TowardLight,Frame.WorldUp.X);
            var DirectLight=new Vector4(Frame.Sun,Frame.WorldUp.Y);
            var AmbientLight=new Vector4(Frame.Ambient,Frame.WorldUp.Z);
            var HeightFog=Vector4.Zero;
            var HeightFogColor=Vector4.Zero;
            if(Frame.Fog is { IsValid:true,DensityPerMeter:>0,MaxOpacity:>0 } Fog){
                HeightFog=new(MathF.Min(float.MaxValue,Fog.RayOriginTerms(Frame.AtmosphereAltitudeMeters)),
                    Fog.HeightFalloffPerMeter,Fog.MaxOpacity,0);
                HeightFogColor=new(Fog.InscatteringLuminance*Frame.AtmosphereExposure+
                    Frame.Ambient*Fog.SkyAtmosphereContributionScale,0);
            }
            var Draws=new LiveDraw[Frame.Draws.Length];
            int Count=0;

            for(int Source=0;Source<Frame.Draws.Length;Source++){
                var Draw=Frame.Draws[Source];
                var Mesh=Frame.Scene.AndroidGeometry(Draw);
                if(MeshIndexCount(Mesh)==0){continue;}
                bool Visible=Draw.VisibleToCamera&&!AndroidViewCull.Outside(Draw.Pose,Mesh.Bounds,LensX,LensY,Lens.Z);
                bool CastsShadow=ShadowBias>=0&&Draw.CastsShadow;
                if(!Visible&&!CastsShadow&&!(IncludeLocalCasters&&Draw.CastsShadow)){continue;}
                Draws[Count++]=new((object?)Draw.SkinPose?.MeshIdentity??Mesh,Mesh,new(Draw.Pose,CreateNormalToEye(Draw.Pose),Lens,Draw.Color,TowardLight,DirectLight,AmbientLight,
                    EyeToShadow,ShadowBias,HeightFog,HeightFogColor,Frame,Draw),Visible,CastsShadow,Source);
            }

            Array.Resize(ref Draws,Count);
            return Draws;
        }

        private static int MeshIndexCount(AndroidIndexedMesh Mesh)=>Mesh.Indices16?.Length??Mesh.Indices32?.Length??0;

        private static Matrix4x4 CreateNormalToEye(in Matrix4x4 Pose){
            var X=new Vector3(Pose.M11,Pose.M12,Pose.M13);
            var Y=new Vector3(Pose.M21,Pose.M22,Pose.M23);
            var Z=new Vector3(Pose.M31,Pose.M32,Pose.M33);
            var CrossYZ=Vector3.Cross(Y,Z);
            // GLES と同じ余因子基底を使う。正規化する法線には行列式の絶対値が不要。
            float Sign;
            if(Vector3.Dot(X,CrossYZ)<0){
                Sign=-1f;
            }else{
                Sign=1f;
            }
            var NormalX=CrossYZ*Sign;
            var NormalY=Vector3.Cross(Z,X)*Sign;
            var NormalZ=Vector3.Cross(X,Y)*Sign;
            return new(NormalX.X,NormalX.Y,NormalX.Z,0,NormalY.X,NormalY.Y,NormalY.Z,0,
                NormalZ.X,NormalZ.Y,NormalZ.Z,0,0,0,0,1);
        }
    }
}
#endif
