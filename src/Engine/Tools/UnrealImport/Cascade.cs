using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>古い粒子の素材（ParticleSystem）を、Niagara と同じ「粒子の値」に直す。部品は決まった種類だけで、値は時刻ごとの表に計算済みで入っている。</summary>
internal sealed class Cascade(Source Source,Niagara Particles){
    /// <summary>時刻ごとの表を読む。表が無い値は <paramref name="Fallback"/>。</summary>
    private static Niagara.Value Read(UnrealObject Module,string Name,params double[] Fallback){
        var Row=UnrealText.Struct(Module.Get(Name));
        var Table=UnrealText.Struct(Row.GetValueOrDefault("Table"));
        double[] Values=[];
        if(Table.TryGetValue("Values",out var Text)&&Text.Length>2){Values=[.. UnrealText.Split(Text[1..^1]).Select(static Item=>UnrealText.Number(Item,0))];}
        int Whole(string Key,int Default)=>(int)UnrealText.Number(Table.GetValueOrDefault(Key),Default);
        var (Count,Stride,Half)=(Whole("EntryCount",0),Whole("EntryStride",0),Whole("SubEntryStride",0));
        if(Count<1||Stride<1||Values.Length<Count*Stride){return (T,R)=>Fallback;}
        var (Scale,Bias)=(UnrealText.Number(Table.GetValueOrDefault("TimeScale"),0),UnrealText.Number(Table.GetValueOrDefault("TimeBias"),0));
        // 乱数で決まる値は、下限と上限が続けて並ぶ。
        var Random=Whole("Op",1)>1&&Half>0;
        var Size=Fallback.Length;
        return (T,R)=>{
            var At=Math.Clamp((T-Bias)*Scale,0,Count-1);
            var First=(int)At;
            var Next=Math.Min(First+1,Count-1);
            var Result=new double[Size];
            for(var Index=0;Index<Size;Index++){
                double One(int Entry,int Shift){
                    var Place=Entry*Stride+Shift+Math.Min(Index,Math.Max((Random?Half:Stride)-1,0));
                    return Place<Values.Length?Values[Place]:0;
                }
                double Both(int Shift)=>One(First,Shift)+(One(Next,Shift)-One(First,Shift))*(At-First);
                Result[Index]=Both(0);
                if(Random){Result[Index]+=(Both(Half)-Result[Index])*R;}
            }
            return Result;
        };
    }
    private static bool On(UnrealObject? Module)=>Module is not null&&UnrealText.Bool(Module.Get("bEnabled"),true);
    internal IEnumerable<JsonObject> Nodes(string Package,UnrealObject System_){
        // 同じ部品が、放出元の中の宣言（種類だけ）と、素材の直下の中身とに分かれて書いてある。段（LOD）の名前は、放出元ごとに同じ。
        UnrealObject? Find(string? Text,UnrealObject? Holder=null){
            if(UnrealText.Reference(Text) is not{}Path){return null;}
            var Name=Path[(Path.LastIndexOfAny([':','.'])+1)..];
            var Same=(Holder??System_).All().Where(Item=>Item.Name==Name).ToArray();
            if(Same.Length==0){return Holder is null?null:Find(Text);}
            var Best=Same.MaxBy(static Item=>Item.Properties.Count)!;
            if(Best.Class.Length==0){Best.Class=Same.Select(static Item=>Item.Class).FirstOrDefault(static Item=>Item.Length>0)??"";}
            return Best;
        }
        for(var Index=0;System_.Get($"Emitters({Index})") is{}Text;Index++){
            if(Find(Text) is not{}Emitter||Find(Emitter.Get("LODLevels(0)"),Emitter) is not{}Level||!On(Level)||Find(Level.Get("RequiredModule")) is not{}Required){continue;}
            var Title=UnrealText.Unquote(Emitter.Get("EmitterName")??"放出元")+"_"+Index;
            var Plan=new Niagara.Plan();
            var Modules=Level.Properties.Where(static Pair=>Pair.Key.StartsWith("Modules(",StringComparison.Ordinal)).Select(Pair=>Find(Pair.Value)).Where(On).Select(static Item=>Item!).ToArray();
            this.Read(Plan,Required,Find(Level.Get("SpawnModule")),Modules);
            string? Model=null;
            if(Find(Level.Get("TypeDataModule")) is{}Kind&&On(Kind)){
                if(Kind.Class.EndsWith("TypeDataMesh",StringComparison.Ordinal)){
                    Model=UnrealText.Reference(Kind.Get("Mesh"));
                    if(Model is null){continue;}
                    // 形の粒では、大きさが倍率になる。
                    Plan.Scale=Plan.SpriteSize;
                }else if(!Kind.Class.EndsWith("TypeDataGpu",StringComparison.Ordinal)){
                    Source.Miss(T("粒子の描き方：","Particle renderer: ","Renderizador de partículas: ","粒子渲染方式：","파티클 렌더링 방식: ")+Kind.Class.Split('.')[^1]);
                    continue;
                }
            }
            if(Particles.Node(Package,Title,0,Plan,UnrealText.Reference(Required.Get("Material")),Model) is{}Node){yield return Node;}
        }
    }
    private void Read(Niagara.Plan Plan,UnrealObject Required,UnrealObject? Spawn,UnrealObject[] Modules){
        double Number(UnrealObject Module,string Name,double Fallback)=>UnrealText.Number(Module.Get(Name),Fallback);
        var Loops=(int)Number(Required,"EmitterLoops",0);
        var Duration=Math.Max(Number(Required,"EmitterDuration",1),0.01);
        (Plan.Once,Plan.Period,Plan.Delay)=(Loops>0,Loops>0?0:Duration,Number(Required,"EmitterDelay",0));
        if(On(Spawn)){
            Plan.Rate=Read(Spawn!,"Rate",0)(0,0.5)[0]*Read(Spawn!,"RateScale",1)(0,0.5)[0];
            for(var Index=0;Spawn!.Get($"BurstList({Index})") is{}Text;Index++){
                var Row=UnrealText.Struct(Text);
                Plan.Burst+=(int)UnrealText.Number(Row.GetValueOrDefault("Count"),0);
                Plan.Delay+=UnrealText.Number(Row.GetValueOrDefault("Time"),0)*Duration;
            }
            if(Loops>0&&Plan.Rate>0){
                // 決まった時間だけ出す放出元は、その間に出る数をまとめて出す。
                Plan.Burst+=(int)Math.Max(Math.Round(Plan.Rate*Duration*Loops),1);
                Plan.Rate=0;
            }
        }
        var Origin=UnrealText.Struct(Required.Get("EmitterOrigin"));
        Plan.Offset=[UnrealText.Number(Origin.GetValueOrDefault("X"),0),UnrealText.Number(Origin.GetValueOrDefault("Y"),0),UnrealText.Number(Origin.GetValueOrDefault("Z"),0)];
        Niagara.Value Color=static (T,R)=>[1,1,1],Alpha=static (T,R)=>[1],Size=static (T,R)=>[1,1,1];
        foreach(var Module in Modules){
            var Kind=Module.Class.Split('.')[^1]["ParticleModule".Length..];
            switch(Kind){
                case "Lifetime":{
                    var Life=Read(Module,"Lifetime",1);
                    Plan.Life_(Life(0,0)[0],Life(0,1)[0]);
                    break;
                }
                case "Size":Size=Times(Size,Read(Module,"StartSize",1,1,1));break;
                case "SizeMultiplyLife":Size=Times(Size,Read(Module,"LifeMultiplier",1,1,1));break;
                case "Velocity":{
                    var Speed=Read(Module,"StartVelocity",0,0,0);
                    Plan.Push(Speed(0,0),Speed(0,1));
                    var Radial=Read(Module,"StartVelocityRadial",0);
                    if(Radial(0,0.5)[0]!=0){Plan.Burst_(Radial(0,0)[0],Radial(0,1)[0]);}
                    break;
                }
                case "AccelerationConstant":Plan.Gravity-=UnrealText.Number(UnrealText.Struct(Module.Get("Acceleration")).GetValueOrDefault("Z"),0)*0.01;break;
                case "Acceleration":Plan.Gravity-=Read(Module,"Acceleration",0,0,0)(0,0.5)[2]*0.01;break;
                case "ColorOverLife":(Color,Alpha)=(Read(Module,"ColorOverLife",1,1,1),Read(Module,"AlphaOverLife",1));break;
                case "ColorScaleOverLife":(Color,Alpha)=(Times(Color,Read(Module,"ColorScaleOverLife",1,1,1)),Times(Alpha,Read(Module,"AlphaScaleOverLife",1)));break;
                case "Color":(Color,Alpha)=(Read(Module,"StartColor",1,1,1),Read(Module,"StartAlpha",1));break;
                case "LocationPrimitiveSphere" or "LocationPrimitiveCylinder":{
                    var Radius=Read(Module,"StartRadius",50)(0,1)[0];
                    Plan.Half=[Radius,Radius,Radius];
                    if(Kind.EndsWith("Cylinder",StringComparison.Ordinal)){Plan.Half[2]=Read(Module,"StartHeight",50)(0,1)[0]/2;}
                    Plan.Round=true;
                    var Center=Read(Module,"StartLocation",0,0,0)(0,0.5);
                    for(var Axis=0;Axis<3;Axis++){Plan.Offset[Axis]+=Center[Axis];}
                    if(UnrealText.Bool(Module.Get("Velocity"),false)){
                        var Most=Radius*Read(Module,"VelocityScale",1)(0,0.5)[0];
                        Plan.Burst_(UnrealText.Bool(Module.Get("SurfaceOnly"),false)?Most:0,Most);
                    }
                    break;
                }
                case "Location":{
                    var Place=Read(Module,"StartLocation",0,0,0);
                    var (Low,High)=(Place(0,0),Place(0,1));
                    for(var Axis=0;Axis<3;Axis++){
                        Plan.Offset[Axis]+=(Low[Axis]+High[Axis])/2;
                        Plan.Half[Axis]=Math.Max(Plan.Half[Axis],Math.Abs(High[Axis]-Low[Axis])/2);
                    }
                    break;
                }
                case "Collision" or "CollisionGPU":Plan.Collides=true;break;
                case "Rotation" or "RotationRate" or "RotationRateMultiplyLife" or "MeshRotation" or "MeshRotationRate" or "SubUV" or "Light" or "ParameterDynamic" or "CameraOffset":break;
                default:Source.Miss(T("古い粒子の部品：","Legacy particle module: ","Módulo de partículas antiguo: ","旧版粒子模块：","구형 파티클 모듈: ")+Kind);break;
            }
        }
        Plan.SpriteSize=(T,R)=>Size(T,R)[..2];
        Plan.Tint=(T,R)=>[.. Color(T,R),Alpha(T,R)[0]];
    }
    private static Niagara.Value Times(Niagara.Value A,Niagara.Value B)=>(T,R)=>[.. A(T,R).Zip(B(T,R),static (X,Y)=>X*Y)];
}
