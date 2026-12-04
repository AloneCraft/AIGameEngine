using System.Runtime.InteropServices;
using System.Diagnostics;
using Android.Views;
using Java.Interop;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe:Java.Lang.Object,ISurfaceHolderCallback {
    private Vulkan.SurfaceSession? Session;
    internal SurfaceView? SceneView { get; init; }
    internal bool Continuous { get; init; }
    internal int RenderScale { get; init; }
    internal bool DirectionalShadows { get; init; }
    internal bool VirtualShadows { get; init; }
    internal bool LocalShadows { get; init; }
    internal int LocalOcclusion { get; init; }=3;
    internal bool ReuseHdr { get; init; }=true;
    internal bool MeasureGpu { get; init; }
    private int SurfaceRevision;
    private bool Active;
    private ISurfaceHolder? CurrentHolder;
    private int SurfaceWidth,SurfaceHeight;
    public void SurfaceCreated(ISurfaceHolder Holder){}
    public void SurfaceDestroyed(ISurfaceHolder Holder){
        this.CurrentHolder=null;
        if(this.Continuous){AndroidGameHost.Input.Resize(0,0);}
        this.Close();
    }

    internal void Resume(){
        this.Active=true;
        if(this.CurrentHolder!=null){this.OpenCurrentSurface();}
    }
    internal void Pause(){this.Active=false;this.Close();}
    internal void Close(){
        this.SurfaceRevision++;
        this.Session?.Dispose();
        this.Session=null;
    }

    public void SurfaceChanged(ISurfaceHolder Holder,global::Android.Graphics.Format Format,int Width,int Height){
        this.CurrentHolder=Holder;
        this.SurfaceWidth=Width;
        this.SurfaceHeight=Height;
        if(this.Continuous){AndroidGameHost.Input.Resize(Width,Height);}
        if(this.Active){this.OpenCurrentSurface();}
    }

    private void OpenCurrentSurface(){
        this.Close();
        if(this.SurfaceWidth<=0||this.SurfaceHeight<=0||this.CurrentHolder is not { Surface:{ IsValid:true } Surface } Holder){return;}
        if(this.SceneView is { } View){
            this.WaitForScene(View,Holder,this.SurfaceWidth,this.SurfaceHeight,this.SurfaceRevision,150);
            return;
        }
        this.Open(Surface,this.SurfaceWidth,this.SurfaceHeight,null);
    }

    private void WaitForScene(SurfaceView View,ISurfaceHolder Holder,int Width,int Height,int Revision,int Remaining){
        if(Revision!=this.SurfaceRevision||Holder.Surface is not { IsValid:true } Surface){return;}
        if(AndroidGameHost.LatestFrame is { Draws.Length:>0 } Frame){
            this.Open(Surface,Width,Height,Frame);
        }else if(Remaining==0||AndroidGameHost.Failure!=null){
            global::Android.Util.Log.Error("AigeVulkanProbe","api=vulkan stage=failed No game scene was published.");
        }else{
            View.PostDelayed(()=>this.WaitForScene(View,Holder,Width,Height,Revision,Remaining-1),100);
        }
    }

    private void Open(Surface Surface,int Width,int Height,PortableFrame? Frame){
        try{
            this.Session=Vulkan.Probe(Surface,Width,Height,Frame,this.Continuous,this.RenderScale,
                this.DirectionalShadows,this.VirtualShadows,this.LocalShadows,this.LocalOcclusion,this.ReuseHdr,this.MeasureGpu);
            var Result=this.Session.Result;
            if(this.Continuous){AndroidGameHost.Input.Resize(checked((int)Result.Width),checked((int)Result.Height));}
            global::Android.Util.Log.Info("AigeVulkanProbe",
                $"api=vulkan stage=presented physical_devices={Result.PhysicalDevices} queue_family={Result.QueueFamily} width={Result.Width} height={Result.Height} images={Result.Images} image_index={Result.ImageIndex}");
            if(this.Continuous&&this.SceneView is { } View){
                int Revision=this.SurfaceRevision;
                this.Session.StartContinuous(Frame,()=>View.Post(()=>{
                    if(this.Active&&this.SurfaceRevision==Revision){this.OpenCurrentSurface();}
                }));
            }
        }catch(Exception Error) when(Error is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException){
            global::Android.Util.Log.Error("AigeVulkanProbe",$"api=vulkan stage=failed {Error.Message}");
        }
    }

    private static unsafe partial class Vulkan {
        private const string Library="libvulkan.so";
        private const uint ColorAttachmentUsage=16,TransferDestinationUsage=2;
        internal readonly record struct Result(uint PhysicalDevices,uint QueueFamily,uint Width,uint Height,uint Images,uint ImageIndex);

        internal sealed class SurfaceSession(Result Result,nint Window,nint Instance,nint Device,ulong Surface,ulong Swapchain,
            delegate* unmanaged<nint,ulong,nint,void> DestroySurface,
            delegate* unmanaged<nint,ulong,nint,void> DestroySwapchain,
            Func<PortableFrame,uint>? Render,Func<bool>? HasPendingShadowPages,Action? EndLive):IDisposable {
            internal Result Result{get;}=Result;
            private bool Disposed;
            private volatile bool Stop;
            private Thread? RenderThread;

            internal void StartContinuous(PortableFrame? First,Action Reopen){
                if(Render==null){return;}
                this.RenderThread=new Thread(()=>this.Run(First,Reopen)){IsBackground=true,Name="CgeVulkanRender"};
                this.RenderThread.Start();
            }

            private void Run(PortableFrame? Previous,Action Reopen){
                long WindowStart=Stopwatch.GetTimestamp();
                int Presented=0,PoseUpdates=0;
                bool Retry=false;
                while(!this.Stop){
                    var Frame=AndroidGameHost.LatestFrame;
                    if(Frame is not { Draws.Length:>0 }||
                        ReferenceEquals(Frame,Previous)&&!Retry&&HasPendingShadowPages?.Invoke()!=true){
                        Thread.Sleep(2);
                        continue;
                    }
                    try{
                        Render!(Frame);
                    }catch(TimeoutException) when(!this.Stop){Retry=true;continue;}
                    catch(SurfaceOutOfDateException){if(!this.Stop){Reopen();}return;}
                    catch(Exception Error) when(Error is InvalidOperationException or TimeoutException){
                        global::Android.Util.Log.Error("AigeVulkanLive",$"stage=failed {Error.Message}");
                        return;
                    }
                    if(Previous?.Draws.Length==Frame.Draws.Length&&
                        Frame.Draws[^1].Pose.Translation!=Previous.Draws[^1].Pose.Translation){PoseUpdates++;}
                    Previous=Frame;
                    Retry=false;
                    Presented++;
                    long Now=Stopwatch.GetTimestamp();
                    if(Now-WindowStart>=Stopwatch.Frequency){
                        global::Android.Util.Log.Info("AigeVulkanLive",
                            $"interval_ms={(Now-WindowStart)*1000/Stopwatch.Frequency} presented={Presented} pose_updates={PoseUpdates} draws={Frame.Draws.Length}");
                        WindowStart=Now;Presented=PoseUpdates=0;
                    }
                }
            }

            public void Dispose(){
                if(this.Disposed){return;}
                this.Disposed=true;
                this.Stop=true;
                this.RenderThread?.Join();
                try{EndLive?.Invoke();}
                finally{Release(Window,Instance,Device,Surface,Swapchain,DestroySurface,DestroySwapchain);}
            }
        }

        internal static SurfaceSession Probe(Surface Surface,int Width,int Height,PortableFrame? Frame,bool Continuous,int RenderScale,
            bool DirectionalShadows,bool VirtualShadows,bool LocalShadows,int LocalOcclusion,bool ReuseHdr,bool MeasureGpu){
            var Window=ANativeWindow_fromSurface(JniEnvironment.EnvironmentPointer,Surface.PeerReference.Handle);
            if(Window==0){throw new InvalidOperationException("ANativeWindow_fromSurface returned null.");}
            nint Instance=0,Device=0;
            ulong VulkanSurface=0,Swapchain=0;
            delegate* unmanaged<nint,ulong,nint,void> DestroySurface=null,DestroySwapchain=null;
            bool OwnershipTransferred=false;
            Func<PortableFrame,uint>? Render=null;
            Func<bool>? HasPendingShadowPages=null;
            Action? EndLive=null;
            try{
                fixed(byte* SurfaceExtension="VK_KHR_surface\0"u8,AndroidExtension="VK_KHR_android_surface\0"u8,
                    SwapchainExtension="VK_KHR_swapchain\0"u8){
                    byte** InstanceExtensions=stackalloc byte*[2]{SurfaceExtension,AndroidExtension};
                    var App=new ApplicationInfo{Type=0,ApiVersion=1u<<22};
                    var InstanceInfo=new InstanceCreateInfo{Type=1,Application=&App,ExtensionCount=2,Extensions=InstanceExtensions};
                    Check(vkCreateInstance(&InstanceInfo,0,&Instance),"vkCreateInstance");
                    DestroySurface=(delegate* unmanaged<nint,ulong,nint,void>)InstanceFunction(Instance,"vkDestroySurfaceKHR\0"u8);
                    var CreateSurface=(delegate* unmanaged<nint,AndroidSurfaceInfo*,nint,ulong*,int>)InstanceFunction(Instance,"vkCreateAndroidSurfaceKHR\0"u8);
                    var SurfaceInfo=new AndroidSurfaceInfo{Type=1000008000,Window=Window};
                    Check(CreateSurface(Instance,&SurfaceInfo,0,&VulkanSurface),"vkCreateAndroidSurfaceKHR");
                    var SupportsPresent=(delegate* unmanaged<nint,uint,ulong,uint*,int>)InstanceFunction(Instance,"vkGetPhysicalDeviceSurfaceSupportKHR\0"u8);
                    var GetCapabilities=(delegate* unmanaged<nint,ulong,SurfaceCapabilities*,int>)InstanceFunction(Instance,"vkGetPhysicalDeviceSurfaceCapabilitiesKHR\0"u8);
                    var GetFormats=(delegate* unmanaged<nint,ulong,uint*,SurfaceFormat*,int>)InstanceFunction(Instance,"vkGetPhysicalDeviceSurfaceFormatsKHR\0"u8);
                    uint Count=0;
                    Check(vkEnumeratePhysicalDevices(Instance,&Count,null),"vkEnumeratePhysicalDevices");
                    var Devices=new nint[checked((int)Count)];
                    if(Count==0){throw new InvalidOperationException("No Vulkan physical devices were found.");}
                    fixed(nint* Handles=Devices){Check(vkEnumeratePhysicalDevices(Instance,&Count,Handles),"vkEnumeratePhysicalDevices");}
                    foreach(var Physical in Devices.AsSpan(0,checked((int)Count))){
                        if(!TryQueue(Physical,VulkanSurface,SupportsPresent,out uint Family)){continue;}
                        SurfaceCapabilities Capabilities=default;
                        Check(GetCapabilities(Physical,VulkanSurface,&Capabilities),"vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
                        const uint Usage=ColorAttachmentUsage|TransferDestinationUsage;
                        if((Capabilities.Usage&Usage)!=Usage||Capabilities.CompositeAlpha==0){continue;}
                        uint FormatCount=0;
                        Check(GetFormats(Physical,VulkanSurface,&FormatCount,null),"vkGetPhysicalDeviceSurfaceFormatsKHR");
                        if(FormatCount==0){continue;}
                        var Formats=new SurfaceFormat[checked((int)FormatCount)];
                        fixed(SurfaceFormat* Items=Formats){Check(GetFormats(Physical,VulkanSurface,&FormatCount,Items),"vkGetPhysicalDeviceSurfaceFormatsKHR");}
                        var Format=Formats[0];
                        // VK_FORMAT_UNDEFINED は任意の形式が選べることを表す。
#if CGE_ANDROID_VULKAN_SHADERS
                        if(Format.Format==0){Format.Format=50;}
                        foreach(var Candidate in Formats.AsSpan(0,checked((int)FormatCount))){
                            if(Candidate.Format is 43 or 50&&Candidate.ColorSpace==0){Format=Candidate;break;}
                        }
                        if(Format.Format is not (43 or 50)||Format.ColorSpace!=0){continue;}
                        VerifyAttachmentFormats(Physical);
#else
                        if(Format.Format==0){Format.Format=44;}
#endif
                        var Extent=Capabilities.Current;
                        if(Extent.Width==uint.MaxValue){
                            Extent=new(){Width=Math.Clamp((uint)Width,Capabilities.Min.Width,Capabilities.Max.Width),
                                Height=Math.Clamp((uint)Height,Capabilities.Min.Height,Capabilities.Max.Height)};
                        }
                        if(Extent.Width==0||Extent.Height==0){continue;}
                        float Priority=1;
                        var Queue=new QueueCreateInfo{Type=2,Family=Family,Count=1,Priorities=&Priority};
                        byte* Extension=SwapchainExtension;
                        var DeviceInfo=new DeviceCreateInfo{Type=3,QueueCount=1,Queues=&Queue,ExtensionCount=1,Extensions=&Extension};
                        const int ExtensionNotPresent=-7;
                        int Status=vkCreateDevice(Physical,&DeviceInfo,0,&Device);
                        if(Status==ExtensionNotPresent){Device=0;continue;}
                        Check(Status,"vkCreateDevice");
#if CGE_ANDROID_VULKAN_SHADERS
                        if(Frame==null){VerifyScenePipelines(Device,Format.Format);}
#endif
                        DestroySwapchain=(delegate* unmanaged<nint,ulong,nint,void>)DeviceFunction(Device,"vkDestroySwapchainKHR\0"u8);
                        var CreateSwapchain=(delegate* unmanaged<nint,SwapchainInfo*,nint,ulong*,int>)DeviceFunction(Device,"vkCreateSwapchainKHR\0"u8);
                        var GetImages=(delegate* unmanaged<nint,ulong,uint*,ulong*,int>)DeviceFunction(Device,"vkGetSwapchainImagesKHR\0"u8);
                        var Info=new SwapchainInfo{Type=1000001000,Surface=VulkanSurface,ImageCount=Capabilities.MinImages,
                            Format=Format.Format,ColorSpace=Format.ColorSpace,Extent=Extent,Layers=1,Usage=Usage,
                            Transform=Capabilities.Transform,CompositeAlpha=Capabilities.CompositeAlpha&unchecked(0u-Capabilities.CompositeAlpha),
                            PresentMode=2,Clipped=1};
                        Check(CreateSwapchain(Device,&Info,0,&Swapchain),"vkCreateSwapchainKHR");
                        uint Images=0;
                        Check(GetImages(Device,Swapchain,&Images,null),"vkGetSwapchainImagesKHR");
                        if(Images==0){throw new InvalidOperationException("The Vulkan swapchain has no images.");}
                        var SwapchainImages=new ulong[checked((int)Images)];
                        fixed(ulong* Handles=SwapchainImages){Check(GetImages(Device,Swapchain,&Images,Handles),"vkGetSwapchainImagesKHR");}
                        var ImageHandles=SwapchainImages.AsSpan(0,checked((int)Images));
#if CGE_ANDROID_VULKAN_SHADERS
                        uint ImageIndex;
                        if(Continuous&&Frame!=null){
                            if(DirectionalShadows){VerifyDirectionalShadowFormat(Physical);}
                            var Live=new LiveScene(Physical,Device,Family,Format.Format,Extent,Swapchain,ImageHandles,
                                RenderScale,DirectionalShadows,DirectionalShadows&&VirtualShadows,
                                DirectionalShadows&&LocalShadows,LocalOcclusion,ReuseHdr,MeasureGpu);
                            EndLive=Live.Dispose;
                            Render=Live.Draw;
                            HasPendingShadowPages=()=>Live.HasPendingShadowPages;
                            ImageIndex=Render(Frame);
                        }else{
                            ImageIndex=Frame!=null?PresentScene(Physical,Device,Family,Format.Format,Extent,Swapchain,ImageHandles,Frame)
                                :PresentClear(Device,Family,Swapchain,ImageHandles);
                        }
#else
                        uint ImageIndex=PresentClear(Device,Family,Swapchain,ImageHandles);
#endif
                        var Session=new SurfaceSession(new(Count,Family,Extent.Width,Extent.Height,Images,ImageIndex),
                            Window,Instance,Device,VulkanSurface,Swapchain,DestroySurface,DestroySwapchain,Render,HasPendingShadowPages,EndLive);
                        OwnershipTransferred=true;
                        return Session;
                    }
                    throw new InvalidOperationException("No Vulkan device can create a graphics and presentation swapchain for this surface.");
                }
            }finally{
                if(!OwnershipTransferred){
                    try{EndLive?.Invoke();}
                    finally{Release(Window,Instance,Device,VulkanSurface,Swapchain,DestroySurface,DestroySwapchain);}
                }
                GC.KeepAlive(Surface);
            }
        }

        private static void Release(nint Window,nint Instance,nint Device,ulong Surface,ulong Swapchain,
            delegate* unmanaged<nint,ulong,nint,void> DestroySurface,delegate* unmanaged<nint,ulong,nint,void> DestroySwapchain){
            if(Device!=0){_ = vkDeviceWaitIdle(Device);}
            if(Swapchain!=0){DestroySwapchain(Device,Swapchain,0);}
            if(Device!=0){vkDestroyDevice(Device,0);}
            if(Surface!=0){DestroySurface(Instance,Surface,0);}
            if(Instance!=0){vkDestroyInstance(Instance,0);}
            ANativeWindow_release(Window);
        }

        private static bool TryQueue(nint Physical,ulong Surface,delegate* unmanaged<nint,uint,ulong,uint*,int> SupportsPresent,out uint Family){
            uint Count=0;
            vkGetPhysicalDeviceQueueFamilyProperties(Physical,&Count,null);
            var Families=new QueueProperties[checked((int)Count)];
            fixed(QueueProperties* Data=Families){vkGetPhysicalDeviceQueueFamilyProperties(Physical,&Count,Data);}
            for(Family=0;Family<Count;Family++){
                if(Families[Family].Count==0||(Families[Family].Flags&1)==0){continue;}
                uint Present=0;
                Check(SupportsPresent(Physical,Family,Surface,&Present),"vkGetPhysicalDeviceSurfaceSupportKHR");
                if(Present!=0){return true;}
            }
            return false;
        }

        private static nint InstanceFunction(nint Instance,ReadOnlySpan<byte> Name){
            fixed(byte* Utf8=Name){return Require(vkGetInstanceProcAddr(Instance,Utf8),Name);}
        }
        private static nint DeviceFunction(nint Device,ReadOnlySpan<byte> Name){
            fixed(byte* Utf8=Name){return Require(vkGetDeviceProcAddr(Device,Utf8),Name);}
        }
        private static nint Require(nint Address,ReadOnlySpan<byte> Name)=>Address!=0?Address:
            throw new InvalidOperationException(System.Text.Encoding.UTF8.GetString(Name[..^1])+" is unavailable.");
        private static void Check(int Status,string Call){
            if(Status!=0){throw new InvalidOperationException($"{Call} returned VkResult {Status}.");}
        }

        [StructLayout(LayoutKind.Sequential)] private struct ApplicationInfo {
            internal uint Type; internal nint Next,Name; internal uint Version; internal nint Engine; internal uint EngineVersion,ApiVersion;
        }
        [StructLayout(LayoutKind.Sequential)] private struct InstanceCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal ApplicationInfo* Application;
            internal uint LayerCount; internal nint Layers; internal uint ExtensionCount; internal byte** Extensions;
        }
        [StructLayout(LayoutKind.Sequential)] private struct AndroidSurfaceInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal nint Window;
        }
        [StructLayout(LayoutKind.Sequential)] private struct QueueProperties {
            internal uint Flags,Count,TimestampBits,GridX,GridY,GridZ;
        }
        [StructLayout(LayoutKind.Sequential)] private struct QueueCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,Family,Count; internal float* Priorities;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DeviceCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,QueueCount; internal QueueCreateInfo* Queues;
            internal uint LayerCount; internal nint Layers; internal uint ExtensionCount; internal byte** Extensions; internal nint Features;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Extent2 {
            internal uint Width,Height;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SurfaceCapabilities {
            internal uint MinImages,MaxImages; internal Extent2 Current,Min,Max;
            internal uint MaxLayers,SupportedTransforms,Transform,CompositeAlpha,Usage;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SurfaceFormat {
            internal int Format,ColorSpace;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SwapchainInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal ulong Surface;
            internal uint ImageCount; internal int Format,ColorSpace; internal Extent2 Extent;
            internal uint Layers,Usage,Sharing,QueueCount; internal nint Queues;
            internal uint Transform,CompositeAlpha; internal int PresentMode; internal uint Clipped; internal ulong OldSwapchain;
        }
        [DllImport("libandroid.so")] private static extern nint ANativeWindow_fromSurface(nint Environment,nint Surface);
        [DllImport("libandroid.so")] private static extern void ANativeWindow_release(nint Window);
        [DllImport(Library)] private static extern int vkCreateInstance(InstanceCreateInfo* Info,nint Allocator,nint* Instance);
        [DllImport(Library)] private static extern void vkDestroyInstance(nint Instance,nint Allocator);
        [DllImport(Library)] private static extern nint vkGetInstanceProcAddr(nint Instance,byte* Name);
        [DllImport(Library)] private static extern int vkEnumeratePhysicalDevices(nint Instance,uint* Count,nint* Devices);
        [DllImport(Library)] private static extern void vkGetPhysicalDeviceQueueFamilyProperties(nint Device,uint* Count,QueueProperties* Data);
        [DllImport(Library)] private static extern int vkCreateDevice(nint Physical,DeviceCreateInfo* Info,nint Allocator,nint* Device);
        [DllImport(Library)] private static extern void vkDestroyDevice(nint Device,nint Allocator);
        [DllImport(Library)] private static extern nint vkGetDeviceProcAddr(nint Device,byte* Name);
    }
}
