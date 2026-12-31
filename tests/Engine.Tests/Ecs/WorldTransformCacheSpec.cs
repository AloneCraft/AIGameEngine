using AIGameEngine.Contracts;
using AIGameEngine.Core;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;
using Place=AIGameEngine.Entities.Transform;

namespace AIGameEngine.Entities.Tests;

/// <summary>ワールド変換の控えが、控えを使わない計算と同じ答えを返し、変わった所だけを計算し直すことを確かめる。</summary>
public sealed class WorldTransformCacheSpec{
    private static Place At(int Right,int Up=0,int Forward=0)=>new(){Position=new(Right,Up,Forward)};

    /// <summary>控えを使わない計算と、結果の種類、行列、座標枠が同じであることを確かめる。</summary>
    private static FixedTransformResolveStatus Same(WorldTransformCache Cache,World World,Entity Entity){
        var Expected=WorldTransform.TryResolveWorld(Entity,World,out var Matrix,out var Frame);
        Assert.Equal(Expected,Cache.TryResolveWorld(Entity,World,out var Cached,out var CachedFrame));
        Assert.Equal(Matrix.Logical,Cached.Logical);
        Assert.Equal(Frame,CachedFrame);
        return Expected;
    }

    [Fact]public void BeginFrame(){
        {
            //使わなくなった Entity の控えは、溜まり続けない
            World World=new();
            var Cache=new WorldTransformCache();
            for(var Round=0;Round<10;Round++){
                Cache.BeginFrame();
                var Made=Enumerable.Range(0,400).Select(Index=>World.Create(At(Index))).ToArray();
                foreach(var Entity in Made){Same(Cache,World,Entity);}
                foreach(var Entity in Made){World.Destroy(Entity);}
            }
            Assert.InRange(Cache.Count,400,1200);
        }
    }

    [Fact]public void TryResolveWorld(){
        {
            //変わらなければ計算せず、親が動いたら子も、子だけが動いたら子だけを計算し直す
            World World=new();
            var Cache=new WorldTransformCache();
            var Root=World.Create(At(10));
            var Left=World.Create(At(1),new Parent{Value=Root});
            var Right=World.Create(At(2),new Parent{Value=Root});
            long Step(){
                var Before=Cache.Computations;
                Cache.BeginFrame();
                Same(Cache,World,Left);
                Same(Cache,World,Right);
                return Cache.Computations-Before;
            }
            Assert.Equal(3,Step());
            Assert.Equal(0,Step());
            Assert.True(World.TrySetComponent(Root,At(20)));
            Assert.Equal(3,Step());
            Assert.True(World.TrySetComponent(Right,At(5)));
            Assert.Equal(1,Step());
            Assert.True(World.TrySetComponent(Right,new Parent{Value=Left}));
            Assert.Equal(1,Step());
        }
        {
            //別の世界の控えは使わない
            World First=new();
            World Second=new();
            var Cache=new WorldTransformCache();
            var A=First.Create(At(1));
            var B=Second.Create(At(9));
            Assert.Equal(A,B);
            Cache.BeginFrame();
            Same(Cache,First,A);
            Same(Cache,Second,B);
        }
        {
            //動かす、付け替える、壊す、輪にする、座標枠や回転を変えることを混ぜても、毎フレーム同じ答えになる
            World World=new();
            var Cache=new WorldTransformCache();
            var Random=new Random(11);
            var Other=new ReferenceFrameId(StableId.Parse("11111111-1111-4111-8111-111111111111"));
            var Alive=new List<Entity>();
            var Seen=new HashSet<FixedTransformResolveStatus>();
            Place Any(){
                var Result=At(Random.Next(-50,50),Random.Next(-50,50),Random.Next(-50,50));
                Result.Scale=new(Random.Next(1,4),Random.Next(1,4),Random.Next(1,4));
                if(Random.Next(3)==0){Result.Rotation=new LogicalQuaternion(0,LogicalScalar.FromRatio(3,5),0,LogicalScalar.FromRatio(4,5));}
                if(Random.Next(40)==0){Result.Rotation=new LogicalQuaternion(0,0,0,0);}
                if(Random.Next(40)==0){Result.Frame=Other;}
                return Result;
            }
            for(var Round=0;Round<300;Round++){
                for(var Change=0;Change<4;Change++){
                    if(Alive.Count<30){
                        if(Alive.Count==0||Random.Next(4)==0){Alive.Add(World.Create(Any()));}
                        else{Alive.Add(World.Create(Any(),new Parent{Value=Alive[Random.Next(Alive.Count)]}));}
                        continue;
                    }
                    var Target=Alive[Random.Next(Alive.Count)];
                    switch(Random.Next(6)){
                        case 0:
                            World.Destroy(Target);
                            Alive.Remove(Target);
                            break;
                        case 1:
                            World.TrySetComponent(Target,new Parent{Value=Alive[Random.Next(Alive.Count)]});
                            break;
                        default:
                            World.TrySetComponent(Target,Any());
                            break;
                    }
                }
                Cache.BeginFrame();
                foreach(var Entity in Alive.OrderBy(_=>Random.Next())){Seen.Add(Same(Cache,World,Entity));}
            }
            Assert.Contains(FixedTransformResolveStatus.Success,Seen);
            Assert.Contains(FixedTransformResolveStatus.DeadParent,Seen);
            Assert.Contains(FixedTransformResolveStatus.Cycle,Seen);
            Assert.Contains(FixedTransformResolveStatus.NonInvertible,Seen);
            Assert.Contains(FixedTransformResolveStatus.FrameMismatch,Seen);
        }
    }
}
