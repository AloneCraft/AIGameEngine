#if CGE_ANDROID_VULKAN_SHADERS
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private sealed class LiveGpuTiming(nint Device,ulong Pool,uint ValidBits,float Period):IDisposable {
            private const int QueryCount=4;
            private const uint TimestampQuery=2,QueryResult64=1;
            private const string Tag="AigeVulkanGpuTiming";
            private readonly ulong Mask=ValidBits==64?ulong.MaxValue:(1UL<<(int)ValidBits)-1;
            private ulong QueryPool=Pool;
            private int Frames,ReusedFrames;
            private long ReportStart;
            private float ShadowUs,SceneUs,DisplayUs;
            private bool ReportedReadFailure;

            internal static LiveGpuTiming? TryCreate(nint Physical,nint Device,uint Family){
                // VkPhysicalDeviceProperties の ABI を確認した 64 ビット環境でだけ計測する。
                if(IntPtr.Size!=8||sizeof(TimestampDeviceProperties)!=824){
                    global::Android.Util.Log.Info(Tag,"supported=false reason=properties_abi");
                    return null;
                }
                uint Count=0;
                vkGetPhysicalDeviceQueueFamilyProperties(Physical,&Count,null);
                var Families=new QueueProperties[checked((int)Count)];
                fixed(QueueProperties* Data=Families){vkGetPhysicalDeviceQueueFamilyProperties(Physical,&Count,Data);}
                uint Bits;
                if(Family<Count){
                    Bits=Families[Family].TimestampBits;
                }else{
                    Bits=0;
                }
                if(Bits is 0 or >64){
                    global::Android.Util.Log.Info(Tag,$"supported=false timestamp_valid_bits={Bits}");
                    return null;
                }
                TimestampDeviceProperties Properties=default;
                vkGetPhysicalDeviceProperties(Physical,&Properties);
                float Period=Properties.Limits.TimestampPeriod;
                if(!float.IsFinite(Period)||Period<=0){
                    global::Android.Util.Log.Info(Tag,"supported=false reason=timestamp_period");
                    return null;
                }
                var Info=new TimestampPoolCreateInfo{Type=11,QueryType=TimestampQuery,Count=QueryCount};
                ulong Pool=0;
                int Status=vkCreateQueryPool(Device,&Info,0,&Pool);
                if(Status!=0){
                    global::Android.Util.Log.Warn(Tag,$"supported=false create_query_pool_result={Status}");
                    return null;
                }
                global::Android.Util.Log.Info(Tag,FormattableString.Invariant(
                    $"supported=true timestamp_valid_bits={Bits} timestamp_period_ns={Period}"));
                return new(Device,Pool,Bits,Period);
            }

            internal void Begin(nint Command){
                vkCmdResetQueryPool(Command,this.QueryPool,0,QueryCount);
                vkCmdWriteTimestamp(Command,TopOfPipe,this.QueryPool,0);
            }

            internal void Mark(nint Command,int Index){
                if(Index is <1 or >=QueryCount){throw new ArgumentOutOfRangeException(nameof(Index));}
                vkCmdWriteTimestamp(Command,BottomOfPipe,this.QueryPool,(uint)Index);
            }

            internal void Report(bool Reused){
                ulong* Ticks=stackalloc ulong[QueryCount];
                // 送出が完了済みなので、クエリー結果の取得で GPU の追加待機はしない。
                int Status=vkGetQueryPoolResults(Device,this.QueryPool,0,QueryCount,
                    (nuint)(QueryCount*sizeof(ulong)),Ticks,sizeof(ulong),QueryResult64);
                if(Status!=0){
                    if(!this.ReportedReadFailure){
                        global::Android.Util.Log.Warn(Tag,$"query_results={Status}");
                        this.ReportedReadFailure=true;
                    }
                    return;
                }
                this.ShadowUs+=this.ElapsedMicroseconds(Ticks[0],Ticks[1]);
                this.SceneUs+=this.ElapsedMicroseconds(Ticks[1],Ticks[2]);
                this.DisplayUs+=this.ElapsedMicroseconds(Ticks[2],Ticks[3]);
                this.Frames++;
                if(Reused){this.ReusedFrames++;}

                long Now=Stopwatch.GetTimestamp();
                if(this.ReportStart==0){this.ReportStart=Now;}
                if(Now-this.ReportStart<Stopwatch.Frequency){return;}
                global::Android.Util.Log.Info(Tag,FormattableString.Invariant(
                    $"frames={this.Frames} shadow_us={this.ShadowUs/this.Frames:F1} scene_us={this.SceneUs/this.Frames:F1} display_us={this.DisplayUs/this.Frames:F1} gpu_us={(this.ShadowUs+this.SceneUs+this.DisplayUs)/this.Frames:F1} hdr_reused={this.ReusedFrames}"));
                this.ReportStart=Now;
                this.Frames=this.ReusedFrames=0;
                this.ShadowUs=this.SceneUs=this.DisplayUs=0;
            }

            private float ElapsedMicroseconds(ulong Start,ulong End)=>
                (unchecked(End-Start)&this.Mask)*(Period/1000f);

            public void Dispose(){
                if(this.QueryPool==0){return;}
                vkDestroyQueryPool(Device,this.QueryPool,0);
                this.QueryPool=0;
            }
        }

        [StructLayout(LayoutKind.Sequential)] private struct TimestampDeviceProperties {
            internal uint ApiVersion,DriverVersion,VendorId,DeviceId,DeviceType;
            internal fixed byte DeviceName[256];
            internal fixed byte PipelineCacheUuid[16];
            internal TimestampDeviceLimits Limits;
            // VkPhysicalDeviceSparseProperties は 5 個の VkBool32 から成る。
            internal fixed uint SparseProperties[5];
        }
        [StructLayout(LayoutKind.Sequential)] private struct TimestampDeviceLimits {
            // VkPhysicalDeviceLimits の連続した 32 ビット項目をまとめ、アラインメントを持つ型は個別に定義する。
            internal fixed uint ImageAndAllocationLimits[11]; // maxImageDimension1D ～ maxSamplerAllocationCount
            internal ulong BufferImageGranularity,SparseAddressSpaceSize;
            internal fixed uint PipelineAndViewportLimits[59]; // maxBoundDescriptorSets ～ viewportSubPixelBits
            internal nuint MinMemoryMapAlignment;
            internal ulong MinTexelBufferOffsetAlignment,MinUniformBufferOffsetAlignment,MinStorageBufferOffsetAlignment;
            internal fixed uint TexelAndFramebufferLimits[22]; // minTexelOffset ～ timestampComputeAndGraphics
            internal float TimestampPeriod;
            internal fixed uint ClipAndRasterizationLimits[12]; // maxClipDistances ～ standardSampleLocations
            internal ulong OptimalBufferCopyOffsetAlignment,OptimalBufferCopyRowPitchAlignment,NonCoherentAtomSize;
        }
        [StructLayout(LayoutKind.Sequential)] private struct TimestampPoolCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,QueryType,Count,PipelineStatistics;
        }

        [DllImport(Library)] private static extern void vkGetPhysicalDeviceProperties(nint Physical,TimestampDeviceProperties* Properties);
        [DllImport(Library)] private static extern int vkCreateQueryPool(nint Device,TimestampPoolCreateInfo* Info,nint Allocator,ulong* Pool);
        [DllImport(Library)] private static extern void vkDestroyQueryPool(nint Device,ulong Pool,nint Allocator);
        [DllImport(Library)] private static extern void vkCmdResetQueryPool(nint Command,ulong Pool,uint First,uint Count);
        [DllImport(Library)] private static extern void vkCmdWriteTimestamp(nint Command,uint Stage,ulong Pool,uint Query);
        [DllImport(Library)] private static extern int vkGetQueryPoolResults(nint Device,ulong Pool,uint First,uint Count,
            nuint Size,void* Results,ulong Stride,uint Flags);
    }
}
#endif
