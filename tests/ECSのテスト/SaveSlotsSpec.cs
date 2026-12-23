using CSharpGameEngine.Core;
using Xunit;

namespace CSharpGameEngine.Tests;

public class SaveSlotsSpec{
    [Fact,Trait("Category","Unit")]
    public void 書いた記録を読み壊れた記録と別の版は読まない(){
        var Folder=Path.Combine(AppContext.BaseDirectory,"save-spec-"+Guid.NewGuid().ToString("N"));
        try{
            var Slots=new SaveSlots(Folder,3);
            Assert.False(Slots.TryRead(0,out _));
            Assert.True(Slots.TryWrite(0,new byte[]{1,2,3}));
            Assert.True(Slots.TryRead(0,out var Content));
            Assert.Equal(new byte[]{1,2,3},Content);
            Assert.False(new SaveSlots(Folder,4).Exists(0));
            var Bytes=File.ReadAllBytes(Slots.PathOf(0));
            Bytes[^1]^=1;
            File.WriteAllBytes(Slots.PathOf(0),Bytes);
            Assert.False(Slots.TryRead(0,out _));
            File.WriteAllBytes(Slots.PathOf(0),Bytes[..10]);
            Assert.False(Slots.Exists(0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>Slots.PathOf(-1));
        }finally{
            if(Directory.Exists(Folder)){Directory.Delete(Folder,true);}
        }
    }
}

public class DeterministicRandomSpec{
    [Fact,Trait("Category","Unit")]
    public void 状態を写すと同じ続きになる(){
        var First=new DeterministicRandom(42);
        for(var Index=0;Index<5;Index++){First.Next(100);}
        var Copy=new DeterministicRandom(First.State);
        for(var Index=0;Index<100;Index++){
            var Value=First.Next(7);
            Assert.InRange(Value,0,6);
            Assert.Equal(Value,Copy.Next(7));
        }
        Assert.Equal(0,First.Next(0));
    }
}
