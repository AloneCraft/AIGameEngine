using System.Globalization;
using System.Text;
namespace AIGameEngine.Authoring;

/// <summary>測定の結果を、画面と文字の表で同じ言葉にする。</summary>
public static class ProfileText{
    public static string Phase(string Group)=>Group switch{
        "FrameInput"=>"入力",
        "FixedSimulation"=>"計算",
        "PhysicsSimulation"=>"物理",
        "PostPhysics"=>"物理の後",
        "Presentation"=>"描画",
        _=>Group
    };

    /// <summary>名前空間を除いた名前。組は「A + B」のまま。</summary>
    public static string ShortName(string Name)=>Name.StartsWith('(')?Name.Trim('(',')'):string.Join(" + ",Name.Split(" + ").Select(static Part=>{
        var Arguments=Part.IndexOf('(');
        var Head=Arguments<0?Part:Part[..Arguments];
        return Head[(Head.LastIndexOf('.')+1)..]+(Arguments<0?"":Part[Arguments..]);
    }));

    public static string Milliseconds(double Value)=>Value.ToString(Value>=10?"0.0":"0.000",CultureInfo.InvariantCulture);
    public static string Percent(double? Value)=>Value is {} Known?(Known*100).ToString("0.0",CultureInfo.InvariantCulture)+"%":"—";
    public static string Times(double? Value)=>Value is {} Known?Known.ToString("0.00",CultureInfo.InvariantCulture)+" 倍":"—";

    /// <summary>並列化率の欄。実測でなければ、必ず「推定」と付ける。</summary>
    public static string Fraction(ProfileRow Row)=>(Row.Scaling??Row.EstimatedScaling) is not {ParallelFraction:{} Known} Value?"—"
        :Percent(Known)+(Row.Scaling is null?"（推定）":"")+State(Value);

    /// <summary>上限の欄。並列化率が 1 のときは上限がない。</summary>
    public static string Limit(Scaling? Value)=>Value?.ParallelFraction is null?"—":Value.Limit is {} Known?Times(Known):"上限なし";

    public static string State(Scaling Value)=>Value.State switch{
        ScalingState.Slower=>"（1 本より遅い）",
        ScalingState.FasterThanWorkers=>"（本数より速い）",
        _=>""
    };

    /// <summary>どのレベルを、どの操作で測ったか。記録のないことは推測せず「記録なし」と出す。</summary>
    public static string Conditions(ProfileResult Result){
        var Level="記録なし";
        if(Result.Level is {} Name){Level=Name;}
        var Loaded="";
        if(Result.Scenes is {Length:>0} Scenes){Loaded="（読み込んだシーン: "+string.Join("、",Scenes)+"）";}
        var Input="記録なし";
        if(Result.Input is {} Given){Input=Given.Length==0?"なし（操作なしで測った）":Given;}
        return $"測ったレベル: {Level}{Loaded}。入力: {Input}。";
    }

    public static string Summary(ProfileReport Report){
        StringBuilder Text=new();
        Text.Append(CultureInfo.InvariantCulture,$"{Report.Workers} 本、{Report.Frames} フレーム（1 フレームに固定ティック {Report.Ticks:0.#} 回）の平均。CPU {Milliseconds(Report.Milliseconds)} ms");
        if(Report.WaitMilliseconds>0){Text.Append(CultureInfo.InvariantCulture,$"、画面と GPU を待つ時間 {Milliseconds(Report.WaitMilliseconds)} ms");}
        Text.Append('。');
        if(Report.AllocatedBytes is {} Allocated){Text.Append(CultureInfo.InvariantCulture,$"1 フレームの確保 {Allocated/1024:0.0} KB。");}
        if(!Report.Rows.Any(static R=>R.Workers>1)){
            Text.Append("分けて動いた処理がないので、本数を変えても速くなりません。");
            if(Report is {SingleMilliseconds:{} Alone,Scaling:{} Noise}){Text.Append(CultureInfo.InvariantCulture,$"1 本では {Milliseconds(Alone)} ms（比 {Times(Noise.Speedup)}。この差は測定のばらつきです）。");}
            Text.Append("効率の目安がないので、処理ごとの見込みは出さず、上限だけを出します。");
        }else if(Report is {SingleMilliseconds:{} Single,Scaling:{} Scaling}){
            Text.Append(CultureInfo.InvariantCulture,$"1 本では {Milliseconds(Single)} ms、速さの比 {Times(Scaling.Speedup)}、並列化率 {Percent(Scaling.ParallelFraction)}{State(Scaling)}、上限 {Limit(Scaling)}。");
        }else{
            Text.Append("1 本の実測がないので、並列化率は推定です。");
        }
        Text.Append(CultureInfo.InvariantCulture,$"1 本で動いた時間 {Milliseconds(Report.SerialMilliseconds)} ms（{Percent(Report.SerialMilliseconds/Report.Milliseconds)}）。");
        if(Report.WholeLimitIfAllSplit is {} All){Text.Append(CultureInfo.InvariantCulture,$"分けられそうな処理を全部、今の並列の処理と同じ効率（{Times(Report.ReferenceSpeedup)}）で分けたときの見込みは、全体で {Times(All)}。");}
        if(Report.SameScene==false){Text.Append("注意: 1 本と複数本で、件数か呼び出しの回数が違います。同じ場面の比較になっていません。");}
        return Text.ToString();
    }

    /// <summary>コマンドと MCP が返す要点。全部の数値は証拠の JSON にある。</summary>
    public static object Digest(ProfileResult Result)=>new{Result.Summary,Table=Table(Result.Report).Split(Environment.NewLine),Result.Report.SameScene,Result.Evidence,Result.Recordings,Result.SingleRecordings};

    public static string Table(ProfileReport Report,int SerialCount=12){
        StringBuilder Text=new();
        Text.AppendLine(Summary(Report));
        if(Report.Rows.Any(static R=>!R.IsLoop&&R.Workers>1)){Text.AppendLine().AppendLine("分けて動いた処理").AppendLine("処理\t時間 ms\t1 本 ms\t件数\t本数\t仕事\t速さの比\t並列化率\t上限\t働いた ms\t始まりの遅れ ms\t終わり待ち ms");}
        foreach(var Row in Report.Rows.Where(static R=>!R.IsLoop&&R.Workers>1).OrderByDescending(static R=>R.Milliseconds)){
            var Value=Row.Scaling??Row.EstimatedScaling;
            Text.AppendLine(string.Join('\t',Phase(Row.Group)+" / "+ShortName(Row.Name),Milliseconds(Row.Milliseconds),Row.Single is {} One?Milliseconds(One):"—",
                Row.Rows.ToString("0",CultureInfo.InvariantCulture),Row.Workers,Row.Jobs.ToString("0",CultureInfo.InvariantCulture),Times(Value?.Speedup),Fraction(Row),Limit(Value),
                Milliseconds(Row.Busy),Milliseconds(Row.Startup),Milliseconds(Row.Waiting)+(Row.Note is null?"":"\t"+Row.Note)));
        }
        Text.AppendLine().AppendLine("1 本で動いた処理（長い順）").AppendLine("処理\t時間 ms\t件数\t全体の見込み\t全体の上限\t理由");
        foreach(var Row in Report.Serial.Where(R=>R.Own>=Report.Milliseconds/1000).Take(SerialCount)){
            Text.AppendLine(string.Join('\t',Phase(Row.Group)+" / "+ShortName(Row.Name),Milliseconds(Row.Own),Row.Rows.ToString("0",CultureInfo.InvariantCulture),
                Times(Row.WholeEstimate),Times(Row.WholeLimit),Row.Note??""));
        }
        return Text.ToString();
    }
}
