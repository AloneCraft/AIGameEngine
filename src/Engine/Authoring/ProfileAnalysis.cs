using System.Text.Json;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>記録したフレーム 1 つ。時間はミリ秒。</summary>
/// <param name="Allocated">全部のスレッドが確保したバイト数。確保を数えていない古い記録は null。</param>
public sealed record ProfileFrame(int Index,double Start,double Milliseconds,int Ticks,long? Allocated=null);

/// <summary>測った場所の名前。<paramref name="Parent"/> は、含んでいる区間の番号。なければ -1。</summary>
public sealed record ProfileSection(int Id,int Parent,string Group,string Name,bool Waits,string? SerialReason);

public enum ProfileKind{
    /// <summary>システムや処理の区間。</summary>
    Section,
    /// <summary>仕事を分けて、全部終わるまで待った範囲。</summary>
    Split,
    /// <summary>1 本のスレッドが、分けた仕事をしていた範囲。</summary>
    Work,
    /// <summary>組の中のループ 1 つ。長さは、全部のスレッドが使った時間の合計。</summary>
    Loop,
    /// <summary>固定ティック 1 回。</summary>
    Tick
}

public sealed record ProfileRecord(int Frame,ProfileKind Kind,int Section,double Start,double Milliseconds,int Rows,int Workers,int Jobs){
    public double End=>this.Start+this.Milliseconds;
}

public sealed record ProfileLane(string Name,ProfileRecord[] Records);

/// <summary>ゲームが書き出した記録（<c>CGE_PROFILE</c>）。</summary>
public sealed record ProfileRecording(int Workers,int PhysicalCores,int LogicalProcessors,ProfileSection[] Sections,ProfileFrame[] Frames,ProfileLane[] Lanes){
    public const string Schema="cge-profile/1";

    public static ProfileRecording Load(string Path)=>Parse(File.ReadAllBytes(Path));

    public static ProfileRecording Parse(ReadOnlyMemory<byte> Json){
        using var Document=JsonDocument.Parse(Json);
        var Root=Document.RootElement;
        if(Root.GetProperty("schema").GetString()!=Schema){throw new InvalidDataException(T("この形式の記録は読めません。","Cannot read records in this format.","No se pueden leer registros de este formato.","无法读取此格式的记录。","이 형식의 기록은 읽을 수 없습니다."));}
        static double Milliseconds(JsonElement Value)=>Value.GetInt64()/1e6;
        return new(Root.GetProperty("workers").GetInt32(),Root.GetProperty("physicalCores").GetInt32(),Root.GetProperty("logicalProcessors").GetInt32(),
            [..Root.GetProperty("sections").EnumerateArray().Select(static S=>new ProfileSection(S.GetProperty("id").GetInt32(),S.GetProperty("parent").GetInt32(),
                S.GetProperty("group").GetString()!,S.GetProperty("name").GetString()!,S.TryGetProperty("waits",out _),
                S.TryGetProperty("serialReason",out var Reason)?Reason.GetString():null))],
            [..Root.GetProperty("frames").EnumerateArray().Select(static F=>new ProfileFrame(F[0].GetInt32(),Milliseconds(F[1]),Milliseconds(F[2]),F[3].GetInt32(),F.GetArrayLength()>4?F[4].GetInt64():null))],
            [..Root.GetProperty("lanes").EnumerateArray().Select(static L=>new ProfileLane(L.GetProperty("name").GetString()!,
                [..L.GetProperty("records").EnumerateArray().Select(static R=>new ProfileRecord(R[0].GetInt32(),(ProfileKind)R[1].GetInt32(),R[2].GetInt32(),
                    Milliseconds(R[3]),Milliseconds(R[4]),R[5].GetInt32(),R[6].GetInt32(),R[7].GetInt32()))]))]);
    }
}

/// <summary>1 フレームの内訳。<paramref name="Serial"/> は、分けた処理と待ちを除いた残り。</summary>
/// <param name="SplitSections">このフレームで、複数本で動いた区間の番号。</param>
public sealed record ProfileFrameTime(int Index,double Start,double Milliseconds,int Ticks,double Serial,double Split,double Wait,IReadOnlySet<int> SplitSections){
    /// <summary>CPU の時間。画面と GPU を待つ時間を除く。</summary>
    public double Work=>this.Serial+this.Split;

    public static ProfileFrameTime[] Measure(ProfileRecording Recording){
        var Waits=Recording.Sections.Where(static S=>S.Waits).Select(static S=>S.Id).ToHashSet();
        var Records=Recording.Lanes.SelectMany(static L=>L.Records).ToLookup(static R=>R.Frame);
        return [..Recording.Frames.Select(Frame=>{
            var Shared=Records[Frame.Index].Where(static R=>R.Section>=0&&R.Workers>1&&R.Kind is ProfileKind.Section or ProfileKind.Split).Select(static R=>R.Section).ToHashSet();
            double Sum(IReadOnlySet<int> Sections)=>Records[Frame.Index].Where(R=>R.Kind==ProfileKind.Section&&Sections.Contains(R.Section)).Sum(static R=>R.Milliseconds);
            var (Split,Wait)=(Sum(Shared),Sum(Waits));
            return new ProfileFrameTime(Frame.Index,Frame.Start,Frame.Milliseconds,Frame.Ticks,Math.Max(0,Frame.Milliseconds-Split-Wait),Split,Wait,Shared);
        })];
    }
}

public enum ScalingState{
    /// <summary>測った並列化率がある。</summary>
    Measured,
    /// <summary>1 本より遅い。並列化率は 0 とみなす。</summary>
    Slower,
    /// <summary>本数より速い。キャッシュの効き方などが違うので、並列化率は 1 とみなす。</summary>
    FasterThanWorkers,
    /// <summary>1 本でしか動いていないので、求められない。</summary>
    OneWorker,
    /// <summary>時間が 0 なので、求められない。</summary>
    NoTime
}

/// <summary>アムダールの法則による並列化率。<paramref name="Limit"/> は、本数をいくら増やしても超えない倍率。上限がなければ null。</summary>
public sealed record Scaling(ScalingState State,double? Speedup,double? ParallelFraction,double? Limit){
    /// <param name="Single">1 本で動かした時間。</param>
    /// <param name="Parallel">同じ仕事を <paramref name="Workers"/> 本で動かした時間。</param>
    public static Scaling Measure(double Single,double Parallel,int Workers){
        ArgumentOutOfRangeException.ThrowIfLessThan(Workers,1);
        if(!(Single>0&&Parallel>0&&double.IsFinite(Single)&&double.IsFinite(Parallel))){return new(ScalingState.NoTime,null,null,null);}
        var Speedup=Single/Parallel;
        if(Workers==1){return new(ScalingState.OneWorker,Speedup,null,null);}
        if(Speedup<1){return new(ScalingState.Slower,Speedup,0,1);}
        if(Speedup>Workers){return new(ScalingState.FasterThanWorkers,Speedup,1,null);}
        var Fraction=(1-1/Speedup)/(1-1.0/Workers);
        // 本数どおりに速くなったときの、丸めの誤差で 1 をわずかに外れた値をそろえる。
        if(Fraction>1-1e-12){return new(ScalingState.Measured,Speedup,1,null);}
        return new(ScalingState.Measured,Speedup,Fraction,1/(1-Fraction));
    }
}

/// <summary>測った場所 1 つの結果。時間は 1 フレームあたりのミリ秒。</summary>
/// <param name="Own">中の処理（待ちを含む）を除いた、この処理だけの時間。中の処理がなければ <paramref name="Milliseconds"/> と同じ。</param>
/// <param name="Single">1 本で動かした実測。なければ null。</param>
/// <param name="Scaling">1 本の実測との比から求めた並列化率。</param>
/// <param name="EstimatedScaling">1 本の実測がないときの推定。全部のスレッドが使った時間の合計を、1 本の時間とみなす。</param>
/// <param name="Busy">分けた範囲で、全部のスレッドが使った時間の合計。</param>
/// <param name="Startup">スレッドが仕事を始めるまでの遅れの合計。始める前に仕事が尽きたスレッドの分も含む。</param>
/// <param name="Waiting">自分の仕事が終わってから、全部終わるまで待った時間の合計。仕事の偏りで増える。</param>
/// <param name="WholeLimit">この処理の時間が 0 になったときの、全体の倍率。</param>
/// <param name="WholeEstimate">この処理を、今ある並列の処理と同じ効率で分けたときの、全体の倍率の見込み。</param>
public sealed record ProfileRow(string Group,string Name,string? Parent,bool IsLoop,bool Waits,double Milliseconds,double Own,double Maximum,double Calls,double Rows,int Workers,double Jobs,
    double? Single,Scaling? Scaling,Scaling? EstimatedScaling,double Busy,double Startup,double Waiting,double? WholeLimit,double? WholeEstimate,string? Note);

/// <param name="Frames">比べたフレームの数。</param>
/// <param name="Ticks">1 フレームの固定ティックの数の平均。</param>
/// <param name="Milliseconds">1 フレームの CPU の時間。画面と GPU を待つ時間を除く。</param>
/// <param name="WaitMilliseconds">画面と GPU を待った時間。</param>
/// <param name="SerialMilliseconds">1 本で動いた処理の合計。</param>
/// <param name="ReferenceSpeedup">今ある並列の処理をまとめた、1 本との実測の比。見込みに使う。</param>
/// <param name="SameScene">1 本と複数本で、どのフレームもティックの数と件数が同じだったか。</param>
/// <param name="Serial">1 本で動いた処理。時間の長い順。</param>
public sealed record ProfileReport(int Workers,int Frames,double Ticks,double Milliseconds,double WaitMilliseconds,double? SingleMilliseconds,Scaling? Scaling,double SerialMilliseconds,
    double? ReferenceSpeedup,double? WholeLimitIfAllSplit,bool? SameScene,ProfileRow[] Rows,ProfileRow[] Serial){
    /// <summary>1 フレームに確保したバイト数の平均。繰り返しのうち、平均の少ない方。確保を数えていない古い記録は null。</summary>
    public double? AllocatedBytes{get;init;}
}

/// <summary>記録から、場所ごとと全体の並列化率を求める。</summary>
public static class ProfileAnalysis{
    /// <summary>1 回がこれより短い処理は、分けても待ち合わせの手間に負ける（エンジンが分け始める目安と同じ）。</summary>
    public const double ShortestSplitMilliseconds=0.006;

    private readonly record struct Key(string Group,string Parent,string Name,bool IsLoop);

    private sealed class Cell{
        internal double Time,Busy,Startup,Waiting,Maximum;
        internal int Calls,Rows,Jobs,Workers=1;
        internal string? SerialReason;
        internal bool Waits;
    }

    private sealed class Table{
        internal int Workers;
        internal readonly Dictionary<int,(ProfileFrame Frame,Dictionary<Key,Cell> Cells)> Frames=[];
        internal readonly List<Key> Order=[];
    }

    /// <param name="Parallel">複数本で動かした記録。同じ入力の繰り返しなら、フレームごとに短い方を採り、ほかの処理の割り込みを除く。</param>
    /// <param name="Single">1 本で動かした記録。</param>
    /// <param name="SkipFrames">準備とみなして除く、最初のフレームの数。</param>
    public static ProfileReport Analyze(IReadOnlyList<ProfileRecording> Parallel,IReadOnlyList<ProfileRecording>? Single=null,int SkipFrames=0){
        if(Parallel.Count==0){throw new ArgumentException(T("記録がありません。","There is no record.","No hay ningún registro.","没有记录。","기록이 없습니다."),nameof(Parallel));}
        var Many=Parallel.Select(Tabulate).ToArray();
        var One=Single is {Count:>0}?Single.Select(Tabulate).ToArray():[];
        var Shared=Many[0].Frames.Keys.Where(Index=>Index>=SkipFrames&&Many.All(T=>T.Frames.ContainsKey(Index))&&One.All(T=>T.Frames.ContainsKey(Index))).Order().ToArray();
        if(Shared.Length==0){throw new InvalidDataException(T("比べられるフレームがありません。","There are no frames to compare.","No hay fotogramas comparables.","没有可比较的帧。","비교할 수 있는 프레임이 없습니다."));}
        var Order=Many.Concat(One).SelectMany(static T=>T.Order).Distinct().ToArray();

        double Sum(Table[] Tables,Func<(ProfileFrame Frame,Dictionary<Key,Cell> Cells),double> Value)=>Shared.Sum(Index=>Tables.Min(T=>Value(T.Frames[Index])))/Shared.Length;
        static double Wait((ProfileFrame Frame,Dictionary<Key,Cell> Cells) Frame)=>Frame.Cells.Values.Where(static C=>C.Waits).Sum(static C=>C.Time);
        static double Work((ProfileFrame Frame,Dictionary<Key,Cell> Cells) Frame)=>Frame.Frame.Milliseconds-Wait(Frame);
        var Whole=Sum(Many,Work);
        double? WholeSingle=One.Length==0?null:Sum(One,Work);
        var Workers=Many.Max(static T=>T.Workers);

        List<ProfileRow> Rows=[];
        foreach(var Key in Order){
            var Cells=Shared.SelectMany(Index=>Many.Select(T=>T.Frames[Index].Cells.GetValueOrDefault(Key))).OfType<Cell>().ToArray();
            if(Cells.Length==0){continue;}
            double Average(Func<Cell,double> Value)=>Cells.Sum(Value)/Many.Length/Shared.Length;
            double TimeOf(Table[] Tables)=>Sum(Tables,Frame=>Frame.Cells.GetValueOrDefault(Key)?.Time??0);
            var Time=TimeOf(Many);
            // 中の処理を除くのは、同じ記録の同じフレームの中で行う。記録ごとに短い方を選んだ後で引くと、待ち時間のぶれが残る。
            var Own=Sum(Many,Frame=>Math.Max(0,(Frame.Cells.GetValueOrDefault(Key)?.Time??0)-Frame.Cells.Where(C=>!C.Key.IsLoop&&C.Key.Parent==Key.Name&&C.Key.Group==Key.Group).Sum(static C=>C.Value.Time)));
            var Used=Cells.Max(static C=>C.Workers);
            var OneCells=One.SelectMany(T=>Shared.Select(Index=>T.Frames[Index].Cells.GetValueOrDefault(Key))).OfType<Cell>().ToArray();
            double? OneTime=OneCells.Length==0?null:TimeOf(One);
            // 1 本の設定でも分かれて動いた処理は、1 本の実測とは言えない。
            var OneWorkers=OneCells.Length==0?1:OneCells.Max(static C=>C.Workers);
            var Reason=Cells[0].SerialReason;
            string? Note=null;
            if(OneWorkers>1){
                Note=T($"1 本の設定でも {OneWorkers} 本で動いたので、並列化率を求められません。",$"It ran on {OneWorkers} threads even with the one-thread setting, so the parallel fraction cannot be computed.",$"Con la opción de 1 hilo se ejecutó en {OneWorkers} hilos, así que no se puede calcular la fracción paralela.",$"即使设为 1 个线程也用了 {OneWorkers} 个线程运行，无法求并行化率。",$"1개 설정에서도 {OneWorkers}개로 동작해 병렬화율을 구할 수 없습니다.");
                OneTime=null;
            }else if(!Key.IsLoop&&Used==1&&!Cells[0].Waits){
                Note=Reason is not null?SerialText.Translate(Reason):Key.Name=="(構造変更)"?T("作成、削除、部品の付け外しは、順番を守るため 1 本で行います。","Creating, deleting and adding or removing components run on one thread to keep order.","Crear, borrar y poner o quitar componentes usa 1 hilo para mantener el orden.","创建、删除和组件增减为保持顺序只用 1 个线程。","생성, 삭제, 부품 추가·제거는 순서를 지키려고 1개로 처리합니다."):null;
            }
            var Busy=Average(static C=>C.Busy);
            Scaling? Measured=null,Estimated=null;
            if(!Key.IsLoop&&Used>1){
                if(OneTime is {} Exact){Measured=Scaling.Measure(Exact,Time,Used);}
                else if(OneWorkers==1&&Busy>0){
                    // 分けた範囲の外はそのまま 1 本の時間とみなす。
                    var SplitWall=(Busy+Average(static C=>C.Startup)+Average(static C=>C.Waiting))/Used;
                    Estimated=Scaling.Measure(Math.Max(0,Time-SplitWall)+Busy,Time,Used);
                }
            }
            Rows.Add(new(Key.Group,Key.Name,Key.Parent.Length==0?null:Key.Parent,Key.IsLoop,Cells[0].Waits,Time,Own,Cells.Max(static C=>C.Maximum),Average(static C=>C.Calls),Average(static C=>C.Rows),
                Used,Average(static C=>C.Jobs),OneTime,Measured,Estimated,Busy,Average(static C=>C.Startup),Average(static C=>C.Waiting),null,null,Note));
        }

        var Split=Rows.Where(static R=>R.Scaling is {Speedup:>1}&&R.Single is not null).ToArray();
        double? Reference=Split.Length==0?null:Split.Sum(static R=>R.Single!.Value)/Split.Sum(static R=>R.Milliseconds);
        // 子の区間がある処理は、子の方で数える。
        var Parents=Rows.Where(static R=>!R.IsLoop&&R.Parent is not null).Select(static R=>(R.Group,R.Parent!)).ToHashSet();
        for(var Index=0;Index<Rows.Count;Index++){
            var Row=Rows[Index];
            if(Row.IsLoop||Row.Waits||Row.Workers>1||Row.Milliseconds<=0){continue;}
            var Own=Row.Own;
            double? Estimate=null;
            var Note=Row.Note;
            if(Parents.Contains((Row.Group,Row.Name))){
                Note=(Note is null?"":Note+" ")+T("中の処理を除いた時間です。","This time excludes inner processing.","Tiempo sin contar el proceso interno.","这是去除内部处理后的时间。","내부 처리를 뺀 시간입니다.");
            }else if(Row.Rows<=Row.Calls){
                Note=(Note is null?"":Note+" ")+(Row.Rows==0?Row.Name.StartsWith('(')?T("件数は数えていません。","Rows are not counted.","No se cuentan las filas.","未统计件数。","건수를 세지 않았습니다."):T("行を回さないか、今は行がありません。","Does not loop over rows, or has none now.","No recorre filas, o ahora no hay ninguna.","不遍历行，或当前没有行。","행을 돌지 않거나 지금은 행이 없습니다."):T("1 件しかないので、分けても速くなりません。","Only 1 item, so splitting would not be faster.","Solo hay 1 elemento; dividir no acelera.","只有 1 个，拆分也不会更快。","1건뿐이라 나눠도 빨라지지 않습니다."));
            }else if(Row.Milliseconds/Math.Max(1,Row.Calls)<ShortestSplitMilliseconds){
                Note=(Note is null?"":Note+" ")+T("1 回が短いので、分けると待ち合わせの手間に負けます。","Each call is short, so splitting loses to the synchronization cost.","Cada llamada es corta; dividir cuesta más que la espera.","单次很短，拆分会输给同步开销。","1회가 짧아 나누면 대기 비용에 밀립니다.");
            }else if(Reference is {} Speedup){
                Estimate=Whole/(Whole-Own+Own/Math.Min(Speedup,Row.Rows/Math.Max(1,Row.Calls)));
            }
            Rows[Index]=Row with{Own=Own,WholeLimit=Own<Whole?Whole/(Whole-Own):null,WholeEstimate=Estimate,Note=Note};
        }
        var Serial=Rows.Where(static R=>!R.IsLoop&&!R.Waits&&R.Workers==1&&R.Own>0&&R.WholeLimit is not null)
            .OrderByDescending(static R=>R.Own).ToArray();
        // 全部の区間から外れた時間（ループの手間）も、1 本で動いた時間に数える。
        var SplitTime=Rows.Where(static R=>!R.IsLoop&&R.Workers>1).Sum(static R=>R.Milliseconds);
        var Splittable=Serial.Where(static R=>R.WholeEstimate is not null).Sum(static R=>R.Own);
        double? AllSplit=Reference is {} Rate?Whole/(Whole-Splittable+Splittable/Rate):null;
        bool? Same=One.Length==0?null:Shared.All(Index=>One.Concat(Many).Select(T=>Fingerprint(T.Frames[Index])).Distinct().Count()==1);
        return new(Workers,Shared.Length,Shared.Average(Index=>Many[0].Frames[Index].Frame.Ticks),Whole,Sum(Many,Wait),WholeSingle,WholeSingle is {} Base?Scaling.Measure(Base,Whole,Workers):null,
            Math.Max(0,Whole-SplitTime),Reference,AllSplit,Same,[..Rows],Serial){AllocatedBytes=Many.Min(T=>Shared.Average(Index=>(double?)T.Frames[Index].Frame.Allocated))};
    }

    private static string Fingerprint((ProfileFrame Frame,Dictionary<Key,Cell> Cells) Frame)=>
        Frame.Frame.Ticks+":"+string.Join(",",Frame.Cells.Where(static C=>!C.Key.IsLoop).OrderBy(static C=>C.Key.Group+C.Key.Parent+C.Key.Name,StringComparer.Ordinal)
            .Select(static C=>C.Key.Name+"="+C.Value.Calls+"/"+C.Value.Rows));

    private static Table Tabulate(ProfileRecording Recording){
        Table Result=new(){Workers=Recording.Workers};
        foreach(var Frame in Recording.Frames){Result.Frames.Add(Frame.Index,(Frame,[]));}
        var Sections=Recording.Sections.ToDictionary(static S=>S.Id);
        Key KeyOf(int Id,bool IsLoop){
            var Section=Sections[Id];
            var Top=Section;
            while(Top.Parent>=0){Top=Sections[Top.Parent];}
            return new(Top.Group,Section.Parent<0?"":Sections[Section.Parent].Name,Section.Name,IsLoop);
        }
        Cell CellOf(int Frame,int Section,bool IsLoop){
            var Key=KeyOf(Section,IsLoop);
            var Cells=Result.Frames[Frame].Cells;
            if(!Cells.TryGetValue(Key,out var Found)){
                Cells.Add(Key,Found=new Cell{SerialReason=Sections[Section].SerialReason,Waits=Sections[Section].Waits});
            }
            return Found;
        }
        foreach(var Section in Recording.Sections){
            var IsLoop=Recording.Lanes.Length>0&&Section.Parent>=0&&Recording.Lanes[0].Records.Any(R=>R.Section==Section.Id&&R.Kind==ProfileKind.Loop);
            Result.Order.Add(KeyOf(Section.Id,IsLoop));
        }
        var Works=Recording.Lanes.SelectMany(static (Lane,Number)=>Lane.Records.Where(static R=>R.Kind==ProfileKind.Work).Select(R=>(Number,Record:R)))
            .ToLookup(static W=>(W.Record.Frame,W.Record.Section));
        foreach(var Record in Recording.Lanes.SelectMany(static L=>L.Records)){
            if(!Result.Frames.ContainsKey(Record.Frame)||Record.Section<0){continue;}
            switch(Record.Kind){
                case ProfileKind.Section or ProfileKind.Loop:{
                    var Cell=CellOf(Record.Frame,Record.Section,Record.Kind==ProfileKind.Loop);
                    Cell.Time+=Record.Milliseconds;
                    Cell.Maximum=Math.Max(Cell.Maximum,Record.Milliseconds);
                    Cell.Calls++;
                    Cell.Rows+=Record.Rows;
                    Cell.Jobs+=Record.Jobs;
                    break;
                }
                case ProfileKind.Split:{
                    var Cell=CellOf(Record.Frame,Record.Section,IsLoop:false);
                    var Inside=Works[(Record.Frame,Record.Section)].Where(W=>W.Record.End>=Record.Start&&W.Record.Start<=Record.End).ToArray();
                    // 1 本が何度も仕事を取りに行くことがあるので、スレッドごとにまとめる。
                    var Threads=Inside.GroupBy(static W=>W.Number).Select(static G=>(First:G.Min(static W=>W.Record.Start),Last:G.Max(static W=>W.Record.End),Busy:G.Sum(static W=>W.Record.Milliseconds))).ToArray();
                    var Used=Math.Max(Record.Workers<=Recording.Workers?Record.Workers:0,Threads.Length);
                    Cell.Workers=Math.Max(Cell.Workers,Used);
                    Cell.Busy+=Threads.Sum(static T=>T.Busy);
                    Cell.Startup+=Threads.Sum(T=>Math.Max(0,T.First-Record.Start))+(Used-Threads.Length)*Record.Milliseconds;
                    Cell.Waiting+=Threads.Sum(T=>Math.Max(0,Record.End-T.Last)+Math.Max(0,T.Last-T.First-T.Busy));
                    break;
                }
            }
        }
        return Result;
    }
}

/// <summary>生成器が出した「1 本で動く理由」（SYSGEN046）を、画面に出す日本語にする。</summary>
public static class SerialText{
    private static (string Pattern,string Text)[] Known=>[
        ("takes 'ref State'",T("`ref State` を受け取り、世界全体を変えられるため。読むだけなら `in State` にします","It takes `ref State` and can change the whole world. Use `in State` if it only reads","Recibe `ref State` y puede cambiar todo el mundo. Si solo lee, use `in State`","接收 `ref State`，可修改整个世界。若只读请用 `in State`","`ref State`를 받아 세계 전체를 바꿀 수 있기 때문입니다. 읽기만 하면 `in State`로 하세요")),
        ("which all rows share",T("全部の行で共有する部品 {0} を受け取るため。イベントで送り、受け取る側で使います","It receives the component {0} shared by all rows. Send it as an event and use it on the receiving side","Recibe el componente {0} compartido por todas las filas. Envíelo como evento y úselo en el receptor","接收所有行共享的组件 {0}。请用事件发送，在接收侧使用","모든 행이 공유하는 부품 {0}을(를) 받기 때문입니다. 이벤트로 보내 받는 쪽에서 쓰세요")),
        ("which other rows can reach",T("ほかの行からも届く {0} に書くため。自分の行の部品だけに書くか、イベントで送ります","It writes to {0}, which other rows can reach. Write only to this row's components, or send an event","Escribe en {0}, accesible desde otras filas. Escriba solo en los componentes de su fila o envíe un evento","写入其他行也能访问的 {0}。请只写本行组件，或用事件发送","다른 행에서도 닿는 {0}에 쓰기 때문입니다. 자기 행의 부품에만 쓰거나 이벤트로 보내세요")),
        ("which reaches the whole World",T("世界全体に届く {0} を使うため。ほかの Entity は State.World.TryGetComponent で読みます","It uses {0}, which reaches the whole world. Read other entities with State.World.TryGetComponent","Usa {0}, que alcanza todo el mundo. Lea otras entidades con State.World.TryGetComponent","使用可访问整个世界的 {0}。其他 Entity 请用 State.World.TryGetComponent 读取","세계 전체에 닿는 {0}을(를) 쓰기 때문입니다. 다른 Entity는 State.World.TryGetComponent로 읽으세요")),
        ("which the generator cannot check",T("安全かどうかを確かめられない {0} を使うため。その処理を別のシステムへ分けます","It uses {0}, whose safety cannot be verified. Move that work into another system","Usa {0}, cuya seguridad no se puede comprobar. Lleve ese trabajo a otro sistema","使用了无法确认是否安全的 {0}。请将该处理拆到另一个系统","안전한지 확인할 수 없는 {0}을(를) 쓰기 때문입니다. 그 처리를 다른 시스템으로 나누세요")),
        ("which depends on the thread's culture",T("文字列を作る {0} を使うため。別のシステムへ分けます","It uses {0}, which builds strings. Move it into another system","Usa {0}, que crea cadenas. Llévelo a otro sistema","使用了生成字符串的 {0}。请拆到另一个系统","문자열을 만드는 {0}을(를) 쓰기 때문입니다. 다른 시스템으로 나누세요")),
        ("also reads it from other entities",T("{0} を書きながら、ほかの Entity からも読むため","It writes {0} while also reading it from other entities","Escribe {0} y a la vez lo lee desde otras entidades","写入 {0} 的同时还从其他 Entity 读取","{0}을(를) 쓰면서 다른 Entity에서도 읽기 때문입니다")),
        ("does not reference the engine's Execution library",T("エンジンの Execution を参照していないため","It does not reference the engine's Execution","No hace referencia a Execution del motor","未引用引擎的 Execution","엔진의 Execution을 참조하지 않기 때문입니다"))
    ];

    public static string Translate(string Message)=>string.Join(" ",Message.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(Line=>{
        foreach(var (Pattern,Text) in Known){
            var At=Line.IndexOf(Pattern,StringComparison.Ordinal);
            if(At<0){continue;}
            var Head=Line[..At];
            var Last=Head.LastIndexOf('\'');
            var First=Last>0?Head.LastIndexOf('\'',Last-1):-1;
            return Text.Replace("{0}",First<0?"":"`"+Shorten(Head[(First+1)..Last])+"`")+"。";
        }
        return Line;
    }).Distinct());

    /// <summary>型の名前だけなら名前空間を省く。式はそのまま出す。</summary>
    private static string Shorten(string Text)=>Text.All(static C=>char.IsLetterOrDigit(C)||C is '.' or '_')&&Text.StartsWith("AIGameEngine.",StringComparison.Ordinal)?Text.Split('.').Last():Text;
}
