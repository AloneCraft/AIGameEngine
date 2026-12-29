using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccScalarKey(long Tick,double Value);

public sealed class DccScalarTrack {
    public required string TargetPath { get; init; }
    public List<DccScalarKey> Keys { get; set; }=[];
}

public sealed class DccSequenceAsset {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    public required string SequenceId { get; init; }
    public long LengthTicks { get; set; }=120;
    public List<DccScalarTrack> ScalarTracks { get; set; }=[];
    public List<DccMotionNotify> Notifies { get; set; }=[];
    public DccSpriteAnimation? SpriteAnimation { get; set; }

    public string ToJson()=>JsonSerializer.Serialize(this,JsonOptions);

    public static DccSequenceAsset ReadJson(string Json){
        var Asset=JsonSerializer.Deserialize<DccSequenceAsset>(Json,JsonOptions);
        if(Asset is null||string.IsNullOrWhiteSpace(Asset.SequenceId)){
            throw new InvalidDataException("Sequence JSON is invalid.");
        }
        return Asset;
    }
}

public sealed record DccSequenceSample(
    long Tick,
    IReadOnlyDictionary<string,double> ScalarValues,
    int? SpriteFrameIndex,
    IReadOnlyList<DccMotionNotify> TriggeredNotifies);

public static class DccUnifiedSequencer {
    public static DccSequenceSample EvaluateAtTick(DccSequenceAsset Asset,long Tick){
        ArgumentNullException.ThrowIfNull(Asset);
        var ClampedTick=Math.Clamp(Tick,0L,Math.Max(0L,Asset.LengthTicks));
        var Values=EvaluateScalars(Asset,ClampedTick);
        int? SpriteFrame=null;
        if(Asset.SpriteAnimation is not null){
            SpriteFrame=DccSpriteTimeline.EvaluateFrameIndex(Asset.SpriteAnimation,ClampedTick);
        }
        return new DccSequenceSample(ClampedTick,Values,SpriteFrame,[]);
    }

    public static DccSequenceSample Advance(DccSequenceAsset Asset,long PreviousTick,long NextTick){
        ArgumentNullException.ThrowIfNull(Asset);
        var Sample=EvaluateAtTick(Asset,NextTick);
        if(NextTick<=PreviousTick){
            return Sample;
        }
        var Triggered=new List<DccMotionNotify>();
        foreach(var Notify in Asset.Notifies){
            if(Notify.Tick>PreviousTick&&Notify.Tick<=NextTick){
                Triggered.Add(Notify);
            }
        }
        Triggered.Sort(static (Left,Right)=>Left.Tick.CompareTo(Right.Tick));
        return Sample with{TriggeredNotifies=Triggered};
    }

    private static IReadOnlyDictionary<string,double> EvaluateScalars(DccSequenceAsset Asset,long Tick){
        var Result=new Dictionary<string,double>(StringComparer.Ordinal);
        foreach(var Track in Asset.ScalarTracks){
            if(Track.Keys.Count==0){
                continue;
            }
            var Ordered=Track.Keys.OrderBy(static Key=>Key.Tick).ToList();
            if(Tick<=Ordered[0].Tick){
                Result[Track.TargetPath]=Ordered[0].Value;
                continue;
            }
            if(Tick>=Ordered[^1].Tick){
                Result[Track.TargetPath]=Ordered[^1].Value;
                continue;
            }
            for(var Index=0;Index<Ordered.Count-1;Index++){
                var Left=Ordered[Index];
                var Right=Ordered[Index+1];
                if(Tick>=Left.Tick&&Tick<=Right.Tick){
                    var Span=(double)(Right.Tick-Left.Tick);
                    var T=(Tick-Left.Tick)/Span;
                    Result[Track.TargetPath]=Left.Value+(Right.Value-Left.Value)*T;
                    break;
                }
            }
        }
        return Result;
    }
}
