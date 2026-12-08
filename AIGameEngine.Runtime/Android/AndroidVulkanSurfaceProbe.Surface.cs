#if CGE_ANDROID_VULKAN_SHADERS
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Portable;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        /// <summary>
        /// 面の素材の画像の束縛。基本色、法線、metallic と粗さ、発光の順に 4 枚と、共通のサンプラー 1 つ（AndroidVulkanScene.hlsl）。
        /// </summary>
        private const uint BaseColorImageBinding=8,SurfaceSamplerBinding=9,NormalImageBinding=10,MetallicRoughnessImageBinding=11,EmissiveImageBinding=12;
        private const int SurfaceImageCount=4;
        /// <summary>面の素材の頂点の流れ（束縛 1）の 1 頂点の float の数。UV 2 個と接線 4 個（xyz と従法線の符号）。</summary>
        private const int SurfaceVertexFloats=6;

        /// <summary>
        /// 面の素材の頂点の流れを作る。スキニングする描画は、その姿勢で変形した接線（<paramref name="Deformed"/>）を使う。
        /// 素材のない描画は位置と法線の頂点バッファを同じ幅（6 個の float）で束縛し、シェーダーは画像を参照しない。
        /// </summary>
        private static float[] SurfaceVertices(AndroidSurface Surface,IReadOnlyList<Vector4>? Deformed){
            var Tangents=Deformed??Surface.Tangents;
            if(Surface.Uvs.Count!=Tangents.Count){throw new InvalidDataException("The UV count must match the tangent count.");}
            var Output=new float[checked(Surface.Uvs.Count*SurfaceVertexFloats)];
            for(int Vertex=0;Vertex<Surface.Uvs.Count;Vertex++){
                var Uv=Surface.Uvs[Vertex];var Tangent=Tangents[Vertex];
                int Offset=Vertex*SurfaceVertexFloats;
                Output[Offset]=Uv.X;Output[Offset+1]=Uv.Y;
                Output[Offset+2]=Tangent.X;Output[Offset+3]=Tangent.Y;Output[Offset+4]=Tangent.Z;Output[Offset+5]=Tangent.W;
            }
            return Output;
        }
        private static ReadOnlySpan<uint> SurfaceImageBindings=>[BaseColorImageBinding,NormalImageBinding,MetallicRoughnessImageBinding,EmissiveImageBinding];
        /// <summary>
        /// 面の素材の画像。内容のハッシュと色空間の組で 1 度だけ作るので、元のモデルと切断した破片が同じ画像を共有する。
        /// 基本色と発光は sRGB の形式で作り、標本を線形の値にする。法線と metallic・粗さはそのままの値の形式で作る。
        /// </summary>
        private sealed class SurfaceImages(nint Physical,nint Device):IDisposable {
            private const int UnormRgba8=37,SrgbRgba8=43,MaximumImageDimension=4096;
            private readonly Dictionary<(Hash256,bool),ImageResource> Images=[];
            private readonly List<TextureUpload> Pending=[];
            internal ulong Sampler { get; private set; }

            /// <summary>素材の 4 枚の画像の見え方を、束縛の順（<see cref="SurfaceImageBindings"/>）に返す。素材がなければ白い画像と平らな法線。</summary>
            internal ulong[] Views(PortableSurface? Surface)=>[
                this.View(Surface?.BaseColor??RenderMaterialDefaults.White,true),
                this.View(Surface?.Normal??RenderMaterialDefaults.FlatNormal,false),
                this.View(Surface?.MetallicRoughness??RenderMaterialDefaults.White,false),
                this.View(Surface?.Emissive??RenderMaterialDefaults.White,true),
            ];

            private ulong View(RenderTextureResource Texture,bool Srgb){
                if(this.Images.TryGetValue((Texture.ContentHash,Srgb),out var Existing)){return Existing.View;}
                if(this.Sampler==0){
                    var Info=new SamplerCreateInfo{Type=31,MagFilter=1,MinFilter=1,MaxLod=0};
                    ulong Handle=0;
                    Check(vkCreateSampler(Device,&Info,0,&Handle),"vkCreateSampler");
                    this.Sampler=Handle;
                }
                var Pixels=Texture.Pixels;
                int Width=Texture.Width,Height=Texture.Height;
                if(Math.Max(Width,Height)>MaximumImageDimension){
                    var Fit=Texture.PreparedMipChain?.Levels.FirstOrDefault(Level=>Math.Max(Level.Width,Level.Height)<=MaximumImageDimension);
                    if(Fit is { } Mip){
                        Width=Mip.Width;Height=Mip.Height;Pixels=Mip.Pixels;
                    }else{
                        while(Math.Max(Width,Height)>MaximumImageDimension){Width=Math.Max(1,Width/2);Height=Math.Max(1,Height/2);}
                        var Reduced=new byte[checked(Width*Height*4)];
                        for(int Y=0;Y<Height;Y++){
                            int SourceRow=Y*Texture.Height/Height*Texture.Width;
                            for(int X=0;X<Width;X++){
                                int SourceColumn=X*Texture.Width/Width;
                                Pixels.Slice((SourceRow+SourceColumn)*4,4).CopyTo(Reduced.AsSpan((Y*Width+X)*4,4));
                            }
                        }
                        Pixels=Reduced;
                    }
                }
                var Staging=CreateBuffer(Physical,Device,(ulong)Pixels.Length,Usage:1);
                ImageResource? Image=null;
                try{
                    Staging.Write(Pixels);
                    int Format;
                    if(Srgb){
                        Format=SrgbRgba8;
                    }else{
                        Format=UnormRgba8;
                    }
                    Image=CreateImage(Physical,Device,(uint)Width,(uint)Height,Format,TransferDestinationUsage|4u,ColorAspect);
                    this.Images.Add((Texture.ContentHash,Srgb),Image);
                    this.Pending.Add(new(Staging,Image.Image,(uint)Width,(uint)Height));
                    return Image.View;
                }catch{
                    Image?.Dispose();
                    Staging.Dispose();
                    throw;
                }
            }

            internal void RecordUploads(nint Command){
                const uint TransferDestinationLayout=7,FragmentStage=0x80,ShaderRead=0x20;
                foreach(var Upload in this.Pending){
                    var Barrier=new ImageMemoryBarrier{
                        Type=45,NewLayout=TransferDestinationLayout,DestinationAccess=TransferWrite,
                        SourceFamily=uint.MaxValue,DestinationFamily=uint.MaxValue,Image=Upload.Image,
                        Range=new(){Aspect=ColorAspect,LevelCount=1,LayerCount=1}
                    };
                    vkCmdPipelineBarrier(Command,TopOfPipe,TransferStage,0,0,0,0,0,1,&Barrier);
                    var Copy=new BufferImageCopy{Aspect=ColorAspect,LayerCount=1,Width=Upload.Width,Height=Upload.Height,Depth=1};
                    vkCmdCopyBufferToImage(Command,Upload.Staging.Handle,Upload.Image,TransferDestinationLayout,1,&Copy);
                    Barrier.OldLayout=TransferDestinationLayout;
                    Barrier.NewLayout=ShaderReadLayout;
                    Barrier.SourceAccess=TransferWrite;
                    Barrier.DestinationAccess=ShaderRead;
                    vkCmdPipelineBarrier(Command,TransferStage,FragmentStage,0,0,0,0,0,1,&Barrier);
                }
            }

            internal void CompleteUploads(){
                foreach(var Upload in this.Pending){Upload.Staging.Dispose();}
                this.Pending.Clear();
            }

            public void Dispose(){
                this.CompleteUploads();
                foreach(var Image in this.Images.Values){Image.Dispose();}
                this.Images.Clear();
                if(this.Sampler!=0){vkDestroySampler(Device,this.Sampler,0);this.Sampler=0;}
            }
        }

        private readonly record struct TextureUpload(BufferResource Staging,ulong Image,uint Width,uint Height);

        [StructLayout(LayoutKind.Sequential)] private struct SamplerCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,MagFilter,MinFilter,MipmapMode,AddressU,AddressV,AddressW;
            internal float LodBias; internal uint EnableAnisotropy; internal float MaxAnisotropy;
            internal uint EnableCompare,CompareOp; internal float MinLod,MaxLod;
            internal uint BorderColor,UnnormalizedCoordinates;
        }
        [DllImport(Library)] private static extern int vkCreateSampler(nint Device,SamplerCreateInfo* Info,nint Allocator,ulong* Sampler);
        [DllImport(Library)] private static extern void vkDestroySampler(nint Device,ulong Sampler,nint Allocator);
        [DllImport(Library)] private static extern void vkCmdCopyBufferToImage(nint Command,ulong Source,ulong Image,uint Layout,uint Count,BufferImageCopy* Regions);
    }
}
#endif
