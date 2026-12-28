using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>MATERIAL_PROBE が pieces か more のとき、上に毎フレーム書き換える板を 4 枚、下に模型の群れを 4 個並べる。どれにも 1 個ごとの値を付ける。more では、値を 4 組とも付ける。途中で板の数と模型の数も変える。</summary>
internal struct PieceProbe:ISystem {
    private MovingShape?Shape;
    private ModelCrowd?Crowd;
    private int Steps;
    public void Spawn(ref Transform Transform,ref MovingMesh Mesh,ref SurfaceMaterial Surface,ref SurfaceMaterialRuntime Shown){}
    public void Spawn(ref Transform Transform,ref MovingModels Models,ref SurfaceMaterial Surface,ref SurfaceMaterialRuntime Shown){}
    public void Update(in OnCanvas Tag,in Transform Transform,ref State State){
        if(ProbeLook.Mode is not("pieces" or "more")){ return; }
        var More=ProbeLook.Mode=="more";
        if(this.Shape is null){
            var Show="Assets/PieceShow.cgesurface";
            if(More){ Show="Assets/PieceMoreShow.cgesurface"; }
            this.Shape=new(true,More);
            this.Crowd=new("Assets/HalfBox.glb",8,true);
            var Place=new Transform();
            Place.Position=Transform.Position;
            State.World.CreateDeferred(Place,new MovingMesh{ Shape=this.Shape },new SurfaceMaterial{ Program=Show },new SurfaceMaterialRuntime());
            State.World.CreateDeferred(Place,new MovingModels{ Crowd=this.Crowd },new SurfaceMaterial{ Program=Show },new SurfaceMaterialRuntime());
        }
        this.Steps++;
        var Phase=this.Steps%50/50f;
        if(this.Steps is 1 or 20){
            var Room=6;
            if(this.Steps==1){ Room=2; }
            this.Shape.Resize(Room*4,[.. Enumerable.Range(0,Room).SelectMany(static Index=>new uint[]{ 0,1,2,1,3,2 }.Select(Corner=>(uint)(Index*4)+Corner))]);
        }
        var Count=Math.Min(this.Shape.Vertices.Length/4,4);
        for(var Index=0;Index<Count;Index++){
            for(var Corner=0;Corner<4;Corner++){
                var At=new Vector2(Corner&1,Corner>>1);
                this.Shape.Vertices[Index*4+Corner]=new(new(-1.2f+0.6f*Index+0.5f*At.X,0.1f+At.Y,Phase*0.1f),-Vector3.UnitZ,new(1f,0f,0f,1f),At);
                this.Shape.Extras[Index*4+Corner]=new(){ Color=Tint(Index,Phase),Uv1=new(Phase,0f),Random=(Index+0.5f)/4f,Values=new(Phase*2f,1f,Phase,Index) };
                if(More){
                    var Values=new Vector4(Phase*2f,1f,Phase,Index);
                    this.Shape.MoreValues[Index*4+Corner]=StageVertexExtra.More(Next(Values,2),Next(Values,3),Next(Values,4));
                }
            }
        }
        if(Count*4<this.Shape.Vertices.Length){ this.Shape.Fold(Count*4,this.Shape.Vertices.Length-Count*4,this.Shape.Vertices[0].Position); }
        this.Shape.Changed();
        this.Crowd!.Count=4;
        if(this.Steps%30<4){ this.Crowd.Count=2; }
        for(var Index=0;Index<this.Crowd.Count;Index++){
            this.Crowd.Instances[Index]=new(new Vector3(-1.2f+0.6f*Index,-0.6f,Phase*0.1f));
            var Values=new Vector4(Phase*2f,0f,Phase,Index);
            this.Crowd.Pieces[Index]=new(Tint(Index,Phase),Values,(Index+0.5f)/4f){ SecondValues=Next(Values,2),ThirdValues=Next(Values,3),FourthValues=Next(Values,4) };
        }
        this.Crowd.Changed();
    }
    private static Vector4 Next(Vector4 First,int Set)=>new Vector4(First.W,First.Z,First.Y,First.X)*Set+new Vector4(0f,0.25f,0.5f,0.75f);
    private static Vector4 Tint(int Index,float Phase)=>new(0.2f*(Index+1),Phase,0.5f,0.7f);
}
