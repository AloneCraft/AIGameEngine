using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    internal sealed class SurfaceOutOfDateException(int Result,string Call)
        :InvalidOperationException($"{Call} returned VkResult {Result}."){
        internal int VkResult{get;}=Result;
    }

    private static unsafe partial class Vulkan {
        private const uint UndefinedLayout=0,TransferDestinationLayout=7,PresentLayout=1000001002;
        private const uint TopOfPipe=1,TransferStage=4096,BottomOfPipe=8192,TransferWrite=4096;
        private const int Suboptimal=1000001003;
        private const int NotReady=1,Timeout=2,SurfaceLost=-1000000000,OutOfDate=-1000001004;
        private const ulong AcquireTimeoutNanoseconds=2_000_000_000;

        private readonly record struct SubmitTiming(long Acquire,long Record,long Queue,long Present);

        private sealed class LiveSubmitter:IDisposable {
            private readonly nint Device,Queue,Command;
            private readonly ulong Swapchain;
            private readonly uint ImageCount;
            private readonly delegate* unmanaged<nint,ulong,ulong,ulong,ulong,uint*,int> Acquire;
            private readonly delegate* unmanaged<nint,PresentInfo*,int> Present;
            private ulong Pool,AvailableSemaphore;
            private bool PendingAcquire;
            private bool Faulted;
            internal SubmitTiming LastTiming { get; private set; }

            internal LiveSubmitter(nint Device,uint Family,ulong Swapchain,int Images){
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Images);
                this.Device=Device;
                this.Swapchain=Swapchain;
                this.ImageCount=(uint)Images;
                this.Acquire=(delegate* unmanaged<nint,ulong,ulong,ulong,ulong,uint*,int>)
                    DeviceFunction(Device,"vkAcquireNextImageKHR\0"u8);
                this.Present=(delegate* unmanaged<nint,PresentInfo*,int>)DeviceFunction(Device,"vkQueuePresentKHR\0"u8);
                vkGetDeviceQueue(Device,Family,0,out nint Queue);
                this.Queue=Queue;
                try{
                    var PoolInfo=new CreateCommandPoolInfo{Type=39,Family=Family};
                    ulong Pool=0;
                    Check(vkCreateCommandPool(Device,&PoolInfo,0,&Pool),"vkCreateCommandPool");
                    this.Pool=Pool;
                    var Allocate=new AllocateCommandBufferInfo{Type=40,Pool=Pool,Count=1};
                    nint Command=0;
                    Check(vkAllocateCommandBuffers(Device,&Allocate,&Command),"vkAllocateCommandBuffers");
                    this.Command=Command;
                    var SemaphoreInfo=new CreateSemaphoreInfo{Type=9};
                    ulong Available=0;
                    Check(vkCreateSemaphore(Device,&SemaphoreInfo,0,&Available),"vkCreateSemaphore");
                    this.AvailableSemaphore=Available;
                }catch{
                    this.Dispose();
                    throw;
                }
            }

            internal uint Submit(Action<nint,uint> Record){
                ObjectDisposedException.ThrowIf(this.Pool==0,this);
                if(this.Faulted){throw new InvalidOperationException("The Vulkan frame submitter must be recreated after a frame failure.");}
                ArgumentNullException.ThrowIfNull(Record);
                ulong Swapchain=this.Swapchain;
                uint Index=0;
                long Started=Stopwatch.GetTimestamp();
                int Acquired=this.Acquire(this.Device,Swapchain,AcquireTimeoutNanoseconds,this.AvailableSemaphore,0,&Index);
                long AfterAcquire=Stopwatch.GetTimestamp();
                // 取得しなかった場合、セマフォは未シグナルのままで次回に使える。
                if(Acquired is Timeout or NotReady){throw new TimeoutException("Vulkan swapchain image acquisition timed out.");}
                try{
                    CheckLiveSurface(Acquired,"vkAcquireNextImageKHR");
                    this.PendingAcquire=true;
                    if(Index>=this.ImageCount){throw new InvalidOperationException("Vulkan returned an invalid swapchain image index.");}

                    Check(vkResetCommandPool(this.Device,this.Pool,0),"vkResetCommandPool");
                    nint Command=this.Command;
                    var Begin=new BeginCommandBufferInfo{Type=42,Flags=1};
                    Check(vkBeginCommandBuffer(Command,&Begin),"vkBeginCommandBuffer");
                    Record(Command,Index);
                    Check(vkEndCommandBuffer(Command),"vkEndCommandBuffer");

                    long AfterRecord=Stopwatch.GetTimestamp();
                    this.SubmitAcquired(&Command,1);
                    long AfterQueue=Stopwatch.GetTimestamp();
                    // 次のフレームの CPU 更新と HDR・深度の再利用は、この描画の完了後に行う。
                    // 描画完了後に表示を要求するため、表示エンジン所有の待機セマフォは不要。
                    var Output=new PresentInfo{Type=1000001001,SwapchainCount=1,Swapchains=&Swapchain,Indices=&Index};
                    CheckLiveSurface(this.Present(this.Queue,&Output),"vkQueuePresentKHR");
                    this.LastTiming=new(AfterAcquire-Started,AfterRecord-AfterAcquire,AfterQueue-AfterRecord,
                        Stopwatch.GetTimestamp()-AfterQueue);
                    return Index;
                }catch{
                    this.Faulted=true;
                    throw;
                }
            }

            private void SubmitAcquired(nint* Commands,uint Count){
                const uint ColorOutputStage=0x400;
                ulong Available=this.AvailableSemaphore;
                uint WaitStage=ColorOutputStage;
                var Work=new SubmitInfo{Type=4,WaitCount=1,Waits=(nint)(&Available),WaitStages=(nint)(&WaitStage),
                    CommandCount=Count,Commands=Commands};
                Check(vkQueueSubmit(this.Queue,1,&Work,0),"vkQueueSubmit");
                this.PendingAcquire=false;
                Check(vkQueueWaitIdle(this.Queue),"vkQueueWaitIdle");
            }

            private static void CheckLiveSurface(int Status,string Call){
                if(Status is SurfaceLost or OutOfDate){throw new SurfaceOutOfDateException(Status,Call);}
                CheckPresent(Status,Call);
            }

            public void Dispose(){
                if(this.PendingAcquire){
                    try{this.SubmitAcquired(null,0);}
                    catch(InvalidOperationException){_ = vkDeviceWaitIdle(this.Device);}
                }
                if(this.AvailableSemaphore!=0){vkDestroySemaphore(this.Device,this.AvailableSemaphore,0);this.AvailableSemaphore=0;}
                if(this.Pool!=0){
                    vkDestroyCommandPool(this.Device,this.Pool,0);
                    this.Pool=0;
                }
            }
        }

        private static uint PresentClear(nint Device,uint Family,ulong Swapchain,ReadOnlySpan<ulong> Images)=>
            PresentImage(Device,Family,Swapchain,Images,RecordClear);

        private static uint PresentImage(nint Device,uint Family,ulong Swapchain,ReadOnlySpan<ulong> Images,Action<nint,uint,ulong> Record){
            var Acquire=(delegate* unmanaged<nint,ulong,ulong,ulong,ulong,uint*,int>)
                DeviceFunction(Device,"vkAcquireNextImageKHR\0"u8);
            var Present=(delegate* unmanaged<nint,PresentInfo*,int>)DeviceFunction(Device,"vkQueuePresentKHR\0"u8);
            vkGetDeviceQueue(Device,Family,0,out nint Queue);
            ulong Available=0,Pool=0;
            try{
                var Fence=new CreateFenceInfo{Type=8};
                Check(vkCreateFence(Device,&Fence,0,&Available),"vkCreateFence");
                uint Index=0;
                CheckPresent(Acquire(Device,Swapchain,AcquireTimeoutNanoseconds,0,Available,&Index),"vkAcquireNextImageKHR");
                Check(vkWaitForFences(Device,1,&Available,1,AcquireTimeoutNanoseconds),"vkWaitForFences");
                if(Index>=Images.Length){throw new InvalidOperationException("Vulkan returned an invalid swapchain image index.");}

                var CreatePool=new CreateCommandPoolInfo{Type=39,Family=Family};
                Check(vkCreateCommandPool(Device,&CreatePool,0,&Pool),"vkCreateCommandPool");
                var Allocate=new AllocateCommandBufferInfo{Type=40,Pool=Pool,Count=1};
                nint Command=0;
                Check(vkAllocateCommandBuffers(Device,&Allocate,&Command),"vkAllocateCommandBuffers");
                var Begin=new BeginCommandBufferInfo{Type=42,Flags=1};
                Check(vkBeginCommandBuffer(Command,&Begin),"vkBeginCommandBuffer");

                Record(Command,Index,Images[(int)Index]);
                Check(vkEndCommandBuffer(Command),"vkEndCommandBuffer");

                var Submit=new SubmitInfo{Type=4,CommandCount=1,Commands=&Command};
                Check(vkQueueSubmit(Queue,1,&Submit,0),"vkQueueSubmit");
                // この診断は一度だけ描画する。コマンド完了後に表示を要求する。
                Check(vkQueueWaitIdle(Queue),"vkQueueWaitIdle");
                var Output=new PresentInfo{Type=1000001001,SwapchainCount=1,Swapchains=&Swapchain,Indices=&Index};
                CheckPresent(Present(Queue,&Output),"vkQueuePresentKHR");
                return Index;
            }finally{
                if(Pool!=0){vkDestroyCommandPool(Device,Pool,0);}
                if(Available!=0){vkDestroyFence(Device,Available,0);}
            }
        }

        private static void RecordClear(nint Command,uint Index,ulong Image){
            var Range=new ImageRange{Aspect=1,LevelCount=1,LayerCount=1};
            var Barrier=new ImageMemoryBarrier{Type=45,DestinationAccess=TransferWrite,
                OldLayout=UndefinedLayout,NewLayout=TransferDestinationLayout,
                SourceFamily=uint.MaxValue,DestinationFamily=uint.MaxValue,Image=Image,Range=Range};
            vkCmdPipelineBarrier(Command,TopOfPipe,TransferStage,0,0,0,0,0,1,&Barrier);
            var Color=new ClearColor{Green=1,Alpha=1};
            vkCmdClearColorImage(Command,Image,TransferDestinationLayout,&Color,1,&Range);
            Barrier.SourceAccess=TransferWrite;
            Barrier.DestinationAccess=0;
            Barrier.OldLayout=TransferDestinationLayout;
            Barrier.NewLayout=PresentLayout;
            vkCmdPipelineBarrier(Command,TransferStage,BottomOfPipe,0,0,0,0,0,1,&Barrier);
        }

        private static void CheckPresent(int Status,string Call){
            if(Status!=Suboptimal){Check(Status,Call);}
        }

        [StructLayout(LayoutKind.Sequential)] private struct CreateFenceInfo {
            internal uint Type; internal nint Next; internal uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)] private struct CreateSemaphoreInfo {
            internal uint Type; internal nint Next; internal uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)] private struct CreateCommandPoolInfo {
            internal uint Type; internal nint Next; internal uint Flags,Family;
        }
        [StructLayout(LayoutKind.Sequential)] private struct AllocateCommandBufferInfo {
            internal uint Type; internal nint Next; internal ulong Pool; internal uint Level,Count;
        }
        [StructLayout(LayoutKind.Sequential)] private struct BeginCommandBufferInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal nint Inheritance;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ImageRange {
            internal uint Aspect,BaseMip,LevelCount,BaseLayer,LayerCount;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ImageMemoryBarrier {
            internal uint Type; internal nint Next; internal uint SourceAccess,DestinationAccess,OldLayout,NewLayout,SourceFamily,DestinationFamily;
            internal ulong Image; internal ImageRange Range;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ClearColor {
            internal float Red,Green,Blue,Alpha;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SubmitInfo {
            internal uint Type; internal nint Next; internal uint WaitCount; internal nint Waits,WaitStages;
            internal uint CommandCount; internal nint* Commands; internal uint SignalCount; internal nint Signals;
        }
        [StructLayout(LayoutKind.Sequential)] private struct PresentInfo {
            internal uint Type; internal nint Next; internal uint WaitCount; internal nint Waits;
            internal uint SwapchainCount; internal ulong* Swapchains; internal uint* Indices; internal nint Results;
        }
        [DllImport(Library)] private static extern void vkGetDeviceQueue(nint Device,uint Family,uint Index,out nint Queue);
        [DllImport(Library)] private static extern int vkCreateFence(nint Device,CreateFenceInfo* Info,nint Allocator,ulong* Fence);
        [DllImport(Library)] private static extern int vkCreateSemaphore(nint Device,CreateSemaphoreInfo* Info,nint Allocator,ulong* Semaphore);
        [DllImport(Library)] private static extern void vkDestroySemaphore(nint Device,ulong Semaphore,nint Allocator);
        [DllImport(Library)] private static extern void vkDestroyFence(nint Device,ulong Fence,nint Allocator);
        [DllImport(Library)] private static extern int vkWaitForFences(nint Device,uint Count,ulong* Fences,uint WaitAll,ulong Timeout);
        [DllImport(Library)] private static extern int vkCreateCommandPool(nint Device,CreateCommandPoolInfo* Info,nint Allocator,ulong* Pool);
        [DllImport(Library)] private static extern void vkDestroyCommandPool(nint Device,ulong Pool,nint Allocator);
        [DllImport(Library)] private static extern int vkResetCommandPool(nint Device,ulong Pool,uint Flags);
        [DllImport(Library)] private static extern int vkAllocateCommandBuffers(nint Device,AllocateCommandBufferInfo* Info,nint* Buffers);
        [DllImport(Library)] private static extern int vkBeginCommandBuffer(nint Command,BeginCommandBufferInfo* Info);
        [DllImport(Library)] private static extern int vkEndCommandBuffer(nint Command);
        [DllImport(Library)] private static extern void vkCmdPipelineBarrier(nint Command,uint SourceStage,uint DestinationStage,uint Dependencies,
            uint MemoryCount,nint Memory,uint BufferCount,nint Buffers,uint ImageCount,ImageMemoryBarrier* Images);
        [DllImport(Library)] private static extern void vkCmdClearColorImage(nint Command,ulong Image,uint Layout,ClearColor* Color,uint Count,ImageRange* Ranges);
        [DllImport(Library)] private static extern int vkQueueSubmit(nint Queue,uint Count,SubmitInfo* Submits,ulong Fence);
        [DllImport(Library)] private static extern int vkQueueWaitIdle(nint Queue);
        [DllImport(Library)] private static extern int vkDeviceWaitIdle(nint Device);
    }
}
