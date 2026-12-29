using System.Runtime.InteropServices;
using AIGameEngine.Runtime.Browser;
using Xunit;

namespace AIGameEngine.CodeAnalysis.Tests;

public sealed class BrowserFramePacketSpec {
    [Fact]
    public void WebGpuFrameLayout(){
        Assert.Equal(32*sizeof(float),Marshal.SizeOf<BrowserFrameHeader>());
        Assert.Equal(49*sizeof(float),Marshal.SizeOf<BrowserDrawRecord>());
        Assert.Equal(28*sizeof(float),(int)Marshal.OffsetOf<BrowserFrameHeader>(nameof(BrowserFrameHeader.OrthographicSize)));
        Assert.Equal(21*sizeof(float),(int)Marshal.OffsetOf<BrowserDrawRecord>(nameof(BrowserDrawRecord.GridPose)));
        Assert.Equal(48*sizeof(float),(int)Marshal.OffsetOf<BrowserDrawRecord>(nameof(BrowserDrawRecord.CastsShadow)));
    }
}
