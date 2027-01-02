using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>測定の結果を、画面と文字の表で同じ言葉にする。</summary>
public static class ProfileText{
    public static string Phase(string Group)=>Group switch{
        "FrameInput"=>T("入力","Input","Entrada","输入","입력"),
        "FixedSimulation"=>T("計算","Simulation","Cálculo","计算","계산"),
        "PhysicsSimulation"=>T("物理","Physics","Física","物理","물리"),
        "PostPhysics"=>T("物理の後","After physics","Tras la física","物理之后","물리 후"),
        "Presentation"=>T("描画","Rendering","Dibujo","绘制","그리기"),
        _=>Group
    };

    /// <summary>エンジンの区間の名前は、記録の鍵を日本語のまま残し、出すときだけ訳す。</summary>
    private static string SectionName(string Name)=>Name switch{
        "接触を探す"=>T("接触を探す","find contacts","buscar contactos","查找接触","접촉 찾기"),
        "接触を解く"=>T("接触を解く","solve contacts","resolver contactos","求解接触","접촉 풀기"),
        "範囲の更新"=>T("範囲の更新","update bounds","actualizar límites","更新范围","범위 갱신"),
        "位置の更新"=>T("位置の更新","update positions","actualizar posiciones","更新位置","위치 갱신"),
        "描画の設定"=>T("描画の設定","render setup","preparación del dibujo","绘制设置","그리기 설정"),
        "描画"=>T("描画","rendering","dibujo","绘制","그리기"),
        "描画の命令を作る"=>T("描画の命令を作る","build draw commands","crear órdenes de dibujo","生成绘制命令","그리기 명령 만들기"),
        "描画の命令を送る"=>T("描画の命令を送る","submit draw commands","enviar órdenes de dibujo","提交绘制命令","그리기 명령 보내기"),
        "画面と GPU を待つ"=>T("画面と GPU を待つ","wait for display and GPU","esperar pantalla y GPU","等待画面和 GPU","화면과 GPU 대기"),
        "構造変更"=>T("構造変更","structural changes","cambios estructurales","结构变更","구조 변경"),
        _=>Name
    };
    /// <summary>名前空間を除いた名前。組は「A + B」のまま。</summary>
    public static string ShortName(string Name)=>Name.StartsWith('(')?SectionName(Name.Trim('(',')')):string.Join(" + ",Name.Split(" + ").Select(static Part=>{
        var Arguments=Part.IndexOf('(');
        var Head=Arguments<0?Part:Part[..Arguments];
        return Head[(Head.LastIndexOf('.')+1)..]+(Arguments<0?"":Part[Arguments..]);
    }));

    public static string Milliseconds(double Value)=>Value.ToString(Value>=10?"0.0":"0.000",CultureInfo.InvariantCulture);
    public static string Percent(double? Value)=>Value is {} Known?(Known*100).ToString("0.0",CultureInfo.InvariantCulture)+"%":"—";
    public static string Times(double? Value)=>Value is {} Known?Known.ToString("0.00",CultureInfo.InvariantCulture)+T(" 倍"," ×"," ×"," 倍","배"):"—";

    /// <summary>並列化率の欄。実測でなければ、必ず「推定」と付ける。</summary>
    public static string Fraction(ProfileRow Row)=>(Row.Scaling??Row.EstimatedScaling) is not {ParallelFraction:{} Known} Value?"—"
        :Percent(Known)+(Row.Scaling is null?T("（推定）"," (estimated)"," (estimado)","（推测）","(추정)"):"")+State(Value);

    /// <summary>上限の欄。並列化率が 1 のときは上限がない。</summary>
    public static string Limit(Scaling? Value)=>Value?.ParallelFraction is null?"—":Value.Limit is {} Known?Times(Known):T("上限なし","No limit","Sin límite","无上限","상한 없음");

    public static string State(Scaling Value)=>Value.State switch{
        ScalingState.Slower=>T("（1 本より遅い）"," (slower than 1 thread)"," (más lento que 1 hilo)","（比 1 个线程慢）","(1개보다 느림)"),
        ScalingState.FasterThanWorkers=>T("（本数より速い）"," (faster than the thread count)"," (más rápido que el nº de hilos)","（快于线程数）","(개수보다 빠름)"),
        _=>""
    };

    /// <summary>どのレベルを、どの操作で測ったか。記録のないことは推測せず「記録なし」と出す。</summary>
    public static string Conditions(ProfileResult Result){
        var Level=T("記録なし","Not recorded","Sin registro","无记录","기록 없음");
        if(Result.Level is {} Name){Level=Name;}
        var Loaded="";
        if(Result.Scenes is {Length:>0} Scenes){Loaded=T("（読み込んだシーン: "," (loaded scenes: "," (escenas cargadas: ","（载入的场景: ","(불러온 씬: ")+string.Join("、",Scenes)+"）";}
        var Input=T("記録なし","Not recorded","Sin registro","无记录","기록 없음");
        if(Result.Input is {} Given){Input=Given.Length==0?T("なし（操作なしで測った）","None (measured without input)","Ninguna (medido sin entrada)","无（无操作测量）","없음(조작 없이 측정)"):Given;}
        return T($"測ったレベル: {Level}{Loaded}。入力: {Input}。",$"Measured level: {Level}{Loaded}. Input: {Input}.",$"Nivel medido: {Level}{Loaded}. Entrada: {Input}.",$"测量的关卡: {Level}{Loaded}。输入: {Input}。",$"측정한 레벨: {Level}{Loaded}. 입력: {Input}.");
    }

    public static string Summary(ProfileReport Report){
        StringBuilder Text=new();
        Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"{Report.Workers} 本、{Report.Frames} フレーム（1 フレームに固定ティック {Report.Ticks:0.#} 回）の平均。CPU {Milliseconds(Report.Milliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$"Average of {Report.Workers} threads over {Report.Frames} frames ({Report.Ticks:0.#} fixed ticks per frame). CPU {Milliseconds(Report.Milliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$"Media de {Report.Workers} hilos, {Report.Frames} fotogramas ({Report.Ticks:0.#} ticks fijos por fotograma). CPU {Milliseconds(Report.Milliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$"{Report.Workers} 个线程、{Report.Frames} 帧（每帧固定 tick {Report.Ticks:0.#} 次）的平均。CPU {Milliseconds(Report.Milliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$"{Report.Workers}개, {Report.Frames}프레임(1프레임당 고정 틱 {Report.Ticks:0.#}회) 평균. CPU {Milliseconds(Report.Milliseconds)} ms")));
        if(Report.WaitMilliseconds>0){Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"、画面と GPU を待つ時間 {Milliseconds(Report.WaitMilliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$", waiting for display and GPU {Milliseconds(Report.WaitMilliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$", espera de pantalla y GPU {Milliseconds(Report.WaitMilliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$"，等待画面和 GPU 的时间 {Milliseconds(Report.WaitMilliseconds)} ms"),string.Create(CultureInfo.InvariantCulture,$", 화면·GPU 대기 시간 {Milliseconds(Report.WaitMilliseconds)} ms")));}
        Text.Append('。');
        if(Report.AllocatedBytes is {} Allocated){Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"1 フレームの確保 {Allocated/1024:0.0} KB。"),string.Create(CultureInfo.InvariantCulture,$"Allocations per frame {Allocated/1024:0.0} KB."),string.Create(CultureInfo.InvariantCulture,$"Asignación por fotograma {Allocated/1024:0.0} KB."),string.Create(CultureInfo.InvariantCulture,$"每帧分配 {Allocated/1024:0.0} KB。"),string.Create(CultureInfo.InvariantCulture,$"1프레임 할당 {Allocated/1024:0.0} KB.")));}
        if(!Report.Rows.Any(static R=>R.Workers>1)){
            Text.Append(T("分けて動いた処理がないので、本数を変えても速くなりません。","Nothing ran in parallel, so changing the thread count will not speed it up.","Nada se ejecutó en paralelo, así que cambiar los hilos no acelera.","没有并行运行的处理，改变线程数也不会变快。","나뉘어 동작한 처리가 없어 개수를 바꿔도 빨라지지 않습니다."));
            if(Report is {SingleMilliseconds:{} Alone,Scaling:{} Noise}){Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"1 本では {Milliseconds(Alone)} ms（比 {Times(Noise.Speedup)}。この差は測定のばらつきです）。"),string.Create(CultureInfo.InvariantCulture,$"{Milliseconds(Alone)} ms with 1 thread (ratio {Times(Noise.Speedup)}; this difference is measurement noise)."),string.Create(CultureInfo.InvariantCulture,$"Con 1 hilo {Milliseconds(Alone)} ms (razón {Times(Noise.Speedup)}; la diferencia es variación de medida)."),string.Create(CultureInfo.InvariantCulture,$"1 个线程时 {Milliseconds(Alone)} ms（比 {Times(Noise.Speedup)}。该差异是测量波动）。"),string.Create(CultureInfo.InvariantCulture,$"1개에서는 {Milliseconds(Alone)} ms(비 {Times(Noise.Speedup)}. 이 차이는 측정 편차입니다).")));}
            Text.Append(T("効率の目安がないので、処理ごとの見込みは出さず、上限だけを出します。","There is no efficiency reference, so per-item projections are not shown, only the limit.","No hay referencia de eficiencia; no se estima por proceso, solo el límite.","没有效率参考，因此不给出各处理的预期，只给上限。","효율 기준이 없어 처리별 예상은 내지 않고 상한만 냅니다."));
        }else if(Report is {SingleMilliseconds:{} Single,Scaling:{} Scaling}){
            Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"1 本では {Milliseconds(Single)} ms、速さの比 {Times(Scaling.Speedup)}、並列化率 {Percent(Scaling.ParallelFraction)}{State(Scaling)}、上限 {Limit(Scaling)}。"),string.Create(CultureInfo.InvariantCulture,$"{Milliseconds(Single)} ms with 1 thread, speed ratio {Times(Scaling.Speedup)}, parallel fraction {Percent(Scaling.ParallelFraction)}{State(Scaling)}, limit {Limit(Scaling)}."),string.Create(CultureInfo.InvariantCulture,$"Con 1 hilo {Milliseconds(Single)} ms, razón de velocidad {Times(Scaling.Speedup)}, fracción paralela {Percent(Scaling.ParallelFraction)}{State(Scaling)}, límite {Limit(Scaling)}."),string.Create(CultureInfo.InvariantCulture,$"1 个线程时 {Milliseconds(Single)} ms，速度比 {Times(Scaling.Speedup)}，并行化率 {Percent(Scaling.ParallelFraction)}{State(Scaling)}，上限 {Limit(Scaling)}。"),string.Create(CultureInfo.InvariantCulture,$"1개에서는 {Milliseconds(Single)} ms, 속도 비 {Times(Scaling.Speedup)}, 병렬화율 {Percent(Scaling.ParallelFraction)}{State(Scaling)}, 상한 {Limit(Scaling)}.")));
        }else{
            Text.Append(T("1 本の実測がないので、並列化率は推定です。","Without a one-thread measurement, the parallel fraction is estimated.","Sin medición con 1 hilo, la fracción paralela es estimada.","没有 1 个线程的实测，并行化率为推测值。","1개 실측이 없어 병렬화율은 추정값입니다."));
        }
        Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"1 本で動いた時間 {Milliseconds(Report.SerialMilliseconds)} ms（{Percent(Report.SerialMilliseconds/Report.Milliseconds)}）。"),string.Create(CultureInfo.InvariantCulture,$"Time run on 1 thread: {Milliseconds(Report.SerialMilliseconds)} ms ({Percent(Report.SerialMilliseconds/Report.Milliseconds)})."),string.Create(CultureInfo.InvariantCulture,$"Tiempo en 1 hilo: {Milliseconds(Report.SerialMilliseconds)} ms ({Percent(Report.SerialMilliseconds/Report.Milliseconds)})."),string.Create(CultureInfo.InvariantCulture,$"单线程运行时间 {Milliseconds(Report.SerialMilliseconds)} ms（{Percent(Report.SerialMilliseconds/Report.Milliseconds)}）。"),string.Create(CultureInfo.InvariantCulture,$"1개로 동작한 시간 {Milliseconds(Report.SerialMilliseconds)} ms({Percent(Report.SerialMilliseconds/Report.Milliseconds)}).")));
        if(Report.WholeLimitIfAllSplit is {} All){Text.Append(T(string.Create(CultureInfo.InvariantCulture,$"分けられそうな処理を全部、今の並列の処理と同じ効率（{Times(Report.ReferenceSpeedup)}）で分けたときの見込みは、全体で {Times(All)}。"),string.Create(CultureInfo.InvariantCulture,$"If all splittable work ran in parallel at the current efficiency ({Times(Report.ReferenceSpeedup)}), the projected overall gain is {Times(All)}."),string.Create(CultureInfo.InvariantCulture,$"Si todo lo divisible se repartiera con la eficiencia actual ({Times(Report.ReferenceSpeedup)}), la mejora total prevista es {Times(All)}."),string.Create(CultureInfo.InvariantCulture,$"若将可拆分的处理全部按当前并行效率（{Times(Report.ReferenceSpeedup)}）拆分，预计整体为 {Times(All)}。"),string.Create(CultureInfo.InvariantCulture,$"나눌 수 있는 처리를 모두 지금 병렬 처리와 같은 효율({Times(Report.ReferenceSpeedup)})로 나누면 전체 예상은 {Times(All)}입니다.")));}
        if(Report.SameScene==false){Text.Append(T("注意: 1 本と複数本で、件数か呼び出しの回数が違います。同じ場面の比較になっていません。","Note: 1 thread and several threads differ in item or call counts, so they do not compare the same situation.","Aviso: con 1 hilo y con varios difiere el número de elementos o llamadas; no se compara la misma situación.","注意: 1 个线程与多个线程的件数或调用次数不同，不是同一场景的比较。","주의: 1개와 여러 개에서 건수나 호출 횟수가 달라 같은 장면의 비교가 아닙니다."));}
        return Text.ToString();
    }

    /// <summary>コマンドと MCP が返す要点。全部の数値は証拠の JSON にある。</summary>
    public static object Digest(ProfileResult Result)=>new{Result.Summary,Table=Table(Result.Report).Split(Environment.NewLine),Result.Report.SameScene,Result.Evidence,Result.Recordings,Result.SingleRecordings};

    public static string Table(ProfileReport Report,int SerialCount=12){
        StringBuilder Text=new();
        Text.AppendLine(Summary(Report));
        if(Report.Rows.Any(static R=>!R.IsLoop&&R.Workers>1)){Text.AppendLine().AppendLine(T("分けて動いた処理","Parallel work","Trabajo en paralelo","并行处理","병렬 처리")).AppendLine(T("処理\t時間 ms\t1 本 ms\t件数\t本数\t仕事\t速さの比\t並列化率\t上限\t働いた ms\t始まりの遅れ ms\t終わり待ち ms","Process\ttime ms\t1-thread ms\titems\tthreads\twork\tspeed ratio\tparallel fraction\tlimit\tworked ms\tstart delay ms\tfinish wait ms","Proceso\ttiempo ms\t1 hilo ms\telementos\thilos\ttrabajo\trazón\tfracción paralela\tlímite\ttrabajado ms\tretraso inicio ms\tespera final ms","处理\t时间 ms\t1 线程 ms\t件数\t线程数\t工作\t速度比\t并行化率\t上限\t工作 ms\t开始延迟 ms\t结束等待 ms","처리\t시간 ms\t1개 ms\t건수\t개수\t작업\t속도 비\t병렬화율\t상한\t작업 ms\t시작 지연 ms\t종료 대기 ms"));}
        foreach(var Row in Report.Rows.Where(static R=>!R.IsLoop&&R.Workers>1).OrderByDescending(static R=>R.Milliseconds)){
            var Value=Row.Scaling??Row.EstimatedScaling;
            Text.AppendLine(string.Join('\t',Phase(Row.Group)+" / "+ShortName(Row.Name),Milliseconds(Row.Milliseconds),Row.Single is {} One?Milliseconds(One):"—",
                Row.Rows.ToString("0",CultureInfo.InvariantCulture),Row.Workers,Row.Jobs.ToString("0",CultureInfo.InvariantCulture),Times(Value?.Speedup),Fraction(Row),Limit(Value),
                Milliseconds(Row.Busy),Milliseconds(Row.Startup),Milliseconds(Row.Waiting)+(Row.Note is null?"":"\t"+Row.Note)));
        }
        Text.AppendLine().AppendLine(T("1 本で動いた処理（長い順）","Single-thread work (longest first)","Trabajo en un hilo (por duración)","单线程处理（按时间从长到短）","단일 스레드 처리(긴 순)")).AppendLine(T("処理\t時間 ms\t件数\t全体の見込み\t全体の上限\t理由","Process\ttime ms\titems\toverall projection\toverall limit\treason","Proceso\ttiempo ms\telementos\tprevisión total\tlímite total\tmotivo","处理\t时间 ms\t件数\t整体预期\t整体上限\t原因","처리\t시간 ms\t건수\t전체 예상\t전체 상한\t이유"));
        foreach(var Row in Report.Serial.Where(R=>R.Own>=Report.Milliseconds/1000).Take(SerialCount)){
            Text.AppendLine(string.Join('\t',Phase(Row.Group)+" / "+ShortName(Row.Name),Milliseconds(Row.Own),Row.Rows.ToString("0",CultureInfo.InvariantCulture),
                Times(Row.WholeEstimate),Times(Row.WholeLimit),Row.Note??""));
        }
        return Text.ToString();
    }
}
