/// <summary>どれかの言語の予約語と、英字でない名前。</summary>
public struct texture2D { public float sampler; public int vec3f; }
[EffectCells(8)]
public struct buffer { public int discard; }
/// <summary>すぐ隣に並ぶ格子。範囲の外へ足すと、もう片方の中身が変わる。</summary>
[EffectCells(4)]
public struct packoffset { public int layout; }
[Effect]
public struct Names {
    public struct sample {
        public int input;
        public uint output;
        public float half;
        public Vector2 fn;
        public texture2D 質感;
        public int 番号;
        public int _;
        public int a__b;
        public int gl_Position;
        public int gl;
    }
    public static void main(ref sample inout,uint Index,in texture2D uniform,ref EffectGrid<buffer>groupshared,ref EffectGrid<packoffset>register){
        var filter=inout.input;
        var let=filter+1;
        var 番号=let*2;
        for(var loop=0;loop<3;loop++){ 番号+=loop; }
        inout.番号=番号+precise(番号)+uniform.vec3f;
        inout.output=Index;
        inout.half=uniform.sampler;
        inout.fn=new(1f,2f);
        inout.質感.vec3f=inout.input*3;
        inout._=4;
        inout.a__b=5;
        inout.gl_Position=6;
        var gl=inout.input-7;
        inout.gl=gl;
        groupshared.Add(filter,new buffer{ discard=1 });
        register.Add(filter,new packoffset{ layout=100 });
    }
    public static void Data(ref sample Cells,in EffectGrid<buffer>Drawn,in EffectGrid<packoffset>technique)=>
        Cells.a__b+=Drawn[Cells.input].discard*Params(Cells.input)+technique[Cells.input].layout*7;
    private static int precise(int highp){
        highp++;
        return highp;
    }
    private static int Params(int Data)=>Data;
}
