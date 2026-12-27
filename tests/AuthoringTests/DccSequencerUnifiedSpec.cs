using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccSequencerUnifiedSpec {
    private static DccSequenceAsset CreateDoorCutscene(){
        return new DccSequenceAsset{
            SequenceId="seq-door-open",
            LengthTicks=120,
            SpriteAnimation=new DccSpriteAnimation("TorchFlame",FrameCount:4,TicksPerFrame:10,Loop:true),
            ScalarTracks=[
                new DccScalarTrack{
                    TargetPath="Door.HingeAngle",
                    Keys=[new DccScalarKey(0,0.0),new DccScalarKey(60,90.0),new DccScalarKey(120,90.0)]
                },
                new DccScalarTrack{
                    TargetPath="Light.Intensity",
                    Keys=[new DccScalarKey(0,1.0),new DccScalarKey(60,5.0)]
                }
            ],
            Notifies=[
                new DccMotionNotify(10,"Audio","DoorCreak"),
                new DccMotionNotify(60,"Vfx","DustBurst")
            ]
        };
    }

    [Fact,Trait("Category","Unit")]public void DirectJump_MatchesSequentialPlaybackExactly(){
        var Asset=CreateDoorCutscene();
        var Sequential=DccUnifiedSequencer.EvaluateAtTick(Asset,0);
        for(var Tick=1;Tick<=30;Tick++){
            Sequential=DccUnifiedSequencer.Advance(Asset,Tick-1,Tick);
        }
        var Jumped=DccUnifiedSequencer.EvaluateAtTick(Asset,30);
        Assert.Equal(45.0,Jumped.ScalarValues["Door.HingeAngle"],6);
        Assert.Equal(3.0,Jumped.ScalarValues["Light.Intensity"],6);
        Assert.Equal(3,Jumped.SpriteFrameIndex);
        Assert.Equal(Sequential.ScalarValues["Door.HingeAngle"],Jumped.ScalarValues["Door.HingeAngle"],6);
        Assert.Equal(Sequential.ScalarValues["Light.Intensity"],Jumped.ScalarValues["Light.Intensity"],6);
        Assert.Equal(Sequential.SpriteFrameIndex,Jumped.SpriteFrameIndex);
    }

    [Fact,Trait("Category","Unit")]public void Notifies_NeverMissedOnAdvanceAndNeverFalseFiredOnJump(){
        var Asset=CreateDoorCutscene();
        {
            //直接ジャンプでは過去の合図（Tick 10）を誤発火しない
            var Jumped=DccUnifiedSequencer.EvaluateAtTick(Asset,30);
            Assert.Empty(Jumped.TriggeredNotifies);
        }
        {
            //順再生で0→60へ進めるとTick 10とTick 60の合図が2件とも正確に発火する
            var Advanced=DccUnifiedSequencer.Advance(Asset,0,60);
            Assert.Equal(2,Advanced.TriggeredNotifies.Count);
            Assert.Equal("DoorCreak",Advanced.TriggeredNotifies[0].Payload);
            Assert.Equal("DustBurst",Advanced.TriggeredNotifies[1].Payload);
        }
    }

    [Fact,Trait("Category","Unit")]public void JsonRoundtrip_PreservesAllTracksNotifiesAndEvaluation(){
        var Asset=CreateDoorCutscene();
        var Restored=DccSequenceAsset.ReadJson(Asset.ToJson());
        var Before=DccUnifiedSequencer.EvaluateAtTick(Asset,45);
        var After=DccUnifiedSequencer.EvaluateAtTick(Restored,45);
        Assert.Equal(Before.ScalarValues["Door.HingeAngle"],After.ScalarValues["Door.HingeAngle"],6);
        Assert.Equal(Before.SpriteFrameIndex,After.SpriteFrameIndex);
        Assert.Equal(Asset.Notifies.Count,Restored.Notifies.Count);
    }
}
