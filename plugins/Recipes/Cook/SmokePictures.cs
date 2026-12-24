using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Recipes;

/// <summary>
/// 流れる煙と炎を計算して、横から見た絵にする。計算は、プラグイン <c>Smoke</c> の効果と同じ C# を、CPU で動かす。
/// 遠くの煙や、数の多い煙を、箱の計算をせずに <c>Sprite</c> で出すのに使う。
/// </summary>
public sealed class SmokePictures:IPictureRecipe {
    /// <summary>箱の大きさ（m）。絵には、横と高さのうち、長い方がちょうど入る。</summary>
    public Vector3 Size=new(3f,3f,3f);
    /// <summary>いちばん長い辺の目の数。計算の時間は、この 3 乗で増える。</summary>
    public int Resolution=48;
    /// <summary>煙の出る所の、箱の底の真ん中からの高さと、広さ（m）。</summary>
    public float SourceHeight=0.35f;
    public float SourceRadius=0.3f;
    /// <summary>1 秒に出る煙と熱の量、上へ吹き出す速さ（m/s）。</summary>
    public float Smoke=4f;
    public float Heat=6f;
    public float Speed=1.5f;
    /// <summary>出し続ける時間（秒）。短くすると、爆発のように 1 度だけ出る。</summary>
    public float Pouring=float.MaxValue;
    /// <summary>始めのコマまでに、先に進めておく時間（秒）。</summary>
    public float Warmup=1f;
    /// <summary>煙の反射率と濃さ（1 m あたり）、渦を戻す強さ、浮き上がる強さ（m/s²）。</summary>
    public Vector3 Color=new(0.35f,0.34f,0.33f);
    public float Thickness=7f;
    public float Swirl=1.2f;
    public float Buoyancy=9f;
    /// <summary>煙が消える速さと、冷める速さ（1 秒あたり）。</summary>
    public float Fading=0.35f;
    public float Cooling=1.3f;
    /// <summary>箱の中を横へ流れる風（m/s）。</summary>
    public float Wind=0f;
    /// <summary>太陽への向き。煙の、太陽の側が明るくなる。</summary>
    public Vector3 Sun=new(0.5f,1f,-0.4f);

    private EffectBox Box;
    private Smoke.Air[]Cells=[];
    private EffectFog[]Shown=[];
    private Smoke Settings;

    public void Start(ref EffectRandom Random){
        this.Settings=new(){
            Size=this.Size,Resolution=this.Resolution,Buoyancy=this.Buoyancy,Swirl=this.Swirl,Fading=this.Fading,Cooling=this.Cooling,Color=this.Color,Thickness=this.Thickness,Embers=0f
        };
        this.Box=EffectBox.Of(Vector3.Zero,this.Size,this.Resolution,2_000_000)??throw new Cook.RecipeException("error RCP004: 'Size' of SmokePictures must be more than 0.");
        this.Cells=new Smoke.Air[this.Box.Count];
        // 同じ種なら同じ渦になり、種を変えると違う渦になる。
        this.Turn=Random.Range(0f,1000f);
        for(var Tick=0;Tick<(int)(this.Warmup*60f);Tick++){ this.Advance(Tick/60f,1f/60f); }
        this.Look();
    }
    private float Turn;
    public void Step(float Time,float Step,ref EffectRandom Random){
        this.Advance(this.Warmup+Time,Step);
        this.Shown=[];
    }
    private void Advance(float Time,float Step){
        var Frame=new EffectFrame{ Step=Step,Time=Time+this.Turn,Right=Vector3.UnitX,Up=Vector3.UnitY,Forward=Vector3.UnitZ };
        var Scene=new EffectScene();
        Scene.Begin(null,(ulong)(Frame.Time*60f),60);
        if(Time<this.Pouring){
            var Outlet=new SmokeOutlet(new(0f,this.SourceHeight-this.Size.Y*0.5f,0f),this.SourceRadius,this.Smoke,this.Heat,Vector3.UnitY*this.Speed);
            Scene.Put(in Outlet);
        }
        if(this.Wind!=0f){ Scene.Add(new EffectWind(WindShape.Everywhere,Logical.Vector3.Zero,Vector3.UnitX,this.Wind,0f,0.3f,2f)); }
        var Near=new EffectNear(default,Frame,this.Size.Length());
        var Sources=new SmokeSources(new(SmokeSources.Gather(Scene,in Near,[])));
        var Wind=new Effects.Wind(new(Effects.Wind.Gather(Scene,in Near,[])));
        var Around=default(SceneSurface);
        var Settings=this.Settings;
        this.Run((ref Smoke.Air Cell,in EffectVolume<Smoke.Air>Before,in EffectCell Here)=>Effects.Smoke.Carry(ref Cell,Before,Here,Settings,Frame,Sources,Around,Wind));
        this.Run((ref Smoke.Air Cell,in EffectVolume<Smoke.Air>Before,in EffectCell Here)=>Effects.Smoke.Curl(ref Cell,Before,Here,Settings,Frame));
        this.Run(Effects.Smoke.Measure);
        this.Relax();
        this.Run(Effects.Smoke.Settle);
    }
    private delegate void Stage(ref Smoke.Air Cell,in EffectVolume<Smoke.Air>Around,in EffectCell Here);
    private EffectCell At(int Index,int Turn=0)=>this.Box.Cell(Index%this.Box.CountR,Index/this.Box.CountR%this.Box.CountU,Index/(this.Box.CountR*this.Box.CountU),Turn);
    /// <summary>どの目も、書く前の値を読む。</summary>
    private void Run(Stage Stage){
        var Before=new EffectVolume<Smoke.Air>(this.Box,this.Cells);
        var Next=(Smoke.Air[])this.Cells.Clone();
        Parallel.For(0,this.Box.CountF,Slice=>{
            var Row=this.Box.CountR*this.Box.CountU;
            for(var Index=Slice*Row;Index<(Slice+1)*Row;Index++){ Stage(ref Next[Index],in Before,this.At(Index)); }
        });
        this.Cells=Next;
    }
    /// <summary>市松の片方ずつを、書いてすぐ読む。隣は必ずもう片方なので、並べて動かしても答えは変わらない。</summary>
    private void Relax(){
        var Rounds=((EffectRepeatAttribute)Attribute.GetCustomAttribute(typeof(Smoke).GetMethod(nameof(Effects.Smoke.Relax))!,typeof(EffectRepeatAttribute))!).Count;
        var Around=new EffectVolume<Smoke.Air>(this.Box,this.Cells);
        for(var Turn=0;Turn<Rounds;Turn++){
            Parallel.For(0,this.Box.CountF,Slice=>{
                var Row=this.Box.CountR*this.Box.CountU;
                for(var Index=Slice*Row;Index<(Slice+1)*Row;Index++){
                    var Here=this.At(Index,Turn);
                    if((Here.R+Here.U+Here.F+Turn)%2==0){ Effects.Smoke.Relax(ref this.Cells[Index],in Around,in Here); }
                }
            });
        }
    }
    /// <summary>目ごとの、煙の濃さ、熱さ、太陽の届き方。</summary>
    private void Look(){
        var Scene=new EffectScene();
        Scene.Begin(null,0ul,60);
        Scene.Put(new EffectSun(Vector3.Normalize(this.Sun),1f));
        var Light=new SunLight(new(SunLight.Gather(Scene,default,[])));
        var Around=new EffectVolume<Smoke.Air>(this.Box,this.Cells);
        var Settings=this.Settings;
        var Result=new EffectFog[this.Cells.Length];
        Parallel.For(0,Result.Length,Index=>Result[Index]=Effects.Smoke.Shown(this.Cells[Index],Around,this.At(Index),Settings,Light));
        this.Shown=Result;
    }

    public RecipePixel At(Vector2 Place){
        lock(this.Cells){
            if(this.Shown.Length==0){ this.Look(); }
        }
        var Longest=MathF.Max(this.Size.X,this.Size.Y);
        var Spot=new Vector2((Place.X-0.5f)*Longest/this.Box.Meters.X+this.Box.CountR*0.5f-0.5f,(0.5f-Place.Y)*Longest/this.Box.Meters.Y+this.Box.CountU*0.5f-0.5f);
        if(Spot.X< -0.5f||Spot.Y< -0.5f||Spot.X>this.Box.CountR-0.5f||Spot.Y>this.Box.CountU-0.5f){ return new(this.Color,0f); }
        // 箱の端に着いた煙が、まっすぐ切れて見えないように、絵の端で薄くする。
        var Edge=MathF.Min(MathF.Min(Place.X,1f-Place.X),MathF.Min(Place.Y,1f-Place.Y));
        var Fade=Easing(Math.Clamp(Edge/EdgeWidth,0f,1f));
        var Passed=1f;
        var Color=Vector3.Zero;
        var Glow=Vector3.Zero;
        // 手前から奥へたどる。
        for(var Slice=0;Slice<this.Box.CountF;Slice++){
            var Fog=this.FogAt(Spot,Slice);
            var Kept=MathF.Exp(-Fog.Density*Fade*this.Box.Meters.Z);
            Color+=this.Color*((0.25f+0.75f*Fog.Light)*Passed*(1f-Kept));
            Glow+=Fire(Fog.Heat)*(Fade*Passed*this.Box.Meters.Z*2f);
            Passed*=Kept;
        }
        var Opacity=1f-Passed;
        if(Opacity<=0f){ return new(this.Color,0f,Glow); }
        return new(Color/Opacity,Opacity,Glow);
    }
    private EffectFog FogAt(Vector2 Spot,int Slice){
        var (R,U)=((int)MathF.Floor(Spot.X),(int)MathF.Floor(Spot.Y));
        var (PartR,PartU)=(Spot.X-R,Spot.Y-U);
        var Result=new EffectFog(0f,0f,0f);
        for(var Corner=0;Corner<4;Corner++){
            var (SideR,SideU)=(Corner&1,Corner>>1);
            var Weight=float.Lerp(1f-PartR,PartR,SideR)*float.Lerp(1f-PartU,PartU,SideU);
            var Fog=this.Shown[Math.Clamp(R+SideR,0,this.Box.CountR-1)+this.Box.CountR*(Math.Clamp(U+SideU,0,this.Box.CountU-1)+this.Box.CountU*Slice)];
            Result.Density+=Fog.Density*Weight;
            Result.Heat+=Fog.Heat*Weight;
            Result.Light+=Fog.Light*Weight;
        }
        return Result;
    }
    /// <summary>薄くする、絵の端の幅（絵の 1 辺に対する割合）。</summary>
    private const float EdgeWidth=0.15f;
    private static float Easing(float Value)=>Value*Value*(3f-2f*Value);
    /// <summary>熱さから、暗い赤、だいだい、黄へ変わる色。</summary>
    private static Vector3 Fire(float Heat){
        var Hot=Math.Clamp(Heat,0f,1f);
        return new Vector3(Hot*Hot,Hot*Hot*Hot*0.45f,Hot*Hot*Hot*Hot*0.12f);
    }
}
