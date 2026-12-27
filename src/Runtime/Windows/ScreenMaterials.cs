using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Server;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.ShaderArtifacts;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary><see cref="PostProcessVolume.Materials"/> の材質を、レンダラーへ渡す形に直す。</summary>
internal sealed class ScreenMaterials {
    private readonly List<StageMaterialProgramInputs>Inputs=[];
    private readonly List<(string Material,float Weight)>Asked=[];
    private readonly List<(string Material,float Weight)>Sent=[];
    private int SentCaptures;
    private RenderServer?SentTo;
    internal void Submit(EnvironmentCollection Environment,SurfaceTextures Textures,RenderServer Renderer){
        this.Asked.Clear();
        this.Asked.AddRange(Environment.ScreenMaterials);
        // 前と同じなら、レンダラーが値を持ち続けている。
        if(ReferenceEquals(this.SentTo,Renderer)&&this.SentCaptures==Textures.CaptureVersion&&CollectionsMarshal.AsSpan(this.Asked).SequenceEqual(CollectionsMarshal.AsSpan(this.Sent))){ return; }
        this.Inputs.Clear();
        foreach(var (Material,Weight) in this.Asked){
            if(Textures.Slot(Material) is not{ }Surface){ continue; }
            if(Textures.ProgramInputs(in Surface) is not{ }Wanted||Wanted.Program.Document.Blend!=MaterialProgramBlend.Screen){
                Textures.Report($"The material '{Material}' cannot cover the screen; it needs a material program with '//@blend Screen'.");
                continue;
            }
            Mix(this.Inputs,Wanted,Weight);
        }
        Renderer.SetScreenMaterials(CollectionsMarshal.AsSpan(this.Inputs));
        this.Sent.Clear();
        this.Sent.AddRange(this.Asked);
        (this.SentCaptures,this.SentTo)=(Textures.CaptureVersion,Renderer);
    }
    /// <summary>同じ計算の材質がもうあれば値を混ぜ、無ければ、計算に書いた既定の値と混ぜて足す。</summary>
    internal static void Mix(List<StageMaterialProgramInputs>Inputs,StageMaterialProgramInputs Wanted,float Weight){
        var Index=Inputs.FindIndex(Known=>ReferenceEquals(Known.Program,Wanted.Program));
        if(Weight>=1f){
            if(Index<0){ Inputs.Add(Wanted); } else { Inputs[Index]=Wanted; }
            return;
        }
        var From=Index<0?[.. Wanted.Program.Document.Values.Select(static Value=>SurfaceTextures.ToRow(Value.Default))]:Inputs[Index].Values;
        var Values=new Vector4[Wanted.Values.Length];
        for(var Row=0;Row<Values.Length;Row++){ Values[Row]=Vector4.Lerp(From[Row],Wanted.Values[Row],Weight); }
        // 画像は混ぜられないので、効きの強い方を使う。
        var Pictures=Wanted.Textures;
        if(Index>=0&&Weight<0.5f){ Pictures=Inputs[Index].Textures; }
        var Mixed=new StageMaterialProgramInputs(Wanted.Program,Values,Pictures);
        if(Index<0){ Inputs.Add(Mixed); } else { Inputs[Index]=Mixed; }
    }
}
/// <summary>後処理の箱を集めた後で、画面全体に掛ける材質と、後処理の画像を読む所を渡す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EnvironmentCollect))]
[RunsAfter(typeof(SurfaceCanvasSubmit))]
[RunsBefore(typeof(Present))]
internal struct ScreenMaterialSubmit:ISystem {
    public void Update(ref LevelRuntime Runtime,SurfaceTextures Textures,EngineHost Host,ref State State){
        Host.Environment.Pictures=Textures;
        if(Host.Renderer is{ }Renderer){ Host.ScreenMaterials.Submit(Host.Environment,Textures,Renderer); }
    }
}
