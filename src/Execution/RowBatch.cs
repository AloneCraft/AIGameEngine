namespace CSharpGameEngine.Execution;

/// <summary>
/// 同時に動かしてよいループの組。違う構成の配列も、違うシステムも、まとめて 1 列の仕事にして配る。待ち合わせは組に 1 回で済む。
/// 中身は毎回入れ直す。加えた順が、1 本で動かすときの順になる。
/// </summary>
public sealed class RowBatch {
    internal struct Entry {
        internal RowLoop Loop;
        internal int Rows;
        internal int JobRows;
        internal int FirstJob;
        internal int Jobs;
        /// <summary>分けて動かしたときに、各スレッドが使った時間の合計。</summary>
        internal long Busy;
    }

    internal Entry[]Entries=new Entry[4];
    internal BatchTiming Timing;
    internal int Count{get;private set;}
    internal int Jobs{get;private set;}

    public RowBatch Begin(){
        this.Count=0;
        return this;
    }

    public void Add(RowLoop Loop,int Rows){
        if(Rows<=0){ return; }
        if(this.Count==this.Entries.Length){ Array.Resize(ref this.Entries,this.Count*2); }
        this.Entries[this.Count++]=new Entry{ Loop=Loop,Rows=Rows };
    }

    /// <summary>仕事に番号を付ける。先に加えたループほど、同じループの中では行番号が大きいほど、番号が小さい。</summary>
    internal void Number(int Entry,int JobRows){
        ref var Target=ref this.Entries[Entry];
        Target.JobRows=JobRows;
        Target.FirstJob=Entry==0?0:this.Jobs;
        Target.Jobs=(Target.Rows-1)/JobRows+1;
        this.Jobs=Target.FirstJob+Target.Jobs;
    }
}
