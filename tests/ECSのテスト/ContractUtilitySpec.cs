using AIGameEngine.Contracts;
using Xunit;

namespace AIGameEngine.ECSのテスト;

public sealed class ContractUtilitySpec{
    [Fact]
    public void FatalErrorsPassThroughRecoveryFilters(){
        Assert.True(ExceptionGuard.IsFatal(new OutOfMemoryException()));
        Assert.True(ExceptionGuard.IsFatal(new AccessViolationException()));
        Assert.False(ExceptionGuard.IsFatal(new InvalidDataException()));
    }
    [Fact]
    public void FnvKnownVector(){
        var Value=Fnv1aHash64.OffsetBasis;
        foreach(var B in "hello"u8){ Value=Fnv1aHash64.AddByte(Value,B); }
        Assert.Equal(0xa430d84680aabd0bUL,Value);
    }
}
