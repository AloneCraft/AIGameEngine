using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>
/// 実行するノード 1 つ。別のグラフを呼ぶノードは中を広げてあるので、番号はグラフ全体で 1 つずつになる。
/// ノードの種類ごとに 1 つの型を作り、始める時、毎ティック、やめる時のコードを出す。
/// </summary>
internal abstract class BehaviorNodeFragment {
    protected const string Running=BehaviorGraphSymbols.Result+".Running";
    protected const string Success=BehaviorGraphSymbols.Result+".Success";
    protected const string Failure=BehaviorGraphSymbols.Result+".Failure";
    private const string Ticks=BehaviorGraphSymbols.Namespace+"BehaviorTime.ToTicks";

    internal int Index;
    internal string Name=string.Empty;
    /// <summary>前の名前。別のグラフの中では、呼んだノードの前の名前との組を全部並べる。</summary>
    internal string[]FormerNames=[];
    /// <summary>保存に書く種類。種類が変わったノードは、続けられない。</summary>
    internal string Kind=string.Empty;
    internal List<BehaviorNodeFragment>Children=[];
    /// <summary><c>When</c> の条件。無ければ null。</summary>
    internal string?Condition;
    /// <summary>条件が合わなくなったら、やめる。</summary>
    internal bool AbortsSelf;
    /// <summary>条件が合うようになったら、<c>Selector</c> の後ろの子をやめて移る。</summary>
    internal bool AbortsLower;

    protected string Self=>"this.Nodes["+this.Index+"]";
    protected static string After(string Seconds)=>"this.Tick + "+Ticks+"("+Seconds+", this.State.FixedTickRate)";

    /// <summary>始められるかを調べる。始められなければ <c>return</c> する。</summary>
    protected virtual IEnumerable<string>Guard()=>[];
    /// <summary>始める時に 1 回だけ動く。</summary>
    protected virtual IEnumerable<string>Start()=>[];
    /// <summary>毎ティック動く。<c>Result</c> に様子を入れる。</summary>
    protected abstract IEnumerable<string>Body();
    /// <summary>終わった時と、やめる時に動く。</summary>
    protected virtual IEnumerable<string>End()=>[];
    /// <summary>やめる時に、<see cref="End"/> の前に動く。</summary>
    protected virtual IEnumerable<string>Stop()=>this.Children.Select(static Child=>$"this.Stop{Child.Index}();");

    /// <summary>ノード 1 つ分の関数。</summary>
    internal IEnumerable<string>Emit(){
        yield return $"        // {this.Name}";
        if(this.Condition is not null){ yield return $"        private readonly bool When{this.Index}() => {this.Condition};"; }
        if(this.AbortsLower){
            yield return $"        private readonly bool Turned{this.Index}() {{";
            yield return $"            var Now = this.When{this.Index}();";
            yield return $"            var Before = {this.Self}.Seen;";
            yield return $"            {this.Self}.Seen = Now;";
            yield return "            return Now && !Before;";
            yield return "        }";
        }
        yield return $"        internal {BehaviorGraphSymbols.Result} Run{this.Index}() {{";
        yield return $"            ref var Node = ref {this.Self};";
        yield return "            if (!Node.Running) {";
        if(this.Condition is not null){ yield return $"                if (!this.When{this.Index}()) return Node.Result = {Failure};"; }
        foreach(var Line in this.Guard()){ yield return "                "+Line; }
        yield return "                Node.Running = true;";
        foreach(var Line in this.Start()){ yield return "                "+Line; }
        if(this.AbortsSelf){
            yield return $"            }} else if (!this.When{this.Index}()) {{";
            yield return $"                this.Stop{this.Index}();";
            yield return $"                return Node.Result = {Failure};";
        }
        yield return "            }";
        yield return $"            var Result = {Running};";
        foreach(var Line in this.Body()){ yield return "            "+Line; }
        yield return "            Node.Result = Result;";
        yield return $"            Node.Running = Result == {Running};";
        string[]Last=[.. this.End()];
        if(Last.Length>0){
            yield return "            if (!Node.Running) {";
            foreach(var Line in Last){ yield return "                "+Line; }
            yield return "            }";
        }
        yield return "            return Result;";
        yield return "        }";
        yield return $"        private void Stop{this.Index}() {{";
        yield return $"            ref var Node = ref {this.Self};";
        yield return "            if (!Node.Running) return;";
        yield return "            Node.Running = false;";
        foreach(var Line in this.Stop().Concat(Last)){ yield return "            "+Line; }
        yield return "        }";
    }
}

/// <summary>順番に行う。</summary>
internal sealed class SequenceFragment:BehaviorNodeFragment {
    protected override IEnumerable<string>Start()=>["Node.Step = 0;"];
    protected override IEnumerable<string>Body(){
        yield return "switch (Node.Step) {";
        for(var Step=0;Step<this.Children.Count;Step++){
            yield return $"    case {Step}:";
            yield return $"        Result = this.Run{this.Children[Step].Index}();";
            if(Step+1<this.Children.Count){
                yield return $"        if (Result != {Success}) break;";
                yield return $"        Node.Step = {Step+1};";
                yield return $"        goto case {Step+1};";
            }else{
                yield return "        break;";
            }
        }
        yield return "}";
    }
}

/// <summary>上から試す。前の子の条件が合うようになったら、今の子をやめて移る。</summary>
internal sealed class SelectorFragment:BehaviorNodeFragment {
    protected override IEnumerable<string>Start()=>["Node.Step = 0;"];
    protected override IEnumerable<string>Body(){
        var Else=string.Empty;
        for(var Step=0;Step+1<this.Children.Count;Step++){
            if(!this.Children[Step].AbortsLower){ continue; }
            yield return $"{Else}if (Node.Step > {Step} && this.Turned{this.Children[Step].Index}()) {{";
            foreach(var Later in this.Children.Skip(Step+1)){ yield return $"    this.Stop{Later.Index}();"; }
            yield return $"    Node.Step = {Step};";
            Else="} else ";
        }
        if(Else.Length>0){ yield return "}"; }
        yield return "switch (Node.Step) {";
        for(var Step=0;Step<this.Children.Count;Step++){
            var Child=this.Children[Step];
            yield return $"    case {Step}:";
            yield return $"        Result = this.Run{Child.Index}();";
            if(Step+1<this.Children.Count){
                yield return $"        if (Result != {Failure}) break;";
                // 失敗した後に条件が合ったままなら、崩れてまた合うまで戻らない。
                if(Child.AbortsLower){ yield return $"        this.Nodes[{Child.Index}].Seen = this.When{Child.Index}();"; }
                yield return $"        Node.Step = {Step+1};";
                yield return $"        goto case {Step+1};";
            }else{
                yield return "        break;";
            }
        }
        yield return "}";
    }
}

/// <summary>同時に行う。どの子も 1 回ずつ進めてから、終わるかを決める。</summary>
internal sealed class ParallelFragment(bool AnySuccess,bool AnyFailure):BehaviorNodeFragment {
    protected override IEnumerable<string>Start()=>this.Children.Select(static Child=>$"this.Nodes[{Child.Index}].Result = {Running};");
    protected override IEnumerable<string>Body(){
        yield return "var Succeeded = 0;";
        yield return "var Failed = 0;";
        foreach(var Child in this.Children){
            var Node=$"this.Nodes[{Child.Index}]";
            yield return $"if ({Node}.Result == {Running}) this.Run{Child.Index}();";
            yield return $"if ({Node}.Result == {Success}) Succeeded++;";
            yield return $"else if ({Node}.Result == {Failure}) Failed++;";
        }
        yield return $"if (Failed >= {(AnyFailure?1:this.Children.Count)}) Result = {Failure};";
        yield return $"else if (Succeeded >= {(AnySuccess?1:this.Children.Count)}) Result = {Success};";
        // 全部終わっても、どちらの数もそろわない。
        yield return $"else if (Succeeded + Failed == {this.Children.Count}) Result = {Failure};";
        yield return $"if (Result != {Running}) {{";
        foreach(var Child in this.Children){ yield return $"    this.Stop{Child.Index}();"; }
        yield return "}";
    }
}

/// <summary>繰り返す。1 ティックに 1 回まで。</summary>
internal sealed class RepeatFragment(int Times,string?Until):BehaviorNodeFragment {
    protected override IEnumerable<string>Start()=>["Node.Step = 0;"];
    protected override IEnumerable<string>Body(){
        yield return $"var Once = this.Run{this.Children[0].Index}();";
        yield return $"if (Once != {Running}) {{";
        if(Times>0){ yield return "    Node.Step++;"; }
        var Else="    ";
        if(Until is not null){
            yield return $"    if (Once == {BehaviorGraphSymbols.Result}.{Until}) Result = {Success};";
            Else="    else ";
        }
        if(Times>0){ yield return $"{Else}if (Node.Step >= {Times}) Result = {(Until is null?Success:Failure)};"; }
        yield return "}";
    }
}

/// <summary>成功と失敗を逆にする。</summary>
internal sealed class InvertFragment:BehaviorNodeFragment {
    protected override IEnumerable<string>Body()=>[
        $"Result = this.Run{this.Children[0].Index}();",
        $"if (Result == {Success}) Result = {Failure};",
        $"else if (Result == {Failure}) Result = {Success};",
    ];
}

/// <summary>別のグラフ。中の始まりのノードと同じ結果になる。</summary>
internal sealed class GraphFragment:BehaviorNodeFragment {
    protected override IEnumerable<string>Body()=>[$"Result = this.Run{this.Children[0].Index}();"];
}

/// <summary>終わるか、やめてから、しばらく行わない。</summary>
internal sealed class CooldownFragment(string Seconds):BehaviorNodeFragment {
    protected override IEnumerable<string>Guard()=>[$"if (this.Tick < Node.Until) return Node.Result = {Failure};"];
    protected override IEnumerable<string>Body()=>[$"Result = this.Run{this.Children[0].Index}();"];
    protected override IEnumerable<string>End()=>[$"Node.Until = {After(Seconds)};"];
}

/// <summary>時間がたったら、やめて失敗する。同じティックに終わった子は、間に合っている。</summary>
internal sealed class TimeoutFragment(string Seconds):BehaviorNodeFragment {
    protected override IEnumerable<string>Start()=>[$"Node.Until = {After(Seconds)};"];
    protected override IEnumerable<string>Body()=>[
        $"Result = this.Run{this.Children[0].Index}();",
        $"if (Result == {Running} && this.Tick >= Node.Until) {{",
        $"    this.Stop{this.Children[0].Index}();",
        $"    Result = {Failure};",
        "}",
    ];
}

/// <summary>待つ。</summary>
internal sealed class WaitFragment(string Seconds):BehaviorNodeFragment {
    protected override IEnumerable<string>Start()=>[$"Node.Until = {After(Seconds)};"];
    protected override IEnumerable<string>Body()=>[$"if (this.Tick >= Node.Until) Result = {Success};"];
}

/// <summary>条件を 1 回だけ調べる。</summary>
internal sealed class ConditionFragment(string Test):BehaviorNodeFragment {
    protected override IEnumerable<string>Body()=>[$"if ({Test}) Result = {Success};",$"else Result = {Failure};"];
}

/// <summary>値を書く。</summary>
internal sealed class SetFragment(int Part,string Target,string Value):BehaviorNodeFragment {
    protected override IEnumerable<string>Body()=>[$"{Target} = {Value};",$"this.Slot{Part}.Written = true;",$"Result = {Success};"];
}

/// <summary>行動の部品を有効にし、終わるのを待つ。</summary>
internal sealed class DoFragment(BehaviorPart Action,string?Value):BehaviorNodeFragment {
    internal readonly BehaviorPart Action=Action;
    protected override IEnumerable<string>Start(){
        if(Value is not null){ yield return $"this.Part{this.Action.Index} = {Value};"; }
        yield return $"{BehaviorGraphSymbols.Namespace}BehaviorActions.Start(ref this.Part{this.Action.Index}, ref this.Slot{this.Action.Index});";
        yield return "Node.Until = this.Tick;";
    }
    // 始めたティックは、System がまだ動いていない。
    protected override IEnumerable<string>Body()=>[$"if (Node.Until != this.Tick) Result = {BehaviorGraphSymbols.Namespace}BehaviorActions.ResultOf(ref this.Part{this.Action.Index});"];
    protected override IEnumerable<string>End()=>[$"this.Slot{this.Action.Index}.Enabled = false;"];
    // 同じティックに始めてやめた行動は、System が 1 回も動いていないので知らせない。
    protected override IEnumerable<string>Stop()=>[$"if (Node.Until != this.Tick) this.Stopped{this.Action.Index}.Send(new {BehaviorGraphSymbols.Stopped(this.Action.TypeFullyQualifiedName)}(this.Entity));"];
}
