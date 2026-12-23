using System.Runtime.InteropServices;

namespace CSharpGameEngine.Execution;

/// <summary>
/// 並列の仕事が送ったイベントを、1 本で動かしたときと同じ順に並べる。スレッドごとの置き場所に書き、最後に仕事の番号の順でつなぐ。
/// 置き場所は使い回すので、慣れた後はメモリを確保しない。
/// </summary>
public sealed class EventLanes<T> {
    private readonly record struct Part(int Worker,int Start,int Count);

    private readonly List<T>Queue;
    private List<T>?[]Lanes=[];
    private int[]Starts=[];
    private Part[]Parts=[];
    private bool Split;

    public EventLanes(List<T>Queue)=>this.Queue=Queue;

    public void Prepare(int Workers,int Jobs){
        if(this.Lanes.Length<Workers){
            Array.Resize(ref this.Lanes,Workers);
            this.Starts=new int[Workers];
        }
        if(this.Parts.Length<Jobs){ this.Parts=new Part[Math.Max(Jobs,this.Parts.Length*2)]; }
        foreach(var Lane in this.Lanes){ Lane?.Clear(); }
        this.Split=true;
    }

    /// <summary>仕事が書く先。分けていないときは、送り先そのもの。</summary>
    public List<T>Open(int Worker){
        if(!this.Split){ return this.Queue; }
        var Lane=this.Lanes[Worker]??=[];
        this.Starts[Worker]=Lane.Count;
        return Lane;
    }

    public void Close(int Worker,int Job){
        if(!this.Split){ return; }
        var Start=this.Starts[Worker];
        this.Parts[Job]=new(Worker,Start,this.Lanes[Worker]!.Count-Start);
    }

    public void Complete(int Jobs){
        for(var Job=0;Job<Jobs;Job++){
            var Part=this.Parts[Job];
            if(Part.Count>0){ this.Queue.AddRange(CollectionsMarshal.AsSpan(this.Lanes[Part.Worker]!).Slice(Part.Start,Part.Count)); }
        }
        this.Split=false;
    }
}
