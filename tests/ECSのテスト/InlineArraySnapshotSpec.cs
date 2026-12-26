using System.Runtime.CompilerServices;
using CSharpGameEngine.Entities;
using Xunit;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>実行時に型を調べる保存も、固定長の並びの中身を黙って落とさないか。</summary>
public sealed class InlineArraySnapshotSpec {
    [InlineArray(4)]
    public struct Cells {
        private long First;
    }
    public struct Part {
        public int Count;
        public Cells Values;
    }
    [Fact,Trait("Category","Unit")]public void InlineArraysAreRefused(){
        var Failure=Assert.Throws<TypeInitializationException>(static()=>EcsSnapshotComponentCodec<Part>.Serialize(new Part{ Count=1 }));
        Assert.Contains("inline array",Assert.IsType<NotSupportedException>(Failure.InnerException).Message);
    }
}
