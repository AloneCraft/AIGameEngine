using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Runtime.Browser;

/// <summary>
/// 効果の計算の順番を、数の列に書く。<c>effects.js</c> がこの列を読んで WebGPU を呼ぶ。
/// 先頭の <see cref="HeaderWords"/> 語は画面と光で、その後ろに命令が続く。命令は、種類の番号の後ろに値が続く。
/// </summary>
internal sealed class BrowserEffects:PortableEffects {
    internal const int HeaderWords=40;
    /// <summary>置き場をつなぐ。効果の番号、粒の置き場を作るか、残りを作り直すか、4 つの置き場の語の数、描く段の数。</summary>
    internal const uint OpenCode=1;
    /// <summary>CPU から渡す値。語の数、値。</summary>
    internal const uint GivenCode=2;
    /// <summary>描く物を書く置き場。描く段の番号。</summary>
    internal const uint DrawnCode=3;
    /// <summary>計算。計算の番号、組の数、見出し。</summary>
    internal const uint RunCode=4;
    /// <summary>数を GPU が決める計算。計算の番号、引数の語の番号、見出し。</summary>
    internal const uint RunIndirectCode=5;
    /// <summary>描く。効果の番号、描く段の番号、描き方（<see cref="EffectLook"/> の順）、描く数がある語の番号、形の番号（ほかの描き方では 0）。</summary>
    internal const uint ShowCode=6;
    /// <summary>置き場を捨てる。効果の番号。</summary>
    internal const uint CloseCode=7;
    /// <summary>粒ごとに置く形。形の番号、語の数、頂点ごとの場所と法線。初めて描くときに 1 度だけ書く。</summary>
    internal const uint ShapeCode=8;
    /// <summary>煙の箱を描く。効果の番号、描く段の番号、箱の先頭の語、目の数 3 つ、中心、炎の明るさ、大きさ、色。</summary>
    internal const uint FogCode=9;
    /// <summary>粒の置き場の写しを残す。写しの番号。</summary>
    internal const uint KeepCode=10;
    /// <summary>写しを粒の置き場へ戻す。写しの番号。</summary>
    internal const uint ReturnCode=11;
    private readonly ArrayBufferWriter<uint>Words=new();
    private readonly Dictionary<string,uint>Numbers=new(StringComparer.Ordinal);
    private readonly List<string>Texts=[];
    private readonly Dictionary<EffectShape,uint>Shapes=[];

    /// <summary>計算の文字列。<c>effects.js</c> が、初めて見た番号のときだけ読む。</summary>
    internal string TextOf(int Number)=>this.Texts[Number];
    internal int TextCount=>this.Texts.Count;

    /// <summary>1 フレーム分の命令。効果がなく、捨てる物もなければ空。</summary>
    internal ReadOnlyMemory<uint>Write(EffectBatch?Batch,in EffectView View){
        this.Words.Clear();
        var Header=this.Words.GetSpan(HeaderWords)[..HeaderWords];
        Header.Clear();
        var Values=MemoryMarshal.Cast<uint,float>(Header);
        MemoryMarshal.Cast<float,Matrix4x4>(Values)[0]=View.View;
        void Put(Span<float>Target,Vector3 Value,float Last){
            (Target[0],Target[1],Target[2],Target[3])=(Value.X,Value.Y,Value.Z,Last);
        }
        View.Lens.CopyTo(Values[16..]);
        var Parallel=0f;
        if(View.IsParallel){ Parallel=1f; }
        Put(Values[20..],View.TowardLight,Parallel);
        Put(Values[24..],View.Sun,View.Exposure);
        Put(Values[28..],View.Ambient,0f);
        this.Words.Advance(HeaderWords);
        foreach(var Shown in this.Record(Batch)){
            if(Shown.Fog is { } Fog){
                static uint Bits(float Value)=>BitConverter.SingleToUInt32Bits(Value);
                this.Write([FogCode,(uint)Shown.Look,(uint)Shown.Storage.Id,(uint)Shown.Drawing,Fog.DrawnAt(Shown.Storage.Program),(uint)Fog.Box.CountR,(uint)Fog.Box.CountU,(uint)Fog.Box.CountF,
                    Bits(Fog.Center.X),Bits(Fog.Center.Y),Bits(Fog.Center.Z),Bits(Fog.Strength),Bits(Fog.Size.X),Bits(Fog.Size.Y),Bits(Fog.Size.Z),Bits(Fog.Color.X),Bits(Fog.Color.Y),Bits(Fog.Color.Z)]);
                continue;
            }
            var Shape=0u;
            if(Shown.Shape is { } Found){ Shape=this.NumberOf(Found); }
            this.Write([ShowCode,(uint)Shown.Storage.Id,(uint)Shown.Drawing,(uint)Shown.Look,Shown.ArgsWord,Shape]);
        }
        if(this.Words.WrittenCount==HeaderWords){ return ReadOnlyMemory<uint>.Empty; }
        return this.Words.WrittenMemory;
    }
    private uint NumberOf(EffectShape Shape){
        if(!this.Shapes.TryGetValue(Shape,out var Number)){
            Number=(uint)this.Shapes.Count+1u;
            this.Shapes.Add(Shape,Number);
            this.Write([ShapeCode,Number,(uint)Shape.Points.Length]);
            this.Write(MemoryMarshal.Cast<float,uint>(Shape.Points));
        }
        return Number;
    }
    private void Write(params ReadOnlySpan<uint>Values)=>this.Words.Write(Values);
    protected override void Open(in EffectSizes Sizes,bool IsNew,bool IsGrown){
        static uint Flag(bool Value){
            if(Value){ return 1u; }
            return 0u;
        }
        this.Write([OpenCode,(uint)this.Current.Id,Flag(IsNew),Flag(IsGrown),Sizes.DataWords,Sizes.CellWords,Sizes.DrawnWords,Sizes.ArgWords,(uint)this.Current.Program.Drawings.Length]);
    }
    protected override void Close(Storage Storage)=>this.Write([CloseCode,(uint)Storage.Id]);
    public override void UseGiven(ReadOnlySpan<uint>Words){
        this.Write([GivenCode,(uint)Words.Length]);
        this.Write(Words);
    }
    public override void UseDrawn(int Drawing)=>this.Write([DrawnCode,(uint)Drawing]);
    public override void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups)=>this.Write(RunCode,Kernel,in Plan,Groups);
    public override void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord)=>this.Write(RunIndirectCode,Kernel,in Plan,ArgsWord);
    public override void Keep(int Slot)=>this.Write([KeepCode,(uint)Slot]);
    public override void Return(int Slot)=>this.Write([ReturnCode,(uint)Slot]);
    private void Write(uint Code,EffectKernel Kernel,in EffectPlan Plan,uint Count){
        if(!this.Numbers.TryGetValue(Kernel.Key,out var Number)){
            Number=(uint)this.Texts.Count;
            this.Numbers.Add(Kernel.Key,Number);
            this.Texts.Add(Kernel.Text);
        }
        this.Write([Code,Number,Count]);
        this.Write(MemoryMarshal.Cast<EffectPlan,uint>(new ReadOnlySpan<EffectPlan>(in Plan)));
    }
}
