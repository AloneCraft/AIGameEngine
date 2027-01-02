using System.Text;
using Xunit;
using Target=AIGameEngine.Authoring.ProfileAnalysis;

namespace AIGameEngine.Authoring.Tests;

public sealed class ProfileAnalysis{
    [Fact,Trait("Category","Unit")]public void Measure(){
        {
            // 速くならない（S=1）。並列化率 0、上限 1。
            Assert.Equal(new Scaling(ScalingState.Measured,1,0,1),Scaling.Measure(10,10,8));
        }
        {
            // 本数どおり（S=n）。並列化率 1、上限なし。
            foreach(var Workers in new[]{2,3,7,20}){Assert.Equal(new Scaling(ScalingState.Measured,Workers,1,null),Scaling.Measure(Workers,1,Workers));}
        }
        {
            // 半分が並列にできる仕事を 4 本で動かすと、時間は 0.5+0.5/4。
            var Result=Scaling.Measure(1,0.625,4);
            Assert.Equal(ScalingState.Measured,Result.State);
            Assert.Equal(1.6,Result.Speedup!.Value,9);
            Assert.Equal(0.5,Result.ParallelFraction!.Value,9);
            Assert.Equal(2,Result.Limit!.Value,9);
        }
        {
            // 1 本だけ、本数より速い、1 本より遅い、時間が 0 か数でない。
            Assert.Equal(new Scaling(ScalingState.OneWorker,2,null,null),Scaling.Measure(2,1,1));
            Assert.Equal(new Scaling(ScalingState.FasterThanWorkers,5,1,null),Scaling.Measure(5,1,4));
            Assert.Equal(new Scaling(ScalingState.Slower,0.5,0,1),Scaling.Measure(1,2,4));
            foreach(var (Single,Parallel) in new[]{(0.0,1.0),(1.0,0.0),(0.0,0.0),(double.NaN,1.0),(1.0,double.PositiveInfinity)}){
                Assert.Equal(new Scaling(ScalingState.NoTime,null,null,null),Scaling.Measure(Single,Parallel,4));
            }
            Assert.Throws<ArgumentOutOfRangeException>(()=>Scaling.Measure(1,1,0));
        }
    }

    [Fact,Trait("Category","Unit")]public void Analyze(){
        {
            // 1 本の実測があるとき。10 ms のうち 8 ms を 4 本で分け、2 ms は 1 本のまま。
            var Report=Target.Analyze([Recording(4,2,2)],[Recording(1,8,2)]);
            Assert.Equal((4,2,4.0,10.0),(Report.Workers,Report.Frames,Report.Milliseconds,Report.SingleMilliseconds));
            Assert.Equal((0.8,5.0),(Math.Round(Report.Scaling!.ParallelFraction!.Value,9),Math.Round(Report.Scaling.Limit!.Value,9)));
            Assert.Equal(2,Report.SerialMilliseconds,9);
            Assert.True(Report.SameScene);
            var Split=Report.Rows.Single(static R=>R.Name=="Game.Move");
            Assert.Equal((4,8.0,1.0),(Split.Workers,Split.Single,Split.Scaling!.ParallelFraction));
            Assert.Null(Split.EstimatedScaling);
            // 1 本の処理は、4 倍で分ければ 4 ms が 2.5 ms、なくなれば 2 ms になる。
            var Serial=Assert.Single(Report.Serial);
            Assert.Equal(("Game.Think",1.6,2.0),(Serial.Name,Math.Round(Serial.WholeEstimate!.Value,9),Math.Round(Serial.WholeLimit!.Value,9)));
            Assert.Contains("ref State",Serial.Note);
            Assert.DoesNotContain("推定",ProfileText.Table(Report));
        }
        {
            // 1 本の実測がなければ推定にし、実測の欄には入れない。働いた時間、始まりの遅れ、終わりの待ちは別に出す。
            var Report=Target.Analyze([Recording(4,2,2,Delay:0.5)]);
            var Split=Report.Rows.Single(static R=>R.Name=="Game.Move");
            Assert.Null(Report.Scaling);
            Assert.Null(Split.Scaling);
            Assert.NotNull(Split.EstimatedScaling);
            Assert.Equal((6.5,1.5,0.0),(Math.Round(Split.Busy,9),Math.Round(Split.Startup,9),Math.Round(Split.Waiting,9)));
            Assert.Contains("推定",ProfileText.Table(Report));
        }
        {
            // 1 件しかない処理には、見込みを出さない。
            var Serial=Assert.Single(Target.Analyze([Recording(4,2,2,Rows:1)],[Recording(1,8,2,Rows:1)]).Serial);
            Assert.Null(Serial.WholeEstimate);
            Assert.Contains("1 件",Serial.Note);
        }
        {
            // 件数が違えば、同じ場面の比較ではない。
            Assert.False(Target.Analyze([Recording(4,2,2,Rows:9)],[Recording(1,8,2,Rows:8)]).SameScene);
        }
        {
            // 1 本の設定でも分かれて動いた処理は、並列化率を出さない。
            var Split=Target.Analyze([Recording(4,2,2)],[Recording(1,2,2,SplitWorkers:4)]).Rows.Single(static R=>R.Name=="Game.Move");
            Assert.Null(Split.Single);
            Assert.Null(Split.Scaling);
            Assert.Contains("1 本の設定でも 4 本",Split.Note);
        }
        {
            // 待つ時間は、CPU の時間にも、1 本で動いた時間にも数えない。
            var Report=Target.Analyze([Recording(4,2,2,Wait:5)]);
            Assert.Equal((4.0,5.0),(Report.Milliseconds,Report.WaitMilliseconds));
            Assert.Equal(["Game.Think"],Report.Serial.Select(static R=>R.Name));
        }
        {
            // 中に別の処理や待ちがある処理は、それを除いた時間で並べる。
            var Json="""
                {"schema":"cge-profile/1","workers":4,"logicalProcessors":8,"physicalCores":4,"recordedFrames":1,
                "sections":[{"id":0,"parent":-1,"group":"Presentation","name":"Game.Present"},{"id":1,"parent":0,"group":"","name":"(描く)"},{"id":2,"parent":0,"group":"","name":"(待つ)","waits":true}],
                "frames":[[0,0,10000000,0]],
                "lanes":[{"name":"0","records":[[0,0,1,1000000,3000000,0,1,0],[0,0,2,4000000,6000000,0,1,0],[0,0,0,0,10000000,0,1,0]]}]}
                """;
            var Report=Target.Analyze([ProfileRecording.Parse(Encoding.UTF8.GetBytes(Json))]);
            Assert.Equal((4.0,6.0),(Report.Milliseconds,Report.WaitMilliseconds));
            Assert.Equal([("(描く)",3.0),("Game.Present",1.0)],Report.Serial.Select(static R=>(R.Name,Math.Round(R.Own,9))));
        }
        {
            // 待つ時間が繰り返しごとに違っても、中の処理を除いた時間には混ざらない。
            static ProfileRecording Present(int Draw,int Wait)=>ProfileRecording.Parse(Encoding.UTF8.GetBytes($$"""
                {"schema":"cge-profile/1","workers":4,"logicalProcessors":8,"physicalCores":4,"recordedFrames":1,
                "sections":[{"id":0,"parent":-1,"group":"Presentation","name":"Game.Present"},{"id":1,"parent":0,"group":"","name":"(描く)"},{"id":2,"parent":0,"group":"","name":"(待つ)","waits":true}],
                "frames":[[0,0,{{Draw+Wait+1}}000000,0]],
                "lanes":[{"name":"0","records":[[0,0,1,0,{{Draw}}000000,0,1,0],[0,0,2,{{Draw}}000000,{{Wait}}000000,0,1,0],[0,0,0,0,{{Draw+Wait+1}}000000,0,1,0]]}]}
                """));
            Assert.Equal(1.0,Math.Round(Target.Analyze([Present(3,9),Present(5,2)]).Rows.Single(static R=>R.Name=="Game.Present").Own,9));
        }
        {
            // 確保量は、準備を除いたフレームの平均。繰り返しの中では少ない方を採る。数えていない古い記録では出さない。
            static ProfileRecording Made(params long[] Sizes)=>ProfileRecording.Parse(Encoding.UTF8.GetBytes($$"""
                {"schema":"cge-profile/1","workers":1,"logicalProcessors":8,"physicalCores":4,"recordedFrames":{{Sizes.Length}},
                "sections":[{"id":0,"parent":-1,"group":"Presentation","name":"Game.Present"}],
                "frames":[{{string.Join(",",Sizes.Select(static (Size,Index)=>$"[{Index},{Index*1_000_000},1000000,0,{Size}]"))}}],
                "lanes":[{"name":"0","records":[[0,0,0,0,1000000,0,1,0]]}]}
                """));
            var Report=Target.Analyze([Made(9000,1024,3072),Made(9000,4096,4096)],SkipFrames:1);
            Assert.Equal(2048.0,Report.AllocatedBytes);
            Assert.Contains("1 フレームの確保 2.0 KB。",ProfileText.Summary(Report));
            Assert.Null(Target.Analyze([Recording(4,2,2)]).AllocatedBytes);
            Assert.DoesNotContain("確保",ProfileText.Summary(Target.Analyze([Recording(4,2,2)])));
        }
        {
            // 準備のフレームを除く。残りがなければ止める。
            Assert.Equal(1,Target.Analyze([Recording(4,2,2)],SkipFrames:1).Frames);
            Assert.Throws<InvalidDataException>(()=>Target.Analyze([Recording(4,2,2)],SkipFrames:2));
        }
    }

    [Fact,Trait("Category","Unit")]public void FrameTime(){
        // 分けた時間、1 本の時間、待った時間を分け、足すとフレームの長さになる。
        var Frames=ProfileFrameTime.Measure(Recording(4,2,3,Wait:5));
        Assert.Equal([0,1],Frames.Select(static F=>F.Index));
        Assert.All(Frames,static F=>{
            Assert.Equal((2.0,3.0,5.0,5.0),(Math.Round(F.Split,9),Math.Round(F.Serial,9),Math.Round(F.Wait,9),Math.Round(F.Work,9)));
            Assert.Equal([0],F.SplitSections);
        });
        Assert.All(ProfileFrameTime.Measure(Recording(1,2,3)),static F=>Assert.Equal((0.0,5.0),(F.Split,Math.Round(F.Serial,9))));
    }

    [Fact,Trait("Category","Unit")]public void Translate(){
        Assert.Equal("ほかの行からも届く `Walk[Direction]` に書くため。自分の行の部品だけに書くか、イベントで送ります。",
            SerialText.Translate("'Locomotion' runs on one thread because it writes to 'Walk[Direction]', which other rows can reach. Write only to the 'ref' components and local variables, or send an event with EventWriter<T>."));
        Assert.Equal("知らない理由",SerialText.Translate("知らない理由"));
    }

    /// <summary>同じフレームを 2 つ。分ける処理 <c>Game.Move</c> の後に、1 本の処理 <c>Game.Think</c> が動く。</summary>
    private static ProfileRecording Recording(int Workers,double Split,double Serial,double Delay=0,int Rows=100,double Wait=0,int? SplitWorkers=null){
        static long Ns(double Milliseconds)=>(long)Math.Round(Milliseconds*1e6);
        var Lanes=Enumerable.Range(0,SplitWorkers??Workers).Select(static _=>new List<string>()).ToArray();
        List<string> Frames=[];
        for(var Frame=0;Frame<2;Frame++){
            var Start=Frame*100.0;
            Frames.Add($"[{Frame},{Ns(Start)},{Ns(Split+Serial+Wait)},1]");
            Lanes[0].Add($"[{Frame},0,0,{Ns(Start)},{Ns(Split)},1000,{Lanes.Length},8]");
            if(Lanes.Length>1){
                Lanes[0].Add($"[{Frame},1,0,{Ns(Start)},{Ns(Split)},1000,{Lanes.Length},8]");
                for(var Worker=0;Worker<Lanes.Length;Worker++){
                    var Late=Worker==0?0:Delay;
                    Lanes[Worker].Add($"[{Frame},2,0,{Ns(Start+Late)},{Ns(Split-Late)},0,1,2]");
                }
            }
            Lanes[0].Add($"[{Frame},0,1,{Ns(Start+Split)},{Ns(Serial)},{Rows},1,0]");
            if(Wait>0){Lanes[0].Add($"[{Frame},0,2,{Ns(Start+Split+Serial)},{Ns(Wait)},0,1,0]");}
        }
        var Json=$$"""
            {"schema":"cge-profile/1","workers":{{Workers}},"logicalProcessors":8,"physicalCores":4,"recordedFrames":2,
            "sections":[{"id":0,"parent":-1,"group":"FixedSimulation","name":"Game.Move"},
            {"id":1,"parent":-1,"group":"FixedSimulation","name":"Game.Think","serialReason":"'Think' runs on one thread because it takes 'ref State', which can change the whole World. Fix."},
            {"id":2,"parent":-1,"group":"Presentation","name":"(待つ)","waits":true}],
            "frames":[{{string.Join(",",Frames)}}],
            "lanes":[{{string.Join(",",Lanes.Select(static (Lane,Number)=>$$"""{"name":"{{Number}}","records":[{{string.Join(",",Lane)}}]}"""))}}]}
            """;
        return ProfileRecording.Parse(Encoding.UTF8.GetBytes(Json));
    }
}
