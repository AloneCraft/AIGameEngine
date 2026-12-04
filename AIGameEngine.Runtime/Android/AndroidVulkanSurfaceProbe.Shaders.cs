#if CGE_ANDROID_VULKAN_SHADERS
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private static ulong LoadShaderModule(nint Device,string Entry,string? ResourceName=null){
            var Assembly=typeof(AndroidVulkanSurfaceProbe).Assembly;
            var Name=$"AIGameEngine.Vulkan.{ResourceName??Entry}.spv";
            using var Resource=Assembly.GetManifestResourceStream(Name)
                ??throw new InvalidOperationException($"SPIR-V resource {Name} is missing.");
            var Bytes=new byte[checked((int)Resource.Length)];
            Resource.ReadExactly(Bytes);
            if(Bytes.Length<20||Bytes.Length%4!=0||MemoryMarshal.Read<uint>(Bytes)!=0x07230203){
                throw new InvalidOperationException($"Invalid SPIR-V resource {Name}.");
            }
            fixed(byte* Code=Bytes){
                var Info=new ShaderModuleCreateInfo{Type=16,CodeSize=(nuint)Bytes.Length,Code=(uint*)Code};
                ulong Module=0;
                Check(vkCreateShaderModule(Device,&Info,0,&Module),"vkCreateShaderModule "+Entry);
                global::Android.Util.Log.Info("AigeVulkanShader",$"entry={Entry} bytes={Bytes.Length} created=true");
                return Module;
            }
        }

        [StructLayout(LayoutKind.Sequential)] private struct ShaderModuleCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal nuint CodeSize; internal uint* Code;
        }
        [DllImport(Library)] private static extern int vkCreateShaderModule(nint Device,ShaderModuleCreateInfo* Info,nint Allocator,ulong* Module);
        [DllImport(Library)] private static extern void vkDestroyShaderModule(nint Device,ulong Module,nint Allocator);
    }
}
#endif
