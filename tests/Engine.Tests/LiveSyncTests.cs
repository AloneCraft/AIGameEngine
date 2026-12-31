using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Tests;

public sealed class LiveSyncTests{
    [Fact]
    public void RejectsNonFiniteAndZeroQuaternionTransforms(){
        Assert.False(new LiveSyncTransform(float.NaN,0,0,0,0,0,1,1,1,1).IsFinite);
        Assert.False(new LiveSyncTransform(0,float.PositiveInfinity,0,0,0,0,1,1,1,1).IsFinite);
        Assert.False(new LiveSyncTransform(0,0,0,0,0,0,0,1,1,1).IsFinite);
        Assert.True(new LiveSyncTransform(1,2,3,0,0,0,1,1,1,1).IsFinite);
    }

    [Fact]
    public async Task BidirectionalTransformSyncAndUnloadOverNamedPipe(){
        const string SceneName="LiveSyncTest.SampleScene";
        var Pipe="aige-livesync-test-"+Guid.NewGuid().ToString("N");
        var World=new AIGameEngine.Entities.World();
        var Instance=World.BeginSceneInstance(SceneName);
        var Entity=World.AttachToScene(Instance,World.Create(new Transform{
            Position=new Logical.Vector3(1,2,3),
            Rotation=LogicalQuaternion.Identity,
            Scale=Logical.Vector3.One,
        }));
        World.EndSceneInstance(Instance,Entity);

        using var Server=new LiveSyncServer(Pipe);
        var Received=new List<LiveSyncSnapshot>();
        var SnapshotSignal=new TaskCompletionSource<LiveSyncSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var UnloadSignal=new TaskCompletionSource<LiveSyncSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        Server.SnapshotReceived+=Snapshot=>{
            lock(Received){Received.Add(Snapshot);}
            if(Snapshot.Changed.Count>0){SnapshotSignal.TrySetResult(Snapshot);}
            if(Snapshot.Unloaded.Count>0){UnloadSignal.TrySetResult(Snapshot);}
        };

        using var Client=LiveSyncClient.Start(Pipe);
        var Deadline=DateTime.UtcNow+TimeSpan.FromSeconds(5);
        while((!Server.IsConnected||!Client.IsConnected)&&DateTime.UtcNow<Deadline){
            await Task.Delay(10);
        }
        Assert.True(Server.IsConnected,"LiveSyncServer did not accept connection.");
        Assert.True(Client.IsConnected,"LiveSyncClient did not connect.");

        // 1) 初回のベースライン記録（静止物は送られない）
        Client.Step(World);
        await Task.Delay(80);
        lock(Received){Assert.Empty(Received);}

        // 2) Studio -> Game 方向：Transform 編集を送り、World の Entity へ反映されることを確認
        var FromStudio=new LiveSyncTransform(10f,5f,-3f,0f,0f,0f,1f,2f,2f,2f);
        Server.SendTransform(SceneName,0,FromStudio);
        Deadline=DateTime.UtcNow+TimeSpan.FromSeconds(5);
        Transform Current=default;
        while(DateTime.UtcNow<Deadline){
            Client.Step(World);
            if(World.TryGetComponent(Entity,out Current)
                &&Current.Position.TryToSingle(out var Pos)
                &&MathF.Abs(Pos.X-10f)<1e-3f&&MathF.Abs(Pos.Y-5f)<1e-3f&&MathF.Abs(Pos.Z+3f)<1e-3f){
                break;
            }
            await Task.Delay(15);
        }
        Assert.True(Current.Position.TryToSingle(out var AppliedPos));
        Assert.Equal(10f,AppliedPos.X,3);
        Assert.Equal(5f,AppliedPos.Y,3);
        Assert.Equal(-3f,AppliedPos.Z,3);
        Assert.True(Current.Scale.TryToSingle(out var AppliedScale));
        Assert.Equal(2f,AppliedScale.X,3);

        // エコーバック抑制：Studio が送った値がそのままゲーム発のスナップショットとして戻ってこない
        await Task.Delay(80);
        Client.Step(World);
        await Task.Delay(80);
        lock(Received){Assert.Empty(Received);}

        // 3) Game -> Studio 方向：ゲーム側が移動した Transform が Studio へ届くことを確認
        var Moved=Current;
        Moved.Position=new Logical.Vector3(25,7,-9);
        Assert.True(World.TrySetComponent(Entity,in Moved));
        var PumpStop=DateTime.UtcNow+TimeSpan.FromSeconds(5);
        while(!SnapshotSignal.Task.IsCompleted&&DateTime.UtcNow<PumpStop){
            Client.Step(World);
            await Task.Delay(20);
        }
        var Snap=await SnapshotSignal.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Contains(Snap.Changed,Item=>Item.Scene==SceneName&&Item.Nodes.Any(N=>
            N.Index==0&&MathF.Abs(N.Transform.PosR-25f)<1e-3f&&MathF.Abs(N.Transform.PosU-7f)<1e-3f&&MathF.Abs(N.Transform.PosF+9f)<1e-3f));

        // 4) シーンアンロード通知
        World.UnloadScene(Instance);
        PumpStop=DateTime.UtcNow+TimeSpan.FromSeconds(5);
        while(!UnloadSignal.Task.IsCompleted&&DateTime.UtcNow<PumpStop){
            Client.Step(World);
            await Task.Delay(20);
        }
        var Unloaded=await UnloadSignal.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Contains(SceneName,Unloaded.Unloaded);
    }
}
