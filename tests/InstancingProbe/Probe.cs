using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
namespace InstancingProbe;
/// <summary>箱と人形を並べる場所の原点。</summary>
public struct ProbeOrigin {
    /// <summary>後ろに並べて毎回動かす小さな箱の数（0～65535）。1 つのメッシュで描く。</summary>
    public int Crowd;
}
/// <summary>試験の進み具合。原点の Entity に付く。</summary>
public struct ProbeRuntime:IRuntimeComponent<ProbeOrigin> {
    public int Step;
    public int Boxes;
    public int Dolls;
}
/// <summary>
/// 同じ絵を 2 通りの方法で作る。環境変数 <c>INSTANCING_PROBE</c> が <c>separate</c> なら 1 つずつ別のメッシュを CPU で作って置き、
/// <c>instanced</c> なら <see cref="InstancedMeshes"/> でまとめて描く。<c>recovered</c> は、まとめて描いた後で描画のデバイスを作り直す。<c>empty</c> は 0 個にする。
/// <c>crowd</c> は、置ける数の上限まで小さな箱を足して毎回動かす。
/// 近くの箱と人形、遠く（2～8km）で重なる箱を置くので、位置、法線、骨、影、深度、色のどれが違っても絵が変わる。箱と人形の一部は、大きさをマイナスにして裏返す。
/// </summary>
internal struct ProbeSetup:ISystem {
    private static readonly string Mode=Environment.GetEnvironmentVariable("INSTANCING_PROBE")??"instanced";
    private int CrowdHandle;
    private StageMeshInstance[]?Crowd;
    public void Spawn(ref Transform Transform,ref InstancedMesh Mesh){}
    public void Update(ref Transform Transform,in ProbeOrigin Origin,ref ProbeRuntime Runtime,EngineHost Host,ref State State){
        var Meshes=Host.InstancedMeshes;
        if(!Meshes.IsReady){ return; }
        var Boxes=BoxInstances(1f);
        var Dolls=DollInstances();
        if(Runtime.Step==0){
            if(Mode=="separate"){
                foreach(var Box in Boxes){ this.Place(Bake(Shapes.Box(),Box,null),Transform,Host,ref State); }
                foreach(var Doll in Dolls){ this.Place(Bake(Shapes.Doll(),Doll,Shapes.Poses()),Transform,Host,ref State); }
            } else {
                Runtime.Boxes=Meshes.Add(Shapes.Box() with { Instancing=new StageInstancingCreateInfo { MaximumInstances=64 } },Shapes.Material());
                Runtime.Dolls=Meshes.Add(Shapes.Doll() with { Instancing=new StageInstancingCreateInfo { MaximumInstances=8,Poses=Shapes.Poses() } },Shapes.Material());
                State.World.CreateDeferred(Transform,new InstancedMesh { Handle=Runtime.Boxes });
                State.World.CreateDeferred(Transform,new InstancedMesh { Handle=Runtime.Dolls });
                CheckRejections(Meshes,Runtime.Boxes,Runtime.Dolls);
            }
        } else if(Mode!="separate"){
            // 数と場所を途中で変える。最後の絵は、最後に渡した置き方だけで決まるはず。
            if(Runtime.Step==3){ Meshes.Set(Runtime.Boxes,BoxInstances(3f).AsSpan(0,2)); }
            if(Runtime.Step==6){ Meshes.Set(Runtime.Boxes,BoxInstances(-2f)); Meshes.Set(Runtime.Dolls,Dolls.AsSpan(0,1)); }
            if(Runtime.Step==9){ Meshes.Set(Runtime.Boxes,Boxes); Meshes.Set(Runtime.Dolls,Dolls); }
            if(Runtime.Step==12&&Mode=="empty"){ Meshes.Set(Runtime.Boxes,[]); Meshes.Set(Runtime.Dolls,[]); }
            if(Runtime.Step==12&&Mode=="recovered"){
                // 大きさを 0 にすると描画が休み、戻すとデバイスから作り直す。
                Host.Renderer!.Resize(0,0);
                Host.Renderer.Resize(960,540);
            }
        }
        this.MoveCrowd(Mode=="crowd"?StageInstancingCreateInfo.InstanceLimit:Math.Clamp(Origin.Crowd,0,StageInstancingCreateInfo.InstanceLimit),Runtime.Step,Transform,Meshes,ref State);
        Runtime.Step++;
    }
    /// <summary>小さな箱を格子に並べ、波のように上下させる。置き方は毎回すべて渡し直す。</summary>
    private void MoveCrowd(int Count,int Step,in Transform Transform,InstancedMeshes Meshes,ref State State){
        if(Count==0){ return; }
        if(this.Crowd is null){
            this.Crowd=new StageMeshInstance[Count];
            this.CrowdHandle=Meshes.Add(Shapes.Box() with { Instancing=new StageInstancingCreateInfo { MaximumInstances=Count } },Shapes.Material());
            State.World.CreateDeferred(Transform,new InstancedMesh { Handle=this.CrowdHandle });
        }
        var Side=(int)MathF.Ceiling(MathF.Sqrt(this.Crowd.Length));
        for(var Index=0;Index<this.Crowd.Length;Index++){
            var Column=Index%Side-Side/2;
            var Row=Index/Side;
            this.Crowd[Index]=new StageMeshInstance(new Vector3(Column*0.5f,0.4f+0.25f*MathF.Sin(Column*0.3f+Row*0.2f+Step*0.05f),12f+Row*0.5f)){
                Scale=new Vector3(0.3f),
                UvOffset=new Vector2(Index%Shapes.Colors.Length/(float)Shapes.Colors.Length,0f),
            };
        }
        Meshes.Set(this.CrowdHandle,this.Crowd);
    }
    private static StageMeshInstance[]BoxInstances(float Shift){
        List<StageMeshInstance>Result=[];
        for(var Index=0;Index<24;Index++){
            Result.Add(new StageMeshInstance(new Vector3((Index%6-2.5f)*2.2f*Shift,0.6f,(Index/6)*2.4f)){
                Rotation=Quaternion.CreateFromYawPitchRoll(Index*0.4f,Index*0.15f,0f),
                Scale=new Vector3(0.5f+Index%3*0.4f,0.4f+Index%4*0.5f,0.8f)*Mirror(Index),
                UvOffset=new Vector2(Index%Shapes.Colors.Length/(float)Shapes.Colors.Length,0f),
            });
        }
        for(var Index=0;Index<4;Index++){
            // 奥行きの差が小さい遠くの箱。深度の符号化が違えば、前後が入れ替わる。
            var Distance=2000f*(Index+1);
            Result.Add(new StageMeshInstance(new Vector3((Index-1.5f)*Distance*0.2f,Distance*0.05f,Distance)){
                Scale=new Vector3(Distance*0.12f,Distance*0.12f,2f),
                UvOffset=new Vector2(Index/(float)Shapes.Colors.Length,0f),
            });
            Result.Add(new StageMeshInstance(new Vector3((Index-1.5f)*Distance*0.2f+Distance*0.02f,Distance*0.05f,Distance+6f)){
                Scale=new Vector3(Distance*0.12f,Distance*0.12f,2f),
                UvOffset=new Vector2((Index+1)%Shapes.Colors.Length/(float)Shapes.Colors.Length,0f),
            });
        }
        return [.. Result];
    }
    /// <summary>5 個に 1 個ずつ、1 つの軸と、3 つの軸すべてを裏返す。どちらも形の表と裏が入れ替わるので、面の向きを直さないと黒くなる。</summary>
    private static Vector3 Mirror(int Index)=>(Index%5) switch {
        1=>new Vector3(-1f,1f,1f),
        3=>-Vector3.One,
        _=>Vector3.One,
    };
    private static StageMeshInstance[]DollInstances()=>[
        new(new Vector3(-6f,0f,-3f)){ Pose=0,NextPose=0 },
        new(new Vector3(-3f,0f,-3f)){ Pose=1,NextPose=1,UvOffset=new Vector2(0.25f,0f) },
        new(new Vector3(0f,0f,-3f)){ Pose=1,NextPose=2,PoseBlend=0.4f,UvOffset=new Vector2(0.5f,0f),Rotation=Quaternion.CreateFromYawPitchRoll(0.7f,0f,0f) },
        new(new Vector3(3f,0f,-3f)){ Pose=2,NextPose=0,PoseBlend=0.75f,UvOffset=new Vector2(0.75f,0f),Scale=new Vector3(1.4f,0.8f,1.4f) },
        new(new Vector3(6f,0f,-3f)){ Pose=1,NextPose=2,PoseBlend=0.4f,Scale=new Vector3(-1f,1f,1f) },
    ];
    private void Place(StageMeshCreateInfo Mesh,in Transform Transform,EngineHost Host,ref State State){
        // 1 個だけをまとめて描くのではなく、骨もまとめる設定も無いメッシュとして足す。
        var Renderer=Host.Renderer!;
        var Entry=(Mesh:Renderer.AddMesh(Mesh),Material:Renderer.AddMaterial(Shapes.Material()));
        var Index=Renderer.AddObject(Entry.Mesh,Entry.Material);
        State.World.CreateDeferred(Transform,new Renderable { ObjectIndex=Index });
    }
    /// <summary>MeshInstancing.hlsl と同じ計算を CPU で行い、置いた後の形のメッシュを作る。</summary>
    private static StageMeshCreateInfo Bake(StageMeshCreateInfo Mesh,StageMeshInstance Instance,Matrix4x4[]?Poses){
        var Positions=Mesh.Positions.ToArray();
        var Normals=Mesh.Normals.ToArray();
        var Tangents=Mesh.Tangents.ToArray();
        var Uvs=Mesh.Uvs.ToArray();
        for(var Index=0;Index<Positions.Length;Index++){
            var Skin=Matrix4x4.Identity;
            if(Mesh.Skin is{ }Influences){
                Skin=default;
                for(var Slot=0;Slot<8;Slot++){
                    var Joint=Influences.JointIndices[Index*8+Slot];
                    var Weight=Influences.Weights[Index*8+Slot];
                    Skin+=Poses![Instance.Pose*Influences.JointCount+Joint]*(Weight*(1f-Instance.PoseBlend));
                    Skin+=Poses[Instance.NextPose*Influences.JointCount+Joint]*(Weight*Instance.PoseBlend);
                }
            }
            var World=Skin*Matrix4x4.CreateScale(Instance.Scale)*Matrix4x4.CreateFromQuaternion(Instance.Rotation)*Matrix4x4.CreateTranslation(Instance.Position);
            var InverseScale=Skin*Matrix4x4.CreateScale(Vector3.One/Instance.Scale)*Matrix4x4.CreateFromQuaternion(Instance.Rotation);
            Positions[Index]=Vector3.Transform(Positions[Index],World);
            Normals[Index]=Vector3.Normalize(Vector3.TransformNormal(Normals[Index],InverseScale));
            var Tangent=Vector3.Normalize(Vector3.TransformNormal(new Vector3(Tangents[Index].X,Tangents[Index].Y,Tangents[Index].Z),World));
            Tangents[Index]=new Vector4(Tangent,Tangents[Index].W);
            Uvs[Index]+=Instance.UvOffset;
        }
        return new StageMeshCreateInfo { Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,Indices=Mesh.Indices };
    }
    /// <summary>受け付けてはいけない入力。</summary>
    private static void CheckRejections(InstancedMeshes Meshes,int Boxes,int Dolls){
        MustReject("too many instances",()=>Meshes.Set(Boxes,new StageMeshInstance[65]));
        MustReject("an unknown pose",()=>Meshes.Set(Dolls,[new StageMeshInstance(Vector3.Zero){ Pose=3 }]));
        MustReject("a mesh without instancing",()=>Meshes.Add(Shapes.Box(),Shapes.Material()));
        MustReject("no room",()=>Meshes.Add(Shapes.Box() with { Instancing=new StageInstancingCreateInfo { MaximumInstances=0 } },Shapes.Material()));
        MustReject("poses without a skin",()=>Meshes.Add(Shapes.Box() with { Instancing=new StageInstancingCreateInfo { MaximumInstances=1,Poses=[Matrix4x4.Identity] } },Shapes.Material()));
        MustReject("half a pose",()=>Meshes.Add(Shapes.Doll() with { Instancing=new StageInstancingCreateInfo { MaximumInstances=1,Poses=[Matrix4x4.Identity] } },Shapes.Material()));
        Console.WriteLine("PROBE rejections ok");
    }
    private static void MustReject(string What,Action Action){
        try {
            Action();
        } catch(ArgumentException){
            return;
        }
        throw new InvalidOperationException($"The engine accepted {What}.");
    }
}
/// <summary>文字の入力を確かめる。受け付ける前の文字は届かず、受け付けた後の文字と編集のキーは順に届き、文字の欄で編集できるはず。</summary>
internal struct ProbeText:ISystem {
    private bool Begun;
    private bool Ended;
    private TextField?Field;
    public void Update(in ProbeOrigin Origin,EngineHost Host){
        // 自動実行の番号は、画面に出したフレームの数。
        var Frame=Host.Automation?.PresentedFrames??0;
        if(!this.Begun&&Frame>=10){
            this.Begun=true;
            Host.TextInput.Begin(20,20);
        }
        var Events=Host.TextInput.TakeEvents();
        this.Field??=new TextField(100);
        foreach(var Input in Events){ _=this.Field.Apply(Input,Host.TextInput); }
        var Text=string.Concat(Events.Where(static Input=>Input.Key==TextEditKey.None).Select(static Input=>Input.Character));
        if(Text.Length>0){ Console.WriteLine($"PROBE text {string.Join(' ',Text.Select(static Value=>((int)Value).ToString("X4",System.Globalization.CultureInfo.InvariantCulture)))}"); }
        if(!this.Ended&&Text.Contains('\r')){
            this.Ended=true;
            Console.WriteLine($"PROBE field {string.Join(' ',this.Field.Text.Select(static Value=>((int)Value).ToString("X4",System.Globalization.CultureInfo.InvariantCulture)))}");
            Host.TextInput.End();
        }
    }
}
