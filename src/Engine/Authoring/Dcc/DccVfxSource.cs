using System.Globalization;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 効果のレシピから、ゲームが実行する C# を書き出す。Studio の見本（<see cref="DccVfxSimulation"/>）と同じ数、速さ、重力、大きさになる。
/// どの種類も、知らせを 1 つ送るだけで、その場所に絵と音が出る。
/// </summary>
public static class DccVfxSource{
    /// <summary>光る板は縁へ向かって薄くなるので、見本の半径 1 に対して、さし渡しをこれだけ大きくする。</summary>
    private const float GlowSizePerRadius=3.6f;

    /// <summary>C# の型の頭に付ける名前。</summary>
    public static string TypeStem(string Name){
        var Sb=new StringBuilder();
        var UpperNext=true;
        foreach(var Ch in Name??""){
            if(!char.IsLetterOrDigit(Ch)){
                UpperNext=true;
                continue;
            }
            Sb.Append(UpperNext?char.ToUpperInvariant(Ch):Ch);
            UpperNext=false;
        }
        if(Sb.Length==0||char.IsDigit(Sb[0])){Sb.Insert(0,"DccVfx");}
        return Sb.ToString();
    }
    public static string FileName(string Stem)=>$"Source/Effects/{Stem}Effect.cs";
    /// <summary>送ると効果が出る知らせの型。</summary>
    public static string EventType(string Name)=>TypeStem(Name)+"Burst";
    /// <summary>シーンに置く部品の型。</summary>
    public static string PlayerType(string Name)=>TypeStem(Name)+"Player";
    /// <summary>ゲームのコードから呼ぶ 1 行。</summary>
    public static string CallLine(string Name)=>$"Bursts.Send(new {EventType(Name)}{{Place=場所}});";

    public static string Write(DccVfxRecipe Recipe,string SoundPath){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentException.ThrowIfNullOrWhiteSpace(SoundPath);
        var (Body,Values)=Recipe.Kind switch{
            DccVfxKind.ParticleBurst=>(ParticleCode,Particle(Recipe)),
            DccVfxKind.Destruction=>(DestructionCode,Destruction(Recipe)),
            DccVfxKind.FluidSplash=>(FluidCode,Fluid(Recipe)),
            _=>throw new ArgumentOutOfRangeException(nameof(Recipe))
        };
        var Life=Math.Clamp(Recipe.LifetimeSeconds,0.15f,10f);
        var Text=new StringBuilder(Head+Body);
        foreach(var (Key,Value) in Values){Text.Replace("$"+Key+"$",Value);}
        Text.Replace("$Using$",Recipe.Kind==DccVfxKind.Destruction?"using AIGameEngine.Destruction;\n":"");
        Text.Replace("$Sound$",SoundPath).Replace("$Life$",Number(Life)).Replace("$Stay$",Number(Math.Max(Life+0.5f,1f)));
        Text.Replace("$Gravity$",Number(Recipe.Gravity)).Replace("$Speed$",Number(Recipe.InitialSpeed));
        return Text.Replace("$T$",TypeStem(Recipe.Name)).ToString().ReplaceLineEndings("\n");
    }

    private static Dictionary<string,string> Particle(DccVfxRecipe Recipe)=>new(){
        ["Count"]=Whole(Math.Clamp(Recipe.Count,4,256)),
        ["Capacity"]=Whole(Math.Clamp(Recipe.Count,4,256)*32),
        ["Size"]=Plain(0.14f*GlowSizePerRadius),["EndSize"]=Plain(0.14f*GlowSizePerRadius*0.35f),
        ["Color"]=Color(Recipe,8f),["Brightness"]=Number(Recipe.EmissiveIntensity)
    };
    /// <summary>衝撃は、見本と同じく 12 m/s を 1 とする。結合の強さは、この衝撃で切れ始める境になる。</summary>
    private static Dictionary<string,string> Destruction(DccVfxRecipe Recipe)=>new(){
        ["Count"]=Whole(Math.Clamp(Recipe.Count,4,128)),["Capacity"]=Whole(Math.Clamp(Recipe.Count,4,128)*32),
        ["Strain"]=Number(BreakStrain*Math.Clamp(Recipe.ImpactSpeedMetersPerSec/12f,0.1f,2f)*1.5f),
        ["Color"]=Color(Recipe,1f)
    };
    private static Dictionary<string,string> Fluid(DccVfxRecipe Recipe){
        var Radius=Recipe.FluidCellSizeMeters*2.5f;
        var Volume=MathF.PI*Radius*Radius*Recipe.FluidInflowDepthMeters*0.5f;
        return new(){
            ["Count"]=Whole(Math.Clamp(Recipe.Count,4,256)),["Capacity"]=Whole(Math.Clamp(Recipe.Count,4,256)*32),
            ["Color"]=Color(Recipe,1f),["Radius"]=Number(Radius),["Rate"]=Number(Volume/PourSeconds),["Pour"]=Number(PourSeconds)
        };
    }

    /// <summary>結合の強さ 1 が切れる、ひずみ（N·s）。100 kg の物が 12 m/s でぶつかる強さ。</summary>
    internal const float BreakStrain=1200f;
    /// <summary>水柱の分の水を足し終えるまでの秒。</summary>
    private const float PourSeconds=0.25f;
    private static string Color(DccVfxRecipe Recipe,float Most)=>
        string.Join(',',new[]{Recipe.LinearColorR,Recipe.LinearColorG,Recipe.LinearColorB}.Select(Part=>Number(Math.Clamp(Part,0f,Most))));
    private static string Number(float Value)=>Plain(Value)+"f";
    /// <summary>曲線の文字に書く数。C# の数と違い、後ろに f を付けると読めない。</summary>
    private static string Plain(float Value)=>Value.ToString("0.####",CultureInfo.InvariantCulture);
    private static string Whole(int Value)=>Value.ToString(CultureInfo.InvariantCulture);

    private const string Head="""
        using System.Numerics;
        $Using$using AIGameEngine.Effects;
        using AIGameEngine.Entities;
        using AIGameEngine.Numerics;
        using AIGameEngine.Runtime.Physics;
        using AIGameEngine.Runtime.Lighting;
        using AIGameEngine.Runtime.Windows;

        /// <summary>
        /// 送ると、その場所で 1 回出る知らせ。System の引数に <c>in EventWriter&lt;$T$Burst&gt; Bursts</c> を足し、
        /// <c>Bursts.Send(new $T$Burst{Place=場所});</c> と書く。
        /// </summary>
        public struct $T$Burst:IEvent{
            public Logical.Vector3 Place;
        }


        """;

    /// <summary>シーンに置いた物が、決めた時に知らせを送る。</summary>
    private const string PlayerCode="""
        /// <summary>シーンに置くと、その場所で自動で出す。</summary>
        public struct $T$Player(){
            /// <summary>ゲームが始まったときに 1 回出す。</summary>
            public bool PlayAtStart=true;
            /// <summary>繰り返す間隔（秒）。0 なら繰り返さない。</summary>
            public float RepeatSeconds=0f;
        }
        public struct $T$PlayerState:IRuntimeComponent<$T$Player>{
            public bool Started;
            public float Waited;
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        public struct $T$Repeat:ISystem{
            public void Update(Entity Entity,in Transform Transform,in $T$Player Player,ref $T$PlayerState Runtime,in EventWriter<$T$Burst> Bursts,in State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime||State.FixedTickRate<=0){return;}
                var Due=!Runtime.Started&&Player.PlayAtStart;
                Runtime.Started=true;
                Runtime.Waited+=1f/State.FixedTickRate;
                if(Player.RepeatSeconds>0f&&Runtime.Waited>=Player.RepeatSeconds){Due=true;}
                if(!Due||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
                Runtime.Waited=0f;
                Bursts.Send(new $T$Burst{Place=new(World.M41,World.M42,World.M43)});
            }
        }

        """;

    private const string ParticleCode="""
        /// <summary>光る粒。知らせを受けるたびに作り、消えるまで残す。</summary>
        [Effect(Capacity=$Capacity$)]
        public struct $T$Effect(){
            /// <summary>1 回に出す粒の数。</summary>
            public int Count=$Count$;
            /// <summary>飛び出す速さ（m/s）。</summary>
            public float Speed=$Speed$;
            /// <summary>下へ引く強さ（m/s²）。負なら昇る。</summary>
            public float Gravity=$Gravity$;
            /// <summary>粒が消えるまでの秒。</summary>
            public float LifeSeconds=$Life$;
            /// <summary>粒のさし渡し（m）。「寿命の割合 大きさ」を並べる。</summary>
            public OverLife Size=new(){Keys="0 $Size$, 1 $EndSize$"};
            public Vector3 Color=new($Color$);
            /// <summary>明るさ。1 で、画面の白と同じくらいになる。</summary>
            public float Brightness=$Brightness$;
            /// <summary>画面の白の明るさ（nit）。出すときに、シーンの露出から決まる。</summary>
            public float White=1f;
            /// <summary>床や壁にぶつかる範囲（m）。</summary>
            public float Reach=12f;
            public struct Particle{
                public Vector3 Position;
                public Vector3 Velocity;
                public float Age;
                public float Life;
                public float Scale;
            }

            [EffectBirth(Count=nameof(Count))]
            public static void Spawn(ref Particle Particle,in $T$Effect Self,in EffectFrame Frame,ref EffectRandom Random){
                var Angle=Random.Unit()*MathF.Tau;
                var Rise=Random.Range(0.25f,1f);
                var Direction=new Vector3(MathF.Cos(Angle)*MathF.Cos(Rise),MathF.Sin(Rise),MathF.Sin(Angle)*MathF.Cos(Rise));
                Particle.Position=Frame.Origin;
                Particle.Velocity=Frame.Turn(Direction)*(Self.Speed*Random.Range(0.55f,1.3f));
                Particle.Age=-Random.Range(0f,0.18f);
                Particle.Life=Self.LifeSeconds;
                Particle.Scale=Random.Range(0.57f,1.43f);
            }
            public static void Move(ref Particle Particle,in $T$Effect Self,in EffectFrame Frame,in SceneSurface Scene){
                if(Particle.Age>=0f){
                    Motion.Fall(ref Particle.Velocity,Self.Gravity,Frame.Step);
                    Motion.Move(ref Particle.Position,Particle.Velocity,Frame.Step);
                    Motion.Collide(ref Particle.Position,ref Particle.Velocity,in Scene,0.02f,0.2f,0.1f);
                }
            }
            [EffectDraw(Look=EffectLook.Glow)]
            public static EffectSprite Draw(in Particle Particle,in $T$Effect Self){
                var Part=Math.Clamp(Particle.Age/Particle.Life,0f,1f);
                var Shown=1f;
                if(Particle.Age<0f){Shown=0f;}
                return new(Particle.Position,Self.Size.At(Part)*Particle.Scale,Self.Color*(Self.Brightness*Self.White*(1f-Part)),Shown);
            }
        }
        /// <summary>知らせの場所に、粒と音を作る。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        public struct $T$Show:ISystem{
            private float White;
            public void Spawn(ref Transform Transform,ref $T$Effect Effect,ref AudioSource Sound,ref Lifetime Lifetime){}
            public void Update(in PostProcessVolume Post){
                this.White=MathF.Pow(2f,(Post.MinEv100+MathF.Max(Post.MinEv100,Post.MaxEv100))*0.5f-Post.ExposureCompensation)*1.2f;
                if(Post.ExposureMethod==ExposureMethod.Manual){this.White=MathF.Pow(2f,Post.MinEv100-Post.ExposureCompensation)*1.2f;}
                if(Post.ExposureMethod==ExposureMethod.Legacy){this.White=0f;}
            }
            public void Update(in $T$Burst Burst,ref State State){
                var Effect=new $T$Effect();
                if(this.White>0f){Effect.White=this.White;}
                State.World.CreateDeferred(new Transform{Position=Burst.Place},Effect,new AudioSource{Sound="$Sound$",MaximumDistance=60f},new Lifetime{Seconds=LogicalScalar.FromSingle($Stay$)});
            }
        }

        """+PlayerCode;

    private const string DestructionCode="""
        /// <summary>割れた所から出る粉じん。</summary>
        [Effect(Capacity=$Capacity$)]
        public struct $T$Effect(){
            /// <summary>1 回に出す粒の数。</summary>
            public int Count=$Count$;
            /// <summary>広がる速さ（m/s）。</summary>
            public float Speed=$Speed$;
            /// <summary>消えるまでの秒。</summary>
            public float LifeSeconds=$Life$;
            /// <summary>粉じんのさし渡し（m）。「寿命の割合 大きさ」を並べる。</summary>
            public OverLife Size=new(){Keys="0 0.15, 1 0.9"};
            public Vector3 Color=new($Color$);
            public struct Particle{
                public Vector3 Position;
                public Vector3 Velocity;
                public float Age;
                public float Life;
                public float Scale;
                public float Angle;
            }

            [EffectBirth(Count=nameof(Count))]
            public static void Spawn(ref Particle Particle,in $T$Effect Self,in EffectFrame Frame,ref EffectRandom Random){
                Particle.Position=Frame.Origin+Random.InBox()*0.3f;
                Particle.Velocity=Random.OnSphere()*(Self.Speed*Random.Range(0.2f,0.6f));
                Particle.Life=Self.LifeSeconds*Random.Range(0.6f,1f);
                Particle.Scale=Random.Range(0.6f,1.4f);
                Particle.Angle=Random.Unit()*MathF.Tau;
            }
            public static void Move(ref Particle Particle,in EffectFrame Frame){
                Motion.Fall(ref Particle.Velocity,0.6f,Frame.Step);
                Motion.Drag(ref Particle.Velocity,Vector3.Zero,2.5f,Frame.Step);
                Motion.Move(ref Particle.Position,Particle.Velocity,Frame.Step);
            }
            [EffectDraw(Look=EffectLook.Smoke)]
            public static EffectSprite Draw(in Particle Particle,in $T$Effect Self){
                var Part=Math.Clamp(Particle.Age/Particle.Life,0f,1f);
                return new(Particle.Position,Self.Size.At(Part)*Particle.Scale,Self.Color,0.35f*(1f-Part)){Angle=Particle.Angle};
            }
        }
        /// <summary>壊れる物に付ける。割れた時に、粉じんと音を出す。</summary>
        public struct $T$Player(){
            /// <summary>ゲームが始まってから、自分で割れるまでの秒。0 なら、知らせか衝突を待つ。</summary>
            public float BreakAfterSeconds=0f;
        }
        public struct $T$PlayerState:IRuntimeComponent<$T$Player>{
            public float Waited;
            public int Breaks;
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        public struct $T$Watch:ISystem{
            public void Spawn(ref Transform Transform,ref $T$Effect Effect,ref AudioSource Sound,ref Lifetime Lifetime){}
            public void Update(Entity Entity,in Transform Transform,in $T$Player Player,ref $T$PlayerState Runtime,in DestructibleState Broken,in EventWriter<$T$Burst> Bursts,ref State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime||State.FixedTickRate<=0){return;}
                if(Broken.BreakSerial!=Runtime.Breaks){
                    // 1 度に割れると続けて知らせが来るので、始めの 1 回だけ音と粉じんを出す。
                    if(Runtime.Breaks==0){
                        State.World.CreateDeferred(new Transform{Position=Broken.LastBreakPosition},new $T$Effect(),new AudioSource{Sound="$Sound$",MaximumDistance=60f},new Lifetime{Seconds=LogicalScalar.FromSingle($Stay$)});
                    }
                    Runtime.Breaks=Broken.BreakSerial;
                }
                if(Player.BreakAfterSeconds<=0f||Runtime.Waited<0f){return;}
                Runtime.Waited+=1f/State.FixedTickRate;
                if(Runtime.Waited<Player.BreakAfterSeconds||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
                Runtime.Waited=-1f;
                Bursts.Send(new $T$Burst{Place=new(World.M41,World.M42,World.M43)});
            }
        }
        /// <summary>知らせの場所の、壊れる物を割り、かけらを飛ばす。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        public struct $T$Strike:ISystem{
            public void Spawn(ref Transform Transform,ref StrainField Strain,ref StrainFieldState Struck,ref ForceField Force,ref ForceFieldState Pushed,ref Lifetime Lifetime){}
            public void Update(in $T$Burst Burst,ref State State)=>State.World.CreateDeferred(new Transform{Position=Burst.Place},
                new StrainField{Radius=2,Strain=LogicalScalar.FromSingle($Strain$)},new StrainFieldState(),
                new ForceField{Radius=2,Speed=LogicalScalar.FromSingle($Speed$)},new ForceFieldState(),new Lifetime{Seconds=LogicalScalar.FromSingle(0.1f)});
        }

        """;

    private const string FluidCode="""
        /// <summary>水のしぶき。知らせを受けるたびに作り、消えるまで残す。</summary>
        [Effect(Capacity=$Capacity$)]
        public struct $T$Effect(){
            /// <summary>1 回に出すしぶきの数。</summary>
            public int Count=$Count$;
            /// <summary>飛び出す速さ（m/s）。</summary>
            public float Speed=$Speed$;
            /// <summary>下へ引く強さ（m/s²）。</summary>
            public float Gravity=$Gravity$;
            /// <summary>しぶきが消えるまでの秒。</summary>
            public float LifeSeconds=$Life$;
            /// <summary>しぶきのさし渡し（m）。「寿命の割合 大きさ」を並べる。</summary>
            public OverLife Size=new(){Keys="0 0.14, 1 0.05"};
            public Vector3 Color=new($Color$);
            public struct Particle{
                public Vector3 Position;
                public Vector3 Velocity;
                public float Age;
                public float Life;
                public float Scale;
            }

            [EffectBirth(Count=nameof(Count))]
            public static void Spawn(ref Particle Particle,in $T$Effect Self,in EffectFrame Frame,ref EffectRandom Random){
                var Angle=Random.Unit()*MathF.Tau;
                var Rise=Random.Range(0.8f,1.5f);
                var Direction=new Vector3(MathF.Cos(Angle)*MathF.Cos(Rise),MathF.Sin(Rise),MathF.Sin(Angle)*MathF.Cos(Rise));
                Particle.Position=Frame.Origin;
                Particle.Velocity=Frame.Turn(Direction)*(Self.Speed*Random.Range(0.55f,1.3f));
                Particle.Age=-Random.Range(0f,0.18f);
                Particle.Life=Self.LifeSeconds;
                Particle.Scale=Random.Range(0.57f,1.43f);
            }
            public static void Move(ref Particle Particle,in $T$Effect Self,in EffectFrame Frame){
                if(Particle.Age>=0f){
                    Motion.Fall(ref Particle.Velocity,Self.Gravity,Frame.Step);
                    Motion.Move(ref Particle.Position,Particle.Velocity,Frame.Step);
                }
            }
            [EffectDraw(Look=EffectLook.Smoke)]
            public static EffectSprite Draw(in Particle Particle,in $T$Effect Self){
                var Part=Math.Clamp(Particle.Age/Particle.Life,0f,1f);
                var Shown=0.85f*(1f-Part);
                if(Particle.Age<0f){Shown=0f;}
                return new(Particle.Position,Self.Size.At(Part)*Particle.Scale,Vector3.Lerp(Self.Color,Vector3.One,0.5f),Shown);
            }
        }
        /// <summary>知らせの場所に、しぶきと音を作り、そこの水面へ水を足して波を立てる。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        public struct $T$Show:ISystem{
            public void Spawn(ref Transform Transform,ref $T$Effect Effect,ref AudioSource Sound,ref Lifetime Lifetime){}
            public void Spawn(ref Transform Transform,ref WaterSource Source,ref Lifetime Lifetime){}
            public void Update(in $T$Burst Burst,ref State State){
                var Place=new Transform{Position=Burst.Place};
                State.World.CreateDeferred(Place,new $T$Effect(),new AudioSource{Sound="$Sound$",MaximumDistance=60f},new Lifetime{Seconds=LogicalScalar.FromSingle($Stay$)});
                State.World.CreateDeferred(Place,new WaterSource{Rate=LogicalScalar.FromSingle($Rate$),Radius=LogicalScalar.FromSingle($Radius$)},new Lifetime{Seconds=LogicalScalar.FromSingle($Pour$)});
            }
        }

        """+PlayerCode;
}
