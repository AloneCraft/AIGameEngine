using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>MATERIAL_PROBE が compute のとき、GPU で毎フレーム 1 つ数え、その数の入った絵を作って見せる。絵は別の置き場へ写してから画像にし、数は CPU へも戻す。</summary>
internal struct ComputeProbe:ISystem {
    private const int Width=13,Height=7,Picture=GpuPicture.Alignment;
    private static readonly int[]Given=[0,1];
    private GpuStorage?Work,Shown;
    private int Steps,Last;
    private int[]?Arrived;
    public void Update(in OnCanvas Tag,ref SurfaceMaterial Surface,EngineHost Host){
        if(ProbeLook.Mode!="compute"){ return; }
        var Words=GpuPicture.RowWords(Width)*Height;
        this.Work??=new(Picture+Words);
        this.Shown??=new(Picture+Words);
        this.Arrived??=[0,0];
        if(Host.Compute.Program("Assets/Steps.cgecompute") is not{ }Program){ return; }
        this.Steps++;
        Host.Compute.Run(Program,"Count",this.Work,[1],Given,1);
        Host.Compute.Run(Program,"Paint",this.Work,[],null,1);
        Host.Compute.Copy(this.Work,Picture,this.Shown,Picture,Words);
        Host.Compute.Picture(this.Shown,Picture,"computed",Width,Height);
        var (Sent,Box)=(this.Steps,this.Arrived);
        Host.Compute.Read(this.Work,0,1,Values=>{
            // 戻った数は、頼んだときの回数と同じはず。
            if(Values[0]!=Sent){ Console.WriteLine($"PROBE GPU から戻った数が {Values[0]}。{Sent} のはず"); }
            Box[0]=Sent;
        });
        // 値は数フレームで戻る（1 フレームに何回も数えることがある）。いつまでも戻らなければ知らせる。
        if(this.Steps-Box[0]>60&&this.Last!=Box[0]+1){
            this.Last=Box[0]+1;
            Console.WriteLine($"PROBE GPU の値が戻らない。{this.Steps} 回目で、最後に戻ったのは {Box[0]} 回目");
        }
        Surface.ProgramValues=$"Picture=capture:computed;Steps={this.Steps};Written=1";
    }
}
/// <summary>MATERIAL_PROBE が次のとき、画像を見せる場所に置く物。volume：光る煙の箱。plate：同じ見え方になるはずの板。cloud：日の光を散らす煙。soot：光を吸うだけの煙。</summary>
internal struct VolumeProbe:ISystem {
    private bool Placed;
    public void Update(in OnCanvas Tag,in Transform Transform,ref State State){
        if(this.Placed||ProbeLook.Mode is not("volume" or "plate" or "cloud" or "soot")){ return; }
        this.Placed=true;
        var Shape=new MovingShape(false);
        var Program="Assets/Volume.cgesurface";
        var Values=ProbeLook.Mode switch{ "cloud"=>"Scatter=0.9;Thickness=3","soot"=>"Thickness=3",_=>"Glow=1.2,0.6,0.1" };
        if(ProbeLook.Mode=="plate"){
            Program="Assets/Plate.cgesurface";
            Shape.Resize(4,[0,1,2,1,3,2]);
            for(var Corner=0;Corner<4;Corner++){ Shape.Vertices[Corner]=new(new((Corner&1)*2f-1f,(Corner>>1)*2f-1f,0f),-System.Numerics.Vector3.UnitZ,System.Numerics.Vector4.One,default); }
        }else{
            // 体積は、形の外接箱の中を満たす。角の 2 点だけで足りる。
            Shape.Resize(3,[0,1,2]);
            Shape.Fold(0,3,new(-1f,-1f,-0.5f));
            Shape.Fold(1,1,new(1f,1f,0.5f));
        }
        Shape.Changed();
        var Place=new Transform();
        Place.Position=Transform.Position;
        State.World.CreateDeferred(Place,new MovingMesh{ Shape=Shape },new SurfaceMaterial{ Program=Program,ProgramValues=Values },new SurfaceMaterialRuntime());
    }
}
