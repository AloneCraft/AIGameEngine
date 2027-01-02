using System.Numerics;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>演技を演出に入れるときの選び方。</summary>
/// <param name="Target">動かす物の名前。</param>
/// <param name="Base">今の位置（R、U、F）。体の動きは、ここからのずれとして足す。</param>
/// <param name="BaseTurn">今の向き（度）。</param>
public sealed record DccPerformancePlacement(string Target,long StartTick,Vector3 Base,Vector3 BaseTurn,bool Body,bool Feet,bool Face,bool Voice);

/// <summary>取り込んだ演技を、演出のキーと音にする。</summary>
public static class DccPerformanceTimeline{
    private static readonly string[] Axes=["R","U","F"];

    /// <summary>入れると書き換わる、今あるトラックと音の名前。</summary>
    public static IReadOnlyList<string> Existing(DccTimelineDocument Document,DccCapturedPerformance Performance,DccPerformancePlacement Placement){
        ArgumentNullException.ThrowIfNull(Document);
        var Made=Build(Performance,Placement);
        List<string> Result=[..Document.Sequence.ScalarTracks.Where(Track=>Track.Keys.Count>0&&Made.ContainsKey(Track.TargetPath)).Select(static Track=>Track.TargetPath)];
        if(Placement.Voice&&Performance.VoiceWavPath.Length>0){
            Result.AddRange(Document.Sounds.Where(Sound=>Sound.Name==VoiceName(Placement.Target)).Select(static Sound=>Sound.Name));
        }
        return Result;
    }

    /// <summary>演技を入れる。同じ項目の前のキーは置き換え、ほかの項目には触らない。</summary>
    /// <returns>実際に入れた物の名前。</returns>
    public static IReadOnlyList<string> Apply(DccTimelineDocument Document,DccCapturedPerformance Performance,DccPerformancePlacement Placement){
        ArgumentNullException.ThrowIfNull(Document);
        var Made=Build(Performance,Placement);
        var Applied=new List<string>();
        foreach(var (Target,Keys) in Made){
            Document.Sequence.ScalarTracks.RemoveAll(Track=>Track.TargetPath==Target);
            Document.Sequence.ScalarTracks.Add(new(){TargetPath=Target,Keys=Keys});
            Applied.Add(Target);
        }
        if(Placement.Voice&&Performance.VoiceWavPath.Length>0){
            var Name=VoiceName(Placement.Target);
            Document.Sounds.RemoveAll(Sound=>ToolNames.Same(Sound.Name,Name));
            Document.Sounds.Add(new(){Name=Name,StartTick=Placement.StartTick,WavPath=Performance.VoiceWavPath});
            Applied.Add(Name);
        }
        if(Applied.Count==0){throw new InvalidOperationException(UiText.T("入れる物がありません。入れたい項目を選んでください。","There is nothing to insert. Select the items you want.","No hay nada que insertar. Selecciona los elementos que quieras.","没有要放入的内容。请选择要放入的项目。","넣을 것이 없습니다. 넣을 항목을 선택하세요."));}
        var End=Placement.StartTick+Math.Max(Performance.FacialFrames.Max(static Frame=>Frame.Tick),Performance.PoseFrames.Select(static Frame=>Frame.Tick).DefaultIfEmpty().Max());
        Document.Sequence.LengthTicks=Math.Max(Document.Sequence.LengthTicks,End);
        return Applied;
    }

    private static string VoiceName(string Target)=>ToolNames.PerformanceVoice.With(Target);

    private static Dictionary<string,List<DccScalarKey>> Build(DccCapturedPerformance Performance,DccPerformancePlacement Placement){
        ArgumentNullException.ThrowIfNull(Performance);
        ArgumentNullException.ThrowIfNull(Placement);
        if(string.IsNullOrWhiteSpace(Placement.Target)){throw new InvalidOperationException(UiText.T("動かす物を選んでください。","Choose the object to animate.","Elige el objeto que quieres animar.","请选择要驱动的物体。","움직일 물체를 선택하세요."));}
        var Result=new Dictionary<string,List<DccScalarKey>>(StringComparer.Ordinal);
        void Add<T>(string Path,IReadOnlyList<T> Frames,Func<T,long> Tick,Func<T,float> Value,double Tolerance)=>
            Result.Add(Placement.Target+Path,Simplify([..Frames.Select(Frame=>new DccScalarKey(Placement.StartTick+Tick(Frame),Math.Round(Value(Frame),4)))],Tolerance));
        void AddSpace(string Path,Func<DccPoseFrame,Vector3> Value){
            for(var Axis=0;Axis<3;Axis++){
                var Which=Axis;
                Add(Path+"."+Axes[Axis],Performance.PoseFrames,static Frame=>Frame.Tick,Frame=>Value(Frame)[Which],0.002);
            }
        }
        if(Performance.HasBody&&Performance.PoseFrames.Count>0){
            var First=ToScene(Performance.PoseFrames[0].HipPosition);
            if(Placement.Body){
                AddSpace(".Position",Frame=>Placement.Base+ToScene(Frame.HipPosition)-First);
                if(Performance.PoseFrames.Any(static Frame=>MathF.Abs(Frame.TorsoPitchDegrees)>0.01f)){
                    AddSpace(".Rotation",Frame=>Placement.BaseTurn+new Vector3(Frame.TorsoPitchDegrees,0f,0f));
                }
            }
            if(Placement.Feet){
                AddSpace("/左足.Position",Frame=>FromBody(Frame.LeftFoot,Frame.HipPosition));
                AddSpace("/右足.Position",Frame=>FromBody(Frame.RightFoot,Frame.HipPosition));
            }
        }
        if(Placement.Face){
            Add(".MouthOpen",Performance.FacialFrames,static Frame=>Frame.Tick,static Frame=>Frame.MouthOpen,0.01);
            Add(".Smile",Performance.FacialFrames,static Frame=>Frame.Tick,static Frame=>Frame.Smile,0.01);
            Add(".BrowRaise",Performance.FacialFrames,static Frame=>Frame.Tick,static Frame=>Frame.BrowRaise,0.01);
        }
        return Result;
    }

    /// <summary>取り込みの Z は、シーンの F と逆を向く。</summary>
    private static Vector3 ToScene(Vector3 Value)=>new(Value.X,Value.Y,-Value.Z);

    /// <summary>体の真下の地面から見た足の位置。</summary>
    private static Vector3 FromBody(Vector3 Foot,Vector3 Hip)=>ToScene(new(Foot.X-Hip.X,Foot.Y,Foot.Z-Hip.Z));

    /// <summary>直線で結んでも変わらないキーを省く。ずれは <paramref name="Tolerance"/> までにする。</summary>
    private static List<DccScalarKey> Simplify(List<DccScalarKey> Keys,double Tolerance){
        if(Keys.Count<3){return Keys;}
        var Kept=new bool[Keys.Count];
        Kept[0]=Kept[^1]=true;
        var Ranges=new Stack<(int From,int To)>();
        Ranges.Push((0,Keys.Count-1));
        while(Ranges.TryPop(out var Range)){
            var (Worst,Far)=(Tolerance,-1);
            var (From,To)=(Keys[Range.From],Keys[Range.To]);
            for(var Index=Range.From+1;Index<Range.To;Index++){
                var Line=From.Value+(To.Value-From.Value)*(Keys[Index].Tick-From.Tick)/(To.Tick-From.Tick);
                var Gap=Math.Abs(Keys[Index].Value-Line);
                if(Gap>Worst){(Worst,Far)=(Gap,Index);}
            }
            if(Far<0){continue;}
            Kept[Far]=true;
            Ranges.Push((Range.From,Far));
            Ranges.Push((Far,Range.To));
        }
        return [..Keys.Where((_,Index)=>Kept[Index])];
    }
}
