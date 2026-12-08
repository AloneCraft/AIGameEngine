#if CGE_ANDROID_VULKAN_SHADERS
using System.Runtime.InteropServices;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private const uint SamplerDescriptor=0,UniformDescriptor=6,StorageDescriptor=7,SampledImageDescriptor=2;
        private sealed class DrawDescriptors(nint Device,ulong Pool,ulong[] Sets,int SceneCount):IDisposable {
            private readonly ulong[] SurfaceViews=new ulong[checked(SceneCount*SurfaceImageCount)];
            private readonly bool[] SamplerBound=new bool[SceneCount];
            internal ulong[] Sets { get; }=Sets;
            /// <summary>描画の面の素材の 4 枚の画像（<see cref="SurfaceImageBindings"/> の順）を束縛する。前と同じ画像は書き直さない。</summary>
            internal void BindSurface(int Draw,ReadOnlySpan<ulong> Views,ulong Sampler){
                ulong Set=this.Sets[Draw];
                if(!this.SamplerBound[Draw]){
                    var Image=new DescriptorImage{Sampler=Sampler};
                    var Write=new DescriptorWrite{Type=35,Set=Set,Binding=SurfaceSamplerBinding,Count=1,Kind=SamplerDescriptor,Image=&Image};
                    vkUpdateDescriptorSets(Device,1,&Write,0,0);
                    this.SamplerBound[Draw]=true;
                }
                var Bindings=SurfaceImageBindings;
                for(int I=0;I<SurfaceImageCount;I++){
                    ref ulong Previous=ref this.SurfaceViews[Draw*SurfaceImageCount+I];
                    if(Previous==Views[I]){continue;}
                    UpdateSampledImage(Device,Set,Bindings[I],Views[I]);
                    Previous=Views[I];
                }
            }
            public void Dispose()=>vkDestroyDescriptorPool(Device,Pool,0);
        }

        private static DrawDescriptors CreateDrawDescriptors(nint Device,ulong SceneLayout,ulong DisplayLayout,ulong UniformBuffer,
            uint UniformSize,int DrawCount,ulong HdrView,ulong ShadowLayout=0,ulong ShadowView=0,
            ulong VirtualUniform=0,uint VirtualSize=0,ulong VirtualAtlas=0,
            ulong LocalBuffer=0,uint LocalSize=0,ulong LocalAtlas=0){
            uint SceneCount=(uint)DrawCount;
            bool Shadows=ShadowLayout!=0;
            bool Virtual=VirtualUniform!=0;
            bool Local=LocalBuffer!=0;
            int UniformCount=checked(Shadows?DrawCount*2:DrawCount);
            var Layouts=new ulong[checked(UniformCount+1)];
            Layouts.AsSpan(0,DrawCount).Fill(SceneLayout);
            if(Shadows){Layouts.AsSpan(DrawCount,DrawCount).Fill(ShadowLayout);}
            Layouts[^1]=DisplayLayout;
            var Sets=new ulong[Layouts.Length];
            DescriptorPoolSize* Sizes=stackalloc DescriptorPoolSize[4]{
                new(){Kind=UniformDescriptor,Count=(uint)UniformCount+(Virtual?SceneCount:0)},
                new(){Kind=SampledImageDescriptor,Count=1+SceneCount*SurfaceImageCount+(Shadows?SceneCount:0)+(Virtual?SceneCount:0)+(Local?SceneCount:0)},
                new(){Kind=SamplerDescriptor,Count=SceneCount},
                new(){Kind=StorageDescriptor,Count=SceneCount}
            };
            var Info=new DescriptorPoolInfo{Type=33,MaxSets=(uint)Layouts.Length,Count=Local?4u:3u,Sizes=Sizes};
            ulong Pool=0;
            Check(vkCreateDescriptorPool(Device,&Info,0,&Pool),"vkCreateDescriptorPool");
            try{
                fixed(ulong* SetLayouts=Layouts,Output=Sets){
                    var Allocate=new DescriptorAllocate{Type=34,Pool=Pool,Count=(uint)Layouts.Length,Layouts=SetLayouts};
                    Check(vkAllocateDescriptorSets(Device,&Allocate,Output),"vkAllocateDescriptorSets");
                }
                var Buffer=new DescriptorBuffer{Buffer=UniformBuffer,Range=UniformSize};
                var Write=new DescriptorWrite{Type=35,Count=1,Kind=UniformDescriptor,Buffer=&Buffer};
                var VirtualData=new DescriptorBuffer{Buffer=VirtualUniform,Range=VirtualSize};
                var PageWrite=new DescriptorWrite{Type=35,Count=1,Kind=UniformDescriptor,Binding=3,Buffer=&VirtualData};
                var LocalData=new DescriptorBuffer{Buffer=LocalBuffer,Range=LocalSize};
                var LocalWrite=new DescriptorWrite{Type=35,Count=1,Kind=StorageDescriptor,Binding=5,Buffer=&LocalData};
                for(int I=0;I<DrawCount;I++){
                    Write.Set=Sets[I];
                    Buffer.Offset=(ulong)I*(uint)UniformStride;
                    vkUpdateDescriptorSets(Device,1,&Write,0,0);
                    if(Shadows){
                        Write.Set=Sets[DrawCount+I];
                        vkUpdateDescriptorSets(Device,1,&Write,0,0);
                        UpdateSampledImage(Device,Sets[I],2,ShadowView);
                    }
                    if(Virtual){
                        PageWrite.Set=Sets[I];
                        vkUpdateDescriptorSets(Device,1,&PageWrite,0,0);
                        UpdateSampledImage(Device,Sets[I],4,VirtualAtlas);
                    }
                    if(Local){
                        LocalWrite.Set=Sets[I];
                        vkUpdateDescriptorSets(Device,1,&LocalWrite,0,0);
                        UpdateSampledImage(Device,Sets[I],6,LocalAtlas);
                    }
                }
                UpdateDisplayDescriptor(Device,Sets[^1],HdrView);
                return new(Device,Pool,Sets,DrawCount);
            }catch{
                vkDestroyDescriptorPool(Device,Pool,0);
                throw;
            }
        }

        private static void UpdateDisplayDescriptor(nint Device,ulong Set,ulong HdrView)=>UpdateSampledImage(Device,Set,1,HdrView);

        private static void UpdateSampledImage(nint Device,ulong Set,uint Binding,ulong View){
            var Image=new DescriptorImage{View=View,Layout=ShaderReadLayout};
            var Write=new DescriptorWrite{Type=35,Set=Set,Binding=Binding,Count=1,Kind=SampledImageDescriptor,Image=&Image};
            vkUpdateDescriptorSets(Device,1,&Write,0,0);
        }

        [StructLayout(LayoutKind.Sequential)] private struct DescriptorPoolSize {
            internal uint Kind,Count;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorPoolInfo {
            internal uint Type; internal nint Next; internal uint Flags,MaxSets,Count; internal DescriptorPoolSize* Sizes;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorAllocate {
            internal uint Type; internal nint Next; internal ulong Pool; internal uint Count; internal ulong* Layouts;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorBuffer {
            internal ulong Buffer,Offset,Range;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorImage {
            internal ulong Sampler,View; internal uint Layout;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorWrite {
            internal uint Type; internal nint Next; internal ulong Set; internal uint Binding,ArrayElement,Count,Kind;
            internal DescriptorImage* Image; internal DescriptorBuffer* Buffer; internal nint TexelView;
        }
        [DllImport(Library)] private static extern int vkCreateDescriptorPool(nint Device,DescriptorPoolInfo* Info,nint Allocator,ulong* Pool);
        [DllImport(Library)] private static extern void vkDestroyDescriptorPool(nint Device,ulong Pool,nint Allocator);
        [DllImport(Library)] private static extern int vkAllocateDescriptorSets(nint Device,DescriptorAllocate* Info,ulong* Sets);
        [DllImport(Library)] private static extern void vkUpdateDescriptorSets(nint Device,uint Count,DescriptorWrite* Writes,uint CopyCount,nint Copies);
    }
}
#endif
